using System;
using System.Collections.Generic;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>Materials of the playground. Existing Bench materials are reused; wet asphalt, gravel and the bump stripes are the only new assets (Assets/Materials/Playground).</summary>
    public sealed class PgMaterials
    {
        public Material dry, wet, gravel, grass, wallA, wallB, bump, line;

        public Material Get(string key)
        {
            switch (key)
            {
                case "dry": return dry;
                case "wet": return wet;
                case "gravel": return gravel;
                case "grass": return grass;
                case "wall_a": return wallA;
                case "wall_b": return wallB;
                case "bump": return bump;
                case "line": return line;
                default: return null;
            }
        }

        public bool Complete => dry && wet && gravel && grass && wallA && wallB && bump && line;
    }

    /// <summary>Marks a wall / barrier collider so a contact counter can tell it from the ground (used by the lap and reset tests).</summary>
    public sealed class PgWall : MonoBehaviour { }

    /// <summary>Counts hull contacts with <see cref="PgWall"/> colliders (events and steps spent touching). Test and HUD use.</summary>
    public sealed class PgWallCounter : MonoBehaviour
    {
        public int Enter, Stay, OtherEnter;
        void OnCollisionEnter(Collision c) { if (c.collider.GetComponent<PgWall>() != null) Enter++; else OtherEnter++; }
        void OnCollisionStay(Collision c) { if (c.collider.GetComponent<PgWall>() != null) Stay++; }
    }

    /// <summary>Accumulates triangles with a requested face normal: the winding is flipped when needed (Unity front face normal = cross(b - a, c - a)).</summary>
    sealed class MeshAcc
    {
        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<int> T = new List<int>();
        public int Add(Vector3 p) { V.Add(p); return V.Count - 1; }

        public void Tri(int a, int b, int c, Vector3 want)
        {
            Vector3 n = Vector3.Cross(V[b] - V[a], V[c] - V[a]);
            if (Vector3.Dot(n, want) < 0f) { int t = b; b = c; c = t; }
            T.Add(a); T.Add(b); T.Add(c);
        }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            if (V.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(V);
            m.SetTriangles(T, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>Builds the playground from <see cref="PlaygroundSpec"/> out of code-made primitives and meshes (no external asset, 1 unit = 1 m).</summary>
    public sealed class PlaygroundWorld
    {
        public GameObject Root { get; private set; }
        public PlaygroundSpec Spec { get; private set; }
        public readonly Dictionary<string, Transform> MarkerTransforms = new Dictionary<string, Transform>();
        public int ColliderCount, TriangleCount, RendererCount;

        struct Station { public Vector2 Pos, Right; public float Y; }

        public static PlaygroundWorld Build(PlaygroundSpec spec, PgMaterials mats)
        {
            var w = new PlaygroundWorld { Spec = spec };
            w.Root = new GameObject("Playground");
            w.BuildBoxes(mats);
            w.BuildRoads(mats);
            w.BuildRing(mats);
            w.BuildIsland(mats);
            w.BuildHairpinWall(mats);
            w.BuildStripes(mats);
            w.BuildMarkers();
            UPhysics.SyncTransforms();
            foreach (Collider c in w.Root.GetComponentsInChildren<Collider>()) w.ColliderCount++;
            foreach (Renderer r in w.Root.GetComponentsInChildren<Renderer>()) w.RendererCount++;
            return w;
        }

        public void Destroy() { if (Root != null) UnityEngine.Object.Destroy(Root); }

        GameObject Child(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent != null ? parent : Root.transform, false);
            return go;
        }

        // ------------------------------------------------------------ boxes (slab, pad, patches, barrier)

        void BuildBoxes(PgMaterials mats)
        {
            foreach (PgBox b in Spec.Boxes)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = b.Name;
                go.transform.SetParent(Root.transform, false);
                go.transform.position = new Vector3(b.Centre.x, b.TopY - b.Height * 0.5f, b.Centre.y);
                go.transform.localScale = new Vector3(b.Size.x, b.Height, b.Size.y);
                go.GetComponent<MeshRenderer>().sharedMaterial = mats.Get(b.Material);
                if (b.Wall) go.AddComponent<PgWall>();
                if (b.Surface != null) b.Surface.Apply(go.AddComponent<SurfaceTag>());
            }
        }

        // ------------------------------------------------------------ road ribbons

        List<Station> TrackStations(float a, float b)
        {
            var list = new List<Station>();
            foreach (float s in Spec.Stations(a, b))
            {
                Spec.Track.Sample(s, out Vector2 p, out float psi);
                list.Add(new Station { Pos = p, Right = new Vector2(Mathf.Cos(psi), -Mathf.Sin(psi)), Y = Spec.Elevation.HeightAt(s) + PlaygroundSpec.RoadYOffset });
            }
            return list;
        }

        Mesh RibbonMesh(string name, List<Station> st, float hw)
        {
            var m = new MeshAcc();
            int n = st.Count;
            var left = new int[n];
            var right = new int[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 l = st[i].Pos - st[i].Right * hw, r = st[i].Pos + st[i].Right * hw;
                left[i] = m.Add(new Vector3(l.x, st[i].Y, l.y));
                right[i] = m.Add(new Vector3(r.x, st[i].Y, r.y));
            }
            Vector3 up = Vector3.up;
            for (int i = 0; i + 1 < n; i++)
            {
                m.Tri(left[i], left[i + 1], right[i], up);
                m.Tri(right[i], left[i + 1], right[i + 1], up);
            }
            // skirts down to the ground slab so that hill and bumps are solid from the side (separate vertices: flat shading at the edge)
            float bottom = PlaygroundSpec.SlabTop;
            for (int side = 0; side < 2; side++)
            {
                for (int i = 0; i + 1 < n; i++)
                {
                    Vector3 e0 = m.V[side == 0 ? left[i] : right[i]], e1 = m.V[side == 0 ? left[i + 1] : right[i + 1]];
                    Vector2 outward2 = side == 0 ? -st[i].Right : st[i].Right;
                    var outward = new Vector3(outward2.x, 0f, outward2.y);
                    int a0 = m.Add(e0), a1 = m.Add(e1), b0 = m.Add(new Vector3(e0.x, bottom, e0.z)), b1 = m.Add(new Vector3(e1.x, bottom, e1.z));
                    m.Tri(a0, a1, b0, outward);
                    m.Tri(b0, a1, b1, outward);
                }
            }
            TriangleCount += m.T.Count / 3;
            return m.ToMesh(name);
        }

        GameObject Piece(string name, Mesh mesh, Material mat, PgSurface surface)
        {
            var go = Child(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
            surface.Apply(go.AddComponent<SurfaceTag>());
            return go;
        }

        static string MatKey(PgSurface s)
        {
            if (s == PgSurface.Wet) return "wet";
            if (s == PgSurface.Gravel) return "gravel";
            if (s == PgSurface.Grass) return "grass";
            return "dry";
        }

        void BuildRoads(PgMaterials mats)
        {
            foreach (PgSection sec in Spec.Sections)
                Piece(sec.Name, RibbonMesh(sec.Name, TrackStations(sec.S0, sec.S1), PlaygroundSpec.RoadHalfWidth), mats.Get(MatKey(sec.Surface)), sec.Surface);
        }

        // the three quarters of the ring that the circuit does not use: clockwise from the east point (where the driven quarter ends) back to the north point
        void BuildRing(PgMaterials mats)
        {
            Vector2 c = Spec.IslandCentre;
            float r = PlaygroundSpec.RingRadius;
            var st = new List<Station>();
            int n = Mathf.CeilToInt(270f * Mathf.Deg2Rad * r / 2f);
            for (int i = 0; i <= n; i++)
            {
                float th = 270f * Mathf.Deg2Rad * i / n;
                Vector2 pos = c + new Vector2(Mathf.Cos(th), -Mathf.Sin(th)) * r;
                Vector2 dir = new Vector2(-Mathf.Sin(th), -Mathf.Cos(th));
                st.Add(new Station { Pos = pos, Right = new Vector2(dir.y, -dir.x), Y = PlaygroundSpec.RoadYOffset });
            }
            Piece("Ring_Extra", RibbonMesh("Ring_Extra", st, PlaygroundSpec.RoadHalfWidth), mats.dry, PgSurface.Dry);
        }

        // ------------------------------------------------------------ roundabout island with kerb

        void BuildIsland(PgMaterials mats)
        {
            Vector2 c = Spec.IslandCentre;
            float r = PlaygroundSpec.IslandRadius, top = PlaygroundSpec.KerbHeight, bottom = PlaygroundSpec.SlabTop;
            const int seg = 48;
            var cap = new MeshAcc();
            int ctr = cap.Add(new Vector3(c.x, top, c.y));
            var ring = new int[seg];
            for (int i = 0; i < seg; i++)
            {
                float a = 2f * Mathf.PI * i / seg;
                ring[i] = cap.Add(new Vector3(c.x + r * Mathf.Cos(a), top, c.y - r * Mathf.Sin(a)));
            }
            for (int i = 0; i < seg; i++) cap.Tri(ctr, ring[i], ring[(i + 1) % seg], Vector3.up);
            var wall = new MeshAcc();
            for (int i = 0; i < seg; i++)
            {
                float a0 = 2f * Mathf.PI * i / seg, a1 = 2f * Mathf.PI * (i + 1) / seg;
                Vector3 p0 = new Vector3(c.x + r * Mathf.Cos(a0), top, c.y - r * Mathf.Sin(a0)), p1 = new Vector3(c.x + r * Mathf.Cos(a1), top, c.y - r * Mathf.Sin(a1));
                Vector3 outward = new Vector3(Mathf.Cos((a0 + a1) * 0.5f), 0f, -Mathf.Sin((a0 + a1) * 0.5f));
                int t0 = wall.Add(p0), t1 = wall.Add(p1), b0 = wall.Add(new Vector3(p0.x, bottom, p0.z)), b1 = wall.Add(new Vector3(p1.x, bottom, p1.z));
                wall.Tri(t0, t1, b0, outward);
                wall.Tri(b0, t1, b1, outward);
            }
            TriangleCount += cap.T.Count / 3 + wall.T.Count / 3;
            var island = Child("Island");
            Mesh capMesh = cap.ToMesh("Island_Top"), wallMesh = wall.ToMesh("Island_Kerb");
            var topGo = Child("Island_Top", island.transform);
            topGo.AddComponent<MeshFilter>().sharedMesh = capMesh;
            topGo.AddComponent<MeshRenderer>().sharedMaterial = mats.grass;
            topGo.AddComponent<MeshCollider>().sharedMesh = capMesh;
            PgSurface.Grass.Apply(topGo.AddComponent<SurfaceTag>());
            var kerbGo = Child("Island_Kerb", island.transform);
            kerbGo.AddComponent<MeshFilter>().sharedMesh = wallMesh;
            kerbGo.AddComponent<MeshRenderer>().sharedMaterial = mats.wallA;
            kerbGo.AddComponent<MeshCollider>().sharedMesh = wallMesh;
        }

        // ------------------------------------------------------------ tyre wall on the outside of the hairpin

        void BuildHairpinWall(PgMaterials mats)
        {
            PgTrack.Seg g = Spec.Track.Segs[PgTrack.SegHairpin];
            var parent = Child("Hairpin_Wall");
            int n = Mathf.CeilToInt(g.Length / 3f);
            for (int i = 0; i < n; i++)
            {
                float s = g.S0 + (i + 0.5f) * g.Length / n;
                Spec.Track.Sample(s, out Vector2 p, out float psi);
                Vector2 left = new Vector2(-Mathf.Cos(psi), Mathf.Sin(psi));    // the outside of a right-hand arc
                Vector2 pos = p + left * (PlaygroundSpec.RoadHalfWidth + 0.7f);
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Wall_" + i;
                go.transform.SetParent(parent.transform, false);
                go.transform.SetPositionAndRotation(new Vector3(pos.x, 0.45f, pos.y), Quaternion.Euler(0f, psi * Mathf.Rad2Deg, 0f));
                go.transform.localScale = new Vector3(0.8f, 0.9f, g.Length / n + 0.4f);
                go.GetComponent<MeshRenderer>().sharedMaterial = mats.wallB;
                go.AddComponent<PgWall>();
            }
        }

        // ------------------------------------------------------------ painted stripes (visual only): bumps, start line, checkpoints

        void Stripe(Transform parent, string name, float s, float width, float lengthAlong, float yTop, Material mat)
        {
            Spec.Track.Sample(s, out Vector2 p, out float psi);
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(new Vector3(p.x, yTop - 0.005f, p.y), Quaternion.Euler(0f, psi * Mathf.Rad2Deg, 0f));
            go.transform.localScale = new Vector3(width, 0.01f, lengthAlong);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        void BuildStripes(PgMaterials mats)
        {
            var parent = Child("Stripes").transform;
            PgElevation el = Spec.Elevation;
            for (int k = 0; k < PgElevation.RidgeCount; k++)
            {
                float s = el.RidgeCentre(k);
                Stripe(parent, "Ridge_" + k, s, 2f * PlaygroundSpec.RoadHalfWidth - 0.4f, 0.25f, el.HeightAt(s) + PlaygroundSpec.RoadYOffset + 0.012f, mats.bump);
            }
            foreach (float d in new[] { -1.6f, 1.6f })
            {
                float s = el.BigBumpCentre + d;
                Stripe(parent, "BigBump_" + (d < 0f ? "A" : "B"), s, 2f * PlaygroundSpec.RoadHalfWidth - 0.4f, 0.3f, el.HeightAt(s) + PlaygroundSpec.RoadYOffset + 0.012f, mats.bump);
            }
            for (float u = 8f; u < PgElevation.HillLength; u += 8f)   // lines across the hill: the slope is hard to read on flat colours
            {
                float s = el.HillStart + u;
                Stripe(parent, "HillLine_" + (int)u, s, 2f * PlaygroundSpec.RoadHalfWidth - 0.4f, 0.3f, el.HeightAt(s) + PlaygroundSpec.RoadYOffset + 0.012f, mats.line);
            }
            Stripe(parent, "StartLine", 0f, 2f * PlaygroundSpec.RoadHalfWidth, 1.2f, PlaygroundSpec.RoadYOffset + 0.012f, mats.line);
            foreach (PgCheckpoint cp in Spec.Checkpoints)
                Stripe(parent, cp.Name + "_Line", cp.S, 2f * PlaygroundSpec.RoadHalfWidth, 0.5f, cp.Position.y + 0.012f, mats.line);
        }

        // ------------------------------------------------------------ named marker transforms

        void BuildMarkers()
        {
            var parent = Child("Markers").transform;
            foreach (PgMarker m in Spec.Markers)
            {
                var t = new GameObject(m.Name).transform;
                t.SetParent(parent, false);
                t.SetPositionAndRotation(m.Position, m.Rotation);
                MarkerTransforms[m.Name] = t;
            }
        }

        // ------------------------------------------------------------ queries

        /// <summary>Downward ray from 'above' metres over the point; true when it hits playground geometry.</summary>
        public static bool Probe(Vector3 point, out RaycastHit hit, float above = 6f)
        {
            return UPhysics.Raycast(new Vector3(point.x, point.y + above, point.z), Vector3.down, out hit, above + 20f, ~(1 << VehiclePhysicsAdapter.CarLayer), QueryTriggerInteraction.Ignore);
        }
    }
}
