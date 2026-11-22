using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.Streaming;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-115 (W4): the third sector source next to kn5 and long. NightRacer.WorldGen road graph -> road ribbon + junction patches + bridge decks
    // as one mesh/MeshCollider per sector (asphalt), a flat ground quad + MeshCollider per sector (grass). Pure data first (WorldGenMap), Unity objects second.
    // Ownership: every edge sample belongs to the sector of its position (the segment sample k -> k+1 is built by the sector of k), every junction patch
    // to the sector of its node. Junction rule: each ribbon incident to a node of degree >= 3 is cut back by R = widest half width + 2 m; the patch is the
    // convex hull of the cut ends' corner points, fanned around the node. Corner heights are the edges' own heights (a flat patch at node height left
    // steps of up to 0.35 m on ramps), the centre is node height + 0.05 m.
    public sealed partial class WorldGenMap
    {
        public static bool LegacyGeometry;   // RG-117: --worldgen-legacy-geo 1 = RG-115 geometry without fixes A / B (before / after shots, mesh hash comparison)
        public const float CellSize = 256f, ShoulderM = 1.5f, Lift = 0.05f, DeckThickM = 0.3f, ShoulderY = 0.02f, SlabThickM = 0.18f;

        sealed class Geo
        {
            public int Edge, N;
            public double Half;
            public bool Bridge, CapStart, CapEnd, Tunnel, PortalA, PortalB;   // RG-120: Tunnel + Portal flags (tube / frame)
            //   // RG-117: a bridge span end (no other bridge edge at that node) gets an end face on the box
            public double[] Wx;   // RG-138: extra half width of the deck per station (span ends take over the approach outline), 0 elsewhere
            public double[] X, Z, Y, Nx, Nz, S;   // stations after trimming; N = left normal, S = metres along the whole edge (UV v)
        }

        public sealed class Content
        {
            public List<Vector3> RoadPos = new List<Vector3>(), RoadNor = new List<Vector3>();
            public List<Vector2> RoadUv = new List<Vector2>();
            public List<int> RoadIdx = new List<int>();
            public Vector3[] GroundPos = new Vector3[4], GroundNor = new Vector3[4];
            public Vector2[] GroundUv = new Vector2[4];
            public int[] GroundIdx = new int[6];
            public ulong RoadHash = 14695981039346656037UL;
            public Buf Tun = new Buf(), Lamp = new Buf(), Brg = new Buf();   // RG-120: tunnel tube + collar, emissive roof strip, bridge piers + railing
            public List<WG.Instance> Scatter;   // RG-154: scatter instances of the sector (pure data, own pump step; null without --worldgen-scatter 1)
        }

        public readonly WG.WorldSpec Spec;
        public readonly WG.RoadGraph Graph;
        public readonly SectorGrid Grid = new SectorGrid(CellSize, 0f, 0f);
        public readonly SectorMap Map;
        public int ShortEdgesCapped, SkippedEdges, PatchesBuilt;
        readonly Geo[] geo;
        readonly int[] degree;
        readonly Dictionary<SectorId, List<long>> segs = new Dictionary<SectorId, List<long>>();
        readonly Dictionary<SectorId, List<int>> patches = new Dictionary<SectorId, List<int>>();
        readonly List<int>[] incident;

        public WorldGenMap(WG.WorldSpec spec, WG.RoadGraph graph, WG.TerrainModel terrain = null)
        {
            Spec = spec; Graph = graph; Terrain = terrain;
            degree = graph.Degrees(); incident = graph.Incident();
            var trim = new double[graph.Nodes.Count];
            foreach (WG.GNode n in graph.Nodes)
            {
                if (degree[n.Id] < 3) continue;
                double half = 0;
                foreach (int ei in incident[n.Id]) half = Math.Max(half, graph.Edges[ei].WidthM * 0.5);
                trim[n.Id] = half + 2.0;
            }
            geo = new Geo[graph.Edges.Count];
            foreach (WG.GEdge e in graph.Edges)
            {
                double ta = JunctionTrim(graph, degree, incident, e.A, e.Id, trim[e.A]);
                double tb = JunctionTrim(graph, degree, incident, e.B, e.Id, trim[e.B]);
                geo[e.Id] = MakeGeo(e, ta, tb);
                if (geo[e.Id] == null) SkippedEdges++;
            }
            foreach (WG.GEdge e in graph.Edges) if (geo[e.Id] != null) TunnelFlags(e, geo[e.Id]);
            if (!LegacyGeometry) MitreDegree2();
            foreach (Geo g in geo)
            {
                if (g == null) continue;
                for (int k = 0; k < g.N - 1; k++)
                {
                    SectorId id = Grid.CellOf((float)g.X[k], (float)g.Z[k]);
                    List<long> l;
                    if (!segs.TryGetValue(id, out l)) segs[id] = l = new List<long>();
                    l.Add(((long)g.Edge << 20) | (long)k);
                }
            }
            foreach (WG.GNode n in graph.Nodes)
            {
                if (degree[n.Id] < 3) continue;
                SectorId id = Grid.CellOf((float)n.P.X, (float)n.P.Z);
                List<int> l;
                if (!patches.TryGetValue(id, out l)) patches[id] = l = new List<int>();
                l.Add(n.Id);
            }
            if (!LegacyGeometry) BuildTunnelLamps();
            Map = new SectorMap(Grid);
            Index();
        }

        // RG-138: at a plain span end (degree-2 node, no other bridge) the deck takes over the approach outline. The span end sits on a bend with a mitre cut, so the sweep's seam probe (0.1-0.9 m from the node, lateral up to
        // half + ShoulderM) lands on the deck wedge: the deck is widened by SpanEndFullW for SpanEndHoldM, then tapers to 0 at SpanEndZoneM (Rework 1: SpanEndFullW = ShoulderM, the deck takes over the approach outline; the sweep's road model widens the bridge outline with the same function).
        // The barrier stands on the widened edge from the span end on (WorldGenBridge, no gap).
        public const float SpanEndHoldM = 1.0f, SpanEndZoneM = 10f, SpanEndFullW = ShoulderM;
        public static double SpanEndWiden(double d) { return d <= SpanEndHoldM ? SpanEndFullW : d >= SpanEndZoneM ? 0.0 : SpanEndFullW * (SpanEndZoneM - d) / (SpanEndZoneM - SpanEndHoldM); }

        static double JunctionTrim(WG.RoadGraph graph, int[] degree, List<int>[] incident, int node, int ei, double baseTrim)
        {
            WG.GEdge e = graph.Edges[ei];
            if (degree[node] < 3 || e.Pts == null || e.Pts.Length < 2) return baseTrim;
            WG.V2 p0 = graph.Nodes[node].P;
            WG.V2 p1 = e.A == node ? e.Pts[1] : e.Pts[e.Pts.Length - 2];
            double dx = p1.X - p0.X, dz = p1.Z - p0.Z, l = Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-6) return baseTrim;
            dx /= l; dz /= l;
            double best = baseTrim;
            foreach (int oj in incident[node])
            {
                if (oj == ei) continue;
                WG.GEdge o = graph.Edges[oj];
                if (o.Span == "tunnel" || o.Pts == null || o.Pts.Length < 2) continue;
                WG.V2 q1 = o.A == node ? o.Pts[1] : o.Pts[o.Pts.Length - 2];
                double odx = q1.X - p0.X, odz = q1.Z - p0.Z, ol = Math.Sqrt(odx * odx + odz * odz);
                if (ol < 1e-6) continue;
                odx /= ol; odz /= ol;
                double dot = dx * odx + dz * odz;
                if (dot <= -0.1) continue;
                double wj = o.WidthM * 0.5 + (o.Span == "bridge" ? 0.0 : ShoulderM);
                double sin = Math.Sqrt(Math.Max(0.0, 1.0 - dot * dot));
                double reach = Math.Max(0.0, baseTrim * dot) + wj * sin + 0.5;
                if (reach > best) best = reach;
            }
            return Math.Min(best, baseTrim + 8.0);
        }

        Geo MakeGeo(WG.GEdge e, double trimA, double trimB)
        {
            int m = e.Pts.Length;
            if (m < 2) return null;
            var s = new double[m];
            for (int i = 1; i < m; i++) s[i] = s[i - 1] + WG.V2.Dist(e.Pts[i], e.Pts[i - 1]);
            double len = s[m - 1];
            if (len < 1.0) return null;
            double allow = Math.Max(0.0, len - 1.0);
            double trimSum = trimA + trimB;
            if (trimSum > allow && trimSum > 1e-9)
            {
                ShortEdgesCapped++;
                double kCap = allow / trimSum;
                trimA *= kCap; trimB *= kCap;
            }
            double a = trimA, b = len - trimB;
            var xs = new List<double>(); var zs = new List<double>(); var ys = new List<double>(); var ss = new List<double>();
            Action<double> add = d =>
            {
                int i = 0;
                while (i < m - 2 && s[i + 1] < d) i++;
                double t = s[i + 1] > s[i] ? (d - s[i]) / (s[i + 1] - s[i]) : 0.0;
                xs.Add(e.Pts[i].X + (e.Pts[i + 1].X - e.Pts[i].X) * t); zs.Add(e.Pts[i].Z + (e.Pts[i + 1].Z - e.Pts[i].Z) * t);
                ys.Add(e.H[i] + (e.H[i + 1] - e.H[i]) * t + Lift); ss.Add(d);
            };
            bool isBridge = e.Span == "bridge";
            bool wideA = PlainSpanEnd(e, false), wideB = PlainSpanEnd(e, true);
            var stations = new List<double>();
            for (int i = 0; i < m; i++) if (s[i] > a + 1e-6 && s[i] < b - 1e-6) stations.Add(s[i]);
            if (wideA) foreach (double d in new[] { a + SpanEndHoldM, a + SpanEndZoneM }) if (d > a + 0.25 && d < b - 0.25) stations.Add(d);
            if (wideB) foreach (double d in new[] { b - SpanEndHoldM, b - SpanEndZoneM }) if (d > a + 0.25 && d < b - 0.25) stations.Add(d);
            stations.Sort();
            add(a);
            double lastS = a;
            foreach (double d in stations) { if (d - lastS < 0.2 || b - d < 0.2) continue; add(d); lastS = d; }
            add(b);
            int n = xs.Count;
            var g = new Geo { Edge = e.Id, N = n, Half = e.WidthM * 0.5, Bridge = e.Span == "bridge", X = xs.ToArray(), Z = zs.ToArray(), Y = ys.ToArray(), S = ss.ToArray(), Nx = new double[n], Nz = new double[n] };
            g.Wx = new double[n];
            for (int k = 0; k < n; k++)
            {
                double w = 0;
                if (wideA) w = Math.Max(w, SpanEndWiden(ss[k] - a));
                if (wideB) w = Math.Max(w, SpanEndWiden(b - ss[k]));
                g.Wx[k] = w;
            }
            if (g.Bridge) { g.CapStart = !OtherBridgeAt(e, e.A); g.CapEnd = !OtherBridgeAt(e, e.B); }
            for (int k = 0; k < n; k++)
            {
                double tx = 0, tz = 0;
                if (k > 0) Dir(g.X[k] - g.X[k - 1], g.Z[k] - g.Z[k - 1], ref tx, ref tz);
                if (k < n - 1) Dir(g.X[k + 1] - g.X[k], g.Z[k + 1] - g.Z[k], ref tx, ref tz);
                double l = Math.Sqrt(tx * tx + tz * tz);
                if (l < 1e-9) { tx = 1; tz = 0; l = 1; }
                g.Nx[k] = -tz / l; g.Nz[k] = tx / l;
            }
            return g;
        }

        // RG-119 rework 1: two ribbons meeting at a degree-2 node got end normals from their own end segment only, so an angled join left an open wedge (outer side) and an overlap (inner side).
        // Both ends now share the mitre normal n * 1/cos(theta/2) (n = left normal of t_in + t_out); Pt() multiplies the normal by the offset, so road edge and shoulder follow.
        public int MitreApplied, MitreHairpins, MitreWidthMismatch;
        public readonly Dictionary<SectorId, List<int>> Deg2Nodes = new Dictionary<SectorId, List<int>>();
        readonly Dictionary<int, int[]> deg2Ends = new Dictionary<int, int[]>();   // node -> { edge1, end1 (0 = start, 1 = end), edge2, end2, hairpin }

        void MitreDegree2()
        {
            foreach (WG.GNode node in Graph.Nodes)
            {
                if (degree[node.Id] != 2) continue;
                List<int> inc = incident[node.Id];
                if (inc.Count != 2 || inc[0] == inc[1]) continue;
                Geo g1 = geo[inc[0]], g2 = geo[inc[1]];
                if (g1 == null || g2 == null) continue;
                int e1 = Graph.Edges[inc[0]].A == node.Id ? 0 : 1, e2 = Graph.Edges[inc[1]].A == node.Id ? 0 : 1;
                int k1 = e1 == 0 ? 0 : g1.N - 1, k2 = e2 == 0 ? 0 : g2.N - 1;
                // unit directions pointing away from the node along each ribbon
                double d1x, d1z, d2x, d2z;
                AwayDir(g1, e1, out d1x, out d1z); AwayDir(g2, e2, out d2x, out d2z);
                // travel tangent into the node = -d1, out of it = d2; mitre direction ~ d2 - d1
                double mx = d2x - d1x, mz = d2z - d1z, ml = Math.Sqrt(mx * mx + mz * mz);
                var rec = new[] { inc[0], e1, inc[1], e2, 0 };
                if (Math.Abs(g1.Half - g2.Half) > 1e-6) MitreWidthMismatch++;
                if (ml < 1e-9) { rec[4] = 1; MitreHairpins++; AddDeg2(node, rec); continue; }
                mx /= ml; mz /= ml;
                double nx = -mz, nz = mx;
                double c1 = nx * g1.Nx[k1] + nz * g1.Nz[k1], c2 = nx * g2.Nx[k2] + nz * g2.Nz[k2];
                // cos(theta/2) = |n . n_i|; theta > 120 deg means cos < 0.5: leave the ends unchanged
                if (Math.Abs(c1) < 0.5 || Math.Abs(c2) < 0.5) { rec[4] = 1; MitreHairpins++; AddDeg2(node, rec); continue; }
                g1.Nx[k1] = Math.Sign(c1) * nx / Math.Abs(c1); g1.Nz[k1] = Math.Sign(c1) * nz / Math.Abs(c1);
                g2.Nx[k2] = Math.Sign(c2) * nx / Math.Abs(c2); g2.Nz[k2] = Math.Sign(c2) * nz / Math.Abs(c2);
                MitreApplied++;
                AddDeg2(node, rec);
            }
        }

        void AddDeg2(WG.GNode node, int[] rec)
        {
            deg2Ends[node.Id] = rec;
            SectorId id = Grid.CellOf((float)node.P.X, (float)node.P.Z);
            List<int> l;
            if (!Deg2Nodes.TryGetValue(id, out l)) Deg2Nodes[id] = l = new List<int>();
            l.Add(node.Id);
        }

        static void AwayDir(Geo g, int end, out double dx, out double dz)
        {
            int a = end == 0 ? 0 : g.N - 1, b = end == 0 ? 1 : g.N - 2;
            dx = g.X[b] - g.X[a]; dz = g.Z[b] - g.Z[a];
            double l = Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-9) { dx = 1; dz = 0; return; }
            dx /= l; dz /= l;
        }

        // RG-119 rework 1 seam check: max distance between matching end corners (road edge and shoulder edge, both sides) of the two ribbons at each degree-2 node whose position is in this sector.
        public sealed class SeamResult { public int Nodes, Hairpins; public float Max; public string Worst = ""; }

        public SeamResult SeamCheck(SectorId id)
        {
            var r = new SeamResult();
            List<int> l;
            if (!Deg2Nodes.TryGetValue(id, out l)) return r;
            foreach (int node in l)
            {
                int[] rec = deg2Ends[node];
                if (rec[4] == 1) { r.Hairpins++; continue; }
                Geo g1 = geo[rec[0]], g2 = geo[rec[2]];
                int k1 = rec[1] == 0 ? 0 : g1.N - 1, k2 = rec[3] == 0 ? 0 : g2.N - 1;
                double sg = g1.Nx[k1] * g2.Nx[k2] + g1.Nz[k1] * g2.Nz[k2] >= 0 ? 1.0 : -1.0;   // same physical side
                r.Nodes++;
                foreach (double o0 in new[] { g1.Half, g1.Half + ShoulderM })
                    foreach (double side in new[] { 1.0, -1.0 })
                    {
                        Vector3 a = Pt(g1, k1, side * o0, (float)g1.Y[k1]), b = Pt(g2, k2, side * sg * o0, (float)g2.Y[k2]);
                        float d = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
                        if (d > r.Max) { r.Max = d; r.Worst = "node " + node + " edges " + rec[0] + "/" + rec[2] + " offset " + (side * o0).ToString("F1"); }
                    }
            }
            return r;
        }

        // RG-138 rework 1: the one definition of a plain span end (degree-2 node, no other bridge edge) and of the generator's mitre end normal, shared with the sweep's road model.
        public bool PlainSpanEnd(WG.GEdge e, bool atEnd)
        {
            int node = atEnd ? e.B : e.A;
            return e.Span == "bridge" && degree[node] == 2 && !OtherBridgeAt(e, node);
        }

        // the end normal of the ribbon (Geo.Nx/Nz at k = 0 / N-1, after MitreDegree2) when the mitre was applied at that end; false for hairpins, junctions, dead ends
        public bool MitreEnd(int edge, bool atEnd, out double nx, out double nz)
        {
            nx = nz = 0;
            WG.GEdge e = Graph.Edges[edge];
            int[] rec;
            Geo g = geo[edge];
            if (g == null || !deg2Ends.TryGetValue(atEnd ? e.B : e.A, out rec) || rec[4] == 1) return false;
            int k = atEnd ? g.N - 1 : 0;
            nx = g.Nx[k]; nz = g.Nz[k];
            return true;
        }

        bool OtherBridgeAt(WG.GEdge e, int node)
        {
            foreach (int ei in incident[node]) if (ei != e.Id && Graph.Edges[ei].Span == "bridge") return true;
            return false;
        }

        static void Dir(double dx, double dz, ref double tx, ref double tz)
        {
            double l = Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-9) return;
            tx += dx / l; tz += dz / l;
        }

        // ------------------------------------------------------------------------------------------------------------------------------ index
        void Index()
        {
            var cells = new HashSet<SectorId>();
            foreach (SectorId id in segs.Keys) cells.Add(id);
            foreach (SectorId id in patches.Keys) cells.Add(id);
            var ring = new HashSet<SectorId>(cells);
            foreach (SectorId id in cells)
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++) ring.Add(new SectorId(id.X + dx, id.Z + dz));
            foreach (SectorId id in ring)
            {
                float x0 = Grid.MinX(id), z0 = Grid.MinZ(id), x1 = x0 + CellSize, z1 = z0 + CellSize;
                var info = new SectorInfo { Id = id, MinX = x0, MinZ = z0, MaxX = x1, MaxZ = z1 };
                int nSeg = 0;
                List<long> l;
                if (segs.TryGetValue(id, out l))
                {
                    nSeg = l.Count;
                    foreach (long p in l)
                    {
                        Geo g = geo[(int)(p >> 20)]; int k = (int)(p & 0xFFFFF);
                        float m = (float)g.Half + ShoulderM + 0.5f;
                        info.MinX = Math.Min(info.MinX, (float)Math.Min(g.X[k], g.X[k + 1]) - m); info.MaxX = Math.Max(info.MaxX, (float)Math.Max(g.X[k], g.X[k + 1]) + m);
                        info.MinZ = Math.Min(info.MinZ, (float)Math.Min(g.Z[k], g.Z[k + 1]) - m); info.MaxZ = Math.Max(info.MaxZ, (float)Math.Max(g.Z[k], g.Z[k + 1]) + m);
                    }
                }
                int nPatch = patches.TryGetValue(id, out var pl) ? pl.Count : 0;
                info.Triangles = 2 + nSeg * 6 + nPatch * 8;
                info.Bytes = 4096 + nSeg * 3200L + nPatch * 1600L;   // meshes + cooked colliders, estimate (the planner only needs the order of magnitude)
                Map.Add(info);
            }
        }

        // ------------------------------------------------------------------------------------------------------------------------------ sector content
        public Content BuildSector(SectorId id)
        {
            var c = new Content();
            float x0 = Grid.MinX(id), z0 = Grid.MinZ(id), x1 = x0 + CellSize, z1 = z0 + CellSize;
            c.GroundPos[0] = new Vector3(x0, 0, z0); c.GroundPos[1] = new Vector3(x0, 0, z1); c.GroundPos[2] = new Vector3(x1, 0, z1); c.GroundPos[3] = new Vector3(x1, 0, z0);
            for (int i = 0; i < 4; i++) { c.GroundNor[i] = Vector3.up; c.GroundUv[i] = new Vector2(c.GroundPos[i].x / 4f, c.GroundPos[i].z / 4f); }
            c.GroundIdx = new[] { 0, 1, 2, 0, 2, 3 };   // clockwise seen from above: front face up
            List<long> l;
            if (segs.TryGetValue(id, out l))
                foreach (long p in l) Segment(c, geo[(int)(p >> 20)], (int)(p & 0xFFFFF));
            List<int> pl;
            if (patches.TryGetValue(id, out pl))
                foreach (int node in pl) Patch(c, node);
            ulong h = c.RoadHash;
            foreach (Vector3 v in c.RoadPos) { h = Fold(h, Mm(v.x)); h = Fold(h, Mm(v.y)); h = Fold(h, Mm(v.z)); }
            c.RoadHash = Fold(h, c.RoadIdx.Count);
            return c;
        }

        static long Mm(float v) { return (long)Math.Round(v * 1000.0); }
        static ulong Fold(ulong h, long v) { unchecked { return (h ^ (ulong)v) * 1099511628211UL; } }

        static Vector3 Pt(Geo g, int k, double off, float y) { return new Vector3((float)(g.X[k] + g.Nx[k] * off), y, (float)(g.Z[k] + g.Nz[k] * off)); }

        void Segment(Content c, Geo g, int k)
        {
            float h = (float)g.Half, y0 = (float)g.Y[k], y1 = (float)g.Y[k + 1];
            float u0 = 0f, u1 = 1f, v0 = (float)g.S[k], v1 = (float)g.S[k + 1];
            Vector3 eL0 = Pt(g, k, h, y0), eR0 = Pt(g, k, -h, y0), eL1 = Pt(g, k + 1, h, y1), eR1 = Pt(g, k + 1, -h, y1);
            Quad(c, eL0, eR0, eR1, eL1, Vector3.up, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
            Vector3 left = new Vector3((float)g.Nx[k], 0, (float)g.Nz[k]).normalized;   // mitre normals are longer than 1
            if (!LegacyGeometry && g.Tunnel) TunnelSegment(c, g, k);
            if (g.Bridge)
            {
                if (!LegacyGeometry) BridgeSegment(c, g, k);
                double w0 = g.Wx[k], w1 = g.Wx[k + 1];
                if (w0 > 0 || w1 > 0)
                {
                    // RG-138: widened deck at a span end, a shoulder-like strip on each side (same height as the road); the underside box and the end face use the wider edges
                    Vector3 xL0 = Pt(g, k, h + w0, y0), xR0 = Pt(g, k, -h - w0, y0), xL1 = Pt(g, k + 1, h + w1, y1), xR1 = Pt(g, k + 1, -h - w1, y1);
                    float uw0 = (float)w0 / (2f * h), uw1 = (float)w1 / (2f * h);
                    Quad(c, xL0, eL0, eL1, xL1, Vector3.up, new Vector2(-uw0, v0), new Vector2(0, v0), new Vector2(0, v1), new Vector2(-uw1, v1));
                    Quad(c, eR0, xR0, xR1, eR1, Vector3.up, new Vector2(1, v0), new Vector2(1 + uw0, v0), new Vector2(1 + uw1, v1), new Vector2(1, v1));
                    eL0 = xL0; eR0 = xR0; eL1 = xL1; eR1 = xR1;
                }
                // closed underside box of the deck: both sides and the bottom (no piers, W5)
                Vector3 d = Vector3.down * DeckThickM;
                Vector3 bL0 = eL0 + d, bR0 = eR0 + d, bL1 = eL1 + d, bR1 = eR1 + d;
                Quad(c, eL0, bL0, bL1, eL1, left, new Vector2(-1, v0), new Vector2(-1.5f, v0), new Vector2(-1.5f, v1), new Vector2(-1, v1));
                Quad(c, eR0, bR0, bR1, eR1, -left, new Vector2(2, v0), new Vector2(2.5f, v0), new Vector2(2.5f, v1), new Vector2(2, v1));
                Quad(c, bL0, bR0, bR1, bL1, Vector3.down, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
                // RG-117 fix A: one rule, every bridge span end is closed with an end face (it was an open box end)
                Vector3 fwd = new Vector3((float)(g.X[k + 1] - g.X[k]), 0f, (float)(g.Z[k + 1] - g.Z[k])).normalized;
                if (!LegacyGeometry && k == 0 && g.CapStart) Quad(c, eL0, eR0, bR0, bL0, -fwd, new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v0 + 0.6f), new Vector2(u0, v0 + 0.6f));
                if (!LegacyGeometry && k == g.N - 2 && g.CapEnd) Quad(c, eL1, eR1, bR1, bL1, fwd, new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v1 + 0.6f), new Vector2(u0, v1 + 0.6f));
            }
            else
            {
                float sy0 = y0 - Lift + ShoulderY, sy1 = y1 - Lift + ShoulderY;   // RG-119: shoulder = terrain/road height + 2 cm, not absolute
                Vector3 sL0 = Pt(g, k, h + ShoulderM, sy0), sR0 = Pt(g, k, -h - ShoulderM, sy0), sL1 = Pt(g, k + 1, h + ShoulderM, sy1), sR1 = Pt(g, k + 1, -h - ShoulderM, sy1);
                float us = ShoulderM / (2f * h);
                Quad(c, sL0, eL0, eL1, sL1, Vector3.up, new Vector2(-us, v0), new Vector2(0, v0), new Vector2(0, v1), new Vector2(-us, v1));
                Quad(c, eR0, sR0, sR1, eR1, Vector3.up, new Vector2(1, v0), new Vector2(1 + us, v0), new Vector2(1 + us, v1), new Vector2(1, v1));
                if (!LegacyGeometry && !g.Tunnel)
                {
                    // RG-206: closed underside slab and side skirts on ground road ribbons so upward/horizontal rays and car colliders never pass through single-sided MeshColliders
                    Vector3 d = Vector3.down * SlabThickM;
                    Vector3 bL0 = sL0 + d, bR0 = sR0 + d, bL1 = sL1 + d, bR1 = sR1 + d;
                    float usb = us + 0.05f;
                    Quad(c, sL0, bL0, bL1, sL1, left, new Vector2(-us, v0), new Vector2(-usb, v0), new Vector2(-usb, v1), new Vector2(-us, v1));
                    Quad(c, sR0, bR0, bR1, sR1, -left, new Vector2(1 + us, v0), new Vector2(1 + usb, v0), new Vector2(1 + usb, v1), new Vector2(1 + us, v1));
                    Quad(c, bL0, bR0, bR1, bL1, Vector3.down, new Vector2(-usb, v0), new Vector2(1 + usb, v0), new Vector2(1 + usb, v1), new Vector2(-usb, v1));
                }
            }
        }

        // one junction patch. RG-128: the patch is the exact union of the legs' strips (road + shoulder, from the node to the cut line) with the cut corners of the
        // ribbons as its own vertices, so no notch can open between the patch and a ribbon or between two neighbouring legs' shoulders (the RG-117 hull + shoulder
        // fill left 0.25-1 m notches on the outer side of a bent through road and at narrow leg angles: ground_over_road / seam_gap "first hit Ground").
        // Every strip is a convex quad with the node on its node-side edge, so the union is star-shaped around the node: boundary radius r(theta) = max over the
        // quads, exact between the breakpoints (quad vertices, ribbon road corners, pairwise edge intersections), fanned from the node.
        void Patch(Content c, int node)
        {
            if (!LegacyGeometry) { StarPatch(c, node); return; }
            var pts = new List<Vector3>();
            foreach (int ei in incident[node])
            {
                WG.GEdge e = Graph.Edges[ei]; Geo g = geo[ei];
                if (g == null) continue;
                if (e.A == node) { pts.Add(Pt(g, 0, g.Half, (float)g.Y[0])); pts.Add(Pt(g, 0, -g.Half, (float)g.Y[0])); }
                if (e.B == node) { int k = g.N - 1; pts.Add(Pt(g, k, g.Half, (float)g.Y[k])); pts.Add(Pt(g, k, -g.Half, (float)g.Y[k])); }
            }
            if (pts.Count < 6) return;
            if (!LegacyGeometry) ShoulderFill(c, node);
            List<Vector3> hull = Hull(pts);
            if (hull.Count < 3) return;
            WG.GNode gn = Graph.Nodes[node];
            var centre = new Vector3((float)gn.P.X, (float)gn.Y + Lift, (float)gn.P.Z);
            for (int i = 0; i < hull.Count; i++)
            {
                Vector3 a = hull[i], b = hull[(i + 1) % hull.Count];
                Tri(c, centre, a, b, Vector3.up, Vector2.zero, Vector2.zero, Vector2.zero);
            }
            PatchesBuilt++;
        }

        // RG-117 fix B, one rule for every junction: the hull only covers the road corners, so where two neighbouring legs' shoulders stop at the cut line a notch of grass was left
        // between them. For every pair of angularly adjacent legs fill the quad (road corner of leg i, its shoulder corner, the shoulder corner of leg i+1, road corner of leg i+1)
        // with the corner heights of the legs' own ends. A bridge leg has no shoulder (its shoulder corner = its road corner).
        void ShoulderFill(Content c, int node)
        {
            WG.GNode gn = Graph.Nodes[node];
            var legs = new List<Leg>();
            foreach (int ei in incident[node])
            {
                WG.GEdge e = Graph.Edges[ei]; Geo g = geo[ei];
                if (g == null) continue;
                bool atA = e.A == node;
                int k = atA ? 0 : g.N - 1;
                double sg = atA ? 1.0 : -1.0;   // offset sign of "left when leaving the node"
                float h = (float)g.Half, sh = g.Bridge ? 0f : ShoulderM;
                var l = new Leg { Angle = Math.Atan2(g.Z[k] - gn.P.Z, g.X[k] - gn.P.X) };
                l.RoadL = Pt(g, k, sg * h, (float)g.Y[k]); l.RoadR = Pt(g, k, -sg * h, (float)g.Y[k]);
                float shy = (float)g.Y[k] - Lift + ShoulderY;
                l.ShL = sh > 0f ? Pt(g, k, sg * (h + sh), shy) : l.RoadL; l.ShR = sh > 0f ? Pt(g, k, -sg * (h + sh), shy) : l.RoadR;
                legs.Add(l);
            }
            if (legs.Count < 3) return;
            legs.Sort((a, b) => a.Angle.CompareTo(b.Angle));
            for (int i = 0; i < legs.Count; i++)
            {
                Leg a = legs[i], b = legs[(i + 1) % legs.Count];   // counter-clockwise order: a's left side faces b's right side
                if (a.ShL == a.RoadL && b.ShR == b.RoadR) continue;
                Quad(c, a.RoadL, a.ShL, b.ShR, b.RoadR, Vector3.up, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            }
        }

        struct Leg { public double Angle; public Vector3 RoadL, RoadR, ShL, ShR; }

        // RG-128: one leg's strip from the node to its cut line (plan, double). n = unit left normal when leaving the node (the ribbon's own end normal),
        // d = unit direction away from the node (perpendicular to n), W = outline half width (road + shoulder; a bridge deck has no shoulder).
        sealed class Strip
        {
            public double Px, Pz, Cx, Cz, Nx, Nz, Dx, Dz, Len, Half, Sh, W, Y0, Y1;
            public readonly double[] Vx = new double[4], Vz = new double[4];   // node right, cut right, cut left, node left
            public Vector3[] Corners;                                          // the ribbon's own cut corners (ShR, RoadR, RoadL, ShL), bit-equal to Segment()
        }

        Strip MakeStrip(int node, int ei)
        {
            WG.GEdge e = Graph.Edges[ei]; Geo g = geo[ei];
            if (g == null) return null;
            WG.GNode gn = Graph.Nodes[node];
            bool atA = e.A == node;
            int k = atA ? 0 : g.N - 1;
            double sg = atA ? 1.0 : -1.0;
            var s = new Strip { Px = gn.P.X, Pz = gn.P.Z, Cx = g.X[k], Cz = g.Z[k], Half = g.Half, Sh = g.Bridge ? 0.0 : ShoulderM };
            double nl = Math.Sqrt(g.Nx[k] * g.Nx[k] + g.Nz[k] * g.Nz[k]);
            if (nl < 1e-9) return null;
            s.Nx = sg * g.Nx[k] / nl; s.Nz = sg * g.Nz[k] / nl;
            s.Dx = s.Nz; s.Dz = -s.Nx;   // left normal n = (-d.z, d.x)  ->  d = (n.z, -n.x)
            s.Len = (s.Cx - s.Px) * s.Dx + (s.Cz - s.Pz) * s.Dz;
            if (s.Len < 0.05) return null;
            s.W = s.Half + s.Sh;
            s.Y0 = (atA ? e.H[0] : e.H[e.H.Length - 1]) + Lift;   // RG-128: the leg's own profile at the joint (interchange legs differ from the node)
            s.Y1 = g.Y[k];
            s.Vx[0] = s.Px - s.Nx * s.W; s.Vz[0] = s.Pz - s.Nz * s.W;
            s.Vx[1] = s.Cx - s.Nx * s.W; s.Vz[1] = s.Cz - s.Nz * s.W;
            s.Vx[2] = s.Cx + s.Nx * s.W; s.Vz[2] = s.Cz + s.Nz * s.W;
            s.Vx[3] = s.Px + s.Nx * s.W; s.Vz[3] = s.Pz + s.Nz * s.W;
            float h = (float)g.Half, shy = (float)g.Y[k] - Lift + ShoulderY;
            Vector3 roadL = Pt(g, k, sg * h, (float)g.Y[k]), roadR = Pt(g, k, -sg * h, (float)g.Y[k]);
            Vector3 shL = s.Sh > 0 ? Pt(g, k, sg * (h + ShoulderM), shy) : roadL, shR = s.Sh > 0 ? Pt(g, k, -sg * (h + ShoulderM), shy) : roadR;
            s.Corners = new[] { shR, roadR, roadL, shL };
            return s;
        }

        // exit distance of the ray node + t * (ux, uz) from the strip (0 when the ray leaves the strip at once)
        static double StripExit(Strip s, double ux, double uz)
        {
            if (ux * s.Dx + uz * s.Dz < -1e-9) return 0.0;
            double best = 0.0;
            for (int q = 0; q < 3; q++)   // the three edges away from the node: node R -> cut R, cut R -> cut L, cut L -> node L
            {
                double ax = s.Vx[q], az = s.Vz[q], ex = s.Vx[q + 1] - ax, ez = s.Vz[q + 1] - az;
                double den = ux * ez - uz * ex;
                if (Math.Abs(den) < 1e-12) continue;
                double wx = ax - s.Px, wz = az - s.Pz;
                double t = (wx * ez - wz * ex) / den, sp = (wx * uz - wz * ux) / den;
                if (sp < -1e-9 || sp > 1 + 1e-9 || t < 0) continue;
                if (t > best) best = t;
            }
            return best;
        }

        static void SegHit(double ax, double az, double bx, double bz, double cx, double cz, double dx, double dz, List<double> outX, List<double> outZ)
        {
            double ex = bx - ax, ez = bz - az, fx = dx - cx, fz = dz - cz, den = ex * fz - ez * fx;
            if (Math.Abs(den) < 1e-12) return;
            double wx = cx - ax, wz = cz - az, t = (wx * fz - wz * fx) / den, u = (wx * ez - wz * ex) / den;
            if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9) return;
            outX.Add(ax + ex * t); outZ.Add(az + ez * t);
        }

        const double CutOverlapM = 0.02;

        void StarPatch(Content c, int node)
        {
            WG.GNode gn = Graph.Nodes[node];
            var strips = new List<Strip>();
            foreach (int ei in incident[node]) { Strip s = MakeStrip(node, ei); if (s != null) strips.Add(s); }   // a nested leg (not cut back) gives none
            if (strips.Count == 0) return;
            double px = gn.P.X, pz = gn.P.Z;
            // breakpoints: quad vertices, the road corners on the cut lines, pairwise intersections of the outer edges
            var bx = new List<double>(); var bz = new List<double>();
            foreach (Strip s in strips)
            {
                for (int q = 0; q < 4; q++) { bx.Add(s.Vx[q]); bz.Add(s.Vz[q]); }
                bx.Add(s.Cx + s.Nx * s.Half); bz.Add(s.Cz + s.Nz * s.Half); bx.Add(s.Cx - s.Nx * s.Half); bz.Add(s.Cz - s.Nz * s.Half);
            }
            for (int i = 0; i < strips.Count; i++)
                for (int j = i + 1; j < strips.Count; j++)
                    for (int qi = 0; qi < 3; qi++)
                        for (int qj = 0; qj < 3; qj++)
                        {
                            Strip a = strips[i], b = strips[j];
                            SegHit(a.Vx[qi], a.Vz[qi], a.Vx[qi + 1], a.Vz[qi + 1], b.Vx[qj], b.Vz[qj], b.Vx[qj + 1], b.Vz[qj + 1], bx, bz);
                        }
            var ang = new List<double>();
            for (int i = 0; i < bx.Count; i++)
            {
                double dx = bx[i] - px, dz = bz[i] - pz;
                if (dx * dx + dz * dz < 1e-10) continue;
                ang.Add(Math.Atan2(dz, dx));
            }
            ang.Sort();
            var boundary = new List<Vector3>(); var owner = new List<Strip>();
            double last = double.NegativeInfinity;
            const double eps = 1e-7;
            foreach (double th in ang)
            {
                if (th - last < 1e-9) continue;
                last = th;
                double ux = Math.Cos(th), uz = Math.Sin(th);
                for (int side = -1; side <= 1; side += 2)   // the boundary may jump at a breakpoint (a strip's range ends there): the value just before, then just after
                {
                    double vx = Math.Cos(th + side * eps), vz = Math.Sin(th + side * eps);
                    double r = 0; Strip own = null;
                    foreach (Strip s in strips)
                    {
                        if (vx * s.Dx + vz * s.Dz < 0) continue;
                        double t = StripExit(s, ux, uz);
                        if (t > r) { r = t; own = s; }
                    }
                    Vector3 p = StarPoint(strips, own, px + ux * r, pz + uz * r, (float)gn.Y + Lift);
                    if (boundary.Count > 0 && (boundary[boundary.Count - 1] - p).sqrMagnitude < 1e-10f) continue;
                    boundary.Add(p); owner.Add(own);
                }
            }
            if (boundary.Count > 1 && (boundary[0] - boundary[boundary.Count - 1]).sqrMagnitude < 1e-10f) { boundary.RemoveAt(boundary.Count - 1); owner.RemoveAt(owner.Count - 1); }
            // outer side of a bend: two neighbouring legs more than 180 deg apart leave a wedge no strip covers (the boundary runs through the node). Close it like
            // a degree-2 mitre: the corner where the two outer shoulder lines meet (wedge <= 60 deg), else the chord between the strips' node corners.
            for (int i = 0; i < boundary.Count && boundary.Count >= 3; i++)
            {
                if (owner[i] != null) continue;
                int ip = (i + boundary.Count - 1) % boundary.Count, inx = (i + 1) % boundary.Count;
                Strip sa = owner[ip], sb = owner[inx];
                if (sa == null || sb == null || sa == sb) continue;
                Vector3 pa = boundary[ip], pb = boundary[inx];
                // lines pa + t * (-da) and pb + u * (-db): back from the node corners, away from the strips
                double ex = -sa.Dx, ez = -sa.Dz, fx = -sb.Dx, fz = -sb.Dz, den = ex * fz - ez * fx;
                double cosGap = -(sa.Dx * sb.Dx + sa.Dz * sb.Dz);   // gap = angle between the legs - 180 deg
                if (Math.Abs(den) > 1e-9 && cosGap >= 0.5)
                {
                    double wx = pb.x - pa.x, wz = pb.z - pa.z, t = (wx * fz - wz * fx) / den;
                    if (t >= 0 && t < 2 * Math.Max(sa.W, sb.W))
                    {
                        boundary[i] = new Vector3((float)(pa.x + ex * t), (pa.y + pb.y) * 0.5f, (float)(pa.z + ez * t));
                        owner[i] = sa;
                        continue;
                    }
                }
                boundary.RemoveAt(i); owner.RemoveAt(i); i--;
            }
            // a boundary point inside a run along one cut line (both neighbours on the same line) is dropped: the patch edge then runs between the ribbon's own corner
            // vertices, so patch and ribbon share the exact float edge (a double-computed point 0.1 mm off that line let seam rays through)
            for (int i = 0; i < boundary.Count && boundary.Count > 3; i++)
            {
                int ip = (i + boundary.Count - 1) % boundary.Count, inx = (i + 1) % boundary.Count;
                foreach (Strip s in strips)
                {
                    if (IsCorner(s, boundary[i]) || !OnCut(s, boundary[i]) || !OnCut(s, boundary[ip]) || !OnCut(s, boundary[inx])) continue;
                    boundary.RemoveAt(i); owner.RemoveAt(i); i--;
                    break;
                }
            }
            // a point left on a cut line that is not a ribbon corner (where another strip's edge leaves the line) is computed in double and cast: it lies up to
            // ~0.5 mm off the ribbon's float edge. Pushed 2 cm past the cut, the patch overlaps the ribbon start there instead of leaving a hairline crack.
            // Save the unpushed boundary so the cut-line skirt check below still recognizes edges along a strip's cut face.
            var origBoundary = new List<Vector3>(boundary);
            for (int i = 0; i < boundary.Count; i++)
                foreach (Strip s in strips)
                {
                    if (IsCorner(s, origBoundary[i]) || !OnCut(s, origBoundary[i])) continue;
                    float cutDy = (!LegacyGeometry && s.Len > 1e-6) ? (float)((s.Y1 - s.Y0) / s.Len * CutOverlapM) : 0f;
                    boundary[i] += new Vector3((float)(s.Dx * CutOverlapM), cutDy, (float)(s.Dz * CutOverlapM));
                    break;
                }
            if (boundary.Count < 3) return;
            var centre = new Vector3((float)px, (float)gn.Y + Lift, (float)pz);
            Vector3 dSlab = Vector3.down * SlabThickM;
            for (int i = 0; i < boundary.Count; i++)
            {
                int inx = (i + 1) % boundary.Count;
                Vector3 a = boundary[i], b = boundary[inx];
                float area = (a.x - centre.x) * (b.z - centre.z) - (a.z - centre.z) * (b.x - centre.x);
                if (Math.Abs(area) < 1e-5f) continue;
                Tri(c, centre, a, b, Vector3.up, Vector2.zero, Vector2.zero, Vector2.zero);
                if (!LegacyGeometry)
                {
                    Tri(c, centre + dSlab, a + dSlab, b + dSlab, Vector3.down, Vector2.zero, Vector2.zero, Vector2.zero);
                    bool onCut = false;
                    Vector3 oa = origBoundary[i], ob = origBoundary[inx];
                    foreach (Strip s in strips) if (OnCut(s, oa) && OnCut(s, ob)) { onCut = true; break; }
                    if (!onCut)
                    {
                        Vector3 outDir = new Vector3((a.x + b.x) * 0.5f - centre.x, 0f, (a.z + b.z) * 0.5f - centre.z);
                        if (outDir.sqrMagnitude > 1e-6f)
                            Quad(c, a, b, b + dSlab, a + dSlab, outDir, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
                    }
                }
            }
            // the fan interpolates between the node and boundary points at shoulder height, so beside a leg it drops under the road corner (up to 9 cm). Each strip's road
            // rectangle (node corners at the leg's own joint height, cut corners = the ribbon's) is laid over the fan: the road surface keeps road height, the fan stays below.
            // RG-130 / RG-217: place node corners at s.Y0 (the leg's own joint height), then conform onto any OTHER steeper sloped leg that holds the corner in plan.
            foreach (Strip s in strips)
            {
                float y0 = (float)s.Y0;
                var nr = new Vector3((float)(s.Px - s.Nx * s.Half), y0, (float)(s.Pz - s.Nz * s.Half));
                var nl = new Vector3((float)(s.Px + s.Nx * s.Half), y0, (float)(s.Pz + s.Nz * s.Half));
                if (!LegacyGeometry) { nr.y = OnSlopedLeg(strips, s, nr, y0); nl.y = OnSlopedLeg(strips, s, nl, y0); }
                Quad(c, nr, s.Corners[1], s.Corners[2], nl, Vector3.up, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            }
            PatchesBuilt++;
        }

        // height of the first OTHER sloped leg's road rectangle (node edge Y0 -> cut edge Y1, linear along the leg) that holds p in plan; fallback when none does
        static float OnSlopedLeg(List<Strip> strips, Strip self, Vector3 p, float fallback)
        {
            foreach (Strip o in strips)
            {
                if (o == self || Math.Abs(o.Y1 - o.Y0) < 0.005) continue;
                double along = (p.x - o.Px) * o.Dx + (p.z - o.Pz) * o.Dz, lat = (p.x - o.Px) * o.Nx + (p.z - o.Pz) * o.Nz;
                if (along >= -1e-6 && along <= o.Len + 1e-6 && Math.Abs(lat) <= o.Half + 1e-6) return (float)(o.Y0 + (o.Y1 - o.Y0) * along / o.Len);
            }
            return fallback;
        }

        static bool IsCorner(Strip s, Vector3 p)
        {
            foreach (Vector3 v in s.Corners) if (v.x == p.x && v.z == p.z) return true;
            return false;
        }

        // within 1 mm of the strip's cut line segment (ribbon corner ShR -> ShL), in plan
        static bool OnCut(Strip s, Vector3 p)
        {
            Vector3 a = s.Corners[0], b = s.Corners[3];
            double ex = b.x - a.x, ez = b.z - a.z, l2 = ex * ex + ez * ez;
            if (l2 < 1e-12) return false;
            double t = ((p.x - a.x) * ex + (p.z - a.z) * ez) / l2;
            if (t < -1e-4 || t > 1 + 1e-4) return false;
            double dx = p.x - (a.x + ex * t), dz = p.z - (a.z + ez * t);
            return dx * dx + dz * dz < 1e-6;
        }

        // a boundary point: a ribbon's own cut corner when it is one (bit-equal, watertight with the ribbon), else the owning strip's height there
        // (its profile from the joint to the cut, the shoulder falling linearly to shoulder height as on the ribbon)
        static Vector3 StarPoint(List<Strip> strips, Strip own, double x, double z, float centreY)
        {
            foreach (Strip s in strips)
                foreach (Vector3 v in s.Corners)
                    if ((v.x - x) * (v.x - x) + (v.z - z) * (v.z - z) < 1e-6) return v;   // 1 mm: float vertices at |x| ~ 5 km have ~0.5 mm resolution
            // on a ribbon's cut line the ribbon's own end height wins over the strip with the larger radius (a crossing leg's profile left 8 cm steps, seed 2 node 209)
            foreach (Strip s in strips) if (OnCut(s, new Vector3((float)x, 0f, (float)z))) { own = s; break; }
            if (own == null) return new Vector3((float)x, centreY, (float)z);
            double a = ((x - own.Px) * own.Dx + (z - own.Pz) * own.Dz) / own.Len;
            if (a < 0) a = 0; else if (a > 1) a = 1;
            double axx = own.Px + (own.Cx - own.Px) * a, axz = own.Pz + (own.Cz - own.Pz) * a;
            double lat = Math.Abs((x - axx) * own.Nx + (z - axz) * own.Nz);
            double y = own.Y0 + (own.Y1 - own.Y0) * a;
            if (own.Sh > 0 && lat > own.Half) y -= Math.Min(1.0, (lat - own.Half) / own.Sh) * (Lift - ShoulderY);
            return new Vector3((float)x, (float)y, (float)z);
        }

        static List<Vector3> Hull(List<Vector3> pts)
        {
            var p = new List<Vector3>(pts);
            p.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.z.CompareTo(b.z));
            var r = new List<Vector3>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = r.Count;
                foreach (Vector3 q in p)
                {
                    while (r.Count >= start + 2 && Cross(r[r.Count - 2], r[r.Count - 1], q) <= 1e-6f) r.RemoveAt(r.Count - 1);
                    r.Add(q);
                }
                r.RemoveAt(r.Count - 1);
                p.Reverse();
            }
            return r;
        }

        static float Cross(Vector3 o, Vector3 a, Vector3 b) { return (a.x - o.x) * (b.z - o.z) - (a.z - o.z) * (b.x - o.x); }

        // Unity front face = cross(b - a, c - a) towards the viewer; `hint` is the side the face must show to
        static void Tri(Content c, Vector3 a, Vector3 b, Vector3 d, Vector3 hint, Vector2 ua, Vector2 ub, Vector2 ud)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, d - a), hint) < 0f) { Vector3 t = b; b = d; d = t; Vector2 tu = ub; ub = ud; ud = tu; }
            int o = c.RoadPos.Count;
            c.RoadPos.Add(a); c.RoadPos.Add(b); c.RoadPos.Add(d);
            Vector3 n = hint.normalized;
            c.RoadNor.Add(n); c.RoadNor.Add(n); c.RoadNor.Add(n);
            c.RoadUv.Add(ua); c.RoadUv.Add(ub); c.RoadUv.Add(ud);
            c.RoadIdx.Add(o); c.RoadIdx.Add(o + 1); c.RoadIdx.Add(o + 2);
        }

        static void Quad(Content c, Vector3 a, Vector3 b, Vector3 d, Vector3 e, Vector3 hint, Vector2 ua, Vector2 ub, Vector2 ud, Vector2 ue)
        {
            Tri(c, a, b, d, hint, ua, ub, ud);
            Tri(c, a, d, e, hint, ua, ud, ue);
        }

        // ------------------------------------------------------------------------------------------------------------------------------ route
        public sealed class RouteInfo
        {
            public List<Vector3> Points = new List<Vector3>();
            public int Junctions, TJunctions, XJunctions, BridgeEdges;
            public double LengthM, BridgeM, FeatureM;
            public string Description = "";
            public List<string> Classes = new List<string>();
        }

        // Dijkstra over the graph. respectOneway: oneway edges only in their direction (the old village / bridge routes); otherwise every edge both ways (feature approach / tail).
        // blocked nodes are never entered (so the tail of a feature route cannot turn back along the approach).
        sealed class Tree { public double[] Dist; public int[] PrevNode, PrevEdge; }

        Tree Dijkstra(int start, bool respectOneway, bool[] blocked)
        {
            int n = Graph.Nodes.Count;
            var t = new Tree { Dist = new double[n], PrevNode = new int[n], PrevEdge = new int[n] };
            var done = new bool[n];
            for (int i = 0; i < n; i++) { t.Dist[i] = double.MaxValue; t.PrevNode[i] = -1; t.PrevEdge[i] = -1; }
            t.Dist[start] = 0;
            for (int iter = 0; iter < n; iter++)
            {
                int u = -1;
                for (int i = 0; i < n; i++) if (!done[i] && t.Dist[i] < double.MaxValue && (u < 0 || t.Dist[i] < t.Dist[u])) u = i;
                if (u < 0) break;
                done[u] = true;
                foreach (int ei in incident[u])
                {
                    WG.GEdge e = Graph.Edges[ei];
                    int v;
                    if (e.A == u) v = e.B; else if (!respectOneway || !e.Oneway) v = e.A; else continue;
                    if (blocked != null && blocked[v]) continue;
                    if (t.Dist[u] + e.LengthM < t.Dist[v]) { t.Dist[v] = t.Dist[u] + e.LengthM; t.PrevNode[v] = u; t.PrevEdge[v] = ei; }
                }
            }
            return t;
        }

        int CityNode()
        {
            int start = 0; double best = double.MaxValue;
            foreach (WG.GNode gn in Graph.Nodes)
            {
                double d = (gn.P.X - Spec.City.X) * (gn.P.X - Spec.City.X) + (gn.P.Z - Spec.City.Z) * (gn.P.Z - Spec.City.Z);
                if (d < best) { best = d; start = gn.Id; }
            }
            return start;
        }

        static List<int> PathTo(Tree t, int root, int target)   // edge ids root -> target
        {
            var path = new List<int>();
            for (int u = target; u != root; u = t.PrevNode[u]) path.Add(t.PrevEdge[u]);
            path.Reverse();
            return path;
        }

        // kind "village": the farthest non-boundary ground node by road distance; "bridge": the farthest boundary node whose shortest path crosses a bridge span.
        int PickTarget(Tree t, int start, string kind)
        {
            int target = -1;
            for (int i = 0; i < t.Dist.Length; i++)
            {
                if (t.Dist[i] == double.MaxValue || i == start) continue;
                WG.GNode gn = Graph.Nodes[i];
                bool ok = kind == "bridge" ? gn.Boundary && PathHasBridge(i, t.PrevNode, t.PrevEdge) : !gn.Boundary && gn.Layer == 0;
                if (ok && (target < 0 || t.Dist[i] > t.Dist[target])) target = i;
            }
            return target;
        }

        // RG-119: the village feature is the junction nearest to the centre of the village that holds the old route's end (the farthest non-boundary ground node,
        // a dead end of ~330 m route in RG-117). The spec carries no village centres, so the centre = mean of the ground junctions (degree >= 3) within 400 m of that end node.
        int VillageCentreNode()
        {
            int start = CityNode();
            int far = PickTarget(Dijkstra(start, true, null), start, "village");
            if (far < 0) return -1;
            WG.V2 e = Graph.Nodes[far].P; double sx = 0, sz = 0; int cnt = 0;
            foreach (WG.GNode gn in Graph.Nodes)
                if (degree[gn.Id] >= 3 && gn.Layer == 0 && !gn.Boundary && WG.V2.Dist(gn.P, e) < 400.0) { sx += gn.P.X; sz += gn.P.Z; cnt++; }
            if (cnt == 0) return far;
            var c = new WG.V2(sx / cnt, sz / cnt);
            int best = far; double bd = double.MaxValue;
            foreach (WG.GNode gn in Graph.Nodes)
                if (degree[gn.Id] >= 3 && gn.Layer == 0 && !gn.Boundary && WG.V2.Dist(gn.P, e) < 400.0 && WG.V2.Dist(gn.P, c) < bd) { bd = WG.V2.Dist(gn.P, c); best = gn.Id; }
            return best;
        }

        public RouteInfo BuildRoute(string kind)
        {
            int start = CityNode();
            Tree t = Dijkstra(start, true, null);
            int target = PickTarget(t, start, kind);
            if (target < 0) return null;
            return RouteFromPath(start, PathTo(t, start, target), kind + " route");
        }

        // the polyline (a point every <= 2.5 m) and the statistics of an edge path that starts at node `start`
        RouteInfo RouteFromPath(int start, List<int> path, string label)
        {
            var r = new RouteInfo();
            int at = start;
            var seen = new HashSet<string>();
            for (int pi = 0; pi < path.Count; pi++)
            {
                WG.GEdge e = Graph.Edges[path[pi]];
                bool fwd = e.A == at;
                int m = e.Pts.Length;
                for (int j = 0; j < m - 1; j++)
                {
                    int i0 = fwd ? j : m - 1 - j, i1 = fwd ? j + 1 : m - 2 - j;
                    double len = WG.V2.Dist(e.Pts[i0], e.Pts[i1]);
                    int steps = Math.Max(1, (int)Math.Ceiling(len / 2.5));
                    for (int s = (pi == 0 && j == 0) ? 0 : 1; s <= steps; s++)   // the first point of every later piece repeats the previous end
                    {
                        double tt = (double)s / steps;
                        r.Points.Add(new Vector3((float)(e.Pts[i0].X + (e.Pts[i1].X - e.Pts[i0].X) * tt), (float)(e.H[i0] + (e.H[i1] - e.H[i0]) * tt + Lift), (float)(e.Pts[i0].Z + (e.Pts[i1].Z - e.Pts[i0].Z) * tt)));
                    }
                }
                int next = fwd ? e.B : e.A;
                r.LengthM += e.LengthM;
                if (seen.Add(e.Class)) r.Classes.Add(e.Class);
                if (e.Span == "bridge") { r.BridgeEdges++; r.BridgeM += e.LengthM; }
                if (pi < path.Count - 1 && degree[next] >= 3) { r.Junctions++; if (degree[next] == 3) r.TJunctions++; else r.XJunctions++; }
                at = next;
            }
            WG.GNode a = Graph.Nodes[start], b = Graph.Nodes[at];
            r.Description = label + ": node " + start + " (" + a.P.X.ToString("F0", CultureInfo.InvariantCulture) + ", " + a.P.Z.ToString("F0", CultureInfo.InvariantCulture) + ") -> node " + at + " (" + b.P.X.ToString("F0", CultureInfo.InvariantCulture) + ", " + b.P.Z.ToString("F0", CultureInfo.InvariantCulture) + ", " + b.Kind + "), "
                + r.LengthM.ToString("F0", CultureInfo.InvariantCulture) + " m, " + path.Count + " edges, " + r.Junctions + " junctions (" + r.TJunctions + " T / " + r.XJunctions + " X+), bridge edges " + r.BridgeEdges + " (" + r.BridgeM.ToString("F0", CultureInfo.InvariantCulture) + " m), classes " + string.Join("+", r.Classes);
            return r;
        }

        // ------------------------------------------------------------------------------------------------------------------------------ features (RG-117)
        // One selection per feature, shared by --worldgen-spawn and --stream-run shots, by rule from the graph (never by coordinates):
        //   t-junction / x-junction / interchange: the node of that kind nearest to the city centre; bridge: the first bridge edge; city: the local edge nearest the origin with >= 4 points;
        //   village: the farthest non-boundary ground node by road distance from the city (the end of the old village route).
        public static readonly string[] FeatureNames = { "bridge", "interchange", "t-junction", "x-junction", "city", "village", "viaduct", "tunnel" };

        public sealed class Feature
        {
            public string Name;
            public int Node = -1, Edge = -1;   // a node feature or an edge feature (Mid = sample index in the middle of the edge)
            public int Mid;
        }

        public Feature FindFeature(string name)
        {
            Func<Func<WG.GNode, bool>, int> nearest = pick =>
            {
                WG.GNode best = null; double bd = 0;
                foreach (WG.GNode gn in Graph.Nodes)
                {
                    if (!pick(gn)) continue;
                    double d = (gn.P.X - Spec.City.X) * (gn.P.X - Spec.City.X) + (gn.P.Z - Spec.City.Z) * (gn.P.Z - Spec.City.Z);
                    if (best == null || d < bd) { best = gn; bd = d; }
                }
                return best == null ? -1 : best.Id;
            };
            var f = new Feature { Name = name };
            switch (name)
            {
                case "t-junction": f.Node = nearest(gn => degree[gn.Id] == 3 && !gn.Boundary && gn.Kind == WG.NodeKind.Junction); break;
                case "x-junction": f.Node = nearest(gn => degree[gn.Id] == 4 && gn.Kind == WG.NodeKind.Junction); break;
                case "interchange": f.Node = nearest(gn => gn.Kind == WG.NodeKind.Interchange); break;
                case "bridge":   // RG-119: a crossing bridge (Layer 1); a viaduct (Layer 0) is its own feature
                    foreach (WG.GEdge e in Graph.Edges) if (e.Span == "bridge" && e.Layer == 1 && e.Pts.Length >= 3) { f.Edge = e.Id; f.Mid = e.Pts.Length / 2; break; }
                    break;
                case "viaduct":   // the longest Layer-0 bridge span
                {
                    double best = 0;
                    foreach (WG.GEdge e in Graph.Edges) if (e.Span == "bridge" && e.Layer == 0 && e.Pts.Length >= 3 && e.LengthM > best) { best = e.LengthM; f.Edge = e.Id; f.Mid = e.Pts.Length / 2; }
                    break;
                }
                case "tunnel":   // RG-120: the longest tunnel edge; the ride starts 250-400 m before its first portal on the ground side
                {
                    double best = 0;
                    foreach (WG.GEdge e in Graph.Edges) if (e.Span == "tunnel" && e.Pts.Length >= 3 && e.LengthM > best) { best = e.LengthM; f.Edge = e.Id; f.Mid = e.Pts.Length / 2; }
                    break;
                }
                case "city":
                {
                    double sd = double.MaxValue;
                    foreach (WG.GEdge e in Graph.Edges)
                    {
                        if (e.Class != "local" || e.Pts.Length < 4) continue;
                        WG.V2 mid = e.Pts[e.Pts.Length / 2];
                        double d = mid.X * mid.X + mid.Z * mid.Z;
                        if (d < sd) { sd = d; f.Edge = e.Id; f.Mid = e.Pts.Length / 2; }
                    }
                    break;
                }
                case "village":
                {
                    f.Node = VillageCentreNode();
                    break;
                }
                default: return null;
            }
            return f.Node < 0 && f.Edge < 0 ? null : f;
        }

        // Route for a feature spawn: from a node 250-400 m (road distance, closest to 325 m) before the feature, through it, on to the farthest node reachable without turning back.
        // Oneway flags are ignored (no traffic yet; the car is the only user). FeatureM = route metres at the feature (the edge middle for an edge feature).
        // the node 250-400 m (road distance + lead0) before the feature, closest to 325 m; the entrance node itself when nothing qualifies
        int ApproachNode(int inNode, int outNode, double lead0, out Tree ta)
        {
            var blockedA = new bool[Graph.Nodes.Count];
            if (outNode != inNode) blockedA[outNode] = true;
            ta = Dijkstra(inNode, false, blockedA);
            int s = -1;
            for (int i = 0; i < ta.Dist.Length; i++)
            {
                if (ta.Dist[i] == double.MaxValue) continue;
                double lead = ta.Dist[i] + lead0;
                if (lead > 400.0) continue;
                bool inRange = lead >= 250.0;
                bool sInRange = s >= 0 && ta.Dist[s] + lead0 >= 250.0;
                double score = Math.Abs(lead - 325.0);
                if (s < 0 || (inRange && !sInRange) || (inRange == sInRange && (inRange ? score < Math.Abs(ta.Dist[s] + lead0 - 325.0) : lead > ta.Dist[s] + lead0))) s = i;
            }
            return s < 0 ? inNode : s;
        }

        // RG-148 (G4): ride on a fixed node pair, e.g. --worldgen-spawn node:913 --worldgen-route-to 949 (the RG-146 test tile). Shortest road path start -> target;
        // without a target the route goes on to the farthest reachable node. Oneway flags are ignored (as in the feature routes).
        public RouteInfo BuildNodeRoute(int startNode, int targetNode, List<string> notes)
        {
            int n = Graph.Nodes.Count;
            if (startNode < 0 || startNode >= n) { notes.Add("spawn node:" + startNode + ": no such node (graph has " + n + " nodes)"); return null; }
            if (targetNode >= n) { notes.Add("route target " + targetNode + ": no such node (graph has " + n + " nodes)"); return null; }
            Tree t = Dijkstra(startNode, false, null);
            int to = targetNode;
            if (to < 0) { to = startNode; for (int i = 0; i < n; i++) if (t.Dist[i] != double.MaxValue && t.Dist[i] > t.Dist[to]) to = i; }
            if (to == startNode || t.Dist[to] == double.MaxValue) { notes.Add("spawn node:" + startNode + ": no road path to node " + to); return null; }
            var path = PathTo(t, startNode, to);
            RouteInfo r = RouteFromPath(startNode, path, "spawn node:" + startNode);
            r.FeatureM = 0.0;
            return r;
        }

        public RouteInfo BuildFeatureRoute(string name, List<string> notes)
        {
            Feature f = FindFeature(name);
            if (f == null) { notes.Add("spawn " + name + ": no such feature in this graph"); return null; }
            int inNode, outNode; double lead0 = 0; var through = new List<int>();
            int s = -1; Tree ta = null;
            if (f.Edge >= 0)
            {
                WG.GEdge fe = Graph.Edges[f.Edge];
                inNode = fe.A; outNode = fe.B; lead0 = fe.LengthM * 0.5 > 400.0 ? 0.0 : fe.LengthM * 0.5; through.Add(fe.Id);   // RG-119: an edge longer than 800 m (a viaduct) is the feature at its START: the ride begins 250-400 m before the entrance
            }
            else inNode = outNode = f.Node;
            s = ApproachNode(inNode, outNode, lead0, out ta);
            if (f.Edge >= 0 && ta.Dist[s] + lead0 < 250.0)
            {
                // RG-119: too little road before this end (seed 1: a tunnel precedes the viaduct): try the other direction of the edge
                Tree tb2; int s2 = ApproachNode(outNode, inNode, lead0, out tb2);
                if (tb2.Dist[s2] + lead0 > ta.Dist[s] + lead0) { int t = inNode; inNode = outNode; outNode = t; s = s2; ta = tb2; }
            }
            var path = PathTo(ta, inNode, s); path.Reverse();   // s -> inNode
            var onApproach = new bool[Graph.Nodes.Count];
            for (int u = s; u != inNode; u = ta.PrevNode[u]) onApproach[u] = true;
            onApproach[inNode] = true;
            double approachM = ta.Dist[s];
            path.AddRange(through);
            var blockedB = new bool[Graph.Nodes.Count];
            for (int i = 0; i < blockedB.Length; i++) blockedB[i] = onApproach[i] && i != outNode;
            Tree tb = Dijkstra(outNode, false, blockedB);
            int far = outNode;
            for (int i = 0; i < tb.Dist.Length; i++) if (tb.Dist[i] != double.MaxValue && tb.Dist[i] > tb.Dist[far]) far = i;
            path.AddRange(PathTo(tb, outNode, far));
            RouteInfo r = RouteFromPath(s, path, "spawn " + name);
            r.FeatureM = approachM + lead0;
            r.Description += "; feature at route " + r.FeatureM.ToString("F0", CultureInfo.InvariantCulture) + " m";
            if (r.LengthM < 2000.0) notes.Add("spawn " + name + ": route only " + r.LengthM.ToString("F0", CultureInfo.InvariantCulture) + " m (< 2 km: graph has no longer path)");
            if (approachM + lead0 < 250.0) notes.Add("spawn " + name + ": only " + (approachM + lead0).ToString("F0", CultureInfo.InvariantCulture) + " m of road before the feature");
            return r;
        }

        // ------------------------------------------------------------------------------------------------------------------------------ shot poses (--stream-run shots)
        // each pose: name, camera position, target; the features come from FindFeature (the same selection as --worldgen-spawn), so the same seed gives the same shots
        public List<KeyValuePair<string, Vector3[]>> ShotPoses(List<string> notes)
        {
            var r = new List<KeyValuePair<string, Vector3[]>>();
            Action<string, string> junction = (name, feature) =>
            {
                Feature f = FindFeature(feature);
                if (f == null || f.Node < 0) { notes.Add("shot " + name + ": no such node in this graph"); return; }
                WG.GNode best = Graph.Nodes[f.Node];
                WG.GEdge e = Graph.Edges[incident[best.Id][0]];
                int k = Math.Min(3, e.Pts.Length - 1);
                WG.V2 leg = (e.A == best.Id ? e.Pts[k] : e.Pts[e.Pts.Length - 1 - k]) - best.P;
                leg = leg.Unit;
                var c = new Vector3((float)(best.P.X + leg.X * 35), (float)best.Y + 7f, (float)(best.P.Z + leg.Z * 35));
                r.Add(new KeyValuePair<string, Vector3[]>(name, new[] { c, new Vector3((float)best.P.X, (float)best.Y, (float)best.P.Z) }));
                notes.Add("shot " + name + ": node " + best.Id + " at (" + best.P.X.ToString("F0", CultureInfo.InvariantCulture) + ", " + best.P.Z.ToString("F0", CultureInfo.InvariantCulture) + "), " + degree[best.Id] + " legs");
            };
            junction("t-junction", "t-junction");
            junction("x-junction", "x-junction");
            junction("interchange-node", "interchange");
            Feature fb = FindFeature("bridge");
            if (fb != null)
            {
                WG.GEdge bridge = Graph.Edges[fb.Edge];
                int m = fb.Mid;
                WG.V2 p = bridge.Pts[m], t = (bridge.Pts[Math.Min(m + 1, bridge.Pts.Length - 1)] - bridge.Pts[Math.Max(m - 1, 0)]).Unit;
                float y = (float)bridge.H[m];
                r.Add(new KeyValuePair<string, Vector3[]>("bridge-on-deck", new[] { new Vector3((float)(p.X - t.X * 30), y + 4f, (float)(p.Z - t.Z * 30)), new Vector3((float)(p.X + t.X * 30), y, (float)(p.Z + t.Z * 30)) }));
                r.Add(new KeyValuePair<string, Vector3[]>("bridge-from-below", new[] { new Vector3((float)(p.X - t.Z * 22), GroundY(p.X - t.Z * 22, p.Z + t.X * 22) + 1.7f, (float)(p.Z + t.X * 22)), new Vector3((float)p.X, y - 0.6f, (float)p.Z) }));
                r.Add(new KeyValuePair<string, Vector3[]>("bridge-side", new[] { new Vector3((float)(p.X - t.Z * 70 - t.X * 30), y + 12f, (float)(p.Z + t.X * 70 - t.Z * 30)), new Vector3((float)p.X, y, (float)p.Z) }));
                // RG-117: the span end seen from the road beyond it (open box end before fix A)
                WG.V2 pe = bridge.Pts[bridge.Pts.Length - 1], te = (bridge.Pts[bridge.Pts.Length - 1] - bridge.Pts[bridge.Pts.Length - 3]).Unit;
                float ye = (float)bridge.H[bridge.H.Length - 1];
                r.Add(new KeyValuePair<string, Vector3[]>("bridge-end", new[] { new Vector3((float)(pe.X + te.X * 14 - te.Z * 9), Mathf.Max(ye - 4f, GroundY(pe.X + te.X * 14 - te.Z * 9, pe.Z + te.Z * 14 + te.X * 9) + 1.2f), (float)(pe.Z + te.Z * 14 + te.X * 9)), new Vector3((float)pe.X, ye - 0.3f, (float)pe.Z) }));
                notes.Add("shot bridge: edge " + bridge.Id + " " + bridge.Class + ", deck y " + y.ToString("F1", CultureInfo.InvariantCulture) + " at (" + p.X.ToString("F0", CultureInfo.InvariantCulture) + ", " + p.Z.ToString("F0", CultureInfo.InvariantCulture) + ")");
            }
            Feature fv = FindFeature("viaduct");
            if (fv != null)
            {
                WG.GEdge via = Graph.Edges[fv.Edge];
                int m = fv.Mid;
                WG.V2 p = via.Pts[m], t = (via.Pts[Math.Min(m + 1, via.Pts.Length - 1)] - via.Pts[Math.Max(m - 1, 0)]).Unit;
                float y = (float)via.H[m];
                double bx = p.X - t.Z * 160, bz = p.Z + t.X * 160;
                r.Add(new KeyValuePair<string, Vector3[]>("viaduct-side", new[] { new Vector3((float)bx, Mathf.Max(GroundY(bx, bz) + 3f, y - 15f), (float)bz), new Vector3((float)p.X, y, (float)p.Z) }));
                // RG-120: a pier close-up: 14 m beside the deck, eye height over the ground, looking at the deck underside
                double px2 = p.X - t.Z * 14, pz2 = p.Z + t.X * 14;
                r.Add(new KeyValuePair<string, Vector3[]>("viaduct-pier", new[] { new Vector3((float)px2, GroundY(px2, pz2) + 1.7f, (float)pz2), new Vector3((float)(p.X - t.Z * 5), y - 1.5f, (float)(p.Z + t.X * 5)) }));
                notes.Add("shot viaduct: edge " + via.Id + ", " + via.LengthM.ToString("F0", CultureInfo.InvariantCulture) + " m, deck y " + y.ToString("F1", CultureInfo.InvariantCulture) + " at (" + p.X.ToString("F0", CultureInfo.InvariantCulture) + ", " + p.Z.ToString("F0", CultureInfo.InvariantCulture) + ")");
            }
            Feature ft = FindFeature("tunnel");
            if (ft != null)
            {
                // RG-120: the portal from the ground side (35 m before it, 5 m above the road), and the inside 40 m behind the portal looking along the tube
                WG.GEdge tun = Graph.Edges[ft.Edge];
                int m = Math.Min(3, tun.Pts.Length - 1);
                WG.V2 p = tun.Pts[0], t = (tun.Pts[m] - tun.Pts[0]).Unit;
                float y = (float)tun.H[0];
                r.Add(new KeyValuePair<string, Vector3[]>("tunnel", new[] { new Vector3((float)(p.X - t.X * 35), y + 5f, (float)(p.Z - t.Z * 35)), new Vector3((float)(p.X + t.X * 6), y + 3f, (float)(p.Z + t.Z * 6)) }));
                WG.V2 pi = p + t * 40.0; int mi = 0; double acc = 0;
                for (int i = 1; i < tun.Pts.Length; i++) { acc += WG.V2.Dist(tun.Pts[i], tun.Pts[i - 1]); if (acc >= 40.0) { mi = i; break; } }
                float yi = mi > 0 ? (float)tun.H[mi] : y;
                r.Add(new KeyValuePair<string, Vector3[]>("tunnel-inside", new[] { new Vector3((float)pi.X, yi + 1.5f, (float)pi.Z), new Vector3((float)(pi.X + t.X * 80), yi + 2.5f, (float)(pi.Z + t.Z * 80)) }));
                WG.V2 sd = new WG.V2(-t.Z, t.X);
                r.Add(new KeyValuePair<string, Vector3[]>("tunnel-top", new[] { new Vector3((float)(p.X - t.X * 14 + sd.X * 4), y + 28f, (float)(p.Z - t.Z * 14 + sd.Z * 4)), new Vector3((float)(p.X + t.X * 6), y, (float)(p.Z + t.Z * 6)) }));
                r.Add(new KeyValuePair<string, Vector3[]>("tunnel-side", new[] { new Vector3((float)(p.X + t.X * 6 + sd.X * 40), y + 9f, (float)(p.Z + t.Z * 6 + sd.Z * 40)), new Vector3((float)(p.X + t.X * 6), y + 2f, (float)(p.Z + t.Z * 6)) }));
                notes.Add("shot tunnel: edge " + tun.Id + " " + tun.Class + ", " + tun.LengthM.ToString("F0", CultureInfo.InvariantCulture) + " m, portal y " + y.ToString("F1", CultureInfo.InvariantCulture) + " at (" + p.X.ToString("F0", CultureInfo.InvariantCulture) + ", " + p.Z.ToString("F0", CultureInfo.InvariantCulture) + ")");
            }
            if (TerrainOn && Spec.Terrain.HasMountain)
            {
                // RG-119 ridge: from the city edge towards the nearest point of the ridge band, at eye height; the target is the ridge centre line at its own height
                WG.V2 a = Spec.Terrain.MountainA, b = Spec.Terrain.MountainB, ab = b - a;
                double tt = Math.Max(0, Math.Min(1, ((Spec.City.X - a.X) * ab.X + (Spec.City.Z - a.Z) * ab.Z) / (ab.X * ab.X + ab.Z * ab.Z)));
                var q = new WG.V2(a.X + ab.X * tt, a.Z + ab.Z * tt);
                float qh = GroundY(q.X, q.Z);
                for (int i = 0; i <= 100; i++)   // the highest point of the centre line within 2 km of the nearest point: the view should show the ridge, not a dip
                {
                    var c = new WG.V2(a.X + ab.X * i / 100.0, a.Z + ab.Z * i / 100.0);
                    float ch = GroundY(c.X, c.Z);
                    if (WG.V2.Dist(c, q) < 2000.0 && ch > qh) { qh = ch; q = c; }
                }
                WG.V2 dir = (q - Spec.City).Unit;
                double ex = Spec.City.X + dir.X * Spec.CityRadiusM, ez = Spec.City.Z + dir.Z * Spec.CityRadiusM;
                r.Add(new KeyValuePair<string, Vector3[]>("ridge", new[] { new Vector3((float)ex, GroundY(ex, ez) + 2f, (float)ez), new Vector3((float)q.X, qh, (float)q.Z) }));
                notes.Add("shot ridge: from (" + ex.ToString("F0", CultureInfo.InvariantCulture) + ", " + ez.ToString("F0", CultureInfo.InvariantCulture) + ") towards the ridge centre (" + q.X.ToString("F0", CultureInfo.InvariantCulture) + ", " + q.Z.ToString("F0", CultureInfo.InvariantCulture) + "), height " + qh.ToString("F0", CultureInfo.InvariantCulture) + " m");
            }
            Feature fc = FindFeature("city");
            if (fc != null)
            {
                WG.GEdge street = Graph.Edges[fc.Edge];
                int m = fc.Mid;
                WG.V2 p = street.Pts[m], t = (street.Pts[m + 1] - street.Pts[m - 1]).Unit;
                r.Add(new KeyValuePair<string, Vector3[]>("city-street", new[] { new Vector3((float)(p.X - t.X * 18), (float)street.H[m] + 3f, (float)(p.Z - t.Z * 18)), new Vector3((float)(p.X + t.X * 30), (float)street.H[m], (float)(p.Z + t.Z * 30)) }));
            }
            WG.GEdge curve = null; int ci = 0; double cmax = 0;
            foreach (WG.GEdge e in Graph.Edges)
            {
                if (e.Class != "primary") continue;
                for (int i = 2; i < e.Pts.Length - 2; i++) if (Math.Abs(e.Curv[i]) > cmax) { cmax = Math.Abs(e.Curv[i]); curve = e; ci = i; }
            }
            if (curve != null)
            {
                WG.V2 p = curve.Pts[ci], t = (curve.Pts[ci + 1] - curve.Pts[ci - 1]).Unit, back = curve.Pts[Math.Max(ci - 2, 0)];
                r.Add(new KeyValuePair<string, Vector3[]>("primary-curve", new[] { new Vector3((float)back.X, (float)curve.H[ci] + 4f, (float)back.Z), new Vector3((float)(p.X + t.X * 25), (float)curve.H[ci], (float)(p.Z + t.Z * 25)) }));
                notes.Add("shot primary-curve: edge " + curve.Id + " sample " + ci + ", radius " + (1.0 / cmax).ToString("F0", CultureInfo.InvariantCulture) + " m");
            }
            return r;
        }

        bool PathHasBridge(int node, int[] prevNode, int[] prevEdge)
        {
            for (int u = node; prevNode[u] >= 0; u = prevNode[u]) if (Graph.Edges[prevEdge[u]].Span == "bridge") return true;
            return false;
        }
    }

    public sealed class WorldGenSectorSource : ISectorSource
    {
        public readonly WorldGenMap World;
        public SourceCounters Counters { get; private set; }
        public SectorMap Map { get { return World.Map; } }
        public bool DestroyImmediately { get; set; }
        public int DrawCallsInViewMax, TrianglesInViewMax;

        readonly Transform parent;
        readonly Material groundMat, roadMat, tunnelMat, lampMat, bridgeMat;
        Light[] lampLights; const int LampLights = 4; const float LampRangeM = 150f;
        readonly Dictionary<SectorId, Loaded> loaded = new Dictionary<SectorId, Loaded>();
        readonly Dictionary<Collider, SectorId> colliderSector = new Dictionary<Collider, SectorId>();
        readonly HashSet<Collider> roadColliders = new HashSet<Collider>();
        readonly SortedDictionary<SectorId, ulong> builtHashes = new SortedDictionary<SectorId, ulong>();
        readonly Plane[] planes = new Plane[6];
        // RG-119: far ring of coarse ground (null on a flat spec or with FarRadiusM = 0); the tile build time of every near sector (worker thread, ms)
        public static float FarRadiusM = 4000f;
        public static bool CheckGroundOn;
        public readonly double[] StageSumMs = new double[8], StageMaxMs = new double[8]; public readonly int[] StageCount = new int[8];   // RG-119: main-thread cost per job stage (0 roads, 1 ground mesh, 2 road mesh, 3 ground collider, 4 road collider)
        public int SeamNodes, SeamHairpins; public float SeamMax; public string SeamWorst = "";
        public int CheckSamples, CheckOverGround, CheckOverBridge; public float CheckMaxOver; public string CheckWorst = "";
        public FarRing Far;
        public WorldGenScatter Scatter;   // RG-154: null unless --worldgen-scatter 1 (EnableScatter)
        public void EnableScatter(WG.ScatterModel model, List<WG.SettlementInfo> settlements) { Scatter = new WorldGenScatter(model); Scatter.Prewarm(settlements); }
        public readonly List<double> GroundTileMs = new List<double>();
        readonly Dictionary<SectorId, Task<WorldGenMap.GroundData>> groundCache = new Dictionary<SectorId, Task<WorldGenMap.GroundData>>();
        readonly List<SectorId> cacheDrop = new List<SectorId>();
        public int PrefetchHits, PrefetchMisses; Vector3 lastCam; public readonly List<string> MissLog = new List<string>();
        public static float PrefetchRadiusM = 950f;

        Task<WorldGenMap.GroundData> TakeGround(SectorId id)
        {
            Task<WorldGenMap.GroundData> t;
            if (groundCache.TryGetValue(id, out t)) { groundCache.Remove(id); PrefetchHits++; return t; }
            PrefetchMisses++;
            if (MissLog.Count < 12) { float cs = WorldGenMap.CellSize; MissLog.Add("miss " + id + " frame " + Time.frameCount + " dist " + Mathf.Sqrt(((id.X + 0.5f) * cs - lastCam.x) * ((id.X + 0.5f) * cs - lastCam.x) + ((id.Z + 0.5f) * cs - lastCam.z) * ((id.Z + 0.5f) * cs - lastCam.z)).ToString("F0") + " cache " + groundCache.Count); }
            var w = World;
            return Task.Run(() => w.BuildGround(id));
        }

        // all tiles within radiusM of c at once (start of a run, shots): the thread pool works on them in parallel while the main thread builds the first sectors
        public void PrefetchAround(Vector3 c, float radiusM)
        {
            if (!World.TerrainOn) return;
            float cs = WorldGenMap.CellSize; SectorInfo sinfo;
            int ring = Mathf.CeilToInt(radiusM / cs) + 1, cx = Mathf.FloorToInt(c.x / cs), cz = Mathf.FloorToInt(c.z / cs);
            for (int dz = -ring; dz <= ring; dz++)
                for (int dx = -ring; dx <= ring; dx++)
                {
                    var id = new SectorId(cx + dx, cz + dz);
                    float ex = (id.X + 0.5f) * cs - c.x, ez = (id.Z + 0.5f) * cs - c.z;
                    if (ex * ex + ez * ez > radiusM * radiusM || loaded.ContainsKey(id) || groundCache.ContainsKey(id) || !World.Map.TryGet(id, out sinfo)) continue;
                    var w = World; groundCache[id] = Task.Run(() => w.BuildGround(id));
                }
        }

        // tile data of the sectors around the camera is computed ahead on the thread pool (a few per frame, nearest first), so a sector job finds it ready
        void Prefetch(Vector3 c)
        {
            if (!World.TerrainOn || PrefetchRadiusM <= 0f) return;
            lastCam = c;
            float cs = WorldGenMap.CellSize;
            int ring = Mathf.CeilToInt(PrefetchRadiusM / cs) + 1, cx = Mathf.FloorToInt(c.x / cs), cz = Mathf.FloorToInt(c.z / cs);
            int started = 0; SectorInfo sinfo;
            for (int r = 0; r <= ring && started < 3; r++)
                for (int dz = -r; dz <= r && started < 3; dz++)
                    for (int dx = -r; dx <= r && started < 3; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != r) continue;
                        var id = new SectorId(cx + dx, cz + dz);
                        float ex = (id.X + 0.5f) * cs - c.x, ez = (id.Z + 0.5f) * cs - c.z;
                        if (ex * ex + ez * ez > PrefetchRadiusM * PrefetchRadiusM || loaded.ContainsKey(id) || groundCache.ContainsKey(id) || !World.Map.TryGet(id, out sinfo)) continue;
                        var w = World; groundCache[id] = Task.Run(() => w.BuildGround(id)); started++;
                    }
            cacheDrop.Clear();
            foreach (SectorId id in groundCache.Keys)
            {
                float ex = (id.X + 0.5f) * cs - c.x, ez = (id.Z + 0.5f) * cs - c.z;
                if (loaded.ContainsKey(id) || ex * ex + ez * ez > (PrefetchRadiusM + 400f) * (PrefetchRadiusM + 400f)) cacheDrop.Add(id);
            }
            foreach (SectorId id in cacheDrop) groundCache.Remove(id);
        }
        void Kill(UnityEngine.Object o) { if (DestroyImmediately) UnityEngine.Object.DestroyImmediate(o); else UnityEngine.Object.Destroy(o); }

        sealed class Loaded
        {
            public GameObject root;
            public Mesh ground, road;
            public MeshCollider groundCol, roadCol;
            public Bounds bounds;
            public int roadTris, groundTris;
            public List<Mesh> structMeshes = new List<Mesh>(); public List<MeshCollider> structCols = new List<MeshCollider>(); public List<Mesh> structColMesh = new List<Mesh>();   // RG-120: tunnel / bridge structures
        }

        public WorldGenSectorSource(WorldGenMap world, Transform parent)
        {
            World = world; this.parent = parent; Counters = new SourceCounters();
            groundMat = Make(new Color(0.30f, 0.40f, 0.22f));
            WorldGenGround.Apply(groundMat);   // RG-148: T1 texture variant, no-op without --worldgen-ground-tex
            roadMat = Make(new Color(0.18f, 0.18f, 0.19f));
            tunnelMat = Make(new Color(0.42f, 0.42f, 0.43f));
            bridgeMat = Make(new Color(0.55f, 0.55f, 0.53f));
            lampMat = Make(new Color(0.9f, 0.85f, 0.7f)); lampMat.EnableKeyword("_EMISSION"); lampMat.SetColor("_EmissionColor", new Color(2.2f, 1.9f, 1.4f)); lampMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            if (world.TerrainOn && FarRadiusM > 0f) Far = new FarRing(world, parent, groundMat, FarRadiusM, id => loaded.ContainsKey(id));
        }

        static Material Make(Color col)
        {
            Material t = Resources.Load<Material>("Kn5/Kn5_Opaque");
            var m = new Material(t) { name = "worldgen" };
            m.color = col;
            return m;
        }

        // hash of the road meshes of every sector built so far (vertex positions in mm), folded in SectorId order: independent of the build order and of reloads
        public ulong RoadMeshHash()
        {
            ulong h = 14695981039346656037UL;
            unchecked { foreach (KeyValuePair<SectorId, ulong> kv in builtHashes) { h = (h ^ (ulong)(long)kv.Key.X) * 1099511628211UL; h = (h ^ (ulong)(long)kv.Key.Z) * 1099511628211UL; h = (h ^ kv.Value) * 1099511628211UL; } }
            return h;
        }
        public int HashedSectors { get { return builtHashes.Count; } }

        public ISectorJob Begin(SectorId id) { return new Job(this, id); }

        sealed class Job : ISectorJob
        {
            readonly WorldGenSectorSource s; readonly SectorId id;
            int stage; WorldGenMap.Content c; Loaded l; bool scatterDone;
            Task<WorldGenMap.GroundData> groundTask; WorldGenMap.GroundData gd; Task bakeTask; long waitStart;
            public Job(WorldGenSectorSource s, SectorId id)
            {
                this.s = s; this.id = id;
                if (s.World.TerrainOn) groundTask = s.TakeGround(id);   // RG-119: tile data off the main thread (usually prefetched by Draw)
            }

            public bool Step()
            {
                int st = stage; long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool done = StepCore();
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (st < s.StageSumMs.Length) { s.StageSumMs[st] += ms; s.StageCount[st]++; if (ms > s.StageMaxMs[st]) s.StageMaxMs[st] = ms; }
                return done;
            }

            // RG-120: tunnel tube / bridge piers + railing as their own mesh (+ collider assigned in the last stage, like the road)
            void MakeStruct(WorldGenMap.Buf b, string name, Material mat, bool collide)
            {
                if (b.Idx.Count == 0) return;
                var m = new Mesh { name = name + " " + id, indexFormat = b.Pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(b.Pos); m.SetNormals(b.Nor); m.SetUVs(0, b.Uv); m.SetIndices(b.Idx, MeshTopology.Triangles, 0);
                m.RecalculateBounds();
                l.bounds.Encapsulate(m.bounds);
                var go = new GameObject(name); go.transform.SetParent(l.root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true;
                l.structMeshes.Add(m);
                if (collide)
                {
                    var mc = go.AddComponent<MeshCollider>();
                    var tag = go.AddComponent<SurfaceTag>(); tag.kind = SurfaceKind.Concrete; tag.frictionScale = 0.8f; tag.rollingResistance = 0.02f;
                    l.structCols.Add(mc); l.structColMesh.Add(m);
                    s.Counters.collisionTrianglesBuilt += b.Idx.Count / 3;
                }
                s.Counters.meshesBuilt++; s.Counters.trianglesBuilt += b.Idx.Count / 3; l.roadTris += b.Idx.Count / 3;
            }

            bool StepCore()
            {
                if (stage == 1 && s.Scatter != null && !scatterDone) { scatterDone = true; c.Scatter = s.Scatter.Place(id); return false; }   // RG-154: placement in its own pump step (the pump budget is checked between steps)
                switch (stage++)
                {
                    case 0:   // pure data
                    {
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        c = s.World.BuildSector(id);
                        s.Counters.contentGenerationMs += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                        l = new Loaded { root = new GameObject("Sector " + id) };
                        l.root.transform.SetParent(s.parent, false);
                        return false;
                    }
                    case 1:   // ground mesh
                    {
                        if (groundTask != null)
                        {
                            if (!groundTask.IsCompleted) { stage--; return false; }   // the pump retries until its budget is spent
                            if (groundTask.IsFaulted) throw groundTask.Exception;
                            gd = groundTask.Result;
                            c.GroundPos = gd.Pos; c.GroundNor = gd.Nor; c.GroundUv = gd.Uv; c.GroundIdx = gd.Idx;
                            s.GroundTileMs.Add(gd.Ms);
                            if (CheckGroundOn)   // RG-119 --worldgen-check-ground 1
                            {
                                WorldGenMap.GroundCheckResult cr = s.World.CheckGround(id, gd);
                                s.CheckSamples += cr.Samples; s.CheckOverGround += cr.OverGround; s.CheckOverBridge += cr.OverBridge;
                                if (cr.MaxOver > s.CheckMaxOver) { s.CheckMaxOver = cr.MaxOver; s.CheckWorst = cr.Worst; }
                            }
                        }
                        if (CheckGroundOn)   // RG-119 rework 1: seam check also on the flat spec (no ground task there)
                        {
                            WorldGenMap.SeamResult sr = s.World.SeamCheck(id);
                            s.SeamNodes += sr.Nodes; s.SeamHairpins += sr.Hairpins;
                            if (sr.Max > s.SeamMax) { s.SeamMax = sr.Max; s.SeamWorst = sr.Worst; }
                        }
                        if (gd != null)
                        {
                            // terrain tile: one interleaved vertex buffer + 16-bit index buffer prepared on the worker, bounds known (RG-119: the generic SetVertices / SetNormals / SetUVs / RecalculateBounds path cost ~3 ms)
                            var fl = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
                            l.ground = new Mesh { name = "ground " + id };
                            l.ground.SetVertexBufferParams(gd.Verts.Length, new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3), new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3), new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
                            l.ground.SetVertexBufferData(gd.Verts, 0, 0, gd.Verts.Length, 0, fl);
                            l.ground.SetIndexBufferParams(gd.Idx16.Length, IndexFormat.UInt16);
                            l.ground.SetIndexBufferData(gd.Idx16, 0, 0, gd.Idx16.Length, fl);
                            l.ground.subMeshCount = 1;
                            l.ground.SetSubMesh(0, new SubMeshDescriptor(0, gd.Idx16.Length, MeshTopology.Triangles) { bounds = gd.Box, firstVertex = 0, vertexCount = gd.Verts.Length }, fl);
                            l.ground.bounds = gd.Box;
                        }
                        else
                        {
                            l.ground = new Mesh { name = "ground " + id };
                            l.ground.SetVertices(c.GroundPos); l.ground.SetNormals(c.GroundNor); l.ground.SetUVs(0, c.GroundUv); l.ground.SetIndices(c.GroundIdx, MeshTopology.Triangles, 0);
                            l.ground.RecalculateBounds();
                        }
                        l.bounds = l.ground.bounds;
                        var go = new GameObject("Ground"); go.transform.SetParent(l.root.transform, false);
                        l.groundCol = go.AddComponent<MeshCollider>();   // RG-119: BEFORE the MeshFilter gets its mesh, or Unity cooks the 8k-triangle tile right here (~2.5 ms); the baked mesh is assigned in stage 3
                        go.AddComponent<MeshFilter>().sharedMesh = l.ground;
                        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = s.groundMat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true;
                        var tag = go.AddComponent<SurfaceTag>(); tag.kind = SurfaceKind.Grass; tag.frictionScale = 0.6f; tag.rollingResistance = 0.08f;
                        int gt = c.GroundIdx.Length / 3;
                        s.Counters.meshesBuilt++; s.Counters.trianglesBuilt += gt; l.groundTris = gt;
                        if (gd != null) { int mid = l.ground.GetInstanceID(); bakeTask = Task.Run(() => UnityEngine.Physics.BakeMesh(mid, false)); }   // collider cooking off the main thread
                        return false;
                    }
                    case 2:   // road mesh (before the ground collider: the bake runs meanwhile)
                    {
                        if (c.RoadIdx.Count == 0) return false;
                        l.road = new Mesh { name = "road " + id, indexFormat = c.RoadPos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                        l.road.SetVertices(c.RoadPos); l.road.SetNormals(c.RoadNor); l.road.SetUVs(0, c.RoadUv); l.road.SetIndices(c.RoadIdx, MeshTopology.Triangles, 0);
                        l.road.RecalculateBounds();
                        l.bounds.Encapsulate(l.road.bounds);
                        var go = new GameObject("Road"); go.transform.SetParent(l.root.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = l.road;
                        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = s.roadMat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true;
                        l.roadCol = go.AddComponent<MeshCollider>();
                        var tag = go.AddComponent<SurfaceTag>(); tag.kind = SurfaceKind.Asphalt; tag.frictionScale = 1f; tag.rollingResistance = 0.015f;
                        l.roadTris = c.RoadIdx.Count / 3;
                        s.Counters.meshesBuilt++; s.Counters.trianglesBuilt += l.roadTris;
                        s.Counters.meshRuntimeBytesBuilt += Profiler.GetRuntimeMemorySizeLong(l.road);
                        MakeStruct(c.Tun, "Tunnel", s.tunnelMat, true);
                        MakeStruct(c.Lamp, "TunnelLamps", s.lampMat, false);
                        MakeStruct(c.Brg, "Viaduct", s.bridgeMat, true);
                        return false;
                    }
                    case 3:   // ground collider
                        if (bakeTask != null && !bakeTask.IsCompleted) { stage--; return false; }
                        l.groundCol.sharedMesh = l.ground;
                        s.Counters.collidersBuilt++; s.Counters.collisionTrianglesBuilt += l.groundTris;
                        s.colliderSector[l.groundCol] = id;
                        return false;
                    default:  // road collider, publish
                        for (int i = 0; i < l.structCols.Count; i++) { l.structCols[i].sharedMesh = l.structColMesh[i]; s.Counters.collidersBuilt++; s.colliderSector[l.structCols[i]] = id; }
                        if (l.roadCol != null)
                        {
                            l.roadCol.sharedMesh = l.road;
                            s.Counters.collidersBuilt++; s.Counters.collisionTrianglesBuilt += l.roadTris;
                            s.colliderSector[l.roadCol] = id; s.roadColliders.Add(l.roadCol);
                            s.builtHashes[id] = c.RoadHash;
                        }
                        s.Counters.sectorsBuilt++;
                        if (s.Scatter != null && c.Scatter != null) s.Scatter.Add(id, c.Scatter);
                        s.loaded[id] = l;
                        c = null;
                        return true;
                }
            }
        }

        public void Unload(SectorId id)
        {
            Loaded l;
            if (!loaded.TryGetValue(id, out l)) return;
            loaded.Remove(id);
            if (l.groundCol != null) colliderSector.Remove(l.groundCol);
            if (l.roadCol != null) { colliderSector.Remove(l.roadCol); roadColliders.Remove(l.roadCol); }
            foreach (MeshCollider mc in l.structCols) colliderSector.Remove(mc);
            if (Scatter != null) Scatter.Remove(id);
            Kill(l.root);
            if (l.ground != null) Kill(l.ground);
            if (l.road != null) Kill(l.road);
            foreach (Mesh sm in l.structMeshes) Kill(sm);
            Counters.sectorsDestroyed++;
        }

        // RG-120: at most LampLights real point lights, moved every frame to the nearest tunnel lamp positions within LampRangeM of the camera
        public void UpdateLamps(Vector3 cam)
        {
            List<Vector3> lamps = World.TunnelLamps;
            if (lamps.Count == 0) return;
            if (lampLights == null)
            {
                lampLights = new Light[LampLights];
                for (int i = 0; i < LampLights; i++)
                {
                    var go = new GameObject("TunnelLight " + i); go.transform.SetParent(parent, false);
                    var li = go.AddComponent<Light>(); li.type = LightType.Point; li.range = 70f; li.intensity = 4f; li.color = new Color(1f, 0.86f, 0.62f); li.shadows = LightShadows.None;
                    li.enabled = false; lampLights[i] = li;
                }
            }
            var best = new float[LampLights]; var pick = new int[LampLights];
            for (int i = 0; i < LampLights; i++) { best[i] = LampRangeM * LampRangeM; pick[i] = -1; }
            for (int j = 0; j < lamps.Count; j++)
            {
                float d = (lamps[j] - cam).sqrMagnitude;
                if (d >= best[LampLights - 1]) continue;
                int p = LampLights - 1;
                while (p > 0 && d < best[p - 1]) { best[p] = best[p - 1]; pick[p] = pick[p - 1]; p--; }
                best[p] = d; pick[p] = j;
            }
            for (int i = 0; i < LampLights; i++)
            {
                lampLights[i].enabled = pick[i] >= 0;
                if (pick[i] >= 0) lampLights[i].transform.position = lamps[pick[i]];
            }
        }

        public void SetLod(SectorId id, int lod) { }
        public bool TryGetSector(Collider c, out SectorId id) { return colliderSector.TryGetValue(c, out id); }
        public bool IsRoad(Collider c)
        {
            bool road = c != null && roadColliders.Contains(c);
            if (!road && CheckGroundOn && c != null)   // RG-119 diagnostics: which sector's ground collider the PathBot stands on
            {
                SectorId sid; string key = colliderSector.TryGetValue(c, out sid) ? sid.ToString() : c.name;
                int cnt; NotRoadBySector.TryGetValue(key, out cnt); NotRoadBySector[key] = cnt + 1;
            }
            return road;
        }
        public readonly Dictionary<string, int> NotRoadBySector = new Dictionary<string, int>();
        public int LoadedSectors { get { return loaded.Count; } }

        // no instanced decoration; counts what the world itself puts in the camera view (one draw call per ground / road renderer, shadows off)
        public void Draw(Camera cam)
        {
            if (cam == null) return;
            if (Far != null) Far.Update(cam.transform.position, 8);
            UpdateLamps(cam.transform.position);
            Prefetch(cam.transform.position);
            if (Scatter != null) Scatter.SetCamera(cam);   // drawn from beginCameraRendering
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            int calls = 0, tris = 0;
            foreach (KeyValuePair<SectorId, Loaded> kv in loaded)
            {
                Loaded l = kv.Value;
                if (!GeometryUtility.TestPlanesAABB(planes, l.bounds)) continue;
                calls += l.road != null ? 2 : 1; tris += l.groundTris + l.roadTris;
            }
            if (Scatter != null) { calls += Scatter.DrawCallsLast; tris += Scatter.TrianglesLast; }
            if (calls > DrawCallsInViewMax) DrawCallsInViewMax = calls;
            if (tris > TrianglesInViewMax) TrianglesInViewMax = tris;
        }
    }
}
