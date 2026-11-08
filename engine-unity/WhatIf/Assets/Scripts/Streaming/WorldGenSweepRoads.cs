using System;
using System.Collections.Generic;
using NightRacer.Streaming;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-122: the road model the rain + flood test compares the built colliders against. Pure data from the road graph (the generator's authority), rebuilt
    // per walk step for the 3 x 3 window only (block loading: the per-step structures never cover more than the window). The only map-wide part is a coarse
    // edge list per 256 m cell (the size of the graph itself), so a step finds its edges without scanning the whole graph.
    //   outline: ground / tunnel road = half width + shoulder (1.5 m), bridge deck = half width (no shoulder); road y = H(s) + Lift, shoulder y = H(s) + 0.02.
    public sealed class SweepRoads
    {
        public struct Hit
        {
            public int Edge, Seg;
            public float T, Dist, Y, S, Half, Outline;
            public bool Tunnel, Bridge;
        }

        public const float FineCell = 8f, FieldCell = 2f, FieldReachM = 62f, WindowMarginM = 72f;
        public readonly WorldGenMap World;
        public readonly WG.RoadGraph Graph;
        public readonly int[] Degree;
        public readonly List<int>[] Incident;
        readonly double[][] st;      // station (m along the edge) of every graph point
        // RG-138 rework 1: the generator's own end geometry, read from the map (one source): mitre end normal per edge end, plain span ends (the deck is wider there)
        readonly bool[] mitS, mitE, wideS, wideE;
        readonly double[] mnS, mnE;   // unit tangent of the mitre line's perpendicular (the end plane normal), x then z interleaved
        readonly float[] nodeTrim;   // ribbon cut-back radius at a junction node (same rule as WorldGenMap: widest half width + 2 m)
        readonly Dictionary<SectorId, List<int>> edgeCells = new Dictionary<SectorId, List<int>>();
        readonly Dictionary<long, List<long>> fine = new Dictionary<long, List<long>>();
        public readonly Dictionary<SectorId, List<int>> NodeCells = new Dictionary<SectorId, List<int>>();   // graph nodes by the sector of their position
        public readonly List<int> WindowEdges = new List<int>();
        public float WinX0, WinZ0, WinX1, WinZ1, MaxRoadY, MinRoadY;
        int fw, fh; float fx0, fz0; float[] field;   // distance to the nearest road EDGE (centreline distance - half width) on a 2 m grid over the window
        readonly HashSet<int> seen = new HashSet<int>();

        public SweepRoads(WorldGenMap world)
        {
            World = world; Graph = world.Graph;
            Degree = Graph.Degrees(); Incident = Graph.Incident();
            st = new double[Graph.Edges.Count][];
            nodeTrim = new float[Graph.Nodes.Count];
            foreach (WG.GNode n in Graph.Nodes)
            {
                if (Degree[n.Id] < 3) continue;
                double half = 0;
                foreach (int ei in Incident[n.Id]) half = Math.Max(half, Graph.Edges[ei].WidthM * 0.5);
                nodeTrim[n.Id] = (float)(half + 2.0);
            }
            int ne = Graph.Edges.Count;
            mitS = new bool[ne]; mitE = new bool[ne]; wideS = new bool[ne]; wideE = new bool[ne]; mnS = new double[ne * 2]; mnE = new double[ne * 2];
            foreach (WG.GEdge e in Graph.Edges)
            {
                double nx, nz;
                if (world.MitreEnd(e.Id, false, out nx, out nz)) { double l = Math.Sqrt(nx * nx + nz * nz); mitS[e.Id] = l > 1e-9; mnS[e.Id * 2] = nz / l; mnS[e.Id * 2 + 1] = -nx / l; }
                if (world.MitreEnd(e.Id, true, out nx, out nz)) { double l = Math.Sqrt(nx * nx + nz * nz); mitE[e.Id] = l > 1e-9; mnE[e.Id * 2] = nz / l; mnE[e.Id * 2 + 1] = -nx / l; }
                wideS[e.Id] = world.PlainSpanEnd(e, false); wideE[e.Id] = world.PlainSpanEnd(e, true);
            }
            float cs = WorldGenMap.CellSize;
            foreach (WG.GNode n in Graph.Nodes)
            {
                SectorId nid = world.Grid.CellOf((float)n.P.X, (float)n.P.Z);
                List<int> nl;
                if (!NodeCells.TryGetValue(nid, out nl)) NodeCells[nid] = nl = new List<int>();
                nl.Add(n.Id);
            }
            foreach (WG.GEdge e in Graph.Edges)
            {
                int m = e.Pts.Length;
                var s = new double[m];
                for (int i = 1; i < m; i++) s[i] = s[i - 1] + WG.V2.Dist(e.Pts[i], e.Pts[i - 1]);
                st[e.Id] = s;
                if (m < 2) continue;
                var cells = new HashSet<SectorId>();
                float pad = (float)e.WidthM * 0.5f + WindowMarginM + FieldReachM + 8f;   // every edge that can reach the window's distance field
                for (int i = 0; i < m - 1; i++)
                {
                    float x0 = (float)Math.Min(e.Pts[i].X, e.Pts[i + 1].X) - pad, x1 = (float)Math.Max(e.Pts[i].X, e.Pts[i + 1].X) + pad;
                    float z0 = (float)Math.Min(e.Pts[i].Z, e.Pts[i + 1].Z) - pad, z1 = (float)Math.Max(e.Pts[i].Z, e.Pts[i + 1].Z) + pad;
                    for (int cz = Mathf.FloorToInt(z0 / cs); cz <= Mathf.FloorToInt(z1 / cs); cz++)
                        for (int cx = Mathf.FloorToInt(x0 / cs); cx <= Mathf.FloorToInt(x1 / cs); cx++) cells.Add(new SectorId(cx, cz));
                }
                foreach (SectorId id in cells)
                {
                    List<int> l;
                    if (!edgeCells.TryGetValue(id, out l)) edgeCells[id] = l = new List<int>();
                    l.Add(e.Id);
                }
            }
        }

        public static float OutlineOf(WG.GEdge e) { return (float)e.WidthM * 0.5f + (e.Span == "bridge" ? 0f : WorldGenMap.ShoulderM); }
        public double Station(int edge, int i) { return st[edge][i]; }
        public float Trim(int node) { return nodeTrim[node]; }

        // the window = the centre sector + WindowMarginM on every side (inside the loaded 3 x 3)
        public void Prepare(SectorId c)
        {
            float cs = WorldGenMap.CellSize;
            WinX0 = World.Grid.MinX(c) - WindowMarginM; WinZ0 = World.Grid.MinZ(c) - WindowMarginM; WinX1 = WinX0 + cs + 2 * WindowMarginM; WinZ1 = WinZ0 + cs + 2 * WindowMarginM;
            WindowEdges.Clear(); seen.Clear();
            fine.Clear();
            MaxRoadY = float.MinValue; MinRoadY = float.MaxValue;
            List<int> l;
            if (edgeCells.TryGetValue(c, out l))
                foreach (int ei in l) if (seen.Add(ei)) WindowEdges.Add(ei);
            WindowEdges.Sort();
            float reachOut = FieldReachM;
            fx0 = WinX0 - 4f; fz0 = WinZ0 - 4f;
            fw = Mathf.CeilToInt((WinX1 - WinX0 + 8f) / FieldCell); fh = Mathf.CeilToInt((WinZ1 - WinZ0 + 8f) / FieldCell);
            if (field == null || field.Length < fw * fh) field = new float[fw * fh];
            for (int i = 0; i < fw * fh; i++) field[i] = float.MaxValue;
            foreach (int ei in WindowEdges)
            {
                WG.GEdge e = Graph.Edges[ei];
                float half = (float)e.WidthM * 0.5f, ol = Math.Max(OutlineOf(e), half + WorldGenMap.SpanEndFullW) + 1f;   // a bridge's span ends carry the approach outline
                for (int i = 0; i < e.Pts.Length - 1; i++)
                {
                    float ax = (float)e.Pts[i].X, az = (float)e.Pts[i].Z, bx = (float)e.Pts[i + 1].X, bz = (float)e.Pts[i + 1].Z;
                    if (Math.Max(ax, bx) < WinX0 - reachOut || Math.Min(ax, bx) > WinX1 + reachOut || Math.Max(az, bz) < WinZ0 - reachOut || Math.Min(az, bz) > WinZ1 + reachOut) continue;
                    float y0 = (float)e.H[i], y1 = (float)e.H[i + 1];
                    MaxRoadY = Mathf.Max(MaxRoadY, Mathf.Max(y0, y1)); MinRoadY = Mathf.Min(MinRoadY, Mathf.Min(y0, y1));
                    long key = ((long)ei << 20) | (long)i;
                    for (int cz = Mathf.FloorToInt((Math.Min(az, bz) - ol) / FineCell); cz <= Mathf.FloorToInt((Math.Max(az, bz) + ol) / FineCell); cz++)
                        for (int cx = Mathf.FloorToInt((Math.Min(ax, bx) - ol) / FineCell); cx <= Mathf.FloorToInt((Math.Max(ax, bx) + ol) / FineCell); cx++)
                        {
                            long ck = ((long)cx << 32) ^ (uint)cz;
                            List<long> fl;
                            if (!fine.TryGetValue(ck, out fl)) fine[ck] = fl = new List<long>(4);
                            fl.Add(key);
                        }
                    // distance field (road edge distance), only the cells within FieldReachM of the segment
                    float r = half + FieldReachM;
                    int ix0 = Math.Max(0, Mathf.FloorToInt((Math.Min(ax, bx) - r - fx0) / FieldCell)), ix1 = Math.Min(fw - 1, Mathf.FloorToInt((Math.Max(ax, bx) + r - fx0) / FieldCell));
                    int iz0 = Math.Max(0, Mathf.FloorToInt((Math.Min(az, bz) - r - fz0) / FieldCell)), iz1 = Math.Min(fh - 1, Mathf.FloorToInt((Math.Max(az, bz) + r - fz0) / FieldCell));
                    float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                    for (int iz = iz0; iz <= iz1; iz++)
                    {
                        float pz = fz0 + (iz + 0.5f) * FieldCell;
                        for (int ix = ix0; ix <= ix1; ix++)
                        {
                            float px = fx0 + (ix + 0.5f) * FieldCell;
                            float t = l2 > 1e-8f ? Mathf.Clamp01(((px - ax) * dx + (pz - az) * dz) / l2) : 0f;
                            float ex = px - (ax + dx * t), ez = pz - (az + dz * t);
                            float d = Mathf.Sqrt(ex * ex + ez * ez) - half;
                            int k = iz * fw + ix;
                            if (d < field[k]) field[k] = d;
                        }
                    }
                }
            }
            if (MaxRoadY == float.MinValue) { MaxRoadY = 0f; MinRoadY = 0f; }
        }

        // distance from (x, z) to the nearest road edge in the window (float.MaxValue: no road within FieldReachM)
        public float EdgeDist(float x, float z)
        {
            int ix = Mathf.FloorToInt((x - fx0) / FieldCell), iz = Mathf.FloorToInt((z - fz0) / FieldCell);
            if (ix < 0 || iz < 0 || ix >= fw || iz >= fh) return float.MaxValue;
            return field[iz * fw + ix];
        }

        // every window road whose outline (+ extra) contains (x, z): the nearest segment per edge
        public void Query(float x, float z, float extra, List<Hit> into)
        {
            into.Clear();
            long ck = ((long)Mathf.FloorToInt(x / FineCell) << 32) ^ (uint)Mathf.FloorToInt(z / FineCell);
            List<long> fl;
            if (!fine.TryGetValue(ck, out fl)) return;
            for (int q = 0; q < fl.Count; q++)
            {
                int ei = (int)(fl[q] >> 20), i = (int)(fl[q] & 0xFFFFF);
                WG.GEdge e = Graph.Edges[ei];
                double ax = e.Pts[i].X, az = e.Pts[i].Z, dx = e.Pts[i + 1].X - ax, dz = e.Pts[i + 1].Z - az, l2 = dx * dx + dz * dz;
                double t = l2 > 1e-12 ? ((x - ax) * dx + (z - az) * dz) / l2 : 0;
                double sl = Math.Sqrt(l2);
                // no round cap beyond the END of an edge (the next edge / the junction patch / nothing at a dead end takes over); joints inside an edge keep the cap (outer side of a bend)
                // RG-138: at a mitred degree-2 node the generator's ribbon ends on the mitre line, not on the plane normal to the end segment: PastEnd tests that line instead
                // (on the outer side of the bend the ribbon reaches past the normal plane, a wedge the old test dropped)
                if ((i == 0 && t * sl < -0.05 && !mitS[ei]) || (i == e.Pts.Length - 2 && (t - 1) * sl > 0.05 && !mitE[ei])) continue;
                // RG-128: nor does an inner joint's cap reach behind the edge's end planes (a motorway outline of 13 m with joints every 10 m: the second joint's cap
                // claimed 3 m of grass behind a dead end at the map border), and at a dead end (degree 1) the outline stops at the end plane: the 5 cm tolerance is
                // for the joint with the next edge / the patch, nothing continues at a dead end (1 m rain columns on that 5 cm line were 86 of 138 ground_over_road, seed 1)
                if (PastEnd(e, x, z, st[ei][i], st[ei][i + 1])) continue;
                if (t < 0) t = 0; else if (t > 1) t = 1;
                double ex = x - (ax + dx * t), ez = z - (az + dz * t);
                float d = (float)Math.Sqrt(ex * ex + ez * ez), ol = OutlineOf(e);
                if (sl > 1e-9 && ((i == 0 && mitS[ei] && t * sl < 0) || (i == e.Pts.Length - 2 && mitE[ei] && (t - 1) * sl > 0)))
                    d = (float)(Math.Abs((x - ax) * -dz + (z - az) * dx) / sl);   // in the mitre wedge the ribbon edge keeps its offset from the extended end segment
                if (e.Span == "bridge" && (wideS[ei] || wideE[ei]))
                {
                    double sAt = st[ei][i] + sl * t, w = 0;   // the deck's widening at that station (the generator's function)
                    if (wideS[ei]) w = Math.Max(w, WorldGenMap.SpanEndWiden(sAt));
                    if (wideE[ei]) w = Math.Max(w, WorldGenMap.SpanEndWiden(st[ei][e.Pts.Length - 1] - sAt));
                    ol += (float)w;
                }
                if (d > ol + extra) continue;
                int found = -1;
                for (int k = 0; k < into.Count; k++) if (into[k].Edge == ei) { found = k; break; }
                if (found >= 0 && into[found].Dist <= d) continue;
                var h = new Hit
                {
                    Edge = ei, Seg = i, T = (float)t, Dist = d, Half = (float)e.WidthM * 0.5f, Outline = ol,
                    Y = (float)(e.H[i] + (e.H[i + 1] - e.H[i]) * t) + WorldGenMap.Lift, S = (float)(st[ei][i] + sl * t),
                    Tunnel = e.Span == "tunnel", Bridge = e.Span == "bridge"
                };
                if (found >= 0) into[found] = h; else into.Add(h);
            }
        }

        // behind the start plane / beyond the end plane of the edge (the planes through its end points, normal to the first / last segment). Only for a segment
        // whose cap can reach there (starting within outline + 1 m of that end): a curved edge's later segments may lie behind its start plane legitimately.
        bool PastEnd(WG.GEdge e, double x, double z, double s0, double s1)
        {
            int m = e.Pts.Length;
            double reach = OutlineOf(e) + 1.0, len = st[e.Id][m - 1];
            double tolA = Degree[e.A] <= 1 ? 0.0 : 0.05, tolB = Degree[e.B] <= 1 ? 0.0 : 0.05;
            if (s0 <= reach)
            {
                double ax = e.Pts[0].X, az = e.Pts[0].Z, dx = e.Pts[1].X - ax, dz = e.Pts[1].Z - az, l = Math.Sqrt(dx * dx + dz * dz);
                if (mitS[e.Id]) { if ((x - ax) * mnS[e.Id * 2] + (z - az) * mnS[e.Id * 2 + 1] < -tolA) return true; }
                else if (l > 1e-9 && ((x - ax) * dx + (z - az) * dz) / l < -tolA) return true;
            }
            if (s1 >= len - reach)
            {
                double bx = e.Pts[m - 1].X, bz = e.Pts[m - 1].Z, dx = bx - e.Pts[m - 2].X, dz = bz - e.Pts[m - 2].Z, l = Math.Sqrt(dx * dx + dz * dz);
                if (mitE[e.Id]) { if ((x - bx) * mnE[e.Id * 2] + (z - bz) * mnE[e.Id * 2 + 1] > tolB) return true; }
                else if (l > 1e-9 && ((x - bx) * dx + (z - bz) * dz) / l > tolB) return true;
            }
            return false;
        }

        // point, left normal and road y at station s of an edge (s clamped to the edge)
        public void At(int edge, double s, out Vector3 p, out Vector3 left)
        {
            WG.GEdge e = Graph.Edges[edge];
            double[] ss = st[edge];
            int m = e.Pts.Length;
            if (s <= 0) s = 0; if (s >= ss[m - 1]) s = ss[m - 1];
            int i = 0;
            while (i < m - 2 && ss[i + 1] < s) i++;
            double len = ss[i + 1] - ss[i], t = len > 1e-9 ? (s - ss[i]) / len : 0;
            double x = e.Pts[i].X + (e.Pts[i + 1].X - e.Pts[i].X) * t, z = e.Pts[i].Z + (e.Pts[i + 1].Z - e.Pts[i].Z) * t;
            double y = e.H[i] + (e.H[i + 1] - e.H[i]) * t + WorldGenMap.Lift;
            WG.V2 d = (e.Pts[i + 1] - e.Pts[i]).Unit;
            p = new Vector3((float)x, (float)y, (float)z);
            left = new Vector3((float)-d.Z, 0f, (float)d.X);
        }

        public double LengthOf(int edge) { double[] ss = st[edge]; return ss[ss.Length - 1]; }
    }
}
