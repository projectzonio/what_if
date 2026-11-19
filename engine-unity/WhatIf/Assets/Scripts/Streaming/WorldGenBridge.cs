using System;
using System.Collections.Generic;
using NightRacer.Streaming;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-120 (W5b-2): viaduct piers and deck railing. Railing: a 1.0 m barrier on both deck edges (collider, inner face collides, both faces render). Piers: a pair of square columns
    // every PierSpacingM along each bridge edge, from the deck underside down to the natural terrain; skipped where the clearance is below PierMinClearM or where the carved terrain differs
    // from the natural one (a road runs underneath: a crossing bridge must not put a column on the road below).
    public sealed partial class WorldGenMap
    {
        public const float RailH = 1.0f, RailT = 0.25f, PierSpacingM = 35f, PierMinClearM = 2f, PierSizeM = 1.2f, PierFootM = 0.5f;
        public int RailsSkipped, PiersBuilt, PiersSkippedClear, PiersSkippedRoad;
        /// <summary>RG-206: optional ground-height and lower-road callbacks for planet corridor bridge maps (which do not own a WorldGen TerrainModel or the crossed corridor's edges).</summary>
        public Func<double, double, float> GroundFootY;
        public Func<double, double, bool> ExternalRoadBelow;
        public float PierExtraFootM;

        // RG-136: why a deck segment has no barrier on one side. Reason null = barrier built. Used by BridgeSegment and by the pitcheck --rails report (one decision, no copy).
        public struct RailSkip { public string Reason; public int Edge, K, Side, Other; public bool OtherBridge; public double DeckMinusOther; public Vector3 Pos; }
        // Height gate: a road counts as merging onto the deck only when its surface at that point is within this many metres of the deck. Negative = off (pre-RG-136 behaviour, for bisects).
        public static double RailHeightTolM = 0.5;

        RailSkip RailSkipReason(Geo g, int k, int side)
        {
            WG.GEdge be = Graph.Edges[g.Edge];
            if ((k == 0 && degree[be.A] >= 3) || (k == g.N - 2 && degree[be.B] >= 3)) return new RailSkip { Reason = "junctionEnd", Other = -1 };   // ramps join here: a barrier would stand in their lane
            double h = g.Half, y0 = g.Y[k], y1 = g.Y[k + 1];
            double mx = (g.X[k] + g.X[k + 1]) * 0.5 + (g.Nx[k] + g.Nx[k + 1]) * 0.5 * side * h, mz = (g.Z[k] + g.Z[k + 1]) * 0.5 + (g.Nz[k] + g.Nz[k + 1]) * 0.5 * side * h;
            RailSkip r;
            // another road's lane (a ramp merging onto the deck, at deck height) reaches this edge: no barrier there
            if (RoadNear(g.Edge, mx, mz, (y0 + y1) * 0.5, 0.3, out r) || RoadNear(g.Edge, g.X[k] + g.Nx[k] * side * h, g.Z[k] + g.Nz[k] * side * h, y0, 0.3, out r) || RoadNear(g.Edge, g.X[k + 1] + g.Nx[k + 1] * side * h, g.Z[k + 1] + g.Nz[k + 1] * side * h, y1, 0.3, out r))
            { r.Reason = "roadBelow"; return r; }
            return default(RailSkip);
        }

        // Every deck segment side without a barrier (pitcheck --rails); Pos = middle of the segment on the outer deck edge.
        public List<RailSkip> RailReport(out int built, out int edges)
        {
            var list = new List<RailSkip>(); built = 0; edges = 0;
            foreach (Geo g in geo)
            {
                if (g == null || !g.Bridge) continue;
                edges++;
                for (int k = 0; k < g.N - 1; k++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        RailSkip r = RailSkipReason(g, k, side);
                        if (r.Reason == null) { built++; continue; }
                        r.Edge = g.Edge; r.K = k; r.Side = side;
                        r.Pos = (Pt(g, k, side * (float)g.Half, (float)g.Y[k]) + Pt(g, k + 1, side * (float)g.Half, (float)g.Y[k + 1])) * 0.5f;
                        list.Add(r);
                    }
            }
            return list;
        }

        void BridgeSegment(Content c, Geo g, int k)
        {
            float h = (float)g.Half, y0 = (float)g.Y[k], y1 = (float)g.Y[k + 1];
            Vector3 left = new Vector3((float)g.Nx[k], 0, (float)g.Nz[k]).normalized;
            Buf b = c.Brg;
            for (int side = -1; side <= 1; side += 2)
            {
                if (RailSkipReason(g, k, side).Reason != null) { RailsSkipped++; continue; }
                // the barrier sits just OUTSIDE the deck width: the lane stays free (the sweep's wall probe counts everything inside the road width); at a span end the deck is wider (g.Wx, RG-138)
                float oIn0 = side * (h + (float)g.Wx[k] + 0.02f), oIn1 = side * (h + (float)g.Wx[k + 1] + 0.02f);
                Vector3 inward = -left * side;
                Vector3 o0 = Pt(g, k, oIn0 + side * RailT, y0), o1 = Pt(g, k + 1, oIn1 + side * RailT, y1), i0 = Pt(g, k, oIn0, y0), i1 = Pt(g, k + 1, oIn1, y1);
                Vector3 up = Vector3.up * RailH;
                QuadB(b, i0, i1, i1 + up, i0 + up, inward, true);        // inner face (the one the car hits)
                QuadB(b, o0, o1, o1 + up, o0 + up, -inward, false);      // outer face
                QuadB(b, i0 + up, i1 + up, o1 + up, o0 + up, Vector3.up, false);   // top
            }
            // piers: the station interval [S[k], S[k+1]) owns every pier line that falls into it
            double s0 = g.S[k], s1 = g.S[k + 1];
            double first = Math.Ceiling(s0 / PierSpacingM) * PierSpacingM;
            for (double s = first; s < s1; s += PierSpacingM)
            {
                double t = s1 > s0 ? (s - s0) / (s1 - s0) : 0.0;
                double x = g.X[k] + (g.X[k + 1] - g.X[k]) * t, z = g.Z[k] + (g.Z[k + 1] - g.Z[k]) * t;
                float yd = (float)(g.Y[k] + (g.Y[k + 1] - g.Y[k]) * t) - DeckThickM;
                float nx = (float)(g.Nx[k] + (g.Nx[k + 1] - g.Nx[k]) * t), nz = (float)(g.Nz[k] + (g.Nz[k + 1] - g.Nz[k]) * t);
                float nl = Mathf.Sqrt(nx * nx + nz * nz); if (nl < 1e-6f) continue; nx /= nl; nz /= nl;
                for (int side = -1; side <= 1; side += 2)
                {
                    double px = x + nx * side * h * 0.5, pz = z + nz * side * h * 0.5;
                    float foot = TerrainOn ? (float)Terrain.Natural(px, pz) : (GroundFootY != null ? GroundFootY(px, pz) : 0f);
                    if ((TerrainOn && Math.Abs(Terrain.Height(px, pz) - foot) > 0.5) || RoadBelow(g.Edge, px, pz) || (ExternalRoadBelow != null && ExternalRoadBelow(px, pz))) { PiersSkippedRoad++; continue; }
                    if (yd - foot < PierMinClearM) { PiersSkippedClear++; continue; }
                    Pier(b, (float)px, (float)pz, foot - PierFootM - PierExtraFootM, yd, nx, nz);
                    PiersBuilt++;
                }
            }
        }

        bool ContinuesAt(int e1, int e2)
        {
            WG.GEdge a = Graph.Edges[e1], b = Graph.Edges[e2];
            return (degree[a.A] == 2 && (b.A == a.A || b.B == a.A)) || (degree[a.B] == 2 && (b.A == a.B || b.B == a.B));
        }

        // a ground road (not a bridge) of another edge passes within its half width + shoulder + 1.5 m of the column: the column would stand in or next to that road
        bool RoadBelow(int edge, double x, double z, bool withBridges = false, double extra = 1.5)
        {
            RailSkip r;
            return RoadNear(edge, x, z, double.NaN, extra, out r, withBridges);
        }

        // deckY not NaN (and RailHeightTolM >= 0): only a road whose surface at the nearest point is within RailHeightTolM of deckY counts (RG-136: a road under the deck is not a merging ramp)
        bool RoadNear(int edge, double x, double z, double deckY, double extra, out RailSkip hit, bool withBridges = true)
        {
            hit = default(RailSkip);
            SectorId c0 = Grid.CellOf((float)x, (float)z);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    List<long> l;
                    if (!segs.TryGetValue(new SectorId(c0.X + dx, c0.Z + dz), out l)) continue;
                    foreach (long p in l)
                    {
                        Geo o = geo[(int)(p >> 20)]; int k = (int)(p & 0xFFFFF);
                        if (o.Edge == edge || (o.Bridge && !withBridges)) continue;
                        if (withBridges && ContinuesAt(edge, o.Edge)) continue;   // the next span of the same road at a plain joint is not an obstacle
                        double ax = o.X[k], az = o.Z[k], bx = o.X[k + 1], bz = o.Z[k + 1], ex = bx - ax, ez = bz - az, l2 = ex * ex + ez * ez;
                        double t = l2 > 1e-9 ? Math.Max(0.0, Math.Min(1.0, ((x - ax) * ex + (z - az) * ez) / l2)) : 0.0;
                        double qx = ax + ex * t - x, qz = az + ez * t - z, r = withBridges ? o.Half + extra : o.Half + ShoulderM + extra;
                        if (qx * qx + qz * qz >= r * r) continue;
                        double oy = o.Y[k] + (o.Y[k + 1] - o.Y[k]) * t;
                        if (!double.IsNaN(deckY) && RailHeightTolM >= 0 && Math.Abs(deckY - oy) > RailHeightTolM) continue;
                        hit = new RailSkip { Other = o.Edge, OtherBridge = o.Bridge, DeckMinusOther = double.IsNaN(deckY) ? 0 : deckY - oy };
                        return true;
                    }
                }
            return false;
        }

        // a square column; faces point outwards, the sides are quads, the top is hidden under the deck
        static void Pier(Buf b, float x, float z, float yLow, float yHigh, float nx, float nz)
        {
            float r = PierSizeM * 0.5f;
            Vector3 t = new Vector3(-nz, 0, nx), n = new Vector3(nx, 0, nz);   // t along the deck, n across it
            Vector3[] lo = new Vector3[4], hi = new Vector3[4];
            float[] cs = { -1, 1, 1, -1 }, ct = { -1, -1, 1, 1 };
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = new Vector3(x, 0, z) + n * (cs[i] * r) + t * (ct[i] * r);
                lo[i] = new Vector3(p.x, yLow, p.z); hi[i] = new Vector3(p.x, yHigh, p.z);
            }
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                Vector3 mid = (lo[i] + lo[j]) * 0.5f - new Vector3(x, yLow, z);
                QuadB(b, lo[i], lo[j], hi[j], hi[i], new Vector3(mid.x, 0, mid.z), false);
            }
        }
    }
}
