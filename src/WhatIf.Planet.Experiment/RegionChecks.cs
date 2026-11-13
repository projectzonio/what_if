using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using WhatIf.Planet;
using WhatIf.Planet.WorldGen;
using GEdge = NightRacer.WorldGen.GEdge;

namespace WhatIf.Planet.Experiment
{
    /// <summary>
    /// RG-167 check group e: adapter v2 (one WorldGen world per level-10 region in the region chart, region-border taper). Rows e1-e4, e6, e8 in the checks
    /// process, e10 in the cost processes (sector build) and the checks process (region world build). Sites: face centre, cube-edge midpoint, cube vertex,
    /// one generic corner where 4 regions meet; seeds as (a)-(d).
    /// </summary>
    public static class RegionChecks
    {
        const int RM = 1 << SectorId.RegionLevel, P = SectorId.PerRegionSide;
        const double R = CubeSphere.Radius;

        /// <summary>Site region and the sector whose 4-neighbour pairs make the e2 seam set (it touches the region border).</summary>
        public static (string Name, RegionId Region, SectorId Seam)[] Sites() => new[]
        {
            ("face-centre", new RegionId(0, 10, RM / 2, RM / 2), new SectorId(0, RM / 2 * P + P / 2, RM / 2 * P)),            // -col side, middle; the region's low corner is the face centre
            ("cube-edge-mid", new RegionId(0, 10, RM / 2, RM - 1), new SectorId(0, RM / 2 * P + P / 2, RM * P - 1)),          // +col side = the cube edge, middle
            ("cube-vertex", new RegionId(0, 10, RM - 1, RM - 1), new SectorId(0, RM * P - 1, RM * P - 1)),                    // the cube vertex: 3 regions on 3 faces
            ("region-corner-4", new RegionId(0, 10, RM / 4, 3 * RM / 4), new SectorId(0, RM / 4 * P, 3 * RM / 4 * P)),        // low corner: 4 regions meet
        };

        static readonly Dictionary<(RegionId, ulong), RegionWorld> cache = new Dictionary<(RegionId, ulong), RegionWorld>();
        static readonly Dictionary<(RegionId, ulong), (double Seconds, double Mb)> buildCost = new Dictionary<(RegionId, ulong), (double, double)>();

        /// <summary>The region world of (region, seed), built once per process. The first build of each also records its time and managed memory.</summary>
        /// <summary>RG-169: when set (the block checks), World / Sector take the region worlds from here (surface base) instead of the synthetic-base cache.</summary>
        public static Func<RegionId, ulong, RegionWorld> WorldOverride;

        public static RegionWorld World(RegionId id, ulong seed)
        {
            if (WorldOverride != null) return WorldOverride(id, seed);
            if (cache.TryGetValue((id, seed), out var w)) return w;
            long m0 = GC.GetTotalMemory(true);
            w = RegionWorld.Build(id, seed);
            long m1 = GC.GetTotalMemory(true);
            cache[(id, seed)] = w; buildCost[(id, seed)] = (w.GenerateSeconds, (m1 - m0) / 1048576.0);
            return w;
        }

        /// <summary>Builds the missing region worlds in parallel (Generator.Run of one region takes 3-21 s on the planet relief). Untimed: nothing is measured
        /// while this runs; the worlds are independent (no static mutable state in NightRacer.WorldGen besides [ThreadStatic] scratch lists).</summary>
        public static void Prebuild(IEnumerable<(RegionId, ulong)> keys)
        {
            var todo = keys.Distinct().Where(k => !cache.ContainsKey(k)).ToList();
            var built = new RegionWorld[todo.Count];
            Parallel.For(0, todo.Count, i => built[i] = RegionWorld.Build(todo[i].Item1, todo[i].Item2));
            for (int i = 0; i < todo.Count; i++) cache[todo[i]] = built[i];
        }

        /// <summary>The e2 seam set of a site: the seam sector with its 4 neighbours (cube vertex: the 3 corner sectors too), or the 2 x 2 block around the corner
        /// where 4 regions meet.</summary>
        public static List<(SectorId A, SectorId B)> SeamPairs(string name, SectorId seam, out List<SectorId> set)
        {
            if (name != "region-corner-4") return WorldGenChecks.Pairs(seam, out set);
            var b = new[] { seam, seam.Neighbour(1), seam.Neighbour(3), seam.Neighbour(1).Neighbour(3) };
            set = b.ToList(); return new List<(SectorId, SectorId)> { (b[0], b[1]), (b[0], b[2]), (b[1], b[3]), (b[2], b[3]) };
        }

        public static AdaptedSector Sector(SectorId id, ulong seed)
        {
            var o = new AdaptedSector(); SectorBuild.Build(World(id.Region, seed), new QuadSector(id), o); return o;
        }

        static Row Mk(string check, string region, string seed, string metric, string measured, string thr, bool pass, bool diag = false) =>
            new Row { Check = check, Region = region, Seed = seed, Metric = metric, Measured = measured, Threshold = thr, Pass = pass, Diag = diag };
        static string F(double v, string f = "G6") => v.ToString(f);
        static bool Adjacent(SectorId a, SectorId b) { for (int d = 0; d < 4; d++) if (a.Neighbour(d).Equals(b)) return true; return false; }
        static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
        static bool Same(Vec3 a, Vec3 b) => Same(a.X, b.X) && Same(a.Y, b.Y) && Same(a.Z, b.Z);

