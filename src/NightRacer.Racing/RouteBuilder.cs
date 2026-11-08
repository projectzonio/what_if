using System;
using System.Collections.Generic;
using System.Globalization;
using NightRacer.WorldGen;

namespace NightRacer.Racing
{
    public sealed class BuildOptions
    {
        public double MinM = 2000, MaxM = 6000;     // circuit length window
        public double GateSpacingM = 200;           // target distance between checkpoints (the real spacing is length / round(length / target), 150..250 m)
        public double GateMarginM = 4;              // gate width = road width + margin
        public double DefaultWidthM = 10;           // mod routes carry no width
        public int Laps = 1;
        public bool AllowRamps = false;             // class "link" edges
        public bool AllowBoundary = false;          // boundary nodes as through-nodes
        public SpeedProfile Profile = new SpeedProfile();
        public string SourceNote = "";
    }

    public sealed class RouteBuildException : Exception { public RouteBuildException(string m) : base(m) { } }

    public static class RouteBuilder
    {
        // ---------------- node selectors ----------------

        /// <summary>"12" or "node:12" = node id; "portal:k", "junction:k", "end:k", "interchange:k" = the k-th node of that kind in id order (boundary nodes for "boundary:k").</summary>
        public static int ResolveNode(RoadGraph g, string sel)
        {
            if (string.IsNullOrEmpty(sel)) throw new RouteBuildException("empty node selector");
            string kind = "node", num = sel;
            int c = sel.IndexOf(':');
            if (c >= 0) { kind = sel.Substring(0, c); num = sel.Substring(c + 1); }
            int k;
            if (!int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out k) || k < 0) throw new RouteBuildException("bad node selector '" + sel + "'");
            if (kind == "node")
            {
                if (k >= g.Nodes.Count) throw new RouteBuildException("node " + k + " does not exist (graph has " + g.Nodes.Count + " nodes)");
                return k;
            }
            int seen = 0;
            foreach (var n in g.Nodes)
            {
                bool m = kind == "boundary" ? n.Boundary : string.Equals(n.Kind, kind, StringComparison.Ordinal);
                if (m && seen++ == k) return n.Id;
            }
            if (kind != "boundary" && Array.IndexOf(new[] { NodeKind.End, NodeKind.Joint, NodeKind.Junction, NodeKind.Interchange, NodeKind.Portal }, kind) < 0) throw new RouteBuildException("unknown node kind '" + kind + "'");
            throw new RouteBuildException("graph has only " + seen + " node(s) of kind '" + kind + "'");
        }

        // ---------------- graph search ----------------

        struct Arc { public int Edge, To; public bool Fwd; public double Len; }

        static List<Arc>[] Adjacency(RoadGraph g, BuildOptions o)
        {
            var adj = new List<Arc>[g.Nodes.Count];
            for (int i = 0; i < adj.Length; i++) adj[i] = new List<Arc>();
            foreach (var e in g.Edges)
            {
                if (!o.AllowRamps && e.Class == RoadClass.Link) continue;
                if (e.A == e.B) continue;
                adj[e.A].Add(new Arc { Edge = e.Id, To = e.B, Fwd = true, Len = e.LengthM });
                if (!e.Oneway) adj[e.B].Add(new Arc { Edge = e.Id, To = e.A, Fwd = false, Len = e.LengthM });
            }
            return adj;
        }

        /// <summary>Shortest path (Dijkstra, ties by node id) from a to b; banned edges are skipped; boundary nodes are only usable as end points unless allowed.</summary>
        static List<Arc> Shortest(RoadGraph g, List<Arc>[] adj, int a, int b, HashSet<int> banned, BuildOptions o)
        {
            int n = g.Nodes.Count;
            var dist = new double[n]; var prev = new Arc[n]; var prevNode = new int[n];
            for (int i = 0; i < n; i++) { dist[i] = double.MaxValue; prevNode[i] = -1; }
            dist[a] = 0;
            var q = new SortedSet<Tuple<double, int>>(Comparer<Tuple<double, int>>.Create((x, y) => { int c = x.Item1.CompareTo(y.Item1); return c != 0 ? c : x.Item2.CompareTo(y.Item2); }));
            q.Add(Tuple.Create(0.0, a));
            while (q.Count > 0)
            {
                var top = q.Min; q.Remove(top);
                int u = top.Item2;
                if (u == b) break;
                if (top.Item1 > dist[u]) continue;
                if (u != a && g.Nodes[u].Boundary && !o.AllowBoundary) continue;
                foreach (var arc in adj[u])
                {
                    if (banned != null && banned.Contains(arc.Edge)) continue;
                    double d = dist[u] + arc.Len;
                    if (d < dist[arc.To] - 1e-9) { dist[arc.To] = d; prev[arc.To] = arc; prevNode[arc.To] = u; q.Add(Tuple.Create(d, arc.To)); }
                }
            }
            if (dist[b] == double.MaxValue) return null;
            var path = new List<Arc>();
            for (int v = b; v != a; v = prevNode[v]) path.Add(prev[v]);
            path.Reverse();
            return path;
        }

