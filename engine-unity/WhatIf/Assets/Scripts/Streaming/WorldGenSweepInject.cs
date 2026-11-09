using System.Collections.Generic;
using NightRacer.Streaming;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-122 --sweep-inject step|collider|wall|seam|hole|all; barrier only by name: one planted defect of each kind, applied to the built Unity objects of the target sector right after
    // its 3 x 3 window is loaded (no hook in WorldGenSectorSource: the sector's GameObjects are found under the stream holder by name). Every kind must be found by
    // the passes at the planted position: step -> step, collider -> ground_over_road, wall -> wall_in_lane, seam -> seam_gap, hole -> hole.
    public sealed class WorldGenSweepInject
    {
        public static readonly string[] Kinds = { "step", "collider", "wall", "seam", "hole" };
        public const string BarrierKind = "barrier";   // RG-139: explicit only (not in "all"): needs a deck over terrain at most 1 m lower, which not every window has
        public sealed class Plant { public string Kind, Expect, Sector, Detail = ""; public Vector3 At; public float Radius; public bool Applied; public SectorId Id; }
        public readonly List<Plant> Plants = new List<Plant>();
        readonly List<GameObject> temp = new List<GameObject>();
        public SectorId Target, ColliderTarget;
        public bool HasCollider;

        public WorldGenSweepInject(string list, SectorId target, SectorId colliderTarget)
        {
            Target = target; ColliderTarget = colliderTarget;
            var want = new List<string>(list == "all" ? Kinds : list.Split(','));
            foreach (string k in new List<string>(Kinds) { BarrierKind })
                if (want.Contains(k))
                    Plants.Add(new Plant { Kind = k, Expect = k == "collider" ? "ground_over_road|road_missing" : k == "wall" ? "wall_in_lane" : k == "seam" ? "seam_gap" : k == "barrier" ? "trap|bridge_edge|fall_off" : k, Id = k == "collider" ? colliderTarget : target, Sector = (k == "collider" ? colliderTarget : target).ToString() });
            foreach (string k in want) if (System.Array.IndexOf(Kinds, k) < 0 && k != BarrierKind) Plants.Add(new Plant { Kind = k, Expect = "?", Detail = "unknown inject kind (step|collider|wall|seam|hole|all; barrier only by name)" });
        }

        static Transform SectorRoot(Transform holder, SectorId id) { return holder != null ? holder.Find("Sector " + id) : null; }

        public void Apply(SweepCtx c, Transform holder)
        {
            // the collider plant goes to its own sector; every other kind is tried in each walked sector (walk order, never the collider's sector) until it applies:
            // a window centred on a bridge or a tunnel has no ground segment or degree-2 node in its centre sector (i1, 2026-11-03)
            foreach (Plant p in Plants)
            {
                if (p.Applied || p.Expect == "?") continue;
                if (p.Kind == "collider" ? !(p.Id == c.Centre) : c.Centre == ColliderTarget) continue;
                p.Id = c.Centre; p.Sector = c.Centre.ToString();
                Transform root = SectorRoot(holder, c.Centre);
                if (root == null) { p.Detail = "sector " + c.Centre + " has no built root"; continue; }
                switch (p.Kind)
                {
                    case "step": Step(c, root, p); break;
                    case "collider": Collider(c, root, p); break;
                    case "wall": Wall(c, p); break;
                    case "seam": Seam(c, root, p); break;
                    case "hole": Hole(c, root, p); break;
                    case "barrier": Barrier(c, root, p); break;
                }
            }
            UnityEngine.Physics.SyncTransforms();
        }

        public void Cleanup()
        {
            foreach (GameObject g in temp) if (g != null) Object.DestroyImmediate(g);
            temp.Clear();
        }

        static void Recook(MeshCollider mc, Mesh m) { mc.sharedMesh = null; mc.sharedMesh = m; }
        static string F0(double d) { return d.ToString("F0", System.Globalization.CultureInfo.InvariantCulture); }
        static string F1(double d) { return d.ToString("F1", System.Globalization.CultureInfo.InvariantCulture); }

        // a ground edge segment i -> i+1 with both points in the sector, >= 30 m from both edge ends; skip = how many to pass over (step 0, wall 1, hole 2)
        static bool PickSegment(SweepCtx c, int skip, out int edge, out int seg)
        {
            edge = -1; seg = -1;
            float x0 = c.World.Grid.MinX(c.Centre), z0 = c.World.Grid.MinZ(c.Centre), cs = WorldGenMap.CellSize;
            int found = 0;
            foreach (int ei in c.Roads.WindowEdges)
            {
                WG.GEdge e = c.Graph.Edges[ei];
                if (e.Span != "ground" || e.Pts.Length < 4) continue;
                double len = c.Roads.LengthOf(ei);
                for (int i = 1; i < e.Pts.Length - 2; i++)
                {
                    double s0 = c.Roads.Station(ei, i), s1 = c.Roads.Station(ei, i + 1);
                    if (s0 < 30 || s1 > len - 30 || s1 - s0 < 2.5) continue;
                    bool inside = true;
                    for (int k = i; k <= i + 1; k++) if (e.Pts[k].X < x0 + 12 || e.Pts[k].X > x0 + cs - 12 || e.Pts[k].Z < z0 + 12 || e.Pts[k].Z > z0 + cs - 12) inside = false;
                    if (!inside) continue;
                    if (found++ < skip) { i += 6; continue; }
                    edge = ei; seg = i; return true;
                }
            }
            return false;
        }

        void Step(SweepCtx c, Transform root, Plant p)
        {
            int ei, i;
            if (!PickSegment(c, 0, out ei, out i)) { p.Detail = "no ground segment >= 30 m from the edge ends inside the sector"; return; }
            WG.GEdge e = c.Graph.Edges[ei];
            Transform road = root.Find("Road");
            MeshFilter mf = road != null ? road.GetComponent<MeshFilter>() : null;
            if (mf == null) { p.Detail = "no road mesh"; return; }
            Mesh m = mf.sharedMesh;
            float ax = (float)e.Pts[i].X, az = (float)e.Pts[i].Z, bx = (float)e.Pts[i + 1].X, bz = (float)e.Pts[i + 1].Z, dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            float ol = SweepRoads.OutlineOf(e) + 0.1f;
            // a real step: the segment's triangles get their own vertex copies lowered 15 cm, the neighbours keep the shared ones (lowering the shared vertices
            // only tilted the next quads, ~3 cm per 2 m, and stayed under the 5 cm tolerance: i2, 2026-11-03)
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var tan = new List<Vector4>(); var col = new List<Color>();
            m.GetVertices(v); m.GetNormals(nrm); m.GetUVs(0, uv); m.GetTangents(tan); m.GetColors(col);
            int n0 = v.Count, moved = 0, tris = 0;
            var copy = new Dictionary<int, int>();
            var subs = new List<List<int>>();
            for (int sub = 0; sub < m.subMeshCount; sub++)
            {
                var t = new List<int>(); m.GetTriangles(t, sub);
                for (int k = 0; k < t.Count; k += 3)
                {
                    Vector3 cen = (v[t[k]] + v[t[k + 1]] + v[t[k + 2]]) / 3f;
                    float u = ((cen.x - ax) * dx + (cen.z - az) * dz) / l2;
                    if (u <= 0f || u >= 1f) continue;
                    float ex = cen.x - (ax + dx * u), ez = cen.z - (az + dz * u);
                    if (ex * ex + ez * ez > ol * ol) continue;
                    tris++;
                    for (int q = 0; q < 3; q++)
                    {
                        int src = t[k + q], dst;
                        if (!copy.TryGetValue(src, out dst))
                        {
                            dst = v.Count; copy[src] = dst; moved++;
                            v.Add(v[src] + Vector3.down * 0.15f);
                            if (nrm.Count == n0) nrm.Add(nrm[src]);
                            if (uv.Count == n0) uv.Add(uv[src]);
                            if (tan.Count == n0) tan.Add(tan[src]);
                            if (col.Count == n0) col.Add(col[src]);
                        }
                        t[k + q] = dst;
                    }
                }
                subs.Add(t);
            }
            if (v.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v);
            if (nrm.Count == v.Count) m.SetNormals(nrm);
            if (uv.Count == v.Count) m.SetUVs(0, uv);
            if (tan.Count == v.Count) m.SetTangents(tan);
            if (col.Count == v.Count) m.SetColors(col);
            for (int sub = 0; sub < subs.Count; sub++) m.SetTriangles(subs[sub], sub);
            m.RecalculateBounds();
            Recook(road.GetComponent<MeshCollider>(), m);
            p.At = new Vector3((ax + bx) * 0.5f, (float)e.H[i], (az + bz) * 0.5f); p.Radius = Mathf.Sqrt(l2) * 0.5f + 3f; p.Applied = tris > 0;
            p.Detail = "edge " + ei + " segment " + i + " (s " + F0(c.Roads.Station(ei, i)) + "-" + F0(c.Roads.Station(ei, i + 1)) + " m): " + tris + " triangles detached and lowered 15 cm (" + moved + " vertex copies)";
        }

        void Collider(SweepCtx c, Transform root, Plant p)
        {
            Transform road = root.Find("Road");
            MeshCollider mc = road != null ? road.GetComponent<MeshCollider>() : null;
            if (mc == null) { p.Detail = "sector " + c.Centre + " has no road collider"; return; }
            mc.enabled = false;
            Bounds b = mc.sharedMesh.bounds;
            p.At = b.center; p.Radius = Mathf.Max(b.extents.x, b.extents.z) + 2f; p.Applied = true;
            p.Detail = "road MeshCollider of sector " + c.Centre + " disabled (mesh still drawn: visible but not solid), " + (mc.sharedMesh.triangles.Length / 3) + " triangles";
        }

        void Wall(SweepCtx c, Plant p)
        {
            int ei, i;
            if (!PickSegment(c, 1, out ei, out i)) { p.Detail = "no second ground segment inside the sector"; return; }
            WG.GEdge e = c.Graph.Edges[ei];
            double s = (c.Roads.Station(ei, i) + c.Roads.Station(ei, i + 1)) * 0.5;
            Vector3 at, left;
            c.Roads.At(ei, s, out at, out left);
            // a block 2 m long (a barrier element): the lane probes stand every 2 m, a 0.4 m slab could fall between two of them (i2, 2026-11-03);
            // its near face stays >= 0.5 m off the lane centre so the 0.3 m probe sphere does not start inside it (a sphere cast ignores an overlapped collider)
            float lane = Mathf.Max((float)e.WidthM * 0.25f, 1.0f);
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = "RG-122 inject wall";
            g.transform.position = at + left * lane + Vector3.up * 0.55f;
            g.transform.rotation = Quaternion.LookRotation(Vector3.Cross(left, Vector3.up), Vector3.up);
            g.transform.localScale = new Vector3(1.0f, 1.3f, 2.0f);
            temp.Add(g);
            p.At = at + left * lane; p.Radius = 2.5f; p.Applied = true;
            p.Detail = "box 1.0 x 1.3 x 2.0 m (across x up x along) " + F1(lane) + " m left of the centre line of edge " + ei + " at s " + F0(s) + " m";
        }

        // RG-139: the railing of a viaduct is missing (its collider off, the mesh still drawn): a car can leave the deck. The flood must find the fall (bridge_edge / fall_off) and,
        // beside shallow terrain (<= MaxDown), the cells it reaches below the deck: the guard for the flood step-down (a barrier blocks a step-down, no barrier must not).
        void Barrier(SweepCtx c, Transform root, Plant p)
        {
            Transform v = root.Find("Viaduct");
            Collider col = v != null ? v.GetComponent<Collider>() : null;
            if (col == null) { p.Detail += "; sector " + c.Centre + " has no viaduct collider"; return; }
            // a deck of its own inside the sector (>= 3 bridge samples inside): a Viaduct object can also hold only the piers / railing of a deck that passes the corner
            float x0 = c.World.Grid.MinX(c.Centre), z0 = c.World.Grid.MinZ(c.Centre), cs = WorldGenMap.CellSize;
            int deck = 0;
            foreach (int ei in c.Roads.WindowEdges)
            {
                WG.GEdge e = c.Graph.Edges[ei];
                if (e.Span != "bridge") continue;
                foreach (WG.V2 q in e.Pts) if (q.X > x0 + 8 && q.X < x0 + cs - 8 && q.Z > z0 + 8 && q.Z < z0 + cs - 8) deck++;
            }
            if (deck < 3) { p.Detail += "; sector " + c.Centre + ": only " + deck + " bridge samples inside"; return; }
            // the guard is for the flood step-down: a deck side with terrain 0.3 - 0.9 m lower (the car steps down onto it once the railing is gone) in the sector
            int shallow = 0, seen = 0; float dMin = 1e9f, dMax = -1e9f;
            if (c.World.TerrainOn)
                foreach (int ei in c.Roads.WindowEdges)
                {
                    WG.GEdge e = c.Graph.Edges[ei];
                    if (e.Span != "bridge") continue;
                    for (int k = 0; k < e.Pts.Length; k++)
                    {
                        double tx = e.Pts[System.Math.Min(k + 1, e.Pts.Length - 1)].X - e.Pts[System.Math.Max(k - 1, 0)].X, tz = e.Pts[System.Math.Min(k + 1, e.Pts.Length - 1)].Z - e.Pts[System.Math.Max(k - 1, 0)].Z, tl = System.Math.Sqrt(tx * tx + tz * tz);
                        if (tl < 1e-6 || e.Pts[k].X < x0 + 8 || e.Pts[k].X > x0 + cs - 8 || e.Pts[k].Z < z0 + 8 || e.Pts[k].Z > z0 + cs - 8) continue;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            foreach (double extra in new[] { 1.0, 2.0, 3.5 })
                            {
                                double off = e.WidthM * 0.5 + extra;
                                float drop = (float)(e.H[k] - c.World.Terrain.Height(e.Pts[k].X - tz / tl * off * side, e.Pts[k].Z + tx / tl * off * side));
                                seen++; dMin = Mathf.Min(dMin, drop); dMax = Mathf.Max(dMax, drop);
                                if (drop > 0.2f && drop < 1.0f) shallow++;
                            }
                        }
                    }
                }
            if (shallow < 1) { p.Detail += "; sector " + c.Centre + ": no deck side with terrain 0.2-1.0 m lower (" + shallow + " of " + seen + " samples, deck minus terrain " + F1(dMin) + " .. " + F1(dMax) + " m)"; return; }
            col.enabled = false;
            Bounds b = v.GetComponent<MeshRenderer>().bounds;   // a disabled collider reports empty bounds
            p.At = b.center; p.Radius = Mathf.Max(b.extents.x, b.extents.z) + 2f; p.Applied = true;
            p.Detail = "viaduct railing + piers collider of sector " + c.Centre + " disabled (mesh still drawn)";
        }

        void Seam(SweepCtx c, Transform root, Plant p)
        {
            // a degree-2 node between two non-tunnel edges (either orientation) first; seed 1 has few ground-ground degree-2 nodes (i3, i5: none in two windows),
            // so the fallback is the patch border of a junction leg - the rain's seam cross-check covers both (node +-1 m, patch border +-1 m)
            List<int> nodes;
            if (!c.Roads.NodeCells.TryGetValue(c.Centre, out nodes)) { p.Detail = "no node in the sector"; return; }
            Transform road = root.Find("Road");
            MeshFilter mf = road != null ? road.GetComponent<MeshFilter>() : null;
            if (mf == null) { p.Detail = "no road mesh"; return; }
            float x0 = c.World.Grid.MinX(c.Centre), z0 = c.World.Grid.MinZ(c.Centre), cs = WorldGenMap.CellSize;
            int candidates = 0;
            for (int pass = 0; pass < 2; pass++)
                foreach (int node in nodes)
                {
                    int deg = c.Roads.Degree[node];
                    if (pass == 0 ? deg != 2 : deg < 3) continue;
                    List<int> inc = c.Roads.Incident[node];
                    if (pass == 0 && (inc.Count != 2 || inc[0] == inc[1])) continue;
                    foreach (int ei in inc)
                    {
                        WG.GEdge e = c.Graph.Edges[ei];
                        if (e.Span == "tunnel" || e.Pts.Length < 2) continue;
                        double len = c.Roads.LengthOf(ei);
                        bool fromA = e.A == node;
                        if (!fromA && e.B != node) continue;
                        float r = pass == 0 ? 0f : (float)System.Math.Min(c.Roads.Trim(node), System.Math.Max(0.0, (len - 1.0) * 0.5));
                        if (len < 2 * r + 12) continue;
                        Vector3 end, left, ahead, la;
                        c.Roads.At(ei, fromA ? r : len - r, out end, out left);
                        c.Roads.At(ei, fromA ? r + 4 : len - r - 4, out ahead, out la);
                        Vector3 d = ahead - end; d.y = 0f; d.Normalize();
                        if (end.x < x0 + 4 || end.x > x0 + cs - 4 || end.z < z0 + 4 || end.z > z0 + cs - 4) continue;
                        candidates++;
                        Vector3 back = Vector3.zero;   // degree 2: the other leg's direction away from the node (the mitre: e's triangles lie nearer d than back)
                        if (pass == 0)
                        {
                            int oi2 = inc[0] == ei ? inc[1] : inc[0];
                            WG.GEdge o = c.Graph.Edges[oi2];
                            if (o.Span == "tunnel") continue;
                            double ol2 = c.Roads.LengthOf(oi2);
                            Vector3 oa, ob, ol3;
                            c.Roads.At(oi2, o.A == node ? 0 : ol2, out oa, out ol3);
                            c.Roads.At(oi2, o.A == node ? 4 : ol2 - 4, out ob, out ol3);
                            back = ob - oa; back.y = 0f; back.Normalize();
                        }
                        Vector3 lft = new Vector3(-d.z, 0f, d.x);
                        float ol = SweepRoads.OutlineOf(e);
                        int moved = Detach(mf.sharedMesh, end, d, back, lft, ol);
                        if (moved == 0) continue;
                        Recook(road.GetComponent<MeshCollider>(), mf.sharedMesh);
                        // the wedge runs over the whole left half of the end line (0 -> 0.3 m): its middle, radius half the outline + 2.8 m (sink clusters are 4 m cells
                        // keyed by their first drop; i6 found the wedge as 4 new clusters 1.7-6 m from a point at 0.8 x outline)
                        p.At = end + lft * (ol * 0.5f) + d * 0.1f; p.Radius = ol * 0.5f + 2.8f; p.Applied = true;
                        p.Detail = (pass == 0 ? "degree-2 node " + node : "junction " + node + " patch border (trim " + F1(r) + " m)") + ": left end of edge " + ei + " pulled back up to 0.3 m (wedge), " + moved + " vertex copies";
                        return;
                    }
                }
            p.Detail = "no usable degree-2 node or junction leg in the sector (" + candidates + " candidates, none with road triangles at the end line)";
        }

        // the wedge: the end triangles of one ribbon get their own copies of the end-line vertices, pulled along d by 0.3 m x (lateral / outline) on the left side
        static int Detach(Mesh m, Vector3 end, Vector3 d, Vector3 back, Vector3 lft, float ol)
        {
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var uv = new List<Vector2>(); var tan = new List<Vector4>(); var col = new List<Color>();
            m.GetVertices(v); m.GetNormals(nrm); m.GetUVs(0, uv); m.GetTangents(tan); m.GetColors(col);
            int n0 = v.Count, moved = 0;
            var copy = new Dictionary<int, int>();
            var subs = new List<List<int>>();
            for (int sub = 0; sub < m.subMeshCount; sub++)
            {
                var t = new List<int>(); m.GetTriangles(t, sub);
                for (int k = 0; k < t.Count; k += 3)
                {
                    Vector3 cen = (v[t[k]] + v[t[k + 1]] + v[t[k + 2]]) / 3f - end; cen.y = 0f;
                    float along = Vector3.Dot(cen, d), lat = Vector3.Dot(cen, lft);
                    if (along > 12f || Mathf.Abs(lat) > ol + 0.5f) continue;
                    if (back != Vector3.zero ? Vector3.Dot(cen, d) <= Vector3.Dot(cen, back) : along <= 0f) continue;   // this ribbon's side of the end line only
                    for (int q = 0; q < 3; q++)
                    {
                        int src = t[k + q];
                        Vector3 rv = v[src] - end; rv.y = 0f;
                        float va = Vector3.Dot(rv, d), vl = Vector3.Dot(rv, lft);
                        if (vl <= 0f || Mathf.Abs(va) > 0.35f * ol + 0.5f) continue;   // left half of the end line (a mitre tilts it by up to tan 15 deg x half width)
                        int dst;
                        if (!copy.TryGetValue(src, out dst))
                        {
                            dst = v.Count; copy[src] = dst; moved++;
                            v.Add(v[src] + d * (0.3f * Mathf.Clamp01(vl / ol)));
                            if (nrm.Count == n0) nrm.Add(nrm[src]);
                            if (uv.Count == n0) uv.Add(uv[src]);
                            if (tan.Count == n0) tan.Add(tan[src]);
                            if (col.Count == n0) col.Add(col[src]);
                        }
                        t[k + q] = dst;
                    }
                }
                subs.Add(t);
            }
            if (moved == 0) return 0;
            if (v.Count > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v);
            if (nrm.Count == v.Count) m.SetNormals(nrm);
            if (uv.Count == v.Count) m.SetUVs(0, uv);
            if (tan.Count == v.Count) m.SetTangents(tan);
            if (col.Count == v.Count) m.SetColors(col);
            for (int sub = 0; sub < subs.Count; sub++) m.SetTriangles(subs[sub], sub);
            m.RecalculateBounds();
            return moved;
        }

        void Hole(SweepCtx c, Transform root, Plant p)
        {
            if (!c.World.TerrainOn) { p.Detail = "flat spec: the ground is one quad per sector, no 4-triangle hole possible"; return; }
            int ei, i;
            if (!PickSegment(c, 2, out ei, out i) && !PickSegment(c, 0, out ei, out i)) { p.Detail = "no ground segment inside the sector"; return; }
            WG.GEdge e = c.Graph.Edges[ei];
            double s = (c.Roads.Station(ei, i) + c.Roads.Station(ei, i + 1)) * 0.5;
            Vector3 at, left;
            c.Roads.At(ei, s, out at, out left);
            float x0 = c.World.Grid.MinX(c.Centre), z0 = c.World.Grid.MinZ(c.Centre);
            foreach (float side in new[] { 1f, -1f })
            {
                Vector3 q = at + left * side * ((float)e.WidthM * 0.5f + 10f);
                int ci = Mathf.FloorToInt((q.x - x0) / WorldGenMap.TileStep), cj = Mathf.FloorToInt((q.z - z0) / WorldGenMap.TileStep);
                int n = (int)(WorldGenMap.CellSize / WorldGenMap.TileStep), w = n + 1;
                if (ci < 1 || cj < 1 || ci + 2 >= n || cj + 1 >= n) continue;
                Transform gt = root.Find("Ground");
                MeshFilter mf = gt != null ? gt.GetComponent<MeshFilter>() : null;
                if (mf == null) { p.Detail = "no ground mesh"; return; }
                Mesh m = mf.sharedMesh;
                int[] t = m.triangles;
                var drop = new HashSet<long>();
                for (int k = ci; k <= ci + 1; k++)
                {
                    int a = cj * w + k, b = (cj + 1) * w + k, cc = (cj + 1) * w + k + 1, d = cj * w + k + 1;
                    drop.Add(Key(a, b, cc)); drop.Add(Key(a, cc, d));
                }
                var keep = new List<int>(t.Length);
                int removed = 0;
                for (int k = 0; k < t.Length; k += 3)
                {
                    if (drop.Contains(Key(t[k], t[k + 1], t[k + 2]))) { removed++; continue; }
                    keep.Add(t[k]); keep.Add(t[k + 1]); keep.Add(t[k + 2]);
                }
                if (removed == 0) continue;
                m.SetTriangles(keep, 0);
                Recook(gt.GetComponent<MeshCollider>(), m);
                p.At = new Vector3(x0 + (ci + 1) * WorldGenMap.TileStep, at.y, z0 + (cj + 0.5f) * WorldGenMap.TileStep); p.Radius = 5f; p.Applied = true;
                p.Detail = removed + " terrain triangles removed (tile cells " + ci + "/" + cj + " and " + (ci + 1) + "/" + cj + "), 10 m beside the edge of road " + ei + " at s " + s.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m";
                return;
            }
            p.Detail = "the cell 10 m beside the road is outside the tile or already open";
        }

        static long Key(int a, int b, int c)
        {
            // order-independent key of one triangle (the tile writes (a, b, c) and (a, c, d) in that order; sort anyway)
            int x = Mathf.Min(a, Mathf.Min(b, c)), z = Mathf.Max(a, Mathf.Max(b, c)), y = a + b + c - x - z;
            return ((long)x << 42) | ((long)y << 21) | (long)z;
        }
    }
}
