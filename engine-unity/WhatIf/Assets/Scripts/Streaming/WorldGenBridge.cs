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

        void BridgeSegment(Content c, Geo g, int k)
        {
            float h = (float)g.Half, y0 = (float)g.Y[k], y1 = (float)g.Y[k + 1];
            Vector3 left = new Vector3((float)g.Nx[k], 0, (float)g.Nz[k]).normalized;
            Buf b = c.Brg;
            WG.GEdge be = Graph.Edges[g.Edge];
            bool junctionEnd = (k == 0 && degree[be.A] >= 3) || (k == g.N - 2 && degree[be.B] >= 3);   // ramps join here: a barrier would stand in their lane
            for (int side = -1; side <= 1; side += 2)
            {
                if (junctionEnd) break;
                Vector3 mid = Pt(g, k, side * h, y0) + Pt(g, k + 1, side * h, y1);
                if (RoadBelow(g.Edge, mid.x * 0.5, mid.z * 0.5, true, 0.3) || RoadBelow(g.Edge, g.X[k] + g.Nx[k] * side * h, g.Z[k] + g.Nz[k] * side * h, true, 0.3) || RoadBelow(g.Edge, g.X[k + 1] + g.Nx[k + 1] * side * h, g.Z[k + 1] + g.Nz[k + 1] * side * h, true, 0.3)) { RailsSkipped++; continue; }   // another road's lane (a ramp merging onto the deck) reaches this edge: no barrier there
                float oIn = side * (h + 0.02f), oOut = side * (h + 0.02f + RailT);   // the barrier sits just OUTSIDE the deck width: the lane stays free (the sweep's wall probe counts everything inside the road width)
                Vector3 inward = -left * side;
                Vector3 o0 = Pt(g, k, oOut, y0), o1 = Pt(g, k + 1, oOut, y1), i0 = Pt(g, k, oIn, y0), i1 = Pt(g, k + 1, oIn, y1);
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
                    float foot = TerrainOn ? (float)Terrain.Natural(px, pz) : 0f;
                    if ((TerrainOn && Math.Abs(Terrain.Height(px, pz) - foot) > 0.5) || RoadBelow(g.Edge, px, pz)) { PiersSkippedRoad++; continue; }
                    if (yd - foot < PierMinClearM) { PiersSkippedClear++; continue; }
                    Pier(b, (float)px, (float)pz, foot - PierFootM, yd, nx, nz);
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
                        if (qx * qx + qz * qz < r * r) return true;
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
