using System;
using System.Collections.Generic;
using NightRacer.Streaming;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-122 rain pass: rays straight down over the whole centre sector (1 m grid within NearRoadM of a road edge, 4 m elsewhere), every collider, first hit.
    // Expected surface: inside a road outline the road (y = H(s) + Lift, shoulder 3 cm lower), elsewhere the designed terrain tile (WorldGenMap.BuildGround:
    // the carved terrain incl. the RG-119 road bench and the portal holes), so the pass checks what is built against what was designed. How far the designed tile
    // departs from the model T(x, z) is measured separately (DevOver*, info: the bench rule moves the terrain on purpose).
    // Seam pass (the RG-119 cross-check): around every node of the centre sector, rays every 0.1 m across the full width incl. shoulders within 1 m of the ribbon
    // ends (degree 2) or of the junction patch border (degree >= 3).
    public sealed class WorldGenSweepRain
    {
        public const float Tol = 0.3f, NearRoadM = 40f, FallM = 20f, EdgeBand = 0.25f, BenchZoneM = 11.2f, Step = 4f;
        public long Drops, FineDrops, RoadDrops, BandDrops, OffDrops, PortalDrops, DevCells, DevOver, DevOverBench, SeamRays, SeamNodes, SeamJunctions, SeamHairpins;
        public float DevMax; public string DevWorst = "";
        readonly List<SweepRoads.Hit> hits = new List<SweepRoads.Hit>();
        readonly List<SweepRoads.Hit> vis = new List<SweepRoads.Hit>();
        const int W = 65;
        readonly float[] th = new float[W * W];
        readonly bool[] thole = new bool[W * W];
        float x0, z0, gMin, gMax;
        bool terrain;

        public void Run(SweepCtx c)
        {
            WorldGenMap world = c.World;
            x0 = world.Grid.MinX(c.Centre); z0 = world.Grid.MinZ(c.Centre);
            terrain = world.TerrainOn;
            gMin = 0f; gMax = 0f;
            if (terrain)
            {
                WorldGenMap.GroundData gd = world.BuildGround(c.Centre);   // pure data, the same tile the sector job built
                for (int i = 0; i < W * W; i++) th[i] = gd.Pos[i].y;
                for (int j = 0; j < W; j++) for (int i = 0; i < W; i++) thole[j * W + i] = gd.Omit != null ? gd.Omit[j * W + i] : world.Terrain.Hole(x0 + i * Step, z0 + j * Step);   // RG-120: the mask the tile was really cut with
                gMin = gd.Box.min.y; gMax = gd.Box.max.y;
            }
            else { Array.Clear(th, 0, th.Length); Array.Clear(thole, 0, thole.Length); }
            float top = Mathf.Max(gMax, c.Roads.MaxRoadY) + 30f, bottom = Mathf.Min(gMin, c.Roads.MinRoadY) - FallM - 5f, len = top - bottom;
            int n = (int)(WorldGenMap.CellSize / Step);
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float cx = x0 + (i + 0.5f) * Step, cz = z0 + (j + 0.5f) * Step;
                    if (c.Roads.EdgeDist(cx, cz) <= NearRoadM)
                    {
                        for (int b = 0; b < 4; b++) for (int a = 0; a < 4; a++) { Drop(c, x0 + i * Step + a + 0.5f, z0 + j * Step + b + 0.5f, top, len); FineDrops++; }
                    }
                    else Drop(c, cx, cz, top, len);
                    if (terrain) Dev(c, cx, cz);
                }
        }

        // designed tile height at (x, z) inside the centre sector, and whether that tile triangle is left out (portal hole)
        float Tile(float x, float z, out bool removed)
        {
            removed = false;
            if (!terrain) return 0f;
            float fx = (x - x0) / Step, fz = (z - z0) / Step;
            int i = Mathf.Clamp(Mathf.FloorToInt(fx), 0, W - 2), j = Mathf.Clamp(Mathf.FloorToInt(fz), 0, W - 2);
            float u = fx - i, v = fz - j;
            int a = j * W + i, b = (j + 1) * W + i, cc = (j + 1) * W + i + 1, d = j * W + i + 1;
            // RG-128: a drop on the cell diagonal lies on both triangles; it is left out only when both are (the 1 m rain columns at offsets 0.5..3.5 put 4 of 16 drops on
            // the diagonal: with only (a, b, c) consulted, a kept (a, c, d) next to an omitted one was reported as portal_lid - every portal_lid of seeds 1-3, 8+ m inside the mouth)
            if (Mathf.Abs(u - v) < 1e-5f) { removed = (thole[a] || thole[b] || thole[cc]) && (thole[a] || thole[cc] || thole[d]); return th[a] + (th[cc] - th[a]) * u; }
            if (u <= v) { removed = thole[a] || thole[b] || thole[cc]; return th[a] + (th[b] - th[a]) * v + (th[cc] - th[b]) * u; }
            removed = thole[a] || thole[cc] || thole[d];
            return th[a] + (th[d] - th[a]) * u + (th[cc] - th[d]) * v;
        }

        void Drop(SweepCtx c, float x, float z, float top, float len)
        {
            Drops++;
            c.Roads.Query(x, z, EdgeBand, hits);
            bool removed; float ty = Tile(x, z, out removed);
            bool holeHere = removed;
            vis.Clear();
            bool tunnelOnly = true;
            if (hits.Count > 0)
            {
                bool anyTunnel = false;
                foreach (SweepRoads.Hit h in hits) if (h.Tunnel) anyTunnel = true;
                if (anyTunnel && !holeHere && terrain) holeHere = c.World.Terrain.Hole(x, z);
                foreach (SweepRoads.Hit h in hits) if (!h.Tunnel || holeHere) { vis.Add(h); if (!h.Tunnel) tunnelOnly = false; }
            }
            int inner = -1; float innerY = float.MinValue;
            for (int k = 0; k < vis.Count; k++) if (vis[k].Dist <= vis[k].Outline - EdgeBand && vis[k].Y > innerY) { inner = k; innerY = vis[k].Y; }
            float low = ty;
            foreach (SweepRoads.Hit h in vis) low = Mathf.Min(low, h.Y);
            RaycastHit rh;
            bool got = RayNoStruct(c, new Vector3(x, top, z), len, out rh);   // RG-120: the rain tests ground and road; tube, railing and piers are structures it passes through
            if (!got || rh.point.y < low - FallM)
            {
                if (removed) { PortalDrops++; c.Sink.Add("portal_hole", c, x, ty, z, inner >= 0 ? vis[inner].Edge : -1, inner >= 0 ? vis[inner].S : -1f, got ? rh.point.y - low : -99f, "tile triangle left out at the portal, nothing below"); }
                else c.Sink.Add("hole", c, x, ty, z, inner >= 0 ? vis[inner].Edge : -1, inner >= 0 ? vis[inner].S : -1f, got ? rh.point.y - low : -99f, inner >= 0 ? "on the road" : "no collider within 20 m");
                return;
            }
            bool isRoad = c.Src.IsRoad(rh.collider);
            float hy = rh.point.y;
            if (inner >= 0)
            {
                RoadDrops++;
                SweepRoads.Hit top0 = vis[inner];
                if (!isRoad)
                {
                    if (tunnelOnly) { PortalDrops++; c.Sink.Add("portal_lid", c, x, hy, z, top0.Edge, top0.S, hy - top0.Y, "terrain over the open tunnel mouth (Hole true, the 4 m tile keeps the triangle)"); }
                    else c.Sink.Add("ground_over_road", c, x, hy, z, top0.Edge, top0.S, hy - top0.Y, "first hit " + rh.collider.name);
                }
                else
                {
                    float best = RoadDev(hy);
                    if (best > Tol) c.Sink.Add("surface_mismatch", c, x, hy, z, top0.Edge, top0.S, hy - top0.Y, "road hit " + best.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m off the road profile");
                }
            }
            else if (vis.Count > 0)
            {
                BandDrops++;   // the outline edge (+-EdgeBand): road or ground may be the first hit
                float best = Mathf.Min(RoadDev(hy), removed ? float.MaxValue : Mathf.Abs(hy - ty));
                if (best > Tol && !(removed && !isRoad)) c.Sink.Add("surface_mismatch", c, x, hy, z, vis[0].Edge, vis[0].S, hy - ty, "outline edge: neither road nor tile");
            }
            else
            {
                OffDrops++;
                if (removed) { PitHits++; return; }   // RG-120: the left-out triangles are a pit floor now; a hit there is the closed pit, nothing below is the defect (handled above)
                if (isRoad)
                {
                    c.Roads.Query(x, z, 1.0f, hits);   // a ribbon overhang just outside the modelled outline (curve joints)
                    float best = float.MaxValue;
                    foreach (SweepRoads.Hit h in hits) best = Mathf.Min(best, Mathf.Abs(hy - h.Y));
                    if (best > Tol && Mathf.Abs(hy - ty) > Tol) c.Sink.Add("surface_mismatch", c, x, hy, z, -1, -1f, hy - ty, "road collider outside every road outline");
                }
                else if (Mathf.Abs(hy - ty) > Tol) c.Sink.Add("surface_mismatch", c, x, hy, z, -1, -1f, hy - ty, "ground hit " + (hy - ty).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m off the designed tile (" + rh.collider.name + ")");
            }
        }

        public long PitHits;

        public static bool IsStructure(Collider col) { return col != null && (col.name == "Tunnel" || col.name == "Viaduct"); }

        static bool RayNoStruct(SweepCtx c, Vector3 origin, float len, out RaycastHit rh)
        {
            float left = len; rh = default(RaycastHit);
            for (int k = 0; k < 8; k++)
            {
                if (!UnityEngine.Physics.Raycast(origin, Vector3.down, out rh, left, c.Mask, QueryTriggerInteraction.Ignore)) return false;
                if (!IsStructure(rh.collider)) return true;
                origin = rh.point + Vector3.down * 0.01f; left -= rh.distance + 0.01f; if (left <= 0f) return false;
            }
            return false;
        }

        float RoadDev(float hy)
        {
            float best = float.MaxValue;
            foreach (SweepRoads.Hit h in vis)
            {
                float y = h.Dist > h.Half && !h.Bridge ? h.Y - WorldGenMap.Lift + WorldGenMap.ShoulderY : h.Y;
                best = Mathf.Min(best, Mathf.Abs(hy - y));
            }
            return best;
        }

        // info: designed tile vs the model T(x, z) at a cell centre outside every road outline
        void Dev(SweepCtx c, float x, float z)
        {
            c.Roads.Query(x, z, 0f, hits);
            if (hits.Count > 0) return;
            bool removed; float ty = Tile(x, z, out removed);
            if (removed) return;
            DevCells++;
            float d = ty - (float)c.World.Terrain.Height(x, z);
            if (Mathf.Abs(d) <= Tol) return;
            DevOver++;
            if (c.Roads.EdgeDist(x, z) <= BenchZoneM) DevOverBench++;
            if (Mathf.Abs(d) > Mathf.Abs(DevMax)) { DevMax = d; DevWorst = "(" + x.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ", " + z.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ") tile " + ty.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " model " + (ty - d).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + ", road edge " + c.Roads.EdgeDist(x, z).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " m"; }
        }

        // ---------------------------------------------------------------------------------------------------- seams
        public void Seams(SweepCtx c)
        {
            List<int> nodes;
            if (!c.Roads.NodeCells.TryGetValue(c.Centre, out nodes)) return;
            foreach (int node in nodes)
            {
                int deg = c.Roads.Degree[node];
                if (deg < 2) continue;
                List<int> inc = c.Roads.Incident[node];
                if (deg == 2)
                {
                    if (inc.Count != 2 || inc[0] == inc[1]) continue;
                    SeamNodes++;
                    bool hairpin = Hairpin(c, node, inc[0], inc[1]);
                    if (hairpin) SeamHairpins++;
                    bool portal = c.Graph.Nodes[node].Kind == WG.NodeKind.Portal;
                    foreach (int ei in inc) SeamLeg(c, node, ei, 0.1f, 0.9f, 0.2f, (hairpin ? "hairpin node " : portal ? "portal node " : "node ") + node, portal);
                }
                else
                {
                    SeamJunctions++;
                    foreach (int ei in inc)
                    {
                        double len = c.Roads.LengthOf(ei);
                        float r = (float)Math.Min(c.Roads.Trim(node), Math.Max(0.0, (len - 1.0) * 0.5));
                        SeamLeg(c, node, ei, Mathf.Max(0.05f, r - 1f), r + 1f, 0.2f, "junction " + node + " patch border", false);
                    }
                }
            }
        }

        bool Hairpin(SweepCtx c, int node, int e1, int e2)
        {
            Vector3 p1, l1, p2, l2, q1, q2, m1, m2;
            bool a1 = c.Graph.Edges[e1].A == node, a2 = c.Graph.Edges[e2].A == node;
            double s1 = a1 ? 0 : c.Roads.LengthOf(e1), s2 = a2 ? 0 : c.Roads.LengthOf(e2);
            c.Roads.At(e1, s1, out p1, out l1); c.Roads.At(e1, a1 ? s1 + 3 : s1 - 3, out q1, out m1);
            c.Roads.At(e2, s2, out p2, out l2); c.Roads.At(e2, a2 ? s2 + 3 : s2 - 3, out q2, out m2);
            Vector3 d1 = q1 - p1, d2 = q2 - p2; d1.y = 0; d2.y = 0;
            // both point away from the node: straight through = 180 deg between them; theta (deflection) = 180 - angle; hairpin = theta > 120 deg
            return Vector3.Angle(d1, d2) < 60f;
        }

        // portal: the terrain over the tunnel's own shoulder at the mouth (ground within Tol of the shoulder) is a portal defect for RG-120, not a ribbon gap
        void SeamLeg(SweepCtx c, int node, int ei, float u0, float u1, float du, string what, bool portal)
        {
            WG.GEdge e = c.Graph.Edges[ei];
            bool atA = e.A == node;
            double len = c.Roads.LengthOf(ei);
            float half = (float)e.WidthM * 0.5f, ol = SweepRoads.OutlineOf(e) - 0.1f;
            for (float u = u0; u <= u1 + 1e-4f; u += du)
            {
                if (u > len) break;
                double s = atA ? u : len - u;
                Vector3 p, left;
                c.Roads.At(ei, s, out p, out left);
                for (float lat = -ol; lat <= ol + 1e-4f; lat += 0.1f)
                {
                    SeamRays++;
                    Vector3 q = p + left * lat;
                    float y = Mathf.Abs(lat) > half && e.Span != "bridge" ? p.y - WorldGenMap.Lift + WorldGenMap.ShoulderY : p.y;
                    RaycastHit rh;
                    bool got = UnityEngine.Physics.Raycast(new Vector3(q.x, y + 2f, q.z), Vector3.down, out rh, 4f, c.Mask, QueryTriggerInteraction.Ignore);
                    if (got && c.Src.IsRoad(rh.collider) && Mathf.Abs(rh.point.y - y) <= Tol) continue;
                    bool portalGround = portal && got && Mathf.Abs(rh.point.y - y) <= Tol;
                    c.Sink.Add("seam_gap", c, q.x, got ? rh.point.y : y, q.z, ei, (float)s, got ? rh.point.y - y : -99f, what + (got ? ", first hit " + rh.collider.name : ", no hit within 2 m") + ", lateral " + lat.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + (portalGround ? " (terrain over the tunnel shoulder at the mouth)" : ""), portalGround, portalGround ? "RG-120" : null);
                }
            }
        }
    }
}
