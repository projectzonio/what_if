using System;
using System.Collections.Generic;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-120 (W5b-2): the tunnel tube. Every `Span == "tunnel"` edge gets an inner-face-only tube (two walls from 1 m below the road up to 3.6 m, a low arch roof with 5.5 m clear height)
    // built from the same stations as the ribbon, so the car can neither see the terrain's back faces nor leave the ribbon sideways into the void. Within CollarM of a portal node
    // the tube is double sided (it is the visible concrete collar inside the terrain hole: HoleLeadM = 8 m) and a frame closes the ring between the tube and the carved cover.
    // One emissive strip along the roof; real lights are pooled by WorldGenSectorSource (TunnelLamps).
    public sealed partial class WorldGenMap
    {
        public const float TunnelWallBelowM = 1.0f, TunnelClearM = 5.5f, TunnelWallTopM = 3.6f, TunnelSideGapM = 0.3f, CollarM = 16f, LampSpacingM = 50f;
        static readonly float[] TunO = { 1f, 1f, 0.8f, 0.4f, -0.4f, -0.8f, -1f, -1f };   // profile offsets, fraction of the half span W (left positive)
        static readonly float[] TunD = { -TunnelWallBelowM, TunnelWallTopM, 4.9f, TunnelClearM, TunnelClearM, 4.9f, TunnelWallTopM, -TunnelWallBelowM };

        public sealed class Buf
        {
            public List<Vector3> Pos = new List<Vector3>(), Nor = new List<Vector3>();
            public List<Vector2> Uv = new List<Vector2>();
            public List<int> Idx = new List<int>();
        }

        public readonly List<Vector3> TunnelLamps = new List<Vector3>();   // roof positions every LampSpacingM along tunnel edges (the pooled real lights)
        public int PortalFrames, ThinCoverFrames;

        static void TriB(Buf b, Vector3 a, Vector3 c, Vector3 d, Vector3 hint, Vector2 ua, Vector2 uc, Vector2 ud)
        {
            if (Vector3.Dot(Vector3.Cross(c - a, d - a), hint) < 0f) { Vector3 t = c; c = d; d = t; Vector2 tu = uc; uc = ud; ud = tu; }
            int o = b.Pos.Count;
            b.Pos.Add(a); b.Pos.Add(c); b.Pos.Add(d);
            Vector3 n = hint.normalized;
            b.Nor.Add(n); b.Nor.Add(n); b.Nor.Add(n);
            b.Uv.Add(ua); b.Uv.Add(uc); b.Uv.Add(ud);
            b.Idx.Add(o); b.Idx.Add(o + 1); b.Idx.Add(o + 2);
        }

        static void QuadB(Buf b, Vector3 a, Vector3 c, Vector3 d, Vector3 e, Vector3 hint, Vector2 ua, Vector2 uc, Vector2 ud, Vector2 ue)
        {
            TriB(b, a, c, d, hint, ua, uc, ud);
            TriB(b, a, d, e, hint, ua, ud, ue);
        }

        static void QuadB(Buf b, Vector3 a, Vector3 c, Vector3 d, Vector3 e, Vector3 hint, bool both)
        {
            QuadB(b, a, c, d, e, hint, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
            if (both) QuadB(b, a, c, d, e, -hint, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
        }

        void TunnelFlags(WG.GEdge e, Geo g)
        {
            g.Tunnel = e.Span == "tunnel";
            if (!g.Tunnel) return;
            g.PortalA = Graph.Nodes[e.A].Kind == WG.NodeKind.Portal;
            g.PortalB = Graph.Nodes[e.B].Kind == WG.NodeKind.Portal;
        }

        void BuildTunnelLamps()
        {
            foreach (Geo g in geo)
            {
                if (g == null || !g.Tunnel) continue;
                double next = g.S[0] + LampSpacingM * 0.5;
                for (int k = 0; k < g.N - 1; k++)
                {
                    while (next <= g.S[k + 1])
                    {
                        double t = g.S[k + 1] > g.S[k] ? (next - g.S[k]) / (g.S[k + 1] - g.S[k]) : 0.0;
                        TunnelLamps.Add(new Vector3((float)(g.X[k] + (g.X[k + 1] - g.X[k]) * t), (float)(g.Y[k] + (g.Y[k + 1] - g.Y[k]) * t) + TunnelClearM - 0.4f, (float)(g.Z[k] + (g.Z[k + 1] - g.Z[k]) * t)));
                        next += LampSpacingM;
                    }
                }
            }
        }

        // one tube segment k -> k+1 (the sector of k builds it)
        void TunnelSegment(Content c, Geo g, int k)
        {
            float w = (float)g.Half + ShoulderM + TunnelSideGapM;
            bool both = (g.PortalA && g.S[k] - g.S[0] < CollarM) || (g.PortalB && g.S[g.N - 1] - g.S[k + 1] < CollarM);
            float y0 = (float)g.Y[k] - Lift, y1 = (float)g.Y[k + 1] - Lift;   // the ribbon centre is Lift above the terrain / road height, the shoulders are not
            Vector3 left = new Vector3((float)g.Nx[k], 0, (float)g.Nz[k]).normalized;
            float v0 = (float)g.S[k] / 4f, v1 = (float)g.S[k + 1] / 4f;
            float per = 0f;
            for (int i = 0; i < TunO.Length - 1; i++)
            {
                float o0 = TunO[i] * w, o1 = TunO[i + 1] * w, d0 = TunD[i], d1 = TunD[i + 1];
                float to = o1 - o0, td = d1 - d0;
                Vector2 nrm = new Vector2(-td, to);
                float mo = (o0 + o1) * 0.5f, md = (d0 + d1) * 0.5f;
                if (nrm.x * (0f - mo) + nrm.y * (2.5f - md) < 0f) nrm = -nrm;
                Vector3 hint = left * nrm.x + Vector3.up * nrm.y;
                Vector3 a = Pt(g, k, o0, y0 + d0), b = Pt(g, k, o1, y0 + d1), d = Pt(g, k + 1, o1, y1 + d1), e = Pt(g, k + 1, o0, y1 + d0);
                float len = Mathf.Sqrt(to * to + td * td) / 4f;
                var ua = new Vector2(per, v0); var ub = new Vector2(per + len, v0); var ud = new Vector2(per + len, v1); var ue = new Vector2(per, v1);
                QuadB(c.Tun, a, b, d, e, hint, ua, ub, ud, ue);
                if (both) QuadB(c.Tun, a, b, d, e, -hint, ua, ub, ud, ue);
                per += len;
            }
            // the ground between the shoulder edge and the wall (so there is no slot beside the road inside the tube)
            for (int side = -1; side <= 1; side += 2)
                QuadB(c.Tun, Pt(g, k, side * ((float)g.Half + ShoulderM), y0 + ShoulderY), Pt(g, k, side * w, y0 + ShoulderY), Pt(g, k + 1, side * w, y1 + ShoulderY), Pt(g, k + 1, side * ((float)g.Half + ShoulderM), y1 + ShoulderY), Vector3.up, false);
            // emissive strip on the roof centre
            float sy = TunnelClearM - 0.03f;
            QuadB(c.Lamp, Pt(g, k, 0.3, y0 + sy), Pt(g, k, -0.3, y0 + sy), Pt(g, k + 1, -0.3, y1 + sy), Pt(g, k + 1, 0.3, y1 + sy), Vector3.down, false);
            if (g.PortalA && k == 0) PortalFrame(c, g, 0, w, y0, -1);
            if (g.PortalB && k == g.N - 2) PortalFrame(c, g, g.N - 1, w, y1, 1);
        }

        // ------------------------------------------------------------------------------------------------------------------------------ portal pit (ground tile)
        // The tile triangles with a hole vertex stay out of the ground mesh as in RG-119 (cell (i, j): tri 0 = a b c, tri 1 = a c d; ring index q = (j + 1) * rw + i + 1), but the void they leave
        // is closed: their corners are duplicated at the tunnel floor (road level - 5 cm; corners on the ground side keep their own height) and emitted as a pit floor, and every edge between an
        // omitted and a kept triangle gets a vertical wall (1 m columns) from the floor up to the rim height of the kept tile. Where a wall crosses the tube (|lateral| <= W inside the tunnel) it
        // starts at the tube roof outline: that is the doorway.
        static bool PortalNear(List<TunSeg> tun, float x0, float z0)
        {
            float lo = -40f, hi = CellSize + 40f;
            foreach (TunSeg s in tun) if (s.Portal && ((s.Ax >= x0 + lo && s.Ax <= x0 + hi && s.Az >= z0 + lo && s.Az <= z0 + hi) || (s.Bx >= x0 + lo && s.Bx <= x0 + hi && s.Bz >= z0 + lo && s.Bz <= z0 + hi))) return true;
            return false;
        }

        // 8-neighbourhood dilation by the model's own mask (pure function of the position, so neighbouring tiles agree on the shared vertices)
        bool[] DilateHoles(bool[] holes, int rw, float ox, float oz)
        {
            var r = new bool[holes.Length];
            for (int j = 0; j < rw; j++)
                for (int i = 0; i < rw; i++)
                {
                    int q = j * rw + i;
                    if (holes[q]) { r[q] = true; continue; }
                    float x = ox + i * TileStep, z = oz + j * TileStep;
                    for (int dz = -1; dz <= 1 && !r[q]; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                            if ((dx != 0 || dz != 0) && Terrain.Hole(x + dx * TileStep, z + dz * TileStep)) { r[q] = true; break; }
                }
            return r;
        }

        public static bool PitDebug;
        static bool TriOmitted(bool[] holes, int rw, int i, int j, int tri)
        {
            int q = (j + 1) * rw + i + 1;
            bool ha = holes[q], hb = holes[q + rw], hc = holes[q + rw + 1], hd = holes[q + 1];
            return tri == 0 ? (ha || hb || hc) : (ha || hc || hd);
        }

        // nearest tunnel segment of the polyline (distance to the clamped projection, so the wedge at an interior joint belongs to the tunnel too); false on the ground side of a portal,
        // i.e. where the nearest point is the end of the tunnel edge at a portal. Returns road level (shoulder height), signed lateral offset and half span W of the tube.
        static bool InTunnel(List<TunSeg> tun, float x, float z, out float roadY, out float lat, out float w)
        {
            roadY = lat = w = 0f; float best = float.MaxValue; bool found = false;
            foreach (TunSeg s in tun)
            {
                float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, l2 = dx * dx + dz * dz;
                if (l2 < 1e-6f) continue;
                float raw = ((x - s.Ax) * dx + (z - s.Az) * dz) / l2, t = Mathf.Clamp01(raw);
                float ex = x - (s.Ax + dx * t), ez = z - (s.Az + dz * t), d2 = ex * ex + ez * ez;
                if (d2 >= best) continue;
                best = d2;
                found = !((raw < 0f && s.FirstOfEdge && s.Portal) || (raw > 1f && s.LastOfEdge && s.Portal));
                lat = (ex * -dz + ez * dx) / Mathf.Sqrt(l2);
                roadY = s.Ya + (s.Yb - s.Ya) * t - Lift; w = s.Half + ShoulderM + TunnelSideGapM;
            }
            return found;
        }

        // top of the tube profile at |lateral| / W = u (the polyline TunO / TunD)
        static float ProfileTop(float u)
        {
            for (int i = 1; i <= 3; i++)
                if (u >= TunO[i + 1] || i == 3) { float t = Mathf.InverseLerp(TunO[i], TunO[i + 1], u); return Mathf.Lerp(TunD[i], TunD[i + 1], t); }
            return TunnelClearM;
        }

        void PortalPit(GroundData gd, List<int> idx, bool[] holes, float[] h, int rw, int n, float x0, float z0, List<TunSeg> tun, ref int next)
        {
            var floorIdx = new Dictionary<int, int>();
            int nxt = next;
            Func<int, int, int> fv = (qi, qj) =>
            {
                int q = qj * rw + qi, v;
                if (floorIdx.TryGetValue(q, out v)) return v;
                float x = x0 + (qi - 1) * TileStep, z = z0 + (qj - 1) * TileStep, ry, lat, tw;
                float y = FloorY(tun, x, z, h[q]);
                v = nxt++; gd.Pos[v] = new Vector3(x, y, z); gd.Nor[v] = Vector3.up; gd.Uv[v] = new Vector2(x / 4f, z / 4f);
                floorIdx[q] = v; return v;
            };
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                    for (int tri = 0; tri < 2; tri++)
                    {
                        if (!TriOmitted(holes, rw, i, j, tri)) continue;
                        // corners as ring columns / rows: a (i+1, j+1) b (i+1, j+2) c (i+2, j+2) d (i+2, j+1)
                        int[] cx = tri == 0 ? new[] { i + 1, i + 1, i + 2 } : new[] { i + 1, i + 2, i + 2 };
                        int[] cz = tri == 0 ? new[] { j + 1, j + 2, j + 2 } : new[] { j + 1, j + 2, j + 1 };
                        idx.Add(fv(cx[0], cz[0])); idx.Add(fv(cx[1], cz[1])); idx.Add(fv(cx[2], cz[2])); gd.PitTris++;
                        if (PitDebug) Console.WriteLine("DBGPIT cell " + (x0 + i * TileStep) + "," + (z0 + j * TileStep) + " tri " + tri);
                        float mx = x0 + ((cx[0] + cx[1] + cx[2]) / 3f - 1f) * TileStep, mz = z0 + ((cz[0] + cz[1] + cz[2]) / 3f - 1f) * TileStep;
                        for (int e = 0; e < 3; e++)
                        {
                            int nbI, nbJ, nbT;
                            // edge e runs corner e -> corner e+1; the diagonal edge (tri 0: c -> a, tri 1: a -> c) borders the other triangle of the same cell
                            if (tri == 0) { if (e == 0) { nbI = i - 1; nbJ = j; nbT = 1; } else if (e == 1) { nbI = i; nbJ = j + 1; nbT = 1; } else { nbI = i; nbJ = j; nbT = 1; } }
                            else { if (e == 0) { nbI = i; nbJ = j; nbT = 0; } else if (e == 1) { nbI = i + 1; nbJ = j; nbT = 0; } else { nbI = i; nbJ = j - 1; nbT = 0; } }
                            if (TriOmitted(holes, rw, nbI, nbJ, nbT)) continue;
                            int ia = e, ib = (e + 1) % 3;
                            nxt = PitWall(gd, idx, h, cz[ia] * rw + cx[ia], cz[ib] * rw + cx[ib], cx[ia], cz[ia], cx[ib], cz[ib], mx, mz, x0, z0, tun, nxt);
                        }
                    }
            next = nxt;
        }

        static float FloorY(List<TunSeg> tun, float x, float z, float tileY)
        {
            float ry, lat, tw;
            return InTunnel(tun, x, z, out ry, out lat, out tw) ? ry - 0.05f : tileY;
        }

        // vertical wall along a kept-tile rim edge; faces towards (mx, mz), the middle of the omitted triangle
        int PitWall(GroundData gd, List<int> idx, float[] h, int qa, int qb, int xa, int za, int xb, int zb, float mx, float mz, float x0, float z0, List<TunSeg> tun, int nxt)
        {
            const int cols = 4;
            float ax = x0 + (xa - 1) * TileStep, az = z0 + (za - 1) * TileStep, bx = x0 + (xb - 1) * TileStep, bz = z0 + (zb - 1) * TileStep;
            float ex = bx - ax, ez = bz - az, nl = Mathf.Sqrt(ex * ex + ez * ez);
            Vector3 nrm = new Vector3(-ez / nl, 0f, ex / nl);
            if (nrm.x * (mx - (ax + bx) * 0.5f) + nrm.z * (mz - (az + bz) * 0.5f) < 0f) nrm = -nrm;
            float fa = FloorY(tun, ax, az, h[qa]), fb = FloorY(tun, bx, bz, h[qb]);
            int prevTop = -1, prevBot = -1;
            // RG-130: where the doorway starts or ends between two columns the bottom used to run as a wedge from the floor to the tube wall top (green wedge
            // in the tube wall, open in pitcheck). A column pair at the door boundary (bisection, 16 steps) makes that a vertical edge: door side, then floor side.
            // Inside the doorway the bottom follows the roof outline, which bends at |lat| / tw = 0.8 and 0.4: a straight wall bottom across a bend cut into the
            // tube (thin green slivers in the roof), so a single column also goes at each bend (band = profile segment, -1 outside the doorway).
            Func<float, int> band = t =>
            {
                float ry, lat, tw;
                if (!InTunnel(tun, ax + ex * t, az + ez * t, out ry, out lat, out tw) || Mathf.Abs(lat) > tw) return -1;
                float u = Mathf.Abs(lat) / tw; return u > TunO[2] ? 1 : u > TunO[3] ? 2 : 3;
            };
            var ts = new List<float>(); var door = new List<bool>();
            int prevBand = 0;
            for (int c = 0; c <= cols; c++)
            {
                float t = c / (float)cols; int b = band(t);
                float lo = (c - 1) / (float)cols;
                for (int guard = 0; c > 0 && b != prevBand && guard < 4; guard++)
                {
                    float hi = t; int blo = prevBand;
                    for (int it = 0; it < 16; it++) { float mid = (lo + hi) * 0.5f; if (band(mid) == blo) lo = mid; else hi = mid; }
                    int bhi = band(hi);
                    if (blo == -1 || bhi == -1) { ts.Add(lo); door.Add(blo != -1); ts.Add(lo); door.Add(bhi != -1); }   // door boundary: vertical edge
                    else { ts.Add(lo); door.Add(true); }                                                            // roof bend: one column
                    prevBand = bhi; lo = hi;
                }
                ts.Add(t); door.Add(b != -1); prevBand = b;
            }
            for (int c = 0; c < ts.Count; c++)
            {
                float t = ts[c], x = ax + ex * t, z = az + ez * t, top = h[qa] + (h[qb] - h[qa]) * t, ry, lat, tw, bot;
                bot = fa + (fb - fa) * t;   // the pit floor edge itself (linear between the two corners): welded, no crack
                if (door[c] && InTunnel(tun, x, z, out ry, out lat, out tw)) { bot = ry + ProfileTop(Mathf.Min(1f, Mathf.Abs(lat) / tw)); if (bot > top) bot = top; }   // the doorway
                int vt = nxt++, vb = nxt++;
                gd.Pos[vt] = new Vector3(x, top, z); gd.Pos[vb] = new Vector3(x, bot, z);
                gd.Nor[vt] = nrm; gd.Nor[vb] = nrm; gd.Uv[vt] = new Vector2((x + z) / 4f, top / 4f); gd.Uv[vb] = new Vector2((x + z) / 4f, bot / 4f);
                if (prevTop >= 0)
                {
                    int[] q = { prevBot, prevTop, vt, prevBot, vt, vb };
                    Vector3 cr = Vector3.Cross(gd.Pos[prevTop] - gd.Pos[prevBot], gd.Pos[vt] - gd.Pos[prevBot]);
                    if (Vector3.Dot(cr, nrm) < 0f) { q[1] = vt; q[2] = prevTop; q[4] = vb; q[5] = vt; }
                    idx.AddRange(q); gd.PitWalls++;
                }
                prevTop = vt; prevBot = vb;
            }
            return nxt;
        }

        // portal frame: the ring between the tube outline (inner) and an outer outline pushed out by FrameOutM, facing the ground side. `dir` = -1 at the tunnel start, +1 at its end (direction along the edge).
        void PortalFrame(Content c, Geo g, int k, float w, float y, int dir)
        {
            PortalFrames++;
            Vector3 fwd = new Vector3((float)(g.X[Math.Min(k + 1, g.N - 1)] - g.X[Math.Max(k - 1, 0)]), 0f, (float)(g.Z[Math.Min(k + 1, g.N - 1)] - g.Z[Math.Max(k - 1, 0)])).normalized;
            Vector3 face = fwd * dir;   // the side the frame shows to: away from the tunnel
            const float outM = 1.6f, upM = 1.2f;
            for (int i = 0; i < TunO.Length - 1; i++)
            {
                float o0 = TunO[i] * w, o1 = TunO[i + 1] * w, d0 = TunD[i], d1 = TunD[i + 1];
                Vector3 a = Pt(g, k, o0, y + d0), b = Pt(g, k, o1, y + d1);
                float so0 = o0 + Mathf.Sign(o0) * outM, so1 = o1 + Mathf.Sign(o1) * outM, sd0 = d0 > 2.5f ? d0 + upM : d0, sd1 = d1 > 2.5f ? d1 + upM : d1;
                Vector3 a2 = Pt(g, k, so0, y + sd0), b2 = Pt(g, k, so1, y + sd1);
                QuadB(c.Tun, a, b, b2, a2, face, true);
            }
        }
    }
}