        // ---------------- public builders ----------------

        public static RaceRoute BuildSprint(RoadGraph g, int from, int to, BuildOptions o)
        {
            if (from == to) throw new RouteBuildException("sprint start and end are the same node");
            var path = Shortest(g, Adjacency(g, o), from, to, null, o);
            if (path == null) throw new RouteBuildException("no path from node " + from + " to node " + to + " (oneway, ramps or boundary nodes may block it)");
            return FromPath(g, from, path, RouteType.Sprint, o);
        }

        /// <summary>Circuit through a start edge: edge A-&gt;B plus the shortest return B-&gt;A without that edge. When the length is outside [MinM, MaxM] each edge of the return path is banned in turn and the search repeats (see below), then the next start edge is tried.
        /// from &lt; 0: every node in id order is tried. Deterministic; throws when nothing fits.</summary>
        public static RaceRoute BuildCircuit(RoadGraph g, int from, BuildOptions o)
        {
            var adj = Adjacency(g, o);
            int lo = from >= 0 ? from : 0, hi = from >= 0 ? from : g.Nodes.Count - 1;
            for (int a = lo; a <= hi; a++)
            {
                if (g.Nodes[a].Boundary && !o.AllowBoundary) continue;
                var starts = new List<Arc>(adj[a]);
                starts.Sort((x, y) => { int c = y.Len.CompareTo(x.Len); return c != 0 ? c : x.Edge.CompareTo(y.Edge); });   // longest first
                foreach (var s in starts)
                {
                    if (g.Nodes[s.To].Boundary && !o.AllowBoundary) continue;
                    // Yen-lite: when the shortest return is too short, ban each of its edges in turn (breadth first, at most 12 searches per start edge)
                    var queue = new Queue<HashSet<int>>();
                    queue.Enqueue(new HashSet<int> { s.Edge });
                    for (int tries = 0; queue.Count > 0 && tries < 12; tries++)
                    {
                        var banned = queue.Dequeue();
                        var back = Shortest(g, adj, s.To, a, banned, o);
                        if (back == null) continue;
                        double total = s.Len; foreach (var x in back) total += x.Len;
                        if (total >= o.MinM && total <= o.MaxM)
                        {
                            var path = new List<Arc> { s }; path.AddRange(back);
                            return FromPath(g, a, path, RouteType.Circuit, o);
                        }
                        if (total > o.MaxM) continue;   // banning edges only makes the return longer
                        foreach (var x in back) { var next = new HashSet<int>(banned) { x.Edge }; queue.Enqueue(next); }
                    }
                }
            }
            throw new RouteBuildException("no simple cycle of " + o.MinM + ".." + o.MaxM + " m found" + (from >= 0 ? " through node " + from : ""));
        }

        static RaceRoute FromPath(RoadGraph g, int start, List<Arc> path, string type, BuildOptions o)
        {
            var r = new RaceRoute { Type = type, Laps = Math.Max(1, o.Laps), SourceKind = "worldgen", SourceNote = o.SourceNote, Profile = o.Profile };
            var pts = new List<RoutePoint>(); var limits = new List<double>();
            double s = 0; int cur = start;
            for (int k = 0; k < path.Count; k++)
            {
                var arc = path[k]; var e = g.Edges[arc.Edge];
                int n = e.Pts.Length;
                var seg = new RouteSegment { Edge = e.Id, From = cur, To = arc.To, Forward = arc.Fwd, Oneway = e.Oneway, S0 = s, Class = e.Class };
                double cap = Math.Min(o.Profile.VMax, e.MaxSpeedKmh / 3.6 * o.Profile.LimitFactor);
                for (int j = 0; j < n; j++)
                {
                    int i = arc.Fwd ? j : n - 1 - j;
                    if (k > 0 && j == 0) continue;   // shared node
                    if (pts.Count > 0) { var pp = pts[pts.Count - 1]; double dx = e.Pts[i].X - pp.X, dz = e.Pts[i].Z - pp.Z; s += Math.Sqrt(dx * dx + dz * dz); }
                    pts.Add(new RoutePoint { X = e.Pts[i].X, Z = e.Pts[i].Z, Y = e.H[i], S = s, Curv = arc.Fwd ? e.Curv[i] : -e.Curv[i], Width = e.WidthM, Seg = k });
                    limits.Add(cap);
                }
                seg.S1 = s;
                r.Segments.Add(seg);
                cur = arc.To;
            }
            r.Points = pts.ToArray();
            JunctionTurns(r);
            Finish(r, limits.ToArray(), o);
            // sectors split at the junction closest to each third (graph knowledge), then the route is final
            r.Sectors = Sectors(r, g, o);
            return r;
        }

