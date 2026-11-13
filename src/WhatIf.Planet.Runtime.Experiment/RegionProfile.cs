using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using NightRacer.WorldGen;
using WhatIf.Planet;
using WhatIf.Planet.Runtime;
using WhatIf.Planet.WorldGen;

namespace WhatIf.Planet.Runtime.Experiment
{
    /// <summary>One measured region build: wall ms and allocated bytes of the whole BuildSurface (this thread) plus the per-stage figures from NightRacer.WorldGen.Prof.</summary>
    public sealed class BuildRecord
    {
        public RegionId Id; public double Ms; public long Bytes; public readonly Dictionary<string, (double Ms, long Bytes)> Stages = new Dictionary<string, (double, long)>();
        public string Hash; public int Roads, Nodes;
    }

    /// <summary>
    /// RG-173 rows b2 and b4: builds the 9 regions of block B of RG-169 (F0.L10.r159..161.c1022..1023, F2.L10.r1023.c159..161) on the surface base, sequentially and on 2 threads,
    /// with the stage hook, and hashes every GenResult (graph, settlements, terrain on a 64 m grid) plus 200 sampled sectors so that a before / after run can be compared bit for bit.
    /// </summary>
    public static class RegionProfile
    {
        public static List<RegionId> Block()
        {
            var l = new List<RegionId>();
            for (int r = 159; r <= 161; r++) for (int c = 1022; c <= 1023; c++) l.Add(new RegionId(0, SectorId.RegionLevel, r, c));
            for (int c = 159; c <= 161; c++) l.Add(new RegionId(2, SectorId.RegionLevel, 1023, c));
            return l;
        }

        [ThreadStatic] static Dictionary<string, (double Ms, long Bytes)> cur;

        static void Install()
        {
            Prof.Hook = (n, ms, b) => { var d = cur; if (d == null) return; d.TryGetValue(n, out var v); d[n] = (v.Ms + ms, v.Bytes + b); };
        }

        public static BuildRecord BuildOne(RegionId id, out RegionWorld world)
        {
            var rec = new BuildRecord { Id = id }; cur = rec.Stages;
            long b0 = GC.GetAllocatedBytesForCurrentThread(); long t0 = Stopwatch.GetTimestamp();
            world = RegionWorld.BuildSurface(id, Scenarios.Seed, RegionWorld.ThreadSurface(Scenarios.Seed));
            rec.Ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency; rec.Bytes = GC.GetAllocatedBytesForCurrentThread() - b0;
            cur = null;
            return rec;
        }

        /// <summary>Runs the block sequentially (warm-up build first, not counted) and on 2 threads; returns the records and the sequential worlds.</summary>
        public static void Run(out List<BuildRecord> seq, out List<BuildRecord> par, out List<RegionWorld> worlds, out int gcSeq, out int gcPar, out double wallSeq, out double wallPar)
        {
            Install(); var ids = Block();
            BuildOne(ids[0], out _);                                  // JIT + thread surface warm-up
            seq = new List<BuildRecord>(); worlds = new List<RegionWorld>();
            GC.Collect(); int g0 = GC.CollectionCount(0); var sw = Stopwatch.StartNew();
            foreach (var id in ids) { seq.Add(BuildOne(id, out var w)); worlds.Add(w); }
            wallSeq = sw.Elapsed.TotalSeconds; gcSeq = GC.CollectionCount(0) - g0;
            var parRecs = new BuildRecord[ids.Count]; var parWorlds = new RegionWorld[ids.Count];
            GC.Collect(); g0 = GC.CollectionCount(0); sw.Restart();
            Parallel.For(0, ids.Count, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => { parRecs[i] = BuildOne(ids[i], out parWorlds[i]); });
            wallPar = sw.Elapsed.TotalSeconds; gcPar = GC.CollectionCount(0) - g0;
            par = parRecs.ToList();
            for (int i = 0; i < ids.Count; i++) { par[i].Hash = HashWorld(parWorlds[i], out par[i].Roads, out par[i].Nodes); }
            for (int i = 0; i < ids.Count; i++) { seq[i].Hash = HashWorld(worlds[i], out seq[i].Roads, out seq[i].Nodes); }
            Prof.Hook = null;
        }

