using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NightRacer.WorldGen;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;

namespace WhatIf.Planet.Experiment
{
    /// <summary>One 3 x 3 block of level-10 regions: the centre and the nine ids (row-major from the south-west, chart axes E / N of the centre).</summary>
    public sealed class BlockInfo
    {
        public string Name, Why; public RegionId Centre; public RegionId[] Regions;
        public string Describe() => $"{Name}: centre {Centre}; regions {string.Join(" ", Regions)}; {Why}";
    }

    /// <summary>Per-region facts of the block experiment (rows p2, p3, p7 and the top views).</summary>
    public sealed class RegionStats
    {
        public RegionId Id; public string Name; public bool Ocean, NoSite, VillageOnly; public string Hash = ""; public double LandShare, RoadKm, TreesPerKm2, MeanForest, BuildSeconds, BuildMb; public bool BuildTimed;
        public long[] Rejected = new long[8];
        public int Edges, Components, Settlements, SettlementsOnWater, RoadVertices, RoadVerticesOnWater, Houses, HousesOnWater, Trees, TreesOnWater, TreesForest0, Villages;
        public List<float> TreeXZ = new List<float>();
    }

    /// <summary>
    /// RG-169 check group p: many regions on the planet surface (RegionWorld.BuildSurface, RG-168 surface as the base, water mask, forest density). Two deterministic 3 x 3 blocks
    /// (seed 1): A = coast + a lake on one face, B = across a cube edge. p1 seams (e1-e4), p2 water, p3 forest, p4 coast, p5 sector build sweep, p7 memory and time per region.
    /// </summary>
    public static class BlockChecks
    {
        public const ulong Seed = 1;
        const int RM = 1 << SectorId.RegionLevel, P = SectorId.PerRegionSide;
        const double R = CubeSphere.Radius;

        static Row Mk(string check, string region, string metric, string measured, string thr, bool pass, bool diag = false) =>
            new Row { Check = check, Region = region, Seed = Seed.ToString(), Metric = metric, Measured = measured, Threshold = thr, Pass = pass, Diag = diag };
        static string F(double v, string f = "G6") => v.ToString(f, CultureInfo.InvariantCulture);
        static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);

        // ------------------------------------------------------------------ block selection (deterministic, seed 1)

        /// <summary>The 3 x 3 block around a region: the regions containing the chart points (dc, dr) x side length of the centre region (E, N axes of its chart).</summary>
        public static RegionId[] Block(RegionId centre)
        {
            var c = RegionWorld.Chart(centre); double wd = 0;
            for (int k = 0; k < 4; k++) { int m = (k + 1) & 3; wd += Math.Sqrt((c.CornerX[m] - c.CornerX[k]) * (c.CornerX[m] - c.CornerX[k]) + (c.CornerZ[m] - c.CornerZ[k]) * (c.CornerZ[m] - c.CornerZ[k])); }
            wd /= 4; var l = new RegionId[9]; int n = 0;
            for (int dr = -1; dr <= 1; dr++) for (int dc = -1; dc <= 1; dc++) l[n++] = CubeSphere.RegionOf(c.ToDir(dc * wd, dr * wd), SectorId.RegionLevel);
            return l;
        }

        /// <summary>Sector pairs (a in region a, neighbour in region b) along the border of the two regions.</summary>
        public static List<(SectorId A, SectorId B)> BorderPairs(RegionId a, RegionId b)
        {
            var res = new List<(SectorId, SectorId)>();
            for (int r = 0; r < P; r++)
                for (int c = 0; c < P; c++)
                {
                    if (r != 0 && r != P - 1 && c != 0 && c != P - 1) continue;
                    var id = new SectorId(a.Face, a.Row * P + r, a.Col * P + c);
                    for (int d = 0; d < 4; d++) { var nb = id.Neighbour(d); if (nb.Region.Equals(b)) res.Add((id, nb)); }
                }
            return res;
        }