        /// <summary>Up to 3 sector pairs (different road classes first) where a ground road of the region world crosses a sector border >= 100 m inside the
        /// taper-free interior. Deterministic: edges in id order, samples in order.</summary>
        public static List<(SectorId A, SectorId B, string Class)> RoadPairs(RegionWorld w)
        {
            var l = new List<(SectorId, SectorId, string)>();
            if (w.Gen == null) return l;
            foreach (var pass in new[] { true, false })
                foreach (var e in w.Gen.Graph.Edges)
                {
                    if (l.Count >= 3) return l;
                    if (e.Span != "ground" || (pass && l.Any(x => x.Item3 == e.Class))) continue;
                    for (int k = 0; k + 1 < e.Pts.Length; k++)
                    {
                        if (w.BorderDist(e.Pts[k].X, e.Pts[k].Z) < RegionWorld.TaperM + 100 || w.BorderDist(e.Pts[k + 1].X, e.Pts[k + 1].Z) < RegionWorld.TaperM + 100) continue;
                        SectorId a = SectorId.At(w.ToDir(e.Pts[k].X, e.Pts[k].Z)), b = SectorId.At(w.ToDir(e.Pts[k + 1].X, e.Pts[k + 1].Z));
                        if (a.Equals(b) || !Adjacent(a, b) || l.Any(x => x.Item1.Equals(a) && x.Item2.Equals(b))) continue;
                        l.Add((a, b, e.Class)); break;
                    }
                }
            return l;
        }