        sealed class Hasher
        {
            readonly IncrementalHash h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); readonly byte[] b = new byte[8];
            public void D(double v) { BitConverter.TryWriteBytes(b, BitConverter.DoubleToInt64Bits(v)); h.AppendData(b, 0, 8); }
            public void I(long v) { BitConverter.TryWriteBytes(b, v); h.AppendData(b, 0, 8); }
            public void S(string s) { var x = Encoding.UTF8.GetBytes(s ?? "<null>"); I(x.Length); h.AppendData(x); }
            public void V(V2 p) { D(p.X); D(p.Z); }
            public string Done() => BitConverter.ToString(h.GetHashAndReset()).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>SHA-256 of a whole GenResult: nodes, edges (centreline, heights, curvature), spans, settlements, log and the terrain height on a 64 m grid; ocean / no-site worlds hash their flags.</summary>
        public static string HashWorld(RegionWorld w, out int roads, out int nodes)
        {
            var h = new Hasher(); roads = 0; nodes = 0;
            h.I(w.IsOcean ? 1 : 0); h.I(w.NoSite ? 1 : 0); h.D(w.Spec.City.X); h.D(w.Spec.City.Z); h.D(w.Spec.Half);
            var g = w.Gen; if (g == null) return h.Done();
            h.I(g.Unconnected);
            foreach (var n in g.Graph.Nodes) { h.I(n.Id); h.V(n.P); h.D(n.Y); h.S(n.Kind); h.I(n.Layer); h.I(n.Boundary ? 1 : 0); h.S(n.InterchangeKind); }
            foreach (var e in g.Graph.Edges)
            {
                h.I(e.Id); h.I(e.A); h.I(e.B); h.S(e.Class); h.S(e.Span); h.I(e.Layer); h.I(e.Lanes); h.D(e.WidthM); h.I(e.MaxSpeedKmh); h.I(e.Oneway ? 1 : 0); h.D(e.LengthM);
                h.I(e.Pts.Length); foreach (var p in e.Pts) h.V(p); foreach (var v in e.H) h.D(v); foreach (var v in e.Curv) h.D(v);
            }
            foreach (var s in g.Graph.Spans) { h.I(s.Id); h.S(s.Kind); h.S(s.Class); foreach (int ei in s.Edges) h.I(ei); h.I(s.StartNode); h.I(s.EndNode); h.D(s.LengthM); h.D(s.ClearanceM); h.D(s.CoverDepthM); h.I(s.Viaduct ? 1 : 0); h.I(s.Layer); }
            foreach (var s in g.Settlements) { h.S(s.Name); h.V(s.C); h.D(s.Radius); h.I(s.IsCity ? 1 : 0); }
            foreach (var l in g.Log) h.S(l);
            double half = w.Spec.Half; var m = g.Terrain;
            for (double z = -half; z <= half; z += 64.0) for (double x = -half; x <= half; x += 64.0) h.D(m.Height(x, z));
            roads = g.Graph.Edges.Count; nodes = g.Graph.Nodes.Count;
            return h.Done();
        }

