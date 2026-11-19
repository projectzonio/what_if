using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using NightRacer.StreamingRuntime;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-186 / RG-193 / RG-194: the Unity side of the planet scatter. Worker thread (PlanetView.OnBuilt): PlanetScatter.Build per sector + quantized forest density per instance.
    /// Main thread (Push): routes rocks to WorldGenScatter (procedural), trees/bushes/street trees to PlanetVegetation, and houses to PlanetHouses (12 procedural PBR variants).
    /// </summary>
    public sealed class PlanetScatterLayer
    {
        public readonly ulong Seed;
        public readonly WorldGenScatter Draw;
        public readonly PlanetVegetation Veg;
        public readonly PlanetVegetationSeasonal VegSeasonal;
        public readonly PlanetHouses Houses;

        sealed class SectorEntry
        {
            public List<PInst> List;
            public Matrix4x4[] ProcLoc, VegLoc, HouseLoc, ProcW, VegW, HouseW;
            public byte[] ProcKind, VegSp, HouseVar;
            public Vector3[] ProcPos, VegPos, HousePos;
            public Vec3[] VegDir;
            public SurfaceSample[] VegSurf;
            public ulong[] VegSeed;
            public int ProcN, VegN, HouseN;
        }
        readonly ConcurrentDictionary<SectorId, SectorEntry> lists = new ConcurrentDictionary<SectorId, SectorEntry>();
        readonly Dictionary<SectorId, QuadSector> shown = new Dictionary<SectorId, QuadSector>();
        [ThreadStatic] static float[] tlsH;
        public readonly CostLog BuildMs = new CostLog(), ShowMs = new CostLog(), RebaseMs = new CostLog();
        public readonly int[] KindTotal = new int[PlanetScatter.Rock + PlanetScatter.RockVariants];
        public long Instances, Sectors;
        public int MaxInSector;
        readonly object statGate = new object();

        public PlanetScatterLayer(ulong seed)
        {
            Seed = seed;
            PlanetSeasonalVegState.InitFromArgs();
            Draw = new WorldGenScatter();
            if (PlanetSeasonalVegState.Enabled) VegSeasonal = new PlanetVegetationSeasonal();
            else Veg = new PlanetVegetation();
            Houses = new PlanetHouses();
        }

        public void SetCamera(Camera cam) { Draw.SetCamera(cam); if (VegSeasonal != null) VegSeasonal.SetCamera(cam); else Veg.SetCamera(cam); Houses.SetCamera(cam); }
        public void Unhook() { Draw.Unhook(); if (VegSeasonal != null) VegSeasonal.Dispose(); else Veg.Unhook(); Houses.Dispose(); }

        /// <summary>Worker thread: forest per vertex already computed by the caller (same smoothing as the vertex colour).</summary>
        public void OnBuilt(SectorId id, AdaptedSector o, float[] forest)
        {
            var sw = Stopwatch.StartNew();
            var h = tlsH ?? (tlsH = new float[AdaptedSector.Count]);
            for (int n = 0; n < AdaptedSector.Count; n++) h[n] = (float)(o.PlanetBase[n] + o.Contribution[n]);
            List<PInst> l = PlanetScatter.Build(Seed, id, o.Lx, o.Ly, o.Lz, o.Surface, h, forest);
            int cnt = l.Count, nProc = 0, nVeg = 0, nHouse = 0;
            for (int i = 0; i < cnt; i++) { byte kd = l[i].Kind; if (kd == PlanetScatter.House) nHouse++; else if (kd >= PlanetScatter.Rock) nProc++; else nVeg++; }
            var e = new SectorEntry
            {
                List = l, ProcN = nProc, VegN = nVeg, HouseN = nHouse,
                ProcLoc = nProc > 0 ? new Matrix4x4[nProc] : Array.Empty<Matrix4x4>(),
                ProcW = nProc > 0 ? new Matrix4x4[nProc] : Array.Empty<Matrix4x4>(),
                ProcKind = nProc > 0 ? new byte[nProc] : Array.Empty<byte>(),
                ProcPos = nProc > 0 ? new Vector3[nProc] : Array.Empty<Vector3>(),
                VegLoc = nVeg > 0 ? new Matrix4x4[nVeg] : Array.Empty<Matrix4x4>(),
                VegW = nVeg > 0 ? new Matrix4x4[nVeg] : Array.Empty<Matrix4x4>(),
                VegSp = nVeg > 0 ? new byte[nVeg] : Array.Empty<byte>(),
                VegPos = nVeg > 0 ? new Vector3[nVeg] : Array.Empty<Vector3>(),
                VegDir = (nVeg > 0 && VegSeasonal != null) ? new Vec3[nVeg] : null,
                VegSurf = (nVeg > 0 && VegSeasonal != null) ? new SurfaceSample[nVeg] : null,
                VegSeed = (nVeg > 0 && VegSeasonal != null) ? new ulong[nVeg] : null,
                HouseLoc = nHouse > 0 ? new Matrix4x4[nHouse] : Array.Empty<Matrix4x4>(),
                HouseW = nHouse > 0 ? new Matrix4x4[nHouse] : Array.Empty<Matrix4x4>(),
                HouseVar = nHouse > 0 ? new byte[nHouse] : Array.Empty<byte>(),
                HousePos = nHouse > 0 ? new Vector3[nHouse] : Array.Empty<Vector3>(),
            };
            const int V = AdaptedSector.Verts;
            float x0 = o.Lx[0], z0 = o.Lz[0], dx = o.Lx[V - 1] - x0, dz = o.Lz[(V - 1) * V] - z0;
            float invX = Mathf.Abs(dx) > 1e-3f ? (V - 1) / dx : 0f, invZ = Mathf.Abs(dz) > 1e-3f ? (V - 1) / dz : 0f;
            int ip = 0, iv = 0, ih = 0;
            float[] hx = nHouse > 0 ? new float[nHouse] : Array.Empty<float>();
            float[] hz = nHouse > 0 ? new float[nHouse] : Array.Empty<float>();
            for (int i = 0; i < cnt; i++)
            {
                PInst it = l[i];
                if (it.Kind == PlanetScatter.House)
                {
                    int vr = (int)(HashInst(id, i) % PlanetHouseMeshes.VariantCount);
                    for (int attempt = 0; attempt < PlanetHouseMeshes.VariantCount; attempt++)
                    {
                        bool clash = false;
                        for (int j = 0; j < ih; j++)
                        {
                            float ddx = it.X - hx[j], ddz = it.Z - hz[j];
                            if (ddx * ddx + ddz * ddz < 1024f && e.HouseVar[j] == vr) { clash = true; break; }
                        }
                        if (!clash) break;
                        vr = (vr + 1) % PlanetHouseMeshes.VariantCount;
                    }
                    hx[ih] = it.X; hz[ih] = it.Z;
                    e.HouseLoc[ih] = Matrix4x4.TRS(new Vector3(it.X, it.Y, it.Z), Quaternion.Euler(0f, -it.Yaw * Mathf.Rad2Deg, 0f), new Vector3(it.Scale, it.Scale, it.Scale));
                    e.HouseVar[ih] = (byte)vr;
                    ih++;
                }
                else if (it.Kind >= PlanetScatter.Rock)
                {
                    e.ProcLoc[ip] = Matrix4x4.TRS(new Vector3(it.X, it.Y, it.Z), Quaternion.Euler(0f, -it.Yaw * Mathf.Rad2Deg, 0f), new Vector3(it.Scale, it.Scale, it.Scale));
                    e.ProcKind[ip] = (byte)(10 + it.Variant);
                    ip++;
                }
                else
                {
                    float fval = 0.5f;
                    if (forest != null)
                    {
                        int ci = Mathf.Clamp(Mathf.RoundToInt((it.X - x0) * invX), 0, V - 1);
                        int cj = Mathf.Clamp(Mathf.RoundToInt((it.Z - z0) * invZ), 0, V - 1);
                        fval = forest[cj * V + ci];
                    }
                    byte sp; float sc;
                    uint ih2 = HashInst(id, i);
                    PickSpecies(it.Kind, fval, ih2, out sp, out sc);
                    e.VegLoc[iv] = Matrix4x4.TRS(new Vector3(it.X, it.Y, it.Z), Quaternion.Euler(0f, -it.Yaw * Mathf.Rad2Deg, 0f), new Vector3(sc, sc, sc));
                    e.VegSp[iv] = sp;
                    if (e.VegDir != null)
                    {
                        var sec = new QuadSector(id);
                        Vec3 wp = sec.Centre + sec.East * it.X + sec.Up * it.Y + sec.North * it.Z;
                        Vec3 dir = wp.Normalized();
                        e.VegDir[iv] = dir;
                        e.VegSurf[iv] = PlanetColors.Surface(Seed).Sample(dir);
                        e.VegSeed[iv] = Seed ^ ((ulong)ih2 << 32) ^ (ulong)(uint)i;
                    }
                    iv++;
                }
            }
            lists[id] = e;
            double ms = sw.Elapsed.TotalMilliseconds;
            lock (statGate)
            {
                BuildMs.Add(ms); Instances += l.Count; Sectors++; if (l.Count > MaxInSector) MaxInSector = l.Count;
                for (int i = 0; i < l.Count; i++) KindTotal[l[i].Kind < PlanetScatter.Rock ? l[i].Kind : PlanetScatter.Rock + l[i].Variant]++;
            }
        }

        /// <summary>Instance list of a built sector (null when not built); the test and the shot report read it.</summary>
        public List<PInst> ListOf(SectorId id) { SectorEntry e; return lists.TryGetValue(id, out e) ? e.List : null; }

        /// <summary>Main thread: the sector was integrated.</summary>
        public void Show(SectorId id, QuadSector sec, PlanetFrame f)
        {
            SectorEntry e; if (!lists.TryGetValue(id, out e)) return;
            var sw = Stopwatch.StartNew();
            shown[id] = sec; Push(id, sec, e, f);
            ShowMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        static NightRacer.Streaming.SectorId SKey(SectorId id) { return new NightRacer.Streaming.SectorId((id.Face << 16) | id.Col, id.Row); }

        public void Hide(SectorId id)
        {
            if (shown.Remove(id))
            {
                Draw.Remove(SKey(id));
                if (VegSeasonal != null) VegSeasonal.Remove(id); else Veg.Remove(id);
                Houses.Remove(id);
            }
        }

        public void Release(SectorId id)
        {
            Hide(id);
            SectorEntry e; lists.TryRemove(id, out e);
        }

        public void Rebase(PlanetFrame f)
        {
            var sw = Stopwatch.StartNew();
            foreach (var kv in shown) { SectorEntry e; if (lists.TryGetValue(kv.Key, out e)) Push(kv.Key, kv.Value, e, f); }
            RebaseMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        static uint HashInst(SectorId id, int idx)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)id.Face) * 16777619u;
                h = (h ^ (uint)id.Row) * 16777619u;
                h = (h ^ (uint)id.Col) * 16777619u;
                h = (h ^ (uint)idx) * 16777619u;
                h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
                return h;
            }
        }

        static void PickSpecies(byte kind, float forest, uint h, out byte species, out float scale)
        {
            float u = (h & 0xFFFFu) / 65535f;
            float u2 = ((h >> 16) & 0xFFFFu) / 65535f;
            if (kind == PlanetScatter.Tree)
            {
                if (forest >= 0.45f)
                {
                    if (u < 0.78f) { species = PlanetVegetationLoader.FirTree; scale = 0.80f + u2 * 0.40f; }
                    else if (u < 0.92f) { species = PlanetVegetationLoader.TreeSmall; scale = 0.85f + u2 * 0.35f; }
                    else { species = PlanetVegetationLoader.Jacaranda; scale = 0.80f + u2 * 0.35f; }
                }
                else
                {
                    if (u < 0.38f) { species = PlanetVegetationLoader.FirTree; scale = 0.80f + u2 * 0.40f; }
                    else if (u < 0.78f) { species = PlanetVegetationLoader.TreeSmall; scale = 0.85f + u2 * 0.35f; }
                    else { species = PlanetVegetationLoader.Jacaranda; scale = 0.80f + u2 * 0.35f; }
                }
                return;
            }
            if (kind == PlanetScatter.StreetTree)
            {
                if (u < 0.65f) { species = PlanetVegetationLoader.TreeSmall; scale = 0.85f + u2 * 0.35f; }
                else { species = PlanetVegetationLoader.FirTree; scale = 0.80f + u2 * 0.25f; }
                return;
            }
            // kind == PlanetScatter.Bush -> understorey & forest-edge shrubs (never scale shrub_sorrel_01 up)
            if (forest >= 0.45f)
            {
                if (u < 0.35f) { species = PlanetVegetationLoader.FirSapling; scale = 0.80f + u2 * 0.40f; }
                else if (u < 0.72f) { species = PlanetVegetationLoader.Fern02; scale = 1.00f + u2 * 0.50f; }
                else if (u < 0.95f) { species = PlanetVegetationLoader.Shrub03; scale = 1.00f + u2 * 0.40f; }
                else { species = PlanetVegetationLoader.ShrubSorrel; scale = 0.80f + u2 * 0.40f; }
            }
            else
            {
                if (u < 0.35f) { species = PlanetVegetationLoader.TreeSmall; scale = 0.30f + u2 * 0.20f; }
                else if (u < 0.70f) { species = PlanetVegetationLoader.FirSapling; scale = 0.80f + u2 * 0.40f; }
                else if (u < 0.90f) { species = PlanetVegetationLoader.Shrub03; scale = 1.00f + u2 * 0.40f; }
                else { species = PlanetVegetationLoader.Fern02; scale = 1.00f + u2 * 0.50f; }
            }
        }

        void Push(SectorId id, QuadSector sec, SectorEntry entry, PlanetFrame f)
        {
            Vector3 c = f.ToUnity(sec.Centre); Quaternion rs = f.RotationOf(sec.Up, sec.North); Matrix4x4 ms = Matrix4x4.TRS(c, rs, Vector3.one);
            for (int i = 0; i < entry.ProcN; i++)
            {
                Matrix4x4 w = ms * entry.ProcLoc[i];
                entry.ProcW[i] = w;
                entry.ProcPos[i] = new Vector3(w.m03, w.m13, w.m23);
            }
            for (int i = 0; i < entry.VegN; i++)
            {
                Matrix4x4 w = ms * entry.VegLoc[i];
                entry.VegW[i] = w;
                entry.VegPos[i] = new Vector3(w.m03, w.m13, w.m23);
            }
            for (int i = 0; i < entry.HouseN; i++)
            {
                Matrix4x4 w = ms * entry.HouseLoc[i];
                entry.HouseW[i] = w;
                entry.HousePos[i] = new Vector3(w.m03, w.m13, w.m23);
            }
            Draw.AddMatrices(SKey(id), entry.ProcW, entry.ProcKind, entry.ProcPos, entry.ProcN);
            if (VegSeasonal != null) VegSeasonal.AddMatrices(id, entry.VegW, entry.VegSp, entry.VegPos, entry.VegDir, entry.VegSurf, entry.VegSeed, entry.VegN);
            else Veg.AddMatrices(id, entry.VegW, entry.VegSp, entry.VegPos, entry.VegN);
            Houses.AddMatrices(id, entry.HouseW, entry.HouseVar, entry.HousePos, entry.HouseN);
        }

        public string Describe()
        {
            string kinds = "tree " + KindTotal[0] + ", bush " + KindTotal[1] + ", house " + KindTotal[2] + ", street tree " + KindTotal[3] + ", rock " + (KindTotal[PlanetScatter.Rock] + KindTotal[PlanetScatter.Rock + 1] + KindTotal[PlanetScatter.Rock + 2]);
            string vegDesc = VegSeasonal != null ? VegSeasonal.Describe() : Veg.Describe();
            return "planet scatter: " + Sectors + " sectors built, " + Instances + " instances (" + kinds + "), max " + MaxInSector + " in one sector, mean " + (Sectors > 0 ? (Instances / (double)Sectors).ToString("F0") : "0")
                + "; worker build ms " + BuildMs.Summary + "; main-thread show ms " + ShowMs.Summary + "; rebase re-matrix ms " + RebaseMs.Summary + "; " + Draw.Describe() + "; " + vegDesc + "; " + Houses.Describe();
        }
    }
}
