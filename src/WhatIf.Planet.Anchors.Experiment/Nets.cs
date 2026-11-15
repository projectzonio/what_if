using System;
using System.Collections.Generic;
using System.Linq;
using NightRacer.WorldGen;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;

namespace WhatIf.Planet.Anchors.Experiment
{
    /// <summary>Per-class rule facts of one variant (row n4).</summary>
    public sealed class ClassFacts
    {
        public double Km, MaxGrade, MinRadius = double.PositiveInfinity, WaterM; public long Beyond; public int Edges;
    }

    /// <summary>A road network of one variant over the area in global terms: nodes (unit directions), edges (length, class), settlements (attach node or -1), plus the n1 / n4 facts.</summary>
    public sealed class Net
    {
        public readonly List<Vec3> Nodes = new List<Vec3>();
        public readonly List<(int A, int B, double Len, string Cls)> Edges = new List<(int, int, double, string)>();
        public readonly List<(Vec3 Dir, int Node, bool City)> Settlements = new List<(Vec3, int, bool)>();
        public readonly SortedDictionary<string, int> BorderEnds = new SortedDictionary<string, int>();   // n1 per class
        public readonly SortedDictionary<string, ClassFacts> Classes = new SortedDictionary<string, ClassFacts>();
        public int SettlementsOnWater, Unroutable, Straight;   // Straight (B): routed corridors that stayed one chord (no fillet)
        public List<string> Notes = new List<string>();
        public List<(List<Vec3> Line, string Cls)> Draw = new List<(List<Vec3>, string)>();   // for the top view

        public ClassFacts Of(string c) { if (!Classes.TryGetValue(c, out var f)) Classes[c] = f = new ClassFacts(); return f; }
        public void End(string c) { BorderEnds.TryGetValue(c, out int n); BorderEnds[c] = n + 1; }

        int[] parent;
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        public int[] Components()
        {
            parent = Enumerable.Range(0, Nodes.Count).ToArray();
            foreach (var e in Edges) { int a = Find(e.A), b = Find(e.B); if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b); }
            return Enumerable.Range(0, Nodes.Count).Select(Find).ToArray();
        }

        /// <summary>n2: settlements in the largest component (a settlement with no attach node is its own component).</summary>
        public (int InLargest, int Total) Largest()
        {
            var comp = Components(); var count = new Dictionary<int, int>();
            foreach (var s in Settlements) if (s.Node >= 0) { count.TryGetValue(comp[s.Node], out int n); count[comp[s.Node]] = n + 1; }
            return (count.Count == 0 ? (Settlements.Count > 0 ? 1 : 0) : count.Values.Max(), Settlements.Count);
        }