        /// <summary>Chart distance of (x, z) to the nearest ground road centreline minus its half width (negative = on the road surface).</summary>
        static double RoadClear(RegionWorld w, double x, double z)
        {
            double best = double.MaxValue;
            if (w.Gen == null) return best;
            foreach (var e in w.Gen.Graph.Edges)
            {
                if (e.Span != "ground") continue;
                for (int k = 0; k + 1 < e.Pts.Length; k++)
                {
                    double ax = e.Pts[k].X, az = e.Pts[k].Z, bx = e.Pts[k + 1].X - ax, bz = e.Pts[k + 1].Z - az;
                    if (Math.Abs(x - ax) > 60 || Math.Abs(z - az) > 60) continue;
                    double l2 = bx * bx + bz * bz, t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((x - ax) * bx + (z - az) * bz) / l2));
                    double qx = ax + bx * t - x, qz = az + bz * t - z;
                    best = Math.Min(best, Math.Sqrt(qx * qx + qz * qz) - e.WidthM * 0.5);
                }
            }
            return best;
        }

        public static List<Row> Run()
        {
            var rows = new List<Row>();
            var sw = Stopwatch.StartNew();
            // region world build time and memory: sequential, one site after the other, first seed (clean numbers); every other world in parallel, untimed
            foreach (var (_, region, _) in Sites()) World(region, Checks.Seeds[0]);
            var keys = new List<(RegionId, ulong)>();
            foreach (var (name, region, seam) in Sites())
            {
                foreach (ulong seed in Checks.Seeds) keys.Add((region, seed));
                SeamPairs(name, seam, out var set); keys.AddRange(set.Select(x => (x.Region, Checks.Seeds[0])));   // e2 neighbour regions: first seed only (run time)
            }
            Prebuild(keys);
            Console.WriteLine($"e: {cache.Count} region worlds built in {sw.Elapsed.TotalSeconds:F1}s");
            foreach (var (name, region, seam) in Sites())
            {
                rows.AddRange(E3(name, region));
                foreach (ulong seed in Checks.Seeds)
                {
                    string s = seed.ToString(); var w = World(region, seed);
                    rows.AddRange(E1(name, s, w, seed, out var roadPair));
                    if (seed == Checks.Seeds[0]) rows.AddRange(E2(name, s, w, seam, seed));
                    rows.AddRange(E4(name, s, w));
                    if (seed == Checks.Seeds[0]) rows.AddRange(E6(name, s, w));
                    if (seed == Checks.Seeds[0]) rows.AddRange(E8(name, s, roadPair, seam, seed));
                    string what = $"{w.Spec.SizeKm:F1} km square, {w.Gen.Graph.Edges.Count} edges / {w.Gen.Graph.Edges.Sum(e => e.LengthM) / 1000:F1} km of road, {w.Gen.Settlements.Count} settlements";
                    if (buildCost.TryGetValue((region, seed), out var bc))
                        rows.Add(Mk("e10", name, s, $"region world build (sequential, single thread): Generator.Run + TerrainModel, {what}: s; managed MB retained", $"{bc.Seconds:F3} s; {bc.Mb:F1} MB", "report", true, true));
                    else
                        rows.Add(Mk("e10", name, s, $"region world build ({what}): s, built in parallel with the other worlds (under load, an upper bound); memory not measured", $"{w.GenerateSeconds:F3} s", "report", true, true));
                    Console.WriteLine($"e {name} seed {s} done {sw.Elapsed.TotalSeconds:F1}s");
                }
            }
            // e10 sector build, single process, every seed (diag; the protocol rows come from the 3 cost processes, first seed)
            foreach (var l in CostRun(Checks.Seeds).Skip(1))
            {
                var p = l.Split(',');
                rows.Add(Mk("e10", p[0], p[1], $"sector build v2 of {p[4]}, this process only (1 run, after the parallel world builds): median / P95 ms", $"{double.Parse(p[2]):F4} / {double.Parse(p[3]):F4}", "report (< 3)", true, true));
            }
            return rows;
        }

        // ------------------------------------------------------------------ e1: shared vertices inside one region
        internal static List<Row> E1(string name, string s, RegionWorld w, ulong seed, out (SectorId A, SectorId B) first)
        {
            var pairs = RoadPairs(w).Select(p => (p.A, p.B, "road " + p.Class)).ToList();
            var mid = new SectorId(w.Id.Face, w.Id.Row * P + P / 2, w.Id.Col * P + P / 2);
            for (int d = 0; d < 4; d++) pairs.Add((mid, mid.Neighbour(d), "centre"));
            first = pairs[0].Item3.StartsWith("road") ? (pairs[0].A, pairs[0].B) : (mid, mid.Neighbour(0));
            int shared = 0, diff = 0, onRoad = 0, roadPairs = pairs.Count(p => p.Item3.StartsWith("road"));
            double maxT = 1;
            foreach (var (ia, ib, _) in pairs)
            {
                AdaptedSector a = Sector(ia, seed), b = Sector(ib, seed);
                foreach (var (ka, kb) in WorldGenChecks.Shared(a, b))
                {
                    shared++;
                    double ha = a.PlanetBase[ka] + a.Taper[ka] * a.Contribution[ka], hb = b.PlanetBase[kb] + b.Taper[kb] * b.Contribution[kb];
                    if (!Same(ha, hb) || !Same(a.World[ka], b.World[kb]) || !Same(a.X[ka], b.X[kb]) || !Same(a.Z[ka], b.Z[kb])) diff++;
                    maxT = Math.Min(maxT, a.Taper[ka]);
                    if (RoadClear(w, a.X[ka], a.Z[ka]) <= 0) onRoad++;
                }
            }
            string pp = $"{pairs.Count} pairs ({roadPairs} crossed by a ground road: {string.Join(" / ", pairs.Where(p => p.Item3.StartsWith("road")).Select(p => p.Item3.Substring(5)))}) / {shared} shared vertices";
            return new List<Row>
            {
                Mk("e1", name, s, $"shared vertices inside one region: differing height / position / chart bits ({pp}; min taper {maxT:F3})", diff.ToString(), "= 0", diff == 0 && (roadPairs >= 1 || w.Gen == null || !w.Gen.Graph.Edges.Any(e => e.Span == "ground"))),
                Mk("e1", name, s, "shared vertices on a road surface (within half width of a ground centreline)", onRoad.ToString(), "report", true, true),
            };
        }

        // ------------------------------------------------------------------ e2: seams across region borders
        static List<Row> E2(string name, string s, RegionWorld w, SectorId seam, ulong seed)
        {
            var pairs = SeamPairs(name, seam, out var set);
            var built = set.ToDictionary(x => x, x => Sector(x, seed));
            double gapD = 0, gapF = 0, rimC = 0; int shared = 0, cross = 0, notSame = 0;
            foreach (var (ia, ib) in pairs)
            {
                bool across = !ia.Region.Equals(ib.Region); if (across) cross++;
                AdaptedSector a = built[ia], b = built[ib]; var qa = new QuadSector(ia); var qb = new QuadSector(ib);
                foreach (var (ka, kb) in WorldGenChecks.Shared(a, b))
                {
                    shared++;
                    gapD = Math.Max(gapD, (a.World[ka] - b.World[kb]).Length);
                    gapF = Math.Max(gapF, (qa.LocalToWorld(a.Lx[ka], a.Ly[ka], a.Lz[ka]) - qb.LocalToWorld(b.Lx[kb], b.Ly[kb], b.Lz[kb])).Length);
                    if (!Same(a.World[ka], b.World[kb])) notSame++;
                    if (across) rimC = Math.Max(rimC, Math.Max(Math.Abs(a.Taper[ka] * a.Contribution[ka]), Math.Abs(b.Taper[kb] * b.Contribution[kb])));
                }
            }
            int band = 0, total = 0;
            foreach (var e in w.Gen.Graph.Edges)
                if (e.Span == "ground")
                    foreach (var p in e.Pts) { double d = w.BorderDist(p.X, p.Z); if (d >= 0) { total++; if (d < RegionWorld.TaperM) band++; } }
            w.BandArea(out double area, out double bandA);
            var regions = set.Select(x => x.Region).Distinct().ToList();
            string pp = $"{pairs.Count} pairs, {cross} across a region border, {regions.Count} regions ({string.Join(" ", regions)}) / {shared} shared vertices; {notSame} not bit-identical";
            var rows = new List<Row>
            {
                Mk("e2", name, s, $"seam across region borders: max world gap mm, double positions ({pp})", F(gapD * 1000), "< 1", gapD * 1000 < 1 && cross >= 1),
                Mk("e2", name, s, $"seam across region borders: max world gap mm, each side's float local mesh through its own frame ({pp})", F(gapF * 1000), "< 1", gapF * 1000 < 1),
                Mk("e2", name, s, "max /taper x WorldGen contribution/ m on the region-border vertices of the cross-region pairs", F(rimC), "= 0", rimC == 0),
                Mk("e2", name, s, $"ground road samples (4 m) inside the {RegionWorld.TaperM:F0} m taper band (of {total} inside the region polygon): they ramp to the planet base until portals carry a road height", $"{band} ({100.0 * band / Math.Max(1, total):F2} %)", "report", true, true),
            };
            if (s == Checks.Seeds[0].ToString())
                rows.Add(Mk("e2", name, "all", $"share of the region area inside the taper band (chart polygon {area / 1e6:F3} km2 minus its {RegionWorld.TaperM:F0} m inward offset) %", F(100 * bandA / area, "F4"), "<= 1.6", 100 * bandA / area <= 1.6));
            return rows;
        }

        // ------------------------------------------------------------------ e3: chart metric
        internal static List<Row> E3(string name, RegionId r)
        {
            var w = RegionWorld.Chart(r);
            ulong st = SplitMix64.Mix(0xE3UL ^ (ulong)(r.Row * 4096 + r.Col)); double maxRel = 0, maxAng = 0, far = 0;
            Vec3 Rand(ref ulong q) => CubeSphere.FromFaceAB(r.Face, -1.0 + 2.0 * (r.Col + SplitMix64.NextDouble(ref q)) / RM, -1.0 + 2.0 * (r.Row + SplitMix64.NextDouble(ref q)) / RM);
            for (int i = 0; i < 10000; i++)
            {
                Vec3 d1 = Rand(ref st), d2 = Rand(ref st);
                double x1, z1, x2, z2; w.ToChart(d1, out x1, out z1); w.ToChart(d2, out x2, out z2);
                double chart = Math.Sqrt((x2 - x1) * (x2 - x1) + (z2 - z1) * (z2 - z1)), gc = R * Vec3.Angle(d1, d2);
                if (gc > 1) maxRel = Math.Max(maxRel, Math.Abs(chart - gc) / gc);
                far = Math.Max(far, Math.Sqrt(x1 * x1 + z1 * z1));
            }
            const double h = 1.0;
            for (int i = 0; i < 1000; i++)
            {
                Vec3 d = Rand(ref st); double x, z; w.ToChart(d, out x, out z);
                double th = 2 * Math.PI * SplitMix64.NextDouble(ref st), ux = Math.Cos(th), uz = Math.Sin(th);
                Vec3 t1 = w.Offset(x + h * ux, z + h * uz, 0) - w.Offset(x - h * ux, z - h * uz, 0), t2 = w.Offset(x - h * uz, z + h * ux, 0) - w.Offset(x + h * uz, z - h * ux, 0);
                maxAng = Math.Max(maxAng, Math.Abs(Vec3.Angle(t1, t2) * 180 / Math.PI - 90));
            }
            return new List<Row>
            {
                Mk("e3", name, "all", $"region chart: 10 000 random point pairs in the region: max /chart distance - great-circle distance/ / great-circle distance (farthest point {far:F0} m from the chart origin)", F(maxRel), "<= 2e-6", maxRel <= 2e-6),
                Mk("e3", name, "all", "region chart: 1 000 random right angles (central differences +-1 m) mapped to the sphere: max deviation deg", F(maxAng), "<= 1e-4", maxAng <= 1e-4),
            };
        }

        // ------------------------------------------------------------------ e4: road rules after mapping to the sphere
        internal static List<Row> E4(string name, string s, RegionWorld w)
        {
            var cls = new SortedDictionary<string, double[]>();   // per class: planar min radius, sphere min radius, planar max grade, sphere max grade, max width rel dev, edges
            foreach (var e in w.Gen.Graph.Edges)
            {
                if (!cls.TryGetValue(e.Class, out var a)) cls[e.Class] = a = new[] { double.MaxValue, double.MaxValue, 0, 0, 0, 0 };
                a[5]++;
                int n = e.Pts.Length; var o = new Vec3[n];
                for (int k = 0; k < n; k++) o[k] = w.Offset(e.Pts[k].X, e.Pts[k].Z, 0);
                for (int k = 1; k + 1 < n; k++)
                {
                    double l1 = Dist(e, k - 1, k), l2 = Dist(e, k, k + 1); if (l1 < 0.5 || l2 < 0.5) continue;
                    double kp = Kappa2(e.Pts[k - 1].X, e.Pts[k - 1].Z, e.Pts[k].X, e.Pts[k].Z, e.Pts[k + 1].X, e.Pts[k + 1].Z);
                    double k3 = Kappa3(o[k - 1], o[k], o[k + 1]), kg = Math.Sqrt(Math.Max(0, k3 * k3 - 1 / (R * R)));
                    if (kp > 1e-9) a[0] = Math.Min(a[0], 1 / kp);
                    if (kg > 1e-9) a[1] = Math.Min(a[1], 1 / kg);
                }
                for (int k = 1; k < n; k++)
                {
                    double dp = Dist(e, k - 1, k), ds = (o[k] - o[k - 1]).Length; if (dp < 1e-6) continue;
                    double dh = Math.Abs(e.H[k] - e.H[k - 1]);
                    a[2] = Math.Max(a[2], dh / dp); a[3] = Math.Max(a[3], dh / ds);
                    double tx = (e.Pts[k].X - e.Pts[k - 1].X) / dp, tz = (e.Pts[k].Z - e.Pts[k - 1].Z) / dp, hw = e.WidthM / 2;
                    double mx = (e.Pts[k].X + e.Pts[k - 1].X) / 2, mz = (e.Pts[k].Z + e.Pts[k - 1].Z) / 2;
                    double wd = (w.Offset(mx - tz * hw, mz + tx * hw, 0) - w.Offset(mx + tz * hw, mz - tx * hw, 0)).Length;
                    a[4] = Math.Max(a[4], Math.Abs(wd - e.WidthM) / e.WidthM);
                }
            }
            double dr = 0, dg = 0, dw = 0;
            foreach (var a in cls.Values)
            {
                if (a[0] < double.MaxValue) dr = Math.Max(dr, Math.Abs(a[1] - a[0]) / a[0]);
                if (a[2] > 0) dg = Math.Max(dg, Math.Abs(a[3] - a[2]) / a[2]);
                dw = Math.Max(dw, a[4]);
            }
            string per = string.Join("; ", cls.Select(kv => $"{kv.Key} x{kv.Value[5]}: R {kv.Value[0]:F2}->{kv.Value[1]:F2} m, grade {kv.Value[2] * 100:F3}->{kv.Value[3] * 100:F3} %"));
            return new List<Row>
            {
                Mk("e4", name, s, $"road edges mapped to the sphere: min horizontal radius per class (3-point; sphere = geodesic curvature): max relative deviation sphere vs chart ({per})", F(dr), "<= 1e-5", dr <= 1e-5),
                Mk("e4", name, s, "road edges mapped to the sphere: max grade per class (rise / chord at h 0): max relative deviation sphere vs chart", F(dg), "<= 1e-5", dg <= 1e-5),
                Mk("e4", name, s, "road edges mapped to the sphere: road width (edge to edge across every 4 m segment): max relative deviation from the class width", F(dw), "<= 1e-5", dw <= 1e-5),
            };
        }

        static double Dist(GEdge e, int a, int b) => Math.Sqrt((e.Pts[b].X - e.Pts[a].X) * (e.Pts[b].X - e.Pts[a].X) + (e.Pts[b].Z - e.Pts[a].Z) * (e.Pts[b].Z - e.Pts[a].Z));
        static double Kappa2(double ax, double az, double bx, double bz, double cx, double cz)
        {
            double ux = bx - ax, uz = bz - az, vx = cx - bx, vz = cz - bz, wx = cx - ax, wz = cz - az;
            return 2 * Math.Abs(ux * vz - uz * vx) / Math.Sqrt((ux * ux + uz * uz) * (vx * vx + vz * vz) * (wx * wx + wz * wz));
        }
        static double Kappa3(Vec3 a, Vec3 b, Vec3 c) => 2 * Vec3.Cross(b - a, c - b).Length / ((b - a).Length * (c - b).Length * (c - a).Length);

        // ------------------------------------------------------------------ e6: carve sampled at the lattice vs the planar 4 m grid
        static List<Row> E6(string name, string s, RegionWorld w)
        {
            var model = w.Model; var tLat = new Dictionary<(int, int, int), double>(); var tGrid = new Dictionary<(long, long), double>();
            double TL(int f, int i, int j, out double x, out double z)
            {
                Lattice.Canonical(f, i, j, out int cf, out int ci, out int cj);
                w.ToChart(Lattice.Direction(cf, ci, cj), out x, out z);
                if (!tLat.TryGetValue((cf, ci, cj), out double t)) tLat[(cf, ci, cj)] = t = model.Height(x, z);
                return t;
            }
            double TG(long i, long j) { if (!tGrid.TryGetValue((i, j), out double t)) tGrid[(i, j)] = t = model.Height(i * 4.0, j * 4.0); return t; }
            var worst = new double[4]; long pts = 0; double spMin = double.MaxValue, spMax = 0;
            var vx = new double[4]; var vz = new double[4]; var vt = new double[4]; var gx = new double[4]; var gz = new double[4]; var gt = new double[4];
            foreach (var e in w.Gen.Graph.Edges)
            {
                if (e.Span != "ground") continue;
                double hw = e.WidthM / 2;
                for (int k = 0; k + 1 < e.Pts.Length; k++)
                {
                    double ax = e.Pts[k].X, az = e.Pts[k].Z, dx = e.Pts[k + 1].X - ax, dz = e.Pts[k + 1].Z - az, len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-6 || w.BorderDist(ax, az) < RegionWorld.TaperM + 60) continue;
                    double nx = -dz / len, nz = dx / len;
                    for (double a = 0.37; a < len; a += 1.7)            // stations off the 4 m sample grid of the road and of the terrain
                        for (double q = -hw; q <= hw + 1e-9; q += hw / 6)
                        {
                            double x = ax + dx * a / len + nx * q, z = az + dz * a / len + nz * q, road = model.Height(x, z); pts++;
                            // lattice quad containing the point (face of the point's direction)
                            CubeSphere.ToFaceAB(w.ToDir(x, z), out int f, out double fa, out double fb);
                            double gi = (fa + 1) * 1048576.0, gj = (fb + 1) * 1048576.0; int i = (int)Math.Floor(gi), j = (int)Math.Floor(gj);
                            for (int c = 0; c < 4; c++) vt[c] = TL(f, i + (c == 1 || c == 2 ? 1 : 0), j + (c >= 2 ? 1 : 0), out vx[c], out vz[c]);
                            double d02 = Math.Sqrt((vx[2] - vx[0]) * (vx[2] - vx[0]) + (vz[2] - vz[0]) * (vz[2] - vz[0])), d13 = Math.Sqrt((vx[3] - vx[1]) * (vx[3] - vx[1]) + (vz[3] - vz[1]) * (vz[3] - vz[1]));
                            spMin = Math.Min(spMin, Math.Min(d02, d13)); spMax = Math.Max(spMax, Math.Max(d02, d13));
                            bool shortIs02 = d02 <= d13;
                            worst[0] = Math.Max(worst[0], Interp(vx, vz, vt, shortIs02, x, z) - road);
                            worst[1] = Math.Max(worst[1], Interp(vx, vz, vt, !shortIs02, x, z) - road);
                            long ii = (long)Math.Floor(x / 4), jj = (long)Math.Floor(z / 4);
                            for (int c = 0; c < 4; c++) { long ci = ii + (c == 1 || c == 2 ? 1 : 0), cj = jj + (c >= 2 ? 1 : 0); gx[c] = ci * 4.0; gz[c] = cj * 4.0; gt[c] = TG(ci, cj); }
                            worst[2] = Math.Max(worst[2], Interp(gx, gz, gt, true, x, z) - road);
                            worst[3] = Math.Max(worst[3], Interp(gx, gz, gt, false, x, z) - road);
                        }
                }
            }
            string n = $"{pts} footprint points of the ground roads >= {RegionWorld.TaperM + 60:F0} m inside the region; lattice quad diagonals {spMin:F2}-{spMax:F2} m";
            return new List<Row>
            {
                Mk("e6", name, s, $"carve at the lattice vertices, quads split along the SHORT diagonal: max terrain above the road surface inside the footprint m ({n})", F(worst[0], "F4"), "report (baseline: 4 m grid)", true, true),
                Mk("e6", name, s, "carve at the lattice vertices, quads split along the LONG diagonal: max terrain above the road surface m", F(worst[1], "F4"), "report", true, true),
                Mk("e6", name, s, "baseline: carve on the planar 4 m chart grid (SampleTile spacing), diagonal (i,j)-(i+1,j+1) / the other: max terrain above the road surface m", $"{worst[2]:F4} / {worst[3]:F4}", "report", true, true),
                Mk("e6", name, s, "lattice SHORT diagonal minus the better 4 m baseline m (> 0 = worse than the baseline: a finding)", F(worst[0] - Math.Min(worst[2], worst[3]), "F4"), "report", true, true),
            };
        }

        // value at (x, z) of the quad (0, 1, 2, 3 counter-clockwise) split along 0-2 (diag02) or 1-3, linear on the triangle that contains the point
        static double Interp(double[] x, double[] z, double[] t, bool diag02, double px, double pz)
        {
            int a, b, c;
            if (diag02) { bool first = Side(x[0], z[0], x[2], z[2], px, pz) * Side(x[0], z[0], x[2], z[2], x[1], z[1]) >= 0; a = 0; b = first ? 1 : 3; c = 2; }
            else { bool first = Side(x[1], z[1], x[3], z[3], px, pz) * Side(x[1], z[1], x[3], z[3], x[0], z[0]) >= 0; a = 1; b = first ? 0 : 2; c = 3; }
            double det = (x[b] - x[a]) * (z[c] - z[a]) - (x[c] - x[a]) * (z[b] - z[a]);
            double l1 = ((px - x[a]) * (z[c] - z[a]) - (x[c] - x[a]) * (pz - z[a])) / det, l2 = ((x[b] - x[a]) * (pz - z[a]) - (px - x[a]) * (z[b] - z[a])) / det;
            return t[a] + l1 * (t[b] - t[a]) + l2 * (t[c] - t[a]);
        }
        static double Side(double ax, double az, double bx, double bz, double px, double pz) => (bx - ax) * (pz - az) - (bz - az) * (px - ax);

        // ------------------------------------------------------------------ e8: float emit into a floating-origin frame
        static List<Row> E8(string name, string s, (SectorId A, SectorId B) inside, SectorId seam, ulong seed)
        {
            var rows = new List<Row>();
            var cases = new List<(string, SectorId, SectorId)> { ("inside one region", inside.A, inside.B) };
            for (int d = 0; d < 4; d++) if (!seam.Neighbour(d).Region.Equals(seam.Region)) { cases.Add(("across a region border", seam, seam.Neighbour(d))); break; }
            foreach (var (label, ia, ib) in cases)
            {
                AdaptedSector a = Sector(ia, seed), b = Sector(ib, seed); QuadSector qa = new QuadSector(ia), qb = new QuadSector(ib);
                var sh = WorldGenChecks.Shared(a, b);
                Vec3 mid = (a.World[sh[sh.Count / 2].A]).Normalized();
                var parts = new List<string>();
                foreach (double dist in new[] { 0.0, 600.0, 10000.0 })
                {
                    // origin: dist metres along the surface from the seam midpoint, towards sector A's east; axes = the origin's tangent frame on A's face
                    Vec3 dir = mid; if (dist > 0) { Vec3 ax = Vec3.Cross(mid, qa.East).Normalized(); dir = Rot(mid, ax, dist / R); }
                    CubeSphere.TangentAxes(ia.Face, dir, out Vec3 oe, out Vec3 on); Vec3 ou = dir, org = dir * R;
                    var ea = Emit(qa, a, sh.Select(p => p.A), org, oe, ou, on); var eb = Emit(qb, b, sh.Select(p => p.B), org, oe, ou, on);
                    double gap = 0; int same = 0;
                    for (int k = 0; k < sh.Count; k++)
                    {
                        double gx = ea[k * 3] - (double)eb[k * 3], gy = ea[k * 3 + 1] - (double)eb[k * 3 + 1], gz = ea[k * 3 + 2] - (double)eb[k * 3 + 2];
                        gap = Math.Max(gap, Math.Sqrt(gx * gx + gy * gy + gz * gz));
                        if (ea[k * 3] == eb[k * 3] && ea[k * 3 + 1] == eb[k * 3 + 1] && ea[k * 3 + 2] == eb[k * 3 + 2]) same++;
                    }
                    parts.Add($"{dist:F0} m: {gap * 1e6:F1} um / {same} of {sh.Count} bit-identical");
                }
                rows.Add(Mk("e8", name, s, $"float emit {label} ({ia} / {ib}): own float32 local mesh x float32 object matrix into a floating-origin frame at 0 / 600 m / 10 km from the seam: max gap of the shared vertices; bit-identical count", string.Join("; ", parts), "report", true, true));
            }
            return rows;
        }

        static Vec3 Rot(Vec3 v, Vec3 k, double ang) => v * Math.Cos(ang) + Vec3.Cross(k, v) * Math.Sin(ang) + k * (Vec3.Dot(k, v) * (1 - Math.Cos(ang)));

        // M v + t in float32, as a vertex shader does: M = sector axes in the origin frame, t = sector centre - origin in the origin frame (both rounded to float)
        static float[] Emit(QuadSector q, AdaptedSector s, IEnumerable<int> idx, Vec3 org, Vec3 oe, Vec3 ou, Vec3 on)
        {
            Vec3[] o = { oe, ou, on }, ax = { q.East, q.Up, q.North }; var m = new float[9]; var t = new float[3];
            for (int r = 0; r < 3; r++) { t[r] = (float)Vec3.Dot(q.Centre - org, o[r]); for (int c = 0; c < 3; c++) m[r * 3 + c] = (float)Vec3.Dot(ax[c], o[r]); }
            var l = new List<float>();
            foreach (int k in idx)
                for (int r = 0; r < 3; r++)
                {
                    float p0 = m[r * 3] * s.Lx[k], p1 = m[r * 3 + 1] * s.Ly[k], p2 = m[r * 3 + 2] * s.Lz[k];
                    float sum = p0 + p1; sum = sum + p2; l.Add(sum + t[r]);
                }
            return l.ToArray();
        }

        // ------------------------------------------------------------------ e10: sector build cost (one line per site, seed and kind)
        /// <summary>RG-167 per-point build, kept as the "before" reference of the RG-170 sweep: one TerrainModel.Height point query per tapered vertex. Output = SectorBuild.Build.</summary>
        static void BuildPointQuery(RegionWorld w, QuadSector sec, AdaptedSector o)
        {
            int face = sec.Id.Face, i0 = sec.Id.Col * QuadSector.Sub, j0 = sec.Id.Row * QuadSector.Sub;
            double r = CubeSphere.Radius; const int V = AdaptedSector.Verts;
            var u = new double[V]; var v = new double[V];
            for (int k = 0; k < V; k++) { u[k] = Lattice.Coord(i0 + k); v[k] = Lattice.Coord(j0 + k); }
            var model = w.Model; var sampler = new PlanetNoise.HeightSampler(w.WorldSeed);
            for (int j = 0, n = 0; j < V; j++)
                for (int i = 0; i < V; i++, n++)
                {
                    int I = i0 + i, J = j0 + j;
                    Vec3 d = Lattice.OnEdge(I, J) ? Lattice.Direction(face, I, J) : Lattice.Compose(face, u[i], v[j]);
                    double pb = sampler.Sample(d * r); double x, z; w.ToChart(d, out x, out z);
                    bool rim = w.OnBorder(I, J); double dist = rim ? 0 : w.BorderDist(x, z), t = rim ? 0 : RegionWorld.Taper(dist);
                    double c = t == 0 ? 0 : -w.Base(x, z) + model.Height(x, z); double h = t == 0 ? pb : pb + t * c;
                    Vec3 p = d * (r + h), rel = p - sec.Centre;
                    o.X[n] = x; o.Z[n] = z; o.PlanetBase[n] = pb; o.Contribution[n] = c; o.Taper[n] = t; o.EdgeDistM[n] = dist; o.World[n] = p;
                    o.Lx[n] = (float)Vec3.Dot(rel, sec.East); o.Ly[n] = (float)Vec3.Dot(rel, sec.Up); o.Lz[n] = (float)Vec3.Dot(rel, sec.North);
                }
        }

        /// <summary>Per site and seed: region world (untimed, parallel), global warm-up >= 1 s, then (RG-170) a sweep of every sector of the region (one pass each of the
        /// per-point build and the batch build, single thread), then 5 warm + 51 timed SectorBuild.Build of the first road-crossing sector ("first") and of the slowest
        /// sector of the sweep ("worst": the 8 slowest of the sweep are re-timed 5 + 11 times, the highest median wins). Single thread. sweepLines = one line per site and seed.</summary>
        public static List<string> CostRun(ulong[] seeds) { List<string> sweep; return CostRun(seeds, out sweep); }

        /// <summary>RG-169 rework: sweepDir != null and process n == 1 runs the e10 sweep and writes the 8 slowest sectors per site to e_top.csv; n > 1 reads e_top.csv and only re-times them (no e_sweep{n}.csv).</summary>
        public static List<string> CostRun(ulong[] seeds, out List<string> sweepLines, string topDir = null, int n = 1)
        {
            var lines = new List<string> { "site,seed,median_ms,p95_ms,sector,triangles_ms,kind" };
            sweepLines = new List<string> { "site,seed,sectors,before_median_ms,before_p95_ms,before_p99_ms,before_max_ms,after_median_ms,after_p95_ms,after_p99_ms,after_max_ms,slowest_sector,slowest_ms,mismatching_sectors" };
            var o = new AdaptedSector(); var o2 = new AdaptedSector(); var idx = new int[64 * 64 * 6]; var sw = new Stopwatch(); double tick = 1000.0 / Stopwatch.Frequency;
            var jobs = new List<(string, ulong, RegionWorld, QuadSector, string)>();
            Prebuild(Sites().SelectMany(x => seeds.Select(sd => (x.Region, sd))));
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            foreach (var (name, region, _) in Sites())
                foreach (ulong seed in seeds)
                {
                    var w = World(region, seed); var rp = RoadPairs(w);
                    var id = rp.Count > 0 ? rp[0].A : new SectorId(region.Face, region.Row * P + P / 2, region.Col * P + P / 2);
                    jobs.Add((name, seed, w, new QuadSector(id), "first"));
                }
            var warm = Stopwatch.StartNew(); int wn = 0;
            while (wn < 60 || warm.ElapsedMilliseconds < 1000) foreach (var j in jobs) { SectorBuild.Build(j.Item3, j.Item4, o); SectorBuild.Triangles(o, idx); wn++; }
            var worst = new List<(string, ulong, RegionWorld, QuadSector, string)>();
            string topFile = topDir == null ? null : Path.Combine(topDir, "e_top.csv"); var topLines = new List<string>();
            foreach (var (name, seed, w, q, _) in jobs.ToList())
            {
                var region = w.Id; var ids = new List<SectorId>();
                for (int r = 0; r < P; r++) for (int c = 0; c < P; c++) ids.Add(new SectorId(region.Face, region.Row * P + r, region.Col * P + c));
                if (topFile != null && n > 1)
                {
                    var cands = File.ReadAllLines(topFile).Select(l => l.Split(',')).Where(f => f[0] == name && f[1] == seed.ToString()).Select(f => new SectorId(int.Parse(f[2]), int.Parse(f[3]), int.Parse(f[4]))).ToList();
                    int bi = 0; double bm = -1;
                    foreach (var cid in cands)
                    {
                        var qs = new QuadSector(cid); var t = new List<double>();
                        for (int rep = 0; rep < 16; rep++) { sw.Restart(); SectorBuild.Build(w, qs, o); long a2 = sw.ElapsedTicks; if (rep >= 5) t.Add(a2 * tick); }
                        double m = Q(t, 0.5); if (m > bm) { bm = m; bi = cands.IndexOf(cid); }
                    }
                    worst.Add((name, seed, w, new QuadSector(cands[bi]), "worst"));
                    Console.WriteLine($"e10 retime {name} seed {seed}: slowest {cands[bi]} {bm:F4} ms (candidates from process 1)");
                    continue;
                }
                var before = new List<double>(); var after = new List<double>(); int mism = 0;
                for (int k = 0; k < ids.Count; k++)
                {
                    var qs = new QuadSector(ids[k]);
                    sw.Restart(); BuildPointQuery(w, qs, o2); before.Add(sw.ElapsedTicks * tick);
                    sw.Restart(); SectorBuild.Build(w, qs, o); after.Add(sw.ElapsedTicks * tick);
                    for (int v = 0; v < AdaptedSector.Verts * AdaptedSector.Verts; v++)
                        if (BitConverter.DoubleToInt64Bits(o.Contribution[v]) != BitConverter.DoubleToInt64Bits(o2.Contribution[v]) || BitConverter.DoubleToInt64Bits(o.World[v].Y) != BitConverter.DoubleToInt64Bits(o2.World[v].Y)) { mism++; break; }
                }
                var top = Enumerable.Range(0, ids.Count).OrderByDescending(k => after[k]).Take(8).ToList();
                int best = top[0]; double bestMed = -1;
                foreach (int k in top)
                {
                    var qs = new QuadSector(ids[k]); var t = new List<double>();
                    for (int rep = 0; rep < 16; rep++) { sw.Restart(); SectorBuild.Build(w, qs, o); long a2 = sw.ElapsedTicks; if (rep >= 5) t.Add(a2 * tick); }
                    double m = Q(t, 0.5); if (m > bestMed) { bestMed = m; best = k; }
                }
                sweepLines.Add($"{name},{seed},{ids.Count},{Q(before, 0.5):F5},{Q(before, 0.95):F5},{Q(before, 0.99):F5},{before.Max():F5},{Q(after, 0.5):F5},{Q(after, 0.95):F5},{Q(after, 0.99):F5},{after.Max():F5},{ids[best]},{bestMed:F5},{mism}");
                Console.WriteLine($"e10 sweep {name} seed {seed}: before median {Q(before, 0.5):F4} P95 {Q(before, 0.95):F4} max {before.Max():F4} / after median {Q(after, 0.5):F4} P95 {Q(after, 0.95):F4} P99 {Q(after, 0.99):F4} max {after.Max():F4} ms; slowest {ids[best]} {bestMed:F4} ms; mismatching {mism}");
                worst.Add((name, seed, w, new QuadSector(ids[best]), "worst"));
                foreach (int k in top) topLines.Add($"{name},{seed},{ids[k].Face},{ids[k].Row},{ids[k].Col}");
            }
            if (topFile != null && n == 1) File.WriteAllLines(topFile, topLines);
            jobs.AddRange(worst);
            foreach (var (name, seed, w, q, kind) in jobs)
            {
                var tot = new List<double>(); var tri = new List<double>();
                for (int rep = 0; rep < 56; rep++)
                {
                    sw.Restart(); SectorBuild.Build(w, q, o); long a = sw.ElapsedTicks; SectorBuild.Triangles(o, idx); long b = sw.ElapsedTicks;
                    if (rep >= 5) { tot.Add(a * tick); tri.Add((b - a) * tick); }
                }
                lines.Add($"{name},{seed},{Q(tot, 0.5):F5},{Q(tot, 0.95):F5},{q.Id},{Q(tri, 0.5):F5},{kind}");
                Console.WriteLine($"e10 {kind} {name} seed {seed} {q.Id}: median {Q(tot, 0.5):F4} ms, P95 {Q(tot, 0.95):F4} ms");
            }
            return lines;
        }

        /// <summary>RG-170 split probe (mode "split"): per worst sector, median ms of 31 runs of: the whole build, the batch query (pruned / set reuse only), the per-point Height, Natural alone and Base alone over the sector's tapered chart points.</summary>
        public static void SplitProbe(string[] sites)
        {
            var o = new AdaptedSector(); var sw = new Stopwatch(); double tick = 1000.0 / Stopwatch.Frequency;
            double T(Action a) { var l = new List<double>(); for (int i = 0; i < 36; i++) { sw.Restart(); a(); if (i >= 5) l.Add(sw.ElapsedTicks * tick); } return Q(l, 0.5); }
            foreach (var spec in sites)
            {
                var part = spec.Split(':'); var site = Sites().First(x => x.Name == part[0]); var w = World(site.Region, Checks.Seeds[0]);
                var sid = part[1].Split('.'); var id = new SectorId(0, int.Parse(sid[1].Substring(1)), int.Parse(sid[2].Substring(1)));
                var q = new QuadSector(id); SectorBuild.Build(w, q, o);
                var xs = new List<double>(); var zs = new List<double>();
                for (int k = 0; k < AdaptedSector.Verts * AdaptedSector.Verts; k++) if (o.Taper[k] != 0) { xs.Add(o.X[k]); zs.Add(o.Z[k]); }
                var ax = xs.ToArray(); var az = zs.ToArray(); var oh = new double[ax.Length]; var m = w.Model; double sink = 0;
                double full = T(() => SectorBuild.Build(w, q, o));
                double bp = T(() => m.HeightBatch(ax, az, ax.Length, oh, true)), bn = T(() => m.HeightBatch(ax, az, ax.Length, oh, false));
                double pt = T(() => { for (int i = 0; i < ax.Length; i++) sink += m.Height(ax[i], az[i]); });
                double nat = T(() => { for (int i = 0; i < ax.Length; i++) sink += m.Natural(ax[i], az[i]); });
                double bas = T(() => { for (int i = 0; i < ax.Length; i++) sink += w.Base(ax[i], az[i]); });
                Console.WriteLine($"split {spec} ({ax.Length} tapered points, sink {sink > 0}): full build {full:F3}; batch pruned {bp:F3}; batch set-reuse only {bn:F3}; point Height {pt:F3}; Natural alone {nat:F3}; Base alone {bas:F3} ms");
            }
        }

        static double Q(List<double> v, double q) { var s = v.OrderBy(x => x).ToList(); return s[Math.Min(s.Count - 1, (int)Math.Ceiling(q * s.Count) - 1)]; }
    }
}