        /// <summary>RG-175 quality row: vertical curvature of every edge interior station (chord spacing like the generator), counted beyond the class limit x VcCountTol 1.02;
        /// edges end at the road cuts, so the stations at an edge end are not counted (same bias before and after). minR = smallest radius found (m).</summary>
        public static void Quality(RegionWorld w, out int stations, out int beyond, out int roadsBeyond, out double minR)
        {
            stations = 0; beyond = 0; roadsBeyond = 0; minR = double.MaxValue;
            var g = w.Gen; if (g == null) return;
            double scale = Math.Max(1e-6, w.Spec.VCurveScale);
            foreach (var e in g.Graph.Edges)
            {
                double kc = 1.0 / (WorldRules.VRadiusMin(e.Class, true) * scale), ks = 1.0 / (WorldRules.VRadiusMin(e.Class, false) * scale); bool any = false;
                for (int i = 1; i + 1 < e.Pts.Length; i++)
                {
                    double a = V2.Dist(e.Pts[i], e.Pts[i - 1]), b = V2.Dist(e.Pts[i + 1], e.Pts[i]);
                    if (a < 1e-6 || b < 1e-6) continue;
                    double k = ((e.H[i + 1] - e.H[i]) / b - (e.H[i] - e.H[i - 1]) / a) / ((a + b) * 0.5);
                    stations++;
                    if (Math.Abs(k) > 1e-9) minR = Math.Min(minR, 1 / Math.Abs(k));
                    if (k < -kc * 1.02 || k > ks * 1.02) { beyond++; any = true; }
                }
                if (any) roadsBeyond++;
            }
        }

        /// <summary>200 sampled sectors (deterministic ids spread over the 9 regions) built with SectorBuild.Build and hashed with SectorHash.Of: id -> hash lines.</summary>
        public static List<string> SectorHashes(List<RegionWorld> worlds)
        {
            var lines = new List<string>(); ulong st = 987654321; int per = 23;
            foreach (var w in worlds)
                for (int k = 0; k < per && lines.Count < 200; k++)
                {
                    int r = (int)(SplitMix64.NextDouble(ref st) * SectorId.PerRegionSide), c = (int)(SplitMix64.NextDouble(ref st) * SectorId.PerRegionSide);
                    var id = new SectorId(w.Id.Face, w.Id.Row * SectorId.PerRegionSide + r, w.Id.Col * SectorId.PerRegionSide + c);
                    var o = new AdaptedSector(); SectorBuild.Build(w, new QuadSector(id), o); lines.Add($"{id.Face} {id.Row} {id.Col} {SectorHash.Of(o)}");
                }
            return lines;
        }

        static double Med(IEnumerable<double> v) { var s = v.OrderBy(x => x).ToList(); return s.Count == 0 ? 0 : (s.Count % 2 == 1 ? s[s.Count / 2] : 0.5 * (s[s.Count / 2 - 1] + s[s.Count / 2])); }

        /// <summary>b2 table: per stage median / max ms and median / max MB over the records (a stage missing in a build counts as 0).</summary>
        public static List<string> StageTable(string title, List<BuildRecord> recs)
        {
            var names = recs.SelectMany(r => r.Stages.Keys).Distinct().OrderBy(n => n).ToList(); var o = new List<string>();
            o.Add($"{title}"); o.Add("stage|median ms|max ms|median MB|max MB");
            foreach (var n in names)
            {
                var ms = recs.Select(r => r.Stages.TryGetValue(n, out var v) ? v.Ms : 0).ToList(); var mb = recs.Select(r => r.Stages.TryGetValue(n, out var v) ? v.Bytes / 1048576.0 : 0).ToList();
                o.Add($"{n}|{Stats.F(Med(ms), "F1")}|{Stats.F(ms.Max(), "F1")}|{Stats.F(Med(mb), "F2")}|{Stats.F(mb.Max(), "F2")}");
            }
            o.Add($"TOTAL BuildSurface|{Stats.F(Med(recs.Select(r => r.Ms)), "F1")}|{Stats.F(recs.Max(r => r.Ms), "F1")}|{Stats.F(Med(recs.Select(r => r.Bytes / 1048576.0)), "F2")}|{Stats.F(recs.Max(r => r.Bytes / 1048576.0), "F2")}");
            return o;
        }

        public static double MedianMs(List<BuildRecord> r) => Med(r.Select(x => x.Ms));
        public static double MedianMB(List<BuildRecord> r) => Med(r.Select(x => x.Bytes / 1048576.0));
    }
}