        /// <summary>The analytic Curv of an edge says nothing about the turn between two edges at a node. At every segment join (and the lap join of a circuit) the heading change
        /// is added as a bend: |curv| = (turn / 90 deg) / TurnRadiusM, capped at 1.5 / TurnRadiusM, ignored below 5 deg.</summary>
        static void JunctionTurns(RaceRoute r)
        {
            var p = r.Points; int n = p.Length; double rt = Math.Max(2, r.Profile.TurnRadiusM);
            for (int k = 0; k + 1 < r.Segments.Count + (r.IsCircuit ? 1 : 0); k++)
            {
                int i = n - 1;
                if (k + 1 < r.Segments.Count) { i = 0; while (i < n - 1 && p[i].Seg <= k) i++; i--; }   // last point of segment k = the node
                int a = Math.Max(0, i - 1), b = Math.Min(n - 1, i + 1);
                double hx0, hz0, hx1, hz1;
                if (i == n - 1) { a = n - 2; b = 1; i = n - 1; hx0 = p[n - 1].X - p[n - 2].X; hz0 = p[n - 1].Z - p[n - 2].Z; hx1 = p[1].X - p[0].X; hz1 = p[1].Z - p[0].Z; }
                else { hx0 = p[i].X - p[a].X; hz0 = p[i].Z - p[a].Z; hx1 = p[b].X - p[i].X; hz1 = p[b].Z - p[i].Z; }
                if (hx0 * hx0 + hz0 * hz0 < 1e-9 || hx1 * hx1 + hz1 * hz1 < 1e-9) continue;
                double turn = V2.AngDiff(Math.Atan2(hz1, hx1), Math.Atan2(hz0, hx0));
                if (Math.Abs(turn) < 5 * Math.PI / 180) continue;
                double kk = Math.Min(Math.Abs(turn) / (Math.PI / 2), 1.5) / rt * Math.Sign(turn);
                p[i].Curv += kk;
                if (i == n - 1) p[0].Curv += kk;
            }
        }

        /// <summary>A mod map index route (closed -&gt; circuit, else sprint) as a route without graph edges: segments are polyline pieces of 16 points. Points are (x, y, z) in the index axes; z is WorldGen z.</summary>
        public static RaceRoute FromPolyline(IList<double[]> xyz, bool closed, BuildOptions o)
        {
            if (xyz.Count < 4) throw new RouteBuildException("a route needs at least 4 points");
            var r = new RaceRoute { Type = closed ? RouteType.Circuit : RouteType.Sprint, Laps = Math.Max(1, o.Laps), SourceKind = "mod", SourceNote = o.SourceNote, Profile = o.Profile };
            int m = xyz.Count;
            var pts = new List<RoutePoint>(); var limits = new List<double>(); double s = 0;
            for (int i = 0; i < m + (closed ? 1 : 0); i++)
            {
                var q = xyz[i % m];
                if (pts.Count > 0) { var pp = pts[pts.Count - 1]; double dx = q[0] - pp.X, dz = q[2] - pp.Z; s += Math.Sqrt(dx * dx + dz * dz); }
                pts.Add(new RoutePoint { X = q[0], Y = q[1], Z = q[2], S = s, Width = o.DefaultWidthM });
                limits.Add(o.Profile.VMax);
            }
            int np = pts.Count;
            for (int i = 0; i < np; i++)
            {
                int a = i - 1, c = i + 1;
                if (closed) { a = (i - 1 + np - 1) % (np - 1); c = (i + 1) % (np - 1); }
                else { a = Math.Max(0, i - 1); c = Math.Min(np - 1, i + 1); }
                var pt = pts[i]; pt.Curv = Menger(pts[a], pts[i], pts[c]); pts[i] = pt;
            }
            const int piece = 16;
            int pieces = (np - 1 + piece - 1) / piece;
            for (int k = 0; k < pieces; k++)
            {
                int i0 = k * piece, i1 = Math.Min(np - 1, (k + 1) * piece);
                r.Segments.Add(new RouteSegment { Edge = -1, From = k, To = k + 1 == pieces && closed ? 0 : k + 1, S0 = pts[i0].S, S1 = pts[i1].S, Class = "mod" });
                for (int i = i0; i < i1 || (i == i1 && k == pieces - 1); i++) { var pt = pts[i]; pt.Seg = k; pts[i] = pt; }
            }
            r.Points = pts.ToArray();
            Finish(r, limits.ToArray(), o);
            r.Sectors = Sectors(r, null, o);
            return r;
        }