        /// <summary>The 12 inner borders of a block (horizontal and vertical neighbours in the 3 x 3 grid); false when the nine regions are not distinct or a border is missing.</summary>
        public static bool Valid(RegionId[] b, out List<(int, int)> borders)
        {
            borders = new List<(int, int)>();
            if (b.Distinct().Count() != 9) return false;
            for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++)
                {
                    if (c < 2) borders.Add((r * 3 + c, r * 3 + c + 1));
                    if (r < 2) borders.Add((r * 3 + c, (r + 1) * 3 + c));
                }
            foreach (var (i, j) in borders) if (BorderPairs(b[i], b[j]).Count == 0) return false;
            return true;
        }

        static Vec3 RandomDir(ref ulong st)
        {
            while (true) { var v = new Vec3(SplitMix64.NextDouble(ref st) * 2 - 1, SplitMix64.NextDouble(ref st) * 2 - 1, SplitMix64.NextDouble(ref st) * 2 - 1); double l = v.Length; if (l > 0.05 && l <= 1) return v / l; }
        }

        /// <summary>Share of 9 x 9 lattice samples per kind over the 9 regions: [water (Ocean/Sea), land (Beach/Land), lake].</summary>
        static double[] KindShares(PlanetSurface s, RegionId[] regions)
        {
            double wat = 0, land = 0, lake = 0; int n = 0;
            foreach (var r in regions)
                for (int b = 0; b <= 8; b++) for (int a = 0; a <= 8; a++)
                    {
                        var k = s.Kind(Lattice.Direction(r.Face, r.Col * RegionWorld.Span + a * (RegionWorld.Span / 8), r.Row * RegionWorld.Span + b * (RegionWorld.Span / 8))); n++;
                        if (k == SurfaceKind.Ocean || k == SurfaceKind.Sea) wat++; else if (k == SurfaceKind.Lake) lake++; else land++;
                    }
            return new[] { wat / n, land / n, lake / n };
        }

        /// <summary>Lakes (3D cells of 8192 m) whose centre lies in one of the regions.</summary>
        static int LakesIn(PlanetSurface s, RegionId[] regions)
        {
            double mnx = double.MaxValue, mny = double.MaxValue, mnz = double.MaxValue, mxx = double.MinValue, mxy = double.MinValue, mxz = double.MinValue;
            foreach (var r in regions)
                foreach (var (a, b) in new[] { (0, 0), (RegionWorld.Span, 0), (0, RegionWorld.Span), (RegionWorld.Span, RegionWorld.Span) })
                {
                    var p = Lattice.Direction(r.Face, r.Col * RegionWorld.Span + a, r.Row * RegionWorld.Span + b) * R;
                    mnx = Math.Min(mnx, p.X); mxx = Math.Max(mxx, p.X); mny = Math.Min(mny, p.Y); mxy = Math.Max(mxy, p.Y); mnz = Math.Min(mnz, p.Z); mxz = Math.Max(mxz, p.Z);
                }
            int n = 0; var set = new HashSet<RegionId>(regions);
            for (long ix = PlanetSurface.CellOf(mnx - 2000); ix <= PlanetSurface.CellOf(mxx + 2000); ix++)
                for (long iy = PlanetSurface.CellOf(mny - 2000); iy <= PlanetSurface.CellOf(mxy + 2000); iy++)
                    for (long iz = PlanetSurface.CellOf(mnz - 2000); iz <= PlanetSurface.CellOf(mxz + 2000); iz++)
                    {
                        var lake = s.LakeOfCell(ix, iy, iz); if (lake == null) continue;
                        if (set.Contains(CubeSphere.RegionOf(lake.Centre, SectorId.RegionLevel))) n++;
                    }
            return n;
        }

        /// <summary>Block A: a coast (>= 12 % sea) with land (>= 35 %) and at least one lake, on one face away from its edges. First hit of a seeded random walk over coastal land points.</summary>
        public static BlockInfo FindBlockA(PlanetSurface s)
        {
            ulong st = 0xA11CE5UL; int tried = 0;
            for (int i = 0; i < 4000000; i++)
            {
                var d = RandomDir(ref st); var h = s.HeightKind(d, out var k);
                if (k != SurfaceKind.Land || h > 40) continue;
                var r = CubeSphere.RegionOf(d, SectorId.RegionLevel);
                if (r.Row < 3 || r.Row > RM - 4 || r.Col < 3 || r.Col > RM - 4) continue;
                var b = Block(r); tried++;
                if (!Valid(b, out _) || b.Any(x => x.Face != r.Face)) continue;
                var sh = KindShares(s, b); if (sh[0] < 0.12 || sh[1] < 0.35) continue;
                int lakes = LakesIn(s, b); if (lakes < 1) continue;
                return new BlockInfo { Name = "A", Centre = r, Regions = b, Why = $"coast + lake, one face; 9 x 9 probe per region: {sh[0] * 100:F0} % sea, {sh[1] * 100:F0} % land, {lakes} lake(s) with the centre in the block; {tried} candidates examined" };
            }
            throw new InvalidOperationException("no block A found");
        }

        /// <summary>Block B: the centre region on a cube edge (the block spans two faces), at least seven of nine regions with >= 10 % land. First hit scanning faces 0..5, rows 64..960 step 32.</summary>
        public static BlockInfo FindBlockB(PlanetSurface s)
        {
            for (int f = 0; f < 6; f++)
                for (int row = 64; row < RM - 64; row += 32)
                {
                    var r = new RegionId(f, SectorId.RegionLevel, row, RM - 1);
                    var b = Block(r);
                    if (!Valid(b, out _) || b.Select(x => x.Face).Distinct().Count() != 2) continue;
                    int landish = 0;
                    foreach (var x in b) { var sh = KindShares(s, new[] { x }); if (sh[1] + sh[2] >= 0.10) landish++; }
                    if (landish < 7) continue;
                    var all = KindShares(s, b);
                    return new BlockInfo { Name = "B", Centre = r, Regions = b, Why = $"across the cube edge between faces {string.Join(" and ", b.Select(x => x.Face).Distinct())}; {landish} of 9 regions with >= 10 % land; {all[0] * 100:F0} % sea, {all[1] * 100:F0} % land in the 9 x 9 probe" };
                }
            throw new InvalidOperationException("no block B found");
        }

        // ------------------------------------------------------------------ coast length (p4)

        /// <summary>Marching squares of the sea / land boundary over the region polygon (chart grid step m, cells fully inside the polygon): total length and chord (end to end of every open arc >= 1 km).</summary>
        public static void Coast(RegionWorld c, PlanetSurface surf, double step, out double len, out double chord, out int open)
        {
            double ext = 0; for (int k = 0; k < 4; k++) ext = Math.Max(ext, Math.Max(Math.Abs(c.CornerX[k]), Math.Abs(c.CornerZ[k])));
            int n = (int)Math.Ceiling(2 * ext / step) + 1; double o = -ext;
            var f = new float[n * n]; var inside = new bool[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    double x = o + i * step, z = o + j * step;
                    if (c.BorderDist(x, z) < 0) { f[j * n + i] = 1; continue; }
                    inside[j * n + i] = true;
                    double h = surf.HeightKind(c.ToDir(x, z), out var kd); f[j * n + i] = kd == SurfaceKind.Lake ? 1f : (float)h;
                }
            var pos = new Dictionary<long, (double, double)>(); var adj = new Dictionary<long, List<long>>();
            long Key(int type, int i, int j) => ((long)type << 40) | ((long)j << 20) | (long)i;
            void Link(long a, long b) { if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<long>(); la.Add(b); if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<long>(); lb.Add(a); }
            long Edge(int e, int i, int j, float v0, float v1, float v2, float v3)
            {
                // corners 0 (i,j) 1 (i+1,j) 2 (i+1,j+1) 3 (i,j+1); edges 0 bottom 1 right 2 top 3 left
                int ai = i, aj = j, bi = i, bj = j; float fa, fb; int type;
                switch (e) { case 0: ai = i; aj = j; bi = i + 1; bj = j; fa = v0; fb = v1; type = 0; break; case 1: ai = i + 1; aj = j; bi = i + 1; bj = j + 1; fa = v1; fb = v2; type = 1; break; case 2: ai = i; aj = j + 1; bi = i + 1; bj = j + 1; fa = v3; fb = v2; type = 0; break; default: ai = i; aj = j; bi = i; bj = j + 1; fa = v0; fb = v3; type = 1; break; }
                long key = Key(type, Math.Min(ai, bi), Math.Min(aj, bj));
                if (!pos.ContainsKey(key)) { double t = fa / (fa - fb); pos[key] = (o + (ai + (bi - ai) * t) * step, o + (aj + (bj - aj) * t) * step); }
                return key;
            }
            for (int j = 0; j + 1 < n; j++)
                for (int i = 0; i + 1 < n; i++)
                {
                    if (!(inside[j * n + i] && inside[j * n + i + 1] && inside[(j + 1) * n + i + 1] && inside[(j + 1) * n + i])) continue;
                    float v0 = f[j * n + i], v1 = f[j * n + i + 1], v2 = f[(j + 1) * n + i + 1], v3 = f[(j + 1) * n + i];
                    int cs = (v0 < 0 ? 1 : 0) | (v1 < 0 ? 2 : 0) | (v2 < 0 ? 4 : 0) | (v3 < 0 ? 8 : 0);
                    if (cs == 0 || cs == 15) continue;
                    int[][] segs;
                    switch (cs)
                    {
                        case 1: case 14: segs = new[] { new[] { 3, 0 } }; break;
                        case 2: case 13: segs = new[] { new[] { 0, 1 } }; break;
                        case 3: case 12: segs = new[] { new[] { 3, 1 } }; break;
                        case 4: case 11: segs = new[] { new[] { 1, 2 } }; break;
                        case 6: case 9: segs = new[] { new[] { 0, 2 } }; break;
                        case 7: case 8: segs = new[] { new[] { 3, 2 } }; break;
                        case 5: segs = new[] { new[] { 3, 0 }, new[] { 1, 2 } }; break;
                        default: segs = new[] { new[] { 0, 1 }, new[] { 2, 3 } }; break;   // 10
                    }
                    foreach (var sg in segs) Link(Edge(sg[0], i, j, v0, v1, v2, v3), Edge(sg[1], i, j, v0, v1, v2, v3));
                }
            len = 0; chord = 0; open = 0; var seen = new HashSet<long>();
            foreach (var kv in adj)
            {
                if (kv.Value.Count != 1 || seen.Contains(kv.Key)) continue;
                long prev = -1, cur = kv.Key; double l = 0;
                while (true)
                {
                    seen.Add(cur); var nx = adj[cur].Where(q => q != prev && !seen.Contains(q)).ToList();
                    if (nx.Count == 0) break;
                    long nxt = nx[0]; var pa = pos[cur]; var pb = pos[nxt]; l += Math.Sqrt((pa.Item1 - pb.Item1) * (pa.Item1 - pb.Item1) + (pa.Item2 - pb.Item2) * (pa.Item2 - pb.Item2));
                    prev = cur; cur = nxt;
                }
                if (l < 1000) continue;
                var p0 = pos[kv.Key]; var p1 = pos[cur];
                len += l; chord += Math.Sqrt((p0.Item1 - p1.Item1) * (p0.Item1 - p1.Item1) + (p0.Item2 - p1.Item2) * (p0.Item2 - p1.Item2)); open++;
            }
        }

        /// <summary>Level-10 regions with a coast: seeded random points on the shore (Beach or Sea within 3 m of sea level), first count distinct regions.</summary>
        public static List<RegionId> CoastRegions(PlanetSurface s, int count)
        {
            var l = new List<RegionId>(); var seen = new HashSet<RegionId>(); ulong st = 0xC0A57UL;
            for (int i = 0; i < 20000000 && l.Count < count; i++)
            {
                var d = RandomDir(ref st); var h = s.HeightKind(d, out var k);
                if ((k != SurfaceKind.Beach && k != SurfaceKind.Sea) || Math.Abs(h) > 3) continue;
                var r = CubeSphere.RegionOf(d, SectorId.RegionLevel); if (seen.Add(r)) l.Add(r);
            }
            return l;
        }

        public static List<Row> P4(PlanetSurface s0)
        {
            var regs = CoastRegions(s0, 40); var ratios = new double[regs.Count]; var lens = new double[regs.Count]; var opens = new int[regs.Count];
            Parallel.For(0, regs.Count, i =>
            {
                var surf = new PlanetSurface(Seed); var c = RegionWorld.Chart(regs[i]);
                Coast(c, surf, 32.0, out double len, out double chord, out int open); lens[i] = len; opens[i] = open; ratios[i] = open > 0 && chord > 0 ? len / chord : double.NaN;
            });
            var used = Enumerable.Range(0, regs.Count).Where(i => !double.IsNaN(ratios[i])).ToList();
            var sorted = used.Select(i => ratios[i]).OrderBy(v => v).ToList(); double med = sorted.Count > 0 ? sorted[sorted.Count / 2] : 0;
            var rows = new List<Row> { Mk("p4", "40 coast regions", $"coastline length / straight chord (marching squares on the chart grid, 32 m; arcs >= 1 km end to end; regions with an open arc: {used.Count} of {regs.Count}): median ratio", F(med, "F3"), ">= 1.3", med >= 1.3) };
            rows.Add(Mk("p4", "40 coast regions", $"ratio min / P25 / P75 / max; median coastline length per region km", sorted.Count > 0 ? $"{sorted[0]:F3} / {sorted[sorted.Count / 4]:F3} / {sorted[sorted.Count * 3 / 4]:F3} / {sorted[sorted.Count - 1]:F3}; {used.Select(i => lens[i]).OrderBy(v => v).ElementAt(used.Count / 2) / 1000:F1} km" : "none", "report", true, true));
            return rows;
        }

        // ------------------------------------------------------------------ per-region analysis (p2, p3)

        static int Components(RoadGraph g)
        {
            int n = g.Nodes.Count; var p = new int[n]; for (int i = 0; i < n; i++) p[i] = i;
            int Find(int x) { while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; } return x; }
            foreach (var e in g.Edges) p[Find(e.A)] = Find(e.B);
            var deg = g.Degrees(); return Enumerable.Range(0, n).Where(i => deg[i] > 0).Select(Find).Distinct().Count();
        }

        /// <summary>RG-176: SHA-256 (first 16 hex) of a region's GenResult: flags, city site, nodes, edges (centreline, heights, curvature), spans, settlements, log and the terrain height on a 64 m grid.</summary>
        public static string GenHash(RegionWorld w)
        {
            var h = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            void D(double v) => h.AppendData(BitConverter.GetBytes(BitConverter.DoubleToInt64Bits(v)));
            void I(long v) => h.AppendData(BitConverter.GetBytes(v));
            void S(string v) { var b = Encoding.UTF8.GetBytes(v ?? "<null>"); I(b.Length); h.AppendData(b); }
            I(w.IsOcean ? 1 : 0); I(w.NoSite ? 1 : 0); D(w.Spec.City.X); D(w.Spec.City.Z); D(w.Spec.Half);
            var g = w.Gen;
            if (g != null)
            {
                I(g.Unconnected);
                foreach (var n in g.Graph.Nodes) { I(n.Id); D(n.P.X); D(n.P.Z); D(n.Y); S(n.Kind.ToString()); I(n.Layer); I(n.Boundary ? 1 : 0); S(n.InterchangeKind); }
                foreach (var e in g.Graph.Edges) { I(e.Id); I(e.A); I(e.B); S(e.Class); S(e.Span); I(e.Layer); D(e.WidthM); D(e.LengthM); foreach (var q in e.Pts) { D(q.X); D(q.Z); } foreach (var v in e.H) D(v); foreach (var v in e.Curv) D(v); }
                foreach (var sp in g.Graph.Spans) { I(sp.Id); S(sp.Kind); foreach (int ei in sp.Edges) I(ei); I(sp.StartNode); I(sp.EndNode); D(sp.LengthM); }
                foreach (var st in g.Settlements) { S(st.Name); D(st.C.X); D(st.C.Z); D(st.Radius); I(st.IsCity ? 1 : 0); }
                foreach (var l in g.Log) S(l);
                for (double z = -w.Spec.Half; z <= w.Spec.Half; z += 64.0) for (double x = -w.Spec.Half; x <= w.Spec.Half; x += 64.0) D(g.Terrain.Height(x, z));
            }
            return string.Concat(h.GetHashAndReset().Take(8).Select(b => b.ToString("x2")));
        }

        /// <summary>Road, settlement, house and tree facts of one region world (single thread: the world's surface is not thread safe). Scatter = ScatterModel with the planet forest as density and the water mask.</summary>
        public static RegionStats Analyse(string name, RegionWorld w, bool wantTrees)
        {
            var st = new RegionStats { Id = w.Id, Name = name, Ocean = w.IsOcean, NoSite = w.NoSite, VillageOnly = w.VillageOnly, Hash = GenHash(w) };
            w.BandArea(out double area, out _);
            int land = 0, tot = 0; double fsum = 0; int fn = 0;
            for (double x = -w.Spec.Half; x < w.Spec.Half; x += 200)
                for (double z = -w.Spec.Half; z < w.Spec.Half; z += 200)
                {
                    if (w.BorderDist(x, z) < 0) continue; tot++;
                    var sm = w.SurfaceAt(x, z);
                    if (sm.Kind == SurfaceKind.Beach || sm.Kind == SurfaceKind.Land) land++;
                    if (sm.Kind == SurfaceKind.Land) { fsum += sm.Forest; fn++; }
                }
            st.LandShare = tot == 0 ? 0 : (double)land / tot; st.MeanForest = fn == 0 ? 0 : fsum / fn;
            if (w.Gen == null) return st;
            var g = w.Gen.Graph;
            st.Edges = g.Edges.Count; st.RoadKm = g.Edges.Sum(e => e.LengthM) / 1000.0; st.Components = Components(g);
            foreach (var e in g.Edges) foreach (var q in e.Pts) { st.RoadVertices++; if (w.IsWater(q.X, q.Z)) st.RoadVerticesOnWater++; }
            st.Settlements = w.Gen.Settlements.Count; st.Villages = w.Gen.Settlements.Count(x => !x.IsCity);
            foreach (var s in w.Gen.Settlements) if (w.IsWater(s.C.X, s.C.Z)) st.SettlementsOnWater++;
            if (!wantTrees) return st;
            var sc = w.Scatter();
            int s0 = ScatterModel.SectorOf(-w.Spec.Half), s1 = ScatterModel.SectorOf(w.Spec.Half);
            for (int sx = s0; sx <= s1; sx++)
                for (int sz = s0; sz <= s1; sz++)
                {
                    double cx = (sx + 0.5) * ScatterModel.SectorM, cz = (sz + 0.5) * ScatterModel.SectorM;
                    if (w.BorderDist(cx, cz) < -ScatterModel.SectorM) continue;
                    foreach (var ins in sc.Sector(sx, sz))
                    {
                        if (w.BorderDist(ins.X, ins.Z) < 0) continue;
                        if (ins.Kind == ScatterKind.House) { st.Houses++; if (w.IsWater(ins.X, ins.Z)) st.HousesOnWater++; }
                        else if (ins.Kind == ScatterKind.Tree)
                        {
                            st.Trees++; st.TreeXZ.Add(ins.X); st.TreeXZ.Add(ins.Z);
                            if (w.IsWater(ins.X, ins.Z)) st.TreesOnWater++;
                            if (w.SurfaceAt(ins.X, ins.Z).Forest == 0f) st.TreesForest0++;
                        }
                    }
                }
            double landKm2 = Math.Max(1e-9, st.LandShare * area / 1e6); st.TreesPerKm2 = st.Trees / landKm2; st.Rejected = sc.TreeRejected;
            return st;
        }

        // ------------------------------------------------------------------ builds

        public static Dictionary<RegionId, RegionWorld> Worlds = new Dictionary<RegionId, RegionWorld>();
        public static Dictionary<RegionId, RegionStats> Stats = new Dictionary<RegionId, RegionStats>();

        /// <summary>Builds the worlds of the regions: the first seqCount that are not ocean one after the other (single thread, build time + retained managed memory), the rest in parallel (time = upper bound).</summary>
        public static void BuildAll(IEnumerable<RegionId> ids, int seqCount, Func<RegionId, string> nameOf)
        {
            var todo = ids.Distinct().Where(i => !Worlds.ContainsKey(i)).ToList(); int seq = 0; var par = new List<RegionId>();
            foreach (var id in todo)
            {
                if (seq < seqCount)
                {
                    long m0 = GC.GetTotalMemory(true); var w = RegionWorld.BuildSurface(id, Seed); long m1 = GC.GetTotalMemory(true);
                    Worlds[id] = w;
                    Stats[id] = new RegionStats { Id = id, Name = nameOf(id), BuildSeconds = w.GenerateSeconds, BuildMb = (m1 - m0) / 1048576.0, BuildTimed = !w.IsOcean && !w.NoSite };
                    if (!w.IsOcean && !w.NoSite) seq++;
                    Console.WriteLine($"build {nameOf(id)} {id} sequential: {w.GenerateSeconds:F1} s, {(m1 - m0) / 1048576.0:F1} MB{(w.IsOcean ? " (ocean, no world)" : w.NoSite ? " (no city site)" : "")}");
                }
                else par.Add(id);
            }
            var built = new RegionWorld[par.Count]; var sw = Stopwatch.StartNew();
            Parallel.For(0, par.Count, i => built[i] = RegionWorld.BuildSurface(par[i], Seed));
            for (int i = 0; i < par.Count; i++) { Worlds[par[i]] = built[i]; Stats[par[i]] = new RegionStats { Id = par[i], Name = nameOf(par[i]), BuildSeconds = built[i].GenerateSeconds }; }
            if (par.Count > 0) Console.WriteLine($"build {par.Count} regions in parallel: {sw.Elapsed.TotalSeconds:F1} s wall");
        }

        // ------------------------------------------------------------------ p1 seams

        static Row Agg(string check, string region, string metric, IEnumerable<Row> rows, Func<Row, double> value, string thr, Func<double, bool> ok)
        {
            double worst = 0; foreach (var r in rows) worst = Math.Max(worst, value(r));
            return Mk(check, region, metric, F(worst), thr, ok(worst));
        }

        public static List<Row> P1(BlockInfo b, string name)
        {
            var rows = new List<Row>(); var regs = b.Regions; var nameOf = regs.Select((r, i) => (r, i)).ToDictionary(x => x.r, x => $"{b.Name}{x.i + 1}");
            Valid(regs, out var borders);
            int built = 0, ocean = 0, nosite = 0; foreach (var r in regs) { var w = Worlds[r]; if (w.IsOcean) ocean++; else { built++; if (w.NoSite) nosite++; } }
            rows.Add(Mk("p1", name, $"regions: {regs.Length} (built {built}, of which {nosite} without a city site = surface heights only; skipped as ocean {ocean}); inner borders {borders.Count}", regs.Length.ToString(), "9", built + ocean == 9));
            RegionChecks.WorldOverride = (id, sd) => Worlds[id];
            try
            {
                // e1 inside every region, e3 chart metric, e4 road rules (regions with a road net)
                int e1diff = 0; var e1rows = new List<Row>(); var e3 = new List<Row>(); var e4 = new List<Row>();
                foreach (var r in regs)
                {
                    var w = Worlds[r]; string nm = nameOf[r];
                    e1rows.AddRange(RegionChecks.E1(nm, Seed.ToString(), w, Seed, out _)); e3.AddRange(RegionChecks.E3(nm, r));
                    if (w.Gen != null && w.Gen.Graph.Edges.Count > 0) e4.AddRange(RegionChecks.E4(nm, Seed.ToString(), w));
                }
                foreach (var r in e1rows.Where(x => !x.Diag)) e1diff += int.Parse(r.Measured);
                rows.Add(Mk("p1", name, $"e1 inside the regions: shared vertices of sector pairs (centre + road-crossing pairs) with differing height / position / chart bits, sum over the {regs.Length} regions", e1diff.ToString(), "= 0", e1diff == 0 && e1rows.Where(x => !x.Diag).All(x => x.Pass)));
                rows.Add(Agg("p1", name, "e3 chart metric: max relative distance error over the regions", e3.Where(x => x.Metric.Contains("point pairs")), x => double.Parse(x.Measured, CultureInfo.InvariantCulture), "<= 2e-6", v => v <= 2e-6));
                rows.Add(Agg("p1", name, "e3 chart metric: max right-angle deviation deg over the regions", e3.Where(x => x.Metric.Contains("right angles")), x => double.Parse(x.Measured, CultureInfo.InvariantCulture), "<= 1e-4", v => v <= 1e-4));
                if (e4.Count > 0)
                {
                    rows.Add(Agg("p1", name, $"e4 road rules on the sphere ({e4.Count / 3} regions with roads): max relative deviation radius / grade / width", e4, x => double.Parse(x.Measured, CultureInfo.InvariantCulture), "<= 1e-5", v => v <= 1e-5));
                }
                // e2 across every inner border: up to 8 sector pairs per border, evenly spaced
                double gapD = 0, rimC = 0; int shared = 0, notSame = 0, pairsN = 0; var per = new List<string>();
                foreach (var (i, j) in borders)
                {
                    var all = BorderPairs(regs[i], regs[j]); var pick = new List<(SectorId, SectorId)>();
                    int m = Math.Min(8, all.Count); for (int k = 0; k < m; k++) pick.Add(all[m == 1 ? 0 : (int)Math.Round(k * (all.Count - 1) / (double)(m - 1))]);
                    int bn = 0; double bg = 0;
                    foreach (var (ia, ib) in pick.Distinct())
                    {
                        var a = RegionChecks.Sector(ia, Seed); var bb = RegionChecks.Sector(ib, Seed); pairsN++;
                        foreach (var (ka, kb) in WorldGenChecks.Shared(a, bb))
                        {
                            shared++; double g = (a.World[ka] - bb.World[kb]).Length; gapD = Math.Max(gapD, g); bg = Math.Max(bg, g);
                            if (!Same(a.World[ka].X, bb.World[kb].X) || !Same(a.World[ka].Y, bb.World[kb].Y) || !Same(a.World[ka].Z, bb.World[kb].Z)) { notSame++; bn++; }
                            rimC = Math.Max(rimC, Math.Max(Math.Abs(a.Taper[ka] * a.Contribution[ka]), Math.Abs(bb.Taper[kb] * bb.Contribution[kb])));
                        }
                    }
                    per.Add($"{nameOf[regs[i]]}-{nameOf[regs[j]]}: {pick.Count} pairs, {all.Count} border sectors, {bn} not bit-identical");
                }
                rows.Add(Mk("p1", name, $"e2 across all {borders.Count} inner region borders: {pairsN} sector pairs, {shared} shared vertices: not bit-identical (world position)", notSame.ToString(), "= 0", notSame == 0 && shared > 0));
                rows.Add(Mk("p1", name, "e2 across the inner borders: max world gap mm (double positions)", F(gapD * 1000), "< 1", gapD * 1000 < 1));
                rows.Add(Mk("p1", name, "e2 across the inner borders: max /taper x WorldGen contribution/ m on the border vertices", F(rimC), "= 0", rimC == 0));
                rows.Add(Mk("p1", name, "e2 per inner border", string.Join(" | ", per), "report", true, true));
            }
            finally { RegionChecks.WorldOverride = null; }
            return rows;
        }

        // ------------------------------------------------------------------ p2 / p3 / p7 rows from the stats

        static double Spearman(List<double> a, List<double> b)
        {
            double[] Rank(List<double> v)
            {
                var idx = Enumerable.Range(0, v.Count).OrderBy(i => v[i]).ToArray(); var r = new double[v.Count];
                for (int i = 0; i < idx.Length;) { int j = i; while (j + 1 < idx.Length && v[idx[j + 1]] == v[idx[i]]) j++; for (int k = i; k <= j; k++) r[idx[k]] = (i + j) / 2.0; i = j + 1; }
                return r;
            }
            var ra = Rank(a); var rb = Rank(b); double ma = ra.Average(), mb = rb.Average(), sab = 0, saa = 0, sbb = 0;
            for (int i = 0; i < ra.Length; i++) { sab += (ra[i] - ma) * (rb[i] - mb); saa += (ra[i] - ma) * (ra[i] - ma); sbb += (rb[i] - mb) * (rb[i] - mb); }
            return saa * sbb <= 0 ? 0 : sab / Math.Sqrt(saa * sbb);
        }

        public static List<Row> P23(BlockInfo b)
        {
            var rows = new List<Row>(); var list = b.Regions.Select(r => Stats[r]).ToList();
            rows.Add(Mk("p2", "block " + b.Name, $"road vertices (4 m) on surface water (Ocean / Sea / Lake; {list.Sum(s => s.RoadVertices)} vertices, {list.Sum(s => s.RoadKm):F0} km of road)", list.Sum(s => s.RoadVerticesOnWater).ToString(), "= 0", list.Sum(s => s.RoadVerticesOnWater) == 0));
            rows.Add(Mk("p2", "block " + b.Name, $"settlements (centre; {list.Sum(s => s.Settlements)}) and houses ({list.Sum(s => s.Houses)}) on water", $"{list.Sum(s => s.SettlementsOnWater)} / {list.Sum(s => s.HousesOnWater)}", "= 0 / 0", list.Sum(s => s.SettlementsOnWater) == 0 && list.Sum(s => s.HousesOnWater) == 0));
            foreach (var s in list)
                rows.Add(Mk("p2", s.Name + " " + s.Id, "GenResult hash (RG-176; " + (s.VillageOnly ? "village-only world" : s.NoSite ? "no site" : s.Ocean ? "ocean" : "city world") + ")", s.Hash, "report", true, true));
            foreach (var s in list)
                rows.Add(Mk("p2", s.Name + " " + s.Id, s.Ocean ? "region skipped as ocean (no WorldGen world; sectors = surface heights)" : $"land {s.LandShare * 100:F0} %; {(s.NoSite ? "no city site (no WorldGen world)" : $"{(s.VillageOnly ? "VILLAGE-ONLY world (no city, no motorway); " : "")}road {s.RoadKm:F1} km, {s.Edges} edges, {s.Components} connected component(s), {s.Settlements} settlements ({s.Villages} villages), {s.Houses} houses")}", s.Ocean ? "ocean" : s.NoSite ? "no site" : $"{s.RoadKm:F1} km / {s.Components} comp", "report", true, true));
            var nw = list.Where(s => !s.Ocean && s.LandShare >= 0.25 && s.NoSite).ToList();
            rows.Add(Mk("p2", "block " + b.Name, "RG-176 land regions (>= 25 % land) without a WorldGen world (NoSite)", nw.Count == 0 ? "none" : string.Join(", ", nw.Select(s => $"{s.Name} ({s.LandShare * 100:F0} % land)")), "target: none (report)", true, true));
            var zero = list.Where(s => !s.Ocean && s.LandShare >= 0.30 && s.RoadKm == 0).ToList();
            rows.Add(Mk("p2", "block " + b.Name, "regions with >= 30 % land and 0 km of road (explained: no dry city site within the region, the whole world is skipped)", zero.Count == 0 ? "none" : string.Join(", ", zero.Select(s => $"{s.Name} ({s.LandShare * 100:F0} % land, {(s.NoSite ? "no city site" : "roads dropped on water")})")), "report", true, true));
            rows.Add(Mk("p3", "block " + b.Name, $"trees on water ({list.Sum(s => s.Trees)} trees)", list.Sum(s => s.TreesOnWater).ToString(), "= 0", list.Sum(s => s.TreesOnWater) == 0));
            rows.Add(Mk("p3", "block " + b.Name, "trees where the planet Forest == 0", list.Sum(s => s.TreesForest0).ToString(), "= 0", list.Sum(s => s.TreesForest0) == 0));
            var forested = list.Where(x => !x.Ocean && !x.NoSite && x.LandShare >= 0.30 && x.MeanForest >= 0.3).ToList();
            var bare = forested.Where(x => x.Trees == 0).ToList();
            rows.Add(Mk("p3", "block " + b.Name, $"regions with land >= 30 % and mean Forest >= 0.3 ({forested.Count}) that have trees > 0", bare.Count == 0 ? "all" : "without trees: " + string.Join(", ", bare.Select(x => x.Name)), "all (none without trees)", bare.Count == 0));
            foreach (var s in list.Where(x => !x.Ocean && !x.NoSite))
                rows.Add(Mk("p3", s.Name + " " + s.Id, "trees; trees per km2 of land vs mean planet Forest of the land samples", $"{s.Trees}; {s.TreesPerKm2:F0} per km2; Forest {s.MeanForest:F3}", "report", true, true));
            var cand = list.Where(x => !x.Ocean && !x.NoSite && x.LandShare >= 0.30).ToList();
            rows.Add(Mk("p3", "block " + b.Name, $"rank correlation (Spearman) of trees per km2 vs mean Forest over {cand.Count} regions with land >= 30 % (density must rise with Forest)", cand.Count < 3 ? "n/a" : F(Spearman(cand.Select(x => x.MeanForest).ToList(), cand.Select(x => x.TreesPerKm2).ToList())), "report", true, true));
            var rej = new long[8]; foreach (var x in list) for (int k = 0; k < 8; k++) rej[k] += x.Rejected[k];
            rows.Add(Mk("p3", "block " + b.Name, "tree candidate rejections by reason (first failing test; " + list.Sum(x => x.Trees) + " trees kept)", string.Join(", ", Enumerable.Range(0, 8).Select(k => ScatterModel.RejectNames[k] + " " + rej[k])), "report", true, true));
            return rows;
        }

        public static List<Row> P7(List<RegionStats> all)
        {
            var seq = all.Where(s => s.BuildTimed).ToList(); var rows = new List<Row>();
            if (seq.Count == 0) { rows.Add(Mk("p7", "all", "no sequentially built region", "-", "<= 32 MiB", false)); return rows; }
            var mb = seq.Select(s => s.BuildMb).OrderBy(v => v).ToList(); var sec = seq.Select(s => s.BuildSeconds).OrderBy(v => v).ToList();
            rows.Add(Mk("p7", "all", $"retained managed memory per built region (GC.GetTotalMemory(true) delta, {seq.Count} regions built one after the other): median / max MiB", $"{mb[mb.Count / 2]:F1} / {mb[mb.Count - 1]:F1}", "<= 32", mb[mb.Count - 1] <= 32));
            rows.Add(Mk("p7", "all", $"region build time (BuildSurface, single thread, {seq.Count} regions): median s", F(sec[sec.Count / 2], "F2"), "report", true, true));
            var par = all.Where(s => !s.BuildTimed && !s.Ocean && !s.NoSite && s.BuildSeconds > 0).Select(s => s.BuildSeconds).OrderBy(v => v).ToList();
            rows.Add(Mk("p7", "all", "region build time max s (sequential regions; the parallel ones " + (par.Count == 0 ? "-" : $"max {par[par.Count - 1]:F1} s under load") + " are an upper bound)", F(sec[sec.Count - 1], "F2"), "<= 60", sec[sec.Count - 1] <= 60));
            return rows;
        }

        // ------------------------------------------------------------------ top views

        static void Line(byte[] img, int n, int x0, int y0, byte r, byte g, byte b, int t)
        {
            for (int dy = 0; dy < t; dy++) for (int dx = 0; dx < t; dx++) { int x = x0 + dx, y = y0 + dy; if (x < 0 || y < 0 || x >= n || y >= n) continue; int o = (y * n + x) * 3; img[o] = r; img[o + 1] = g; img[o + 2] = b; }
        }

        /// <summary>Top view of a block: surface kind (forest shade), tree density (darkening), roads by class, settlements, region borders. 768 x 768 px at 40 m, north up, the centre region's chart.</summary>
        public static void Image(string path, BlockInfo b)
        {
            const int N = 768; const double step = 40.0; var c = Worlds[b.Centre]; var surf = new PlanetSurface(Seed); var img = new byte[N * N * 3]; var cnt = new int[N * N];
            bool Px(RegionWorld w, double x, double z, out int px, out int py)
            {
                var d = w.ToDir(x, z); c.ToChart(d, out double cx, out double cz);
                px = (int)Math.Round(cx / step + N / 2.0); py = (int)Math.Round(N / 2.0 - cz / step); return px >= 0 && py >= 0 && px < N && py < N;
            }
            foreach (var r in b.Regions) { var w = Worlds[r]; var st = Stats[r]; for (int i = 0; i + 1 < st.TreeXZ.Count; i += 2) if (Px(w, st.TreeXZ[i], st.TreeXZ[i + 1], out int px, out int py)) cnt[py * N + px]++; }
            for (int py = 0; py < N; py++)
                for (int px = 0; px < N; px++)
                {
                    var sm = surf.Sample(c.ToDir((px - N / 2.0) * step, (N / 2.0 - py) * step)); byte rr, gg, bb;
                    switch (sm.Kind)
                    {
                        case SurfaceKind.Ocean: rr = 10; gg = 30; bb = 90; break;
                        case SurfaceKind.Sea: rr = 30; gg = 80; bb = 150; break;
                        case SurfaceKind.Lake: rr = 70; gg = 160; bb = 210; break;
                        case SurfaceKind.Beach: rr = 225; gg = 210; bb = 150; break;
                        default:
                            double f = sm.Forest; double shade = Math.Max(0.35, 1.0 - 0.07 * cnt[py * N + px]);
                            rr = (byte)((165 - 120 * f) * shade); gg = (byte)((175 - 60 * f) * shade); bb = (byte)((95 - 50 * f) * shade); break;
                    }
                    int o = (py * N + px) * 3; img[o] = rr; img[o + 1] = gg; img[o + 2] = bb;
                }
            foreach (var r in b.Regions)
            {
                var w = Worlds[r];
                for (int k = 0; k < 4; k++) { int m = (k + 1) & 3; for (int s = 0; s <= 400; s++) { double t = s / 400.0; if (Px(w, w.CornerX[k] + (w.CornerX[m] - w.CornerX[k]) * t, w.CornerZ[k] + (w.CornerZ[m] - w.CornerZ[k]) * t, out int px, out int py)) Line(img, N, px, py, 20, 20, 20, 1); } }
                if (w.Gen == null) continue;
                foreach (var e in w.Gen.Graph.Edges)
                {
                    byte rr = 255, gg = 255, bb = 255; int th = 1;
                    if (e.Class == NightRacer.WorldGen.RoadClass.Motorway) { rr = 220; gg = 30; bb = 30; th = 3; } else if (e.Class == NightRacer.WorldGen.RoadClass.Primary || e.Class == NightRacer.WorldGen.RoadClass.Link) { rr = 255; gg = 140; bb = 0; th = 2; } else if (e.Class == NightRacer.WorldGen.RoadClass.Secondary) { rr = 255; gg = 230; bb = 60; th = 2; }
                    foreach (var q in e.Pts) if (Px(w, q.X, q.Z, out int px, out int py)) Line(img, N, px, py, rr, gg, bb, th);
                }
                foreach (var s in w.Gen.Settlements) if (Px(w, s.C.X, s.C.Z, out int px, out int py)) Line(img, N, px - 3, py - 3, 230, 0, 230, s.IsCity ? 8 : 5);
            }
            Png.Write(path, N, N, img);
        }

        // ------------------------------------------------------------------ p5: sweep of all sectors

        public struct SweepResult { public string Region; public int Sectors; public double Median, P95, P99, Max; public string Worst; }

        static double Q(List<double> v, double q) { var s = v.OrderBy(x => x).ToList(); return s[Math.Min(s.Count - 1, (int)Math.Ceiling(q * s.Count) - 1)]; }

        /// <summary>One pass over all 1024 sectors of every region that is not ocean (single thread, after a global warm-up >= 1 s). Returns the per-region results, the pooled times and the 16 slowest sectors.</summary>
        public static List<SweepResult> Sweep(List<RegionId> regions, out List<double> pooled, out List<(RegionId, SectorId, double)> top)
        {
            var o = new AdaptedSector(); var sw = new Stopwatch(); double tick = 1000.0 / Stopwatch.Frequency; var res = new List<SweepResult>(); pooled = new List<double>(); var all = new List<(RegionId, SectorId, double)>();
            var warm = Stopwatch.StartNew(); int wn = 0; var first = regions.First(r => !Worlds[r].IsOcean);
            while (wn < 100 || warm.ElapsedMilliseconds < 1000) { SectorBuild.Build(Worlds[first], new QuadSector(new SectorId(first.Face, first.Row * P + wn % P, first.Col * P + (wn / P) % P)), o); wn++; }
            foreach (var r in regions)
            {
                var w = Worlds[r]; if (w.IsOcean) continue; var t = new List<double>(); var ids = new List<SectorId>();
                for (int rr = 0; rr < P; rr++) for (int cc = 0; cc < P; cc++) ids.Add(new SectorId(r.Face, r.Row * P + rr, r.Col * P + cc));
                foreach (var id in ids) { var q = new QuadSector(id); sw.Restart(); SectorBuild.Build(w, q, o); t.Add(sw.ElapsedTicks * tick); }
                int wi = t.IndexOf(t.Max()); pooled.AddRange(t);
                for (int k = 0; k < ids.Count; k++) all.Add((r, ids[k], t[k]));
                res.Add(new SweepResult { Region = Stats[r].Name + " " + r, Sectors = t.Count, Median = Q(t, 0.5), P95 = Q(t, 0.95), P99 = Q(t, 0.99), Max = t.Max(), Worst = ids[wi].ToString() });
            }
            top = all.OrderByDescending(x => x.Item3).Take(16).ToList();
            return res;
        }

        /// <summary>Median ms of 11 timed builds (5 warm) of each given sector; the worst of the process = the largest median.</summary>
        public static List<(RegionId, SectorId, double)> Retime(List<(RegionId, SectorId)> sectors)
        {
            var o = new AdaptedSector(); var sw = new Stopwatch(); double tick = 1000.0 / Stopwatch.Frequency; var res = new List<(RegionId, SectorId, double)>();
            // RG-169 rework: every process warms the same code first (300 untimed builds of the first = slowest region): tier-0 JIT code and cold caches made processes 2 and 3 read 2x
            var wr = sectors[0].Item1; var ww = Worlds[wr];
            for (int i = 0; i < 300; i++) SectorBuild.Build(ww, new QuadSector(new SectorId(wr.Face, wr.Row * P + i % P, wr.Col * P + (i / P) % P)), o);
            foreach (var (r, id) in sectors)
            {
                var w = Worlds[r]; var q = new QuadSector(id); var t = new List<double>();
                for (int rep = 0; rep < 16; rep++) { sw.Restart(); SectorBuild.Build(w, q, o); long a = sw.ElapsedTicks; if (rep >= 5) t.Add(a * tick); }
                res.Add((r, id, Q(t, 0.5)));
            }
            return res;
        }

        // ------------------------------------------------------------------ driver

        /// <summary>Mode "block": selection, builds, p1-p4, p7, the images and the p5 sweep. Writes p_rows.csv, p_blocks.txt, p_images.txt, p_sweep.csv, p_top.csv, p_worst1.csv, p_pool.csv in dir.</summary>
        public static void Run(string dir, int seqCount)
        {
            var sw = Stopwatch.StartNew(); var surf = new PlanetSurface(Seed);
            var a = FindBlockA(surf); var bb = FindBlockB(surf);
            Console.WriteLine(a.Describe()); Console.WriteLine(bb.Describe()); Console.WriteLine($"blocks found {sw.Elapsed.TotalSeconds:F1}s");
            File.WriteAllLines(Path.Combine(dir, "p_blocks.txt"), new[] { a.Describe(), bb.Describe() });
            var nameOf = new Dictionary<RegionId, string>();
            foreach (var b in new[] { a, bb }) for (int i = 0; i < 9; i++) nameOf[b.Regions[i]] = b.Name + (i + 1);
            if (nameOf.Count != 18) throw new InvalidOperationException("the two blocks share a region");
            var rows = new List<Row>();
            // sequential builds from block A first (timing and memory), then the rest in parallel
            BuildAll(a.Regions.Concat(bb.Regions), seqCount, id => nameOf[id]);
            Console.WriteLine($"built {Worlds.Count} regions {sw.Elapsed.TotalSeconds:F1}s");
            Parallel.ForEach(Worlds.Keys.ToList(), id => { var st = Analyse(nameOf[id], Worlds[id], true); var old = Stats[id]; st.BuildSeconds = old.BuildSeconds; st.BuildMb = old.BuildMb; st.BuildTimed = old.BuildTimed; lock (Stats) Stats[id] = st; });
            Console.WriteLine($"analysed {sw.Elapsed.TotalSeconds:F1}s");
            foreach (var b in new[] { a, bb }) { rows.AddRange(P1(b, "block " + b.Name)); rows.AddRange(P23(b)); }
            Console.WriteLine($"p1-p3 {sw.Elapsed.TotalSeconds:F1}s");
            rows.AddRange(P4(surf)); rows.AddRange(P7(Stats.Values.ToList()));
            Console.WriteLine($"p4, p7 {sw.Elapsed.TotalSeconds:F1}s");
            var imgs = new List<string>();
            foreach (var b in new[] { a, bb }) { string f = $"p_block{b.Name}_top.png"; Image(Path.Combine(dir, f), b); imgs.Add($"{f}  {Png.Sha256(Path.Combine(dir, f))}"); }
            File.WriteAllLines(Path.Combine(dir, "p_images.txt"), imgs);
            Console.WriteLine($"images {sw.Elapsed.TotalSeconds:F1}s");
            // p5: sweep (single thread, nothing else running in this process)
            var regs = a.Regions.Concat(bb.Regions).ToList();
            var res = Sweep(regs, out var pooled, out var top);
            File.WriteAllLines(Path.Combine(dir, "p_sweep.csv"), new[] { "region,sectors,median_ms,p95_ms,p99_ms,max_ms,slowest_sector" }.Concat(res.Select(r => $"{r.Region.Replace(',', ';')},{r.Sectors},{r.Median:F5},{r.P95:F5},{r.P99:F5},{r.Max:F5},{r.Worst}")));
            File.WriteAllLines(Path.Combine(dir, "p_pool.csv"), new[] { "median_ms,p95_ms,p99_ms,max_ms,sectors,regions" }.Concat(new[] { $"{Q(pooled, 0.5):F5},{Q(pooled, 0.95):F5},{Q(pooled, 0.99):F5},{pooled.Max():F5},{pooled.Count},{res.Count}" }));
            File.WriteAllLines(Path.Combine(dir, "p_top.csv"), new[] { "face,level,row,col,sface,srow,scol" }.Concat(top.Select(t => $"{t.Item1.Face},{t.Item1.Level},{t.Item1.Row},{t.Item1.Col},{t.Item2.Face},{t.Item2.Row},{t.Item2.Col}")));
            var worst = Retime(top.Take(8).Select(t => (t.Item1, t.Item2)).ToList());
            File.WriteAllLines(Path.Combine(dir, "p_worst1.csv"), new[] { "sector,median_ms" }.Concat(worst.Select(t => $"{t.Item2},{t.Item3:F5}")));
            File.WriteAllLines(Path.Combine(dir, "p_rows.csv"), rows.Select(r => r.Csv()));
            Console.WriteLine($"p5 sweep: pooled median {Q(pooled, 0.5):F3} P95 {Q(pooled, 0.95):F3} max {pooled.Max():F3} ms over {pooled.Count} sectors; worst retimed {worst.Max(t => t.Item3):F3} ms; total {sw.Elapsed.TotalSeconds:F1}s");
        }

        /// <summary>Mode "pworst n": re-times the 8 slowest sectors of process 1 (p_top.csv) in a fresh process (only the regions that hold them are built, in parallel, untimed). -> p_worst{n}.csv.</summary>
        public static void WorstOnly(string dir, int n)
        {
            var lines = File.ReadAllLines(Path.Combine(dir, "p_top.csv")).Skip(1).Take(8).Select(l => l.Split(',').Select(int.Parse).ToArray()).ToList();
            var regs = lines.Select(p => new RegionId(p[0], p[1], p[2], p[3])).Distinct().ToList();
            BuildAll(regs, 0, id => id.ToString());
            var secs = lines.Select(p => (new RegionId(p[0], p[1], p[2], p[3]), new SectorId(p[4], p[5], p[6]))).ToList();
            var worst = Retime(secs);
            File.WriteAllLines(Path.Combine(dir, $"p_worst{n}.csv"), new[] { "sector,median_ms" }.Concat(worst.Select(t => $"{t.Item2},{t.Item3:F5}")));
            Console.WriteLine($"pworst {n}: worst median {worst.Max(t => t.Item3):F3} ms");
        }
    }
}