        /// <summary>Shortest path length (m) from node a to every node.</summary>
        public double[] Dijkstra(int a)
        {
            if (adj == null) { adj = new List<(int, double)>[Nodes.Count]; for (int i = 0; i < adj.Length; i++) adj[i] = new List<(int, double)>(); foreach (var e in Edges) { adj[e.A].Add((e.B, e.Len)); adj[e.B].Add((e.A, e.Len)); } }
            var d = Enumerable.Repeat(double.PositiveInfinity, Nodes.Count).ToArray(); d[a] = 0;
            var pq = new SortedSet<(double, int)> { (0, a) };
            while (pq.Count > 0)
            {
                var (dist, u) = pq.Min; pq.Remove(pq.Min);
                if (dist > d[u]) continue;
                foreach (var (v, l) in adj[u]) if (dist + l < d[v]) { if (!double.IsInfinity(d[v])) pq.Remove((d[v], v)); d[v] = dist + l; pq.Add((d[v], v)); }
            }
            return d;
        }
        List<(int, double)>[] adj;
    }

    public static class Nets
    {
        const double R = CubeSphere.Radius;
        static bool Water(SurfaceKind k) => k == SurfaceKind.Ocean || k == SurfaceKind.Sea || k == SurfaceKind.Lake;

        /// <summary>
        /// Variant A as the region pipeline delivers it: every region world cut to its polygon (the taper removes what lies outside), each inside run of an edge
        /// one net edge; run ends at the border are new nodes; nodes of different regions are joined only where they coincide within 1 m. n1 = run ends at the
        /// border (cuts) + dead ends (degree 1) within 50 m of the border outside every settlement radius, by class.
        /// </summary>
        public static Net A(IList<RegionWorld> worlds)
        {
            var net = new Net(); var grid = new Dictionary<(long, long, long), List<int>>();
            int AddNode(Vec3 d)
            {
                var p = d * R; var key = ((long)Math.Floor(p.X), (long)Math.Floor(p.Y), (long)Math.Floor(p.Z));
                for (long dx = -1; dx <= 1; dx++) for (long dy = -1; dy <= 1; dy++) for (long dz = -1; dz <= 1; dz++)
                            if (grid.TryGetValue((key.Item1 + dx, key.Item2 + dy, key.Item3 + dz), out var l)) foreach (int n in l) if ((net.Nodes[n] * R - p).Length <= 1.0) return n;
                net.Nodes.Add(d); if (!grid.TryGetValue(key, out var lst)) grid[key] = lst = new List<int>(); lst.Add(net.Nodes.Count - 1);
                return net.Nodes.Count - 1;
            }
            foreach (var w in worlds)
            {
                if (w.Gen == null) continue;
                var g = w.Gen.Graph; var deg = g.Degrees(); var nodeOf = new Dictionary<int, int>();
                int GNode(int id) { if (!nodeOf.TryGetValue(id, out int n)) nodeOf[id] = n = AddNode(w.ToDir(g.Nodes[id].P.X, g.Nodes[id].P.Z)); return n; }
                bool InSettlement(double x, double z) => w.Gen.Settlements.Any(s => Math.Sqrt((s.C.X - x) * (s.C.X - x) + (s.C.Z - z) * (s.C.Z - z)) <= s.Radius);
                foreach (var e in g.Edges)
                {
                    var f = net.Of(e.Class); f.Edges++;
                    int m = e.Pts.Length; var inside = new bool[m];
                    for (int i = 0; i < m; i++) inside[i] = w.BorderDist(e.Pts[i].X, e.Pts[i].Z) >= 0;
                    // runs
                    int i0 = -1; double len = 0; var line = new List<Vec3>();
                    for (int i = 0; i <= m; i++)
                    {
                        bool inn = i < m && inside[i];
                        if (inn)
                        {
                            if (i0 < 0) { i0 = i; len = 0; line = new List<Vec3>(); if (i > 0) net.End(e.Class); }   // run starts at a border cut
                            else len += Math.Sqrt((e.Pts[i].X - e.Pts[i - 1].X) * (e.Pts[i].X - e.Pts[i - 1].X) + (e.Pts[i].Z - e.Pts[i - 1].Z) * (e.Pts[i].Z - e.Pts[i - 1].Z));
                            line.Add(w.ToDir(e.Pts[i].X, e.Pts[i].Z));
                            continue;
                        }
                        if (i0 < 0) continue;
                        int last = i - 1;
                        if (i < m) net.End(e.Class);   // run ends at a border cut
                        int na = i0 == 0 ? GNode(e.A) : AddNode(line[0]), nb = last == m - 1 ? GNode(e.B) : AddNode(line[line.Count - 1]);
                        net.Edges.Add((na, nb, len, e.Class)); net.Draw.Add((line, e.Class));
                        i0 = -1;
                    }
                    // n4 facts on the inside stations
                    var s = new double[m]; for (int i = 1; i < m; i++) s[i] = s[i - 1] + Math.Sqrt((e.Pts[i].X - e.Pts[i - 1].X) * (e.Pts[i].X - e.Pts[i - 1].X) + (e.Pts[i].Z - e.Pts[i - 1].Z) * (e.Pts[i].Z - e.Pts[i - 1].Z));
                    bool anyIn = inside.Any(b => b);
                    if (!anyIn) continue;
                    f.Km += inside.Count(b => b) * e.StepM / 1000.0;
                    for (int i = 0; i < m; i++)
                    {
                        if (!inside[i]) continue;
                        if (i > 0 && inside[i - 1] && s[i] - s[i - 1] > 1e-6) f.MaxGrade = Math.Max(f.MaxGrade, Math.Abs(e.H[i] - e.H[i - 1]) / (s[i] - s[i - 1]));
                        if (e.Curv != null && Math.Abs(e.Curv[i]) > 1e-12) f.MinRadius = Math.Min(f.MinRadius, 1.0 / Math.Abs(e.Curv[i]));
                        if (w.IsWater(e.Pts[i].X, e.Pts[i].Z)) f.WaterM += e.StepM;
                    }
                    f.Beyond += Generator.VerticalCurveViolations(s, e.H, e.Class, w.Spec.VCurveScale);
                }
                // dead ends near the border
                foreach (var n in g.Nodes)
                {
                    if (deg[n.Id] != 1) continue;
                    double bd = w.BorderDist(n.P.X, n.P.Z);
                    if (bd < 0 || bd >= 50 || InSettlement(n.P.X, n.P.Z)) continue;
                    var e = g.Edges.First(x => x.A == n.Id || x.B == n.Id); net.End(e.Class);
                }
                foreach (var st in w.Gen.Settlements)
                {
                    if (w.BorderDist(st.C.X, st.C.Z) < 0) continue;
                    if (w.IsWater(st.C.X, st.C.Z)) net.SettlementsOnWater++;
                    int best = -1; double bd = double.MaxValue;
                    foreach (var kv in nodeOf) { var p = g.Nodes[kv.Key].P; double d = Math.Sqrt((p.X - st.C.X) * (p.X - st.C.X) + (p.Z - st.C.Z) * (p.Z - st.C.Z)); if (d <= st.Radius && d < bd) { bd = d; best = kv.Value; } }
                    net.Settlements.Add((w.ToDir(st.C.X, st.C.Z), best, st.IsCity));
                }
            }
            return net;
        }

        /// <summary>Variant B: settlements = nodes, routed corridors = edges. n1 counts corridor ends that are not settlements within 50 m of a region border (an end is always a settlement by construction; unroutable links give no road).</summary>
        public static Net B(AnchorSet a, PlanetSurface surf)
        {
            var net = new Net(); var idx = new Dictionary<ulong, int>();
            foreach (var s in a.Settlements)
            {
                idx[s.Id] = net.Nodes.Count; net.Nodes.Add(s.Dir); net.Settlements.Add((s.Dir, idx[s.Id], s.Class == SettlementClass.City));
                if (Water(surf.Kind(s.Dir))) net.SettlementsOnWater++;
            }
            foreach (var c in a.Corridors)
            {
                string cls = c.Link.RoadClass; var f = net.Of(cls); f.Edges++;
                if (!c.Routed) { net.Unroutable++; net.Notes.Add($"unroutable {cls} {c.Link.A} - {c.Link.B} ({c.Link.GcM / 1000:F1} km): {c.Why}"); continue; }
                net.Edges.Add((idx[c.Link.A.Id], idx[c.Link.B.Id], c.LengthM, cls));
                var line = new List<Vec3>(); for (int i = 0; i < c.X.Length; i++) line.Add(c.Chart.ToDir(c.X[i], c.Z[i]));
                net.Draw.Add((line, cls));
                f.Km += c.LengthM / 1000; f.MinRadius = Math.Min(f.MinRadius, c.MinRadiusM); if (double.IsInfinity(c.MinRadiusM)) net.Straight++;
                f.WaterM += c.OnWater.Count(b => b) * c.Ds;
                foreach (var sg in a.Segments[c.Link.Key]) { f.MaxGrade = Math.Max(f.MaxGrade, sg.MaxGrade); f.Beyond += sg.BeyondCurve; }
            }
            return net;
        }

        /// <summary>n3: up to 200 seeded settlement pairs 5-40 km apart (great circle): reachable share, route / great-circle median and P95.</summary>
        public static (int Pairs, int Reached, double Med, double P95) Pairs(Net n, ulong seed)
        {
            var st = seed; var ratios = new List<double>(); int pairs = 0, reached = 0; var cache = new Dictionary<int, double[]>();
            if (n.Settlements.Count < 2) return (0, 0, double.NaN, double.NaN);
            for (int t = 0; t < 200000 && pairs < 200; t++)
            {
                int i = (int)(SplitMix64.Next(ref st) % (ulong)n.Settlements.Count), j = (int)(SplitMix64.Next(ref st) % (ulong)n.Settlements.Count);
                if (i == j) continue;
                double gc = SettlementField.Gc(n.Settlements[i].Dir, n.Settlements[j].Dir);
                if (gc < 5000 || gc > 40000) continue;
                pairs++;
                int a = n.Settlements[i].Node, b = n.Settlements[j].Node;
                if (a < 0 || b < 0) continue;
                if (!cache.TryGetValue(a, out var d)) cache[a] = d = n.Dijkstra(a);
                if (double.IsInfinity(d[b])) continue;
                reached++; ratios.Add(d[b] / gc);
            }
            ratios.Sort();
            return (pairs, reached, ratios.Count > 0 ? Stats.Q(ratios, 0.5) : double.NaN, ratios.Count > 0 ? Stats.Q(ratios, 0.95) : double.NaN);
        }
    }

    public static class Stats
    {
        public static double Q(List<double> v, double q) { if (v.Count == 0) return double.NaN; var s = v.OrderBy(x => x).ToList(); return s[Math.Max(0, Math.Min(s.Count - 1, (int)Math.Ceiling(q * s.Count) - 1))]; }
    }
}
