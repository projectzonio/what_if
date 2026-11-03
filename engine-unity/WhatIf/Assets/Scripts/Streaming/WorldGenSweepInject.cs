using System.Collections.Generic;
using NightRacer.Streaming;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-122 --sweep-inject step|collider|wall|seam|hole|all: one planted defect of each kind, applied to the built Unity objects of the target sector right after
    // its 3 x 3 window is loaded (no hook in WorldGenSectorSource: the sector's GameObjects are found under the stream holder by name). Every kind must be found by
    // the passes at the planted position: step -> step, collider -> ground_over_road, wall -> wall_in_lane, seam -> seam_gap, hole -> hole.
    public sealed class WorldGenSweepInject
    {
        public static readonly string[] Kinds = { "step", "collider", "wall", "seam", "hole" };
        public sealed class Plant { public string Kind, Expect, Sector, Detail = ""; public Vector3 At; public float Radius; public bool Applied; public SectorId Id; }
        public readonly List<Plant> Plants = new List<Plant>();
        readonly List<GameObject> temp = new List<GameObject>();
        public SectorId Target, ColliderTarget;
        public bool HasCollider;

        public WorldGenSweepInject(string list, SectorId target, SectorId colliderTarget)
        {
            Target = target; ColliderTarget = colliderTarget;
            var want = new List<string>(list == "all" ? Kinds : list.Split(','));
            foreach (string k in Kinds)
                if (want.Contains(k))
                    Plants.Add(new Plant { Kind = k, Expect = k == "collider" ? "ground_over_road" : k == "wall" ? "wall_in_lane" : k == "seam" ? "seam_gap" : k, Id = k == "collider" ? colliderTarget : target, Sector = (k == "collider" ? colliderTarget : target).ToString() });
            foreach (string k in want) if (System.Array.IndexOf(Kinds, k) < 0) Plants.Add(new Plant { Kind = k, Expect = "?", Detail = "unknown inject kind (step|collider|wall|seam|hole|all)" });
        }

        static Transform SectorRoot(Transform holder, SectorId id) { return holder != null ? holder.Find("Sector " + id) : null; }

        public void Apply(SweepCtx c, Transform holder)
        {
            foreach (Plant p in Plants)
            {
                if (p.Applied || p.Expect == "?" || !(p.Id == c.Centre)) continue;
                Transform root = SectorRoot(holder, c.Centre);
                if (root == null) { p.Detail = "sector " + c.Centre + " has no built root"; continue; }
                switch (p.Kind)
                {
                    case "step": Step(c, root, p); break;
                    case "collider": Collider(c, root, p); break;
                    case "wall": Wall(c, p); break;
                    case "seam": Seam(c, root, p); break;
                    case "hole": Hole(c, root, p); break;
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
            Vector3[] v = m.vertices; int[] t = m.triangles;
            float ax = (float)e.Pts[i].X, az = (float)e.Pts[i].Z, bx = (float)e.Pts[i + 1].X, bz = (float)e.Pts[i + 1].Z, dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            float ol = SweepRoads.OutlineOf(e) + 0.1f;
            int moved = 0; var done = new HashSet<int>();
            for (int k = 0; k < t.Length; k += 3)
            {
                Vector3 cen = (v[t[k]] + v[t[k + 1]] + v[t[k + 2]]) / 3f;
                float u = ((cen.x - ax) * dx + (cen.z - az) * dz) / l2;
                if (u <= 0f || u >= 1f) continue;
                float ex = cen.x - (ax + dx * u), ez = cen.z - (az + dz * u);
                if (ex * ex + ez * ez > ol * ol) continue;
                for (int q = 0; q < 3; q++) if (done.Add(t[k + q])) { v[t[k + q]].y -= 0.15f; moved++; }
            }
            m.vertices = v; m.RecalculateBounds();
            Recook(road.GetComponent<MeshCollider>(), m);
            p.At = new Vector3((ax + bx) * 0.5f, (float)e.H[i], (az + bz) * 0.5f); p.Radius = Mathf.Sqrt(l2) * 0.5f + 3f; p.Applied = moved > 0;
            p.Detail = "edge " + ei + " segment " + i + " (s " + c.Roads.Station(ei, i).ToString("F0") + "-" + c.Roads.Station(ei, i + 1).ToString("F0") + " m) lowered 15 cm, " + moved + " vertices";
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
            float lane = (float)e.WidthM * 0.25f;
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = "RG-122 inject wall";
            g.transform.position = at + left * lane + Vector3.up * 0.55f;
            g.transform.rotation = Quaternion.LookRotation(Vector3.Cross(left, Vector3.up), Vector3.up);
            g.transform.localScale = new Vector3(1.0f, 1.3f, 0.4f);
            temp.Add(g);
            p.At = at + left * lane; p.Radius = 2.5f; p.Applied = true;
            p.Detail = "box 1.0 x 1.3 x 0.4 m in the left lane of edge " + ei + " at s " + s.ToString("F0") + " m";
        }

        void Seam(SweepCtx c, Transform root, Plant p)
        {
            List<int> nodes;
            if (!c.Roads.NodeCells.TryGetValue(c.Centre, out nodes)) { p.Detail = "no node in the sector"; return; }
            foreach (int node in nodes)
            {
                if (c.Roads.Degree[node] != 2) continue;
                List<int> inc = c.Roads.Incident[node];
                if (inc.Count != 2 || inc[0] == inc[1]) continue;
                WG.GEdge e1 = c.Graph.Edges[inc[0]], e2 = c.Graph.Edges[inc[1]];
                if (e1.Span != "ground" || e2.Span != "ground") continue;
                if (e2.A != node) { WG.GEdge t = e1; e1 = e2; e2 = t; }
                if (e2.A != node || e2.Pts.Length < 3) continue;   // e2 starts at the node: its first segment belongs to the node's sector
                double seg2 = WG.V2.Dist(e2.Pts[0], e2.Pts[1]);
                if (seg2 < 4.0 || c.Roads.LengthOf(e1.Id) < 10 || c.Roads.LengthOf(e2.Id) < 10) continue;
                WG.V2 d2v = (e2.Pts[1] - e2.Pts[0]).Unit;
                WG.V2 d1v = (e1.A == node ? e1.Pts[1] - e1.Pts[0] : e1.Pts[e1.Pts.Length - 2] - e1.Pts[e1.Pts.Length - 1]).Unit;
                double defl = 180.0 - System.Math.Acos(System.Math.Max(-1.0, System.Math.Min(1.0, WG.V2.Dot(d1v, d2v)))) * 180.0 / System.Math.PI;
                if (defl < 2.0 || defl > 30.0) continue;
                Transform road = root.Find("Road");
                MeshFilter mf = road != null ? road.GetComponent<MeshFilter>() : null;
                if (mf == null) { p.Detail = "no road mesh"; return; }
                Mesh m = mf.sharedMesh;
                Vector3[] v = m.vertices; int[] t3 = m.triangles;
                WG.GNode gn = c.Graph.Nodes[node];
                Vector3 n0 = new Vector3((float)gn.P.X, 0f, (float)gn.P.Z), d2 = new Vector3((float)d2v.X, 0f, (float)d2v.Z), d1 = new Vector3((float)d1v.X, 0f, (float)d1v.Z), l2 = new Vector3(-d2.z, 0f, d2.x);
                float ol = SweepRoads.OutlineOf(e2);
                int moved = 0; var done = new HashSet<int>();
                for (int k = 0; k < t3.Length; k += 3)
                {
                    Vector3 cen = (v[t3[k]] + v[t3[k + 1]] + v[t3[k + 2]]) / 3f - n0; cen.y = 0f;
                    if (cen.magnitude > (float)seg2 + ol || Vector3.Dot(cen, d2) <= Vector3.Dot(cen, d1)) continue;   // a triangle of e2's first quad, not of e1's last one
                    for (int q = 0; q < 3; q++)
                    {
                        int vi = t3[k + q];
                        Vector3 r = v[vi] - n0; r.y = 0f;
                        if (Vector3.Dot(r, d2) >= 0.5f * (float)seg2 || r.magnitude > ol * 1.6f + 0.5f || !done.Add(vi)) continue;   // the node end line only
                        float lat = Vector3.Dot(r, l2);
                        if (lat <= 0f) continue;
                        v[vi] += d2 * (0.3f * Mathf.Clamp01(lat / ol));
                        moved++;
                    }
                }
                if (moved == 0) continue;
                m.vertices = v; m.RecalculateBounds();
                Recook(road.GetComponent<MeshCollider>(), m);
                p.At = new Vector3(n0.x, (float)gn.Y, n0.z) + l2 * (ol * 0.8f) + d2 * 0.12f; p.Radius = 1.5f; p.Applied = true;
                p.Detail = "degree-2 node " + node + " (edges " + e1.Id + " / " + e2.Id + ", deflection " + defl.ToString("F1") + " deg): left end of edge " + e2.Id + " pulled back up to 0.3 m, " + moved + " vertices";
                return;
            }
            p.Detail = "no degree-2 ground node with deflection 2-30 deg in the sector";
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
                p.Detail = removed + " terrain triangles removed (tile cells " + ci + "/" + cj + " and " + (ci + 1) + "/" + cj + "), 10 m beside the edge of road " + ei + " at s " + s.ToString("F0") + " m";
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
