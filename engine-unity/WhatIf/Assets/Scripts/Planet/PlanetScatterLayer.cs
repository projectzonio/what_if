using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using NightRacer.StreamingRuntime;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.WorldGen;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-186: the Unity side of the planet scatter. Worker thread (PlanetView.OnBuilt): PlanetScatter.Build per sector, kept as sector-local instances. Main thread: when a sector is integrated its instances are turned into world
    /// matrices of the current PlanetFrame (the same transform the sector mesh gets: ToUnity(centre) + RotationOf(up, north)) and handed to WorldGenScatter (instanced, LOD, fade, frustum buckets, no GameObject per
    /// instance); a Rebase re-makes the matrices of every shown sector. Numbers: BuildMs (worker) and ShowMs (main thread, per sector).
    /// </summary>
    public sealed class PlanetScatterLayer
    {
        public readonly ulong Seed; public readonly WorldGenScatter Draw;
        readonly ConcurrentDictionary<SectorId, List<PInst>> lists = new ConcurrentDictionary<SectorId, List<PInst>>();
        readonly Dictionary<SectorId, QuadSector> shown = new Dictionary<SectorId, QuadSector>();
        [ThreadStatic] static float[] tlsForest, tlsH;
        public readonly CostLog BuildMs = new CostLog(), ShowMs = new CostLog(), RebaseMs = new CostLog();
        public readonly int[] KindTotal = new int[PlanetScatter.Rock + PlanetScatter.RockVariants]; public long Instances, Sectors; public int MaxInSector;
        readonly object statGate = new object();

        public PlanetScatterLayer(ulong seed) { Seed = seed; Draw = new WorldGenScatter(); }

        public void SetCamera(Camera cam) { Draw.SetCamera(cam); }
        public void Unhook() { Draw.Unhook(); }

        /// <summary>Worker thread: forest per vertex already computed by the caller (same smoothing as the vertex colour).</summary>
        public void OnBuilt(SectorId id, AdaptedSector o, float[] forest)
        {
            var sw = Stopwatch.StartNew();
            var h = tlsH ?? (tlsH = new float[AdaptedSector.Count]);
            for (int n = 0; n < AdaptedSector.Count; n++) h[n] = (float)(o.PlanetBase[n] + o.Contribution[n]);
            List<PInst> l = PlanetScatter.Build(Seed, id, o.Lx, o.Ly, o.Lz, o.Surface, h, forest);
            lists[id] = l;
            double ms = sw.Elapsed.TotalMilliseconds;
            lock (statGate)
            {
                BuildMs.Add(ms); Instances += l.Count; Sectors++; if (l.Count > MaxInSector) MaxInSector = l.Count;
                for (int i = 0; i < l.Count; i++) KindTotal[l[i].Kind < PlanetScatter.Rock ? l[i].Kind : PlanetScatter.Rock + l[i].Variant]++;
            }
        }

        /// <summary>Instance list of a built sector (null when not built); the test and the shot report read it.</summary>
        public List<PInst> ListOf(SectorId id) { List<PInst> l; return lists.TryGetValue(id, out l) ? l : null; }

        /// <summary>Main thread: the sector was integrated.</summary>
        public void Show(SectorId id, QuadSector sec, PlanetFrame f)
        {
            List<PInst> l; if (!lists.TryGetValue(id, out l)) return;
            var sw = Stopwatch.StartNew();
            shown[id] = sec; Push(id, sec, l, f);
            ShowMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        static NightRacer.Streaming.SectorId SKey(SectorId id) { return new NightRacer.Streaming.SectorId((id.Face << 16) | id.Col, id.Row); }   // WorldGenScatter keys its sectors by the streaming (x, z) id

        public void Release(SectorId id) { if (shown.Remove(id)) Draw.Remove(SKey(id)); List<PInst> l; lists.TryRemove(id, out l); }

        public void Rebase(PlanetFrame f)
        {
            var sw = Stopwatch.StartNew();
            foreach (var kv in shown) { List<PInst> l; if (lists.TryGetValue(kv.Key, out l)) Push(kv.Key, kv.Value, l, f); }
            RebaseMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        void Push(SectorId id, QuadSector sec, List<PInst> l, PlanetFrame f)
        {
            int n = l.Count;
            var m = new Matrix4x4[n]; var k = new byte[n]; var p = new Vector3[n];
            Vector3 c = f.ToUnity(sec.Centre); Quaternion rs = f.RotationOf(sec.Up, sec.North); Matrix4x4 ms = Matrix4x4.TRS(c, rs, Vector3.one);
            for (int i = 0; i < n; i++)
            {
                PInst it = l[i];
                Matrix4x4 loc = Matrix4x4.TRS(new Vector3(it.X, it.Y, it.Z), Quaternion.Euler(0f, -it.Yaw * Mathf.Rad2Deg, 0f), new Vector3(it.Scale, it.Scale, it.Scale));
                m[i] = ms * loc; k[i] = it.Kind == PlanetScatter.Rock ? (byte)(10 + it.Variant) : it.Kind; p[i] = new Vector3(m[i].m03, m[i].m13, m[i].m23);
            }
            Draw.AddMatrices(SKey(id), m, k, p, n);
        }

        public string Describe()
        {
            string kinds = "tree " + KindTotal[0] + ", bush " + KindTotal[1] + ", house " + KindTotal[2] + ", street tree " + KindTotal[3] + ", rock " + (KindTotal[PlanetScatter.Rock] + KindTotal[PlanetScatter.Rock + 1] + KindTotal[PlanetScatter.Rock + 2]);
            return "planet scatter: " + Sectors + " sectors built, " + Instances + " instances (" + kinds + "), max " + MaxInSector + " in one sector, mean " + (Sectors > 0 ? (Instances / (double)Sectors).ToString("F0") : "0") + "; worker build ms " + BuildMs.Summary + "; main-thread show ms " + ShowMs.Summary + "; rebase re-matrix ms " + RebaseMs.Summary + "; " + Draw.Describe();
        }
    }
}