        /// <summary>Signed curvature (left positive) of the circle through three points.</summary>
        static double Menger(RoutePoint a, RoutePoint b, RoutePoint c)
        {
            double abx = b.X - a.X, abz = b.Z - a.Z, bcx = c.X - b.X, bcz = c.Z - b.Z, acx = c.X - a.X, acz = c.Z - a.Z;
            double la = Math.Sqrt(abx * abx + abz * abz), lb = Math.Sqrt(bcx * bcx + bcz * bcz), lc = Math.Sqrt(acx * acx + acz * acz);
            if (la < 1e-6 || lb < 1e-6 || lc < 1e-6) return 0;
            return 2 * (abx * bcz - abz * bcx) / (la * lb * lc);
        }

        /// <summary>Start/finish gates, evenly spaced checkpoints and the speed profile. Mod checkpoints already present in the caller's list are not touched (see ReplaceCheckpoints).</summary>
        static void Finish(RaceRoute r, double[] limits, BuildOptions o)
        {
            SpeedPlanner.Plan(r, limits);
            r.Start = r.GateAt("start", 0, o.GateMarginM);
            r.Finish = r.GateAt("finish", r.LengthM, o.GateMarginM);
            if (r.IsCircuit) { r.Finish.Dx = r.Start.Dx; r.Finish.Dz = r.Start.Dz; }   // the finish line is the start line
            r.Checkpoints = EvenCheckpoints(r, o);
        }

        public static List<Gate> EvenCheckpoints(RaceRoute r, BuildOptions o)
        {
            var res = new List<Gate>(); double len = r.LengthM;
            int n = Math.Max(1, (int)Math.Round(len / Math.Max(1, o.GateSpacingM)));
            for (int i = 1; i < n; i++) res.Add(r.GateAt("cp" + i, len * i / n, o.GateMarginM));
            return res;
        }

        /// <summary>Three sectors; each border is the junction node of the route closest to a third of the length (graph routes), else the exact third.</summary>
        static List<RouteSector> Sectors(RaceRoute r, RoadGraph g, BuildOptions o)
        {
            double len = r.LengthM; var borders = new List<double>(); var nodes = new List<int>();
            for (int t = 1; t <= 2; t++)
            {
                double target = len * t / 3, best = target; int bestNode = -1; double bestD = len / 6;
                if (g != null)
                    for (int i = 0; i + 1 < r.Segments.Count; i++)
                    {
                        var seg = r.Segments[i];
                        if (g.Nodes[seg.To].Kind != NodeKind.Junction && g.Nodes[seg.To].Kind != NodeKind.Interchange) continue;
                        double d = Math.Abs(seg.S1 - target);
                        if (d < bestD && (borders.Count == 0 || seg.S1 > borders[borders.Count - 1] + 1)) { bestD = d; best = seg.S1; bestNode = seg.To; }
                    }
                borders.Add(best); nodes.Add(bestNode);
            }
            var res = new List<RouteSector>(); double s0 = 0;
            for (int k = 0; k < 3; k++)
            {
                double s1 = k < 2 ? borders[k] : len;
                res.Add(new RouteSector { Index = k, S0 = s0, S1 = s1, EndNode = k < 2 ? nodes[k] : -1 });
                s0 = s1;
            }
            return res;
        }

        /// <summary>Re-projects a route's checkpoint list from hand-edited gates: keeps the order given, recomputes nothing but ids. Used by tools that read a mod index with its own checkpoints (position, radius).</summary>
        public static void ReplaceCheckpoints(RaceRoute r, IList<double[]> xzRadius, BuildOptions o)
        {
            r.Checkpoints = new List<Gate>();
            for (int i = 0; i < xzRadius.Count; i++)
            {
                double bestS = 0, bestD = double.MaxValue;
                for (int k = 0; k + 1 < r.Points.Length; k++)
                {
                    var a = r.Points[k]; var b = r.Points[k + 1];
                    double vx = b.X - a.X, vz = b.Z - a.Z, l2 = vx * vx + vz * vz;
                    double t = l2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((xzRadius[i][0] - a.X) * vx + (xzRadius[i][1] - a.Z) * vz) / l2));
                    double dx = a.X + vx * t - xzRadius[i][0], dz = a.Z + vz * t - xzRadius[i][1], d = dx * dx + dz * dz;
                    if (d < bestD - 1e-9) { bestD = d; bestS = a.S + t * Math.Sqrt(l2); }
                }
                var gate = r.GateAt("cp" + (i + 1), bestS, 0);
                gate.WidthM = Math.Max(1, xzRadius[i][2] * 2);
                gate.X = xzRadius[i][0]; gate.Z = xzRadius[i][1];
                r.Checkpoints.Add(gate);
            }
        }
    }
}
