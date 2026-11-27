using System.Collections.Generic;
using UnityEngine;

namespace NightRacer.StreamingRuntime
{
    /// <summary>RG-154: original procedural meshes of the V2 scatter (RG-149 D2), built once at start. Flat shaded (a vertex per triangle corner), vertex colour = part colour
    /// (trunk / crown, wall / roof), no UVs. Local frame: origin at the foot, Y up, house width axis = local X (the Scatter Instance yaw), ridge along X. Units: metres at Scale 1.</summary>
    public static class WorldGenScatterMeshes
    {
        sealed class B
        {
            public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>(); public readonly List<Color32> C = new List<Color32>(); public readonly List<int> I = new List<int>();
            // one triangle; the winding is fixed so that the face looks away from the interior point (no dependency on the corner order of the caller)
            public void Tri(Vector3 a, Vector3 b, Vector3 c, Color32 col, Vector3 inside)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(n, (a + b + c) / 3f - inside) < 0f) { Vector3 t = b; b = c; c = t; n = -n; }
                n.Normalize();
                int o = V.Count;
                V.Add(a); V.Add(b); V.Add(c); N.Add(n); N.Add(n); N.Add(n); C.Add(col); C.Add(col); C.Add(col);
                I.Add(o); I.Add(o + 1); I.Add(o + 2);
            }
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 col, Vector3 inside) { Tri(a, b, c, col, inside); Tri(a, c, d, col, inside); }
            // cone: ring of n sides at height y0 (radius r), apex at y1; capBase adds the bottom disc
            public void Cone(int n, float r, float y0, float y1, Color32 col, bool capBase)
            {
                var inside = new Vector3(0, (y0 + y1) * 0.5f, 0); var apex = new Vector3(0, y1, 0); var cen = new Vector3(0, y0, 0);
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = Ring(i, n, r, y0), q = Ring(i + 1, n, r, y0);
                    Tri(p, apex, q, col, inside);
                    if (capBase) Tri(cen, p, q, col, inside);
                }
            }
            public void Prism(int n, float r, float y0, float y1, Color32 col)
            {
                var inside = new Vector3(0, (y0 + y1) * 0.5f, 0);
                for (int i = 0; i < n; i++) Quad(Ring(i, n, r, y0), Ring(i + 1, n, r, y0), Ring(i + 1, n, r, y1), Ring(i, n, r, y1), col, inside);
            }
            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(V); m.SetNormals(N); m.SetColors(C); m.SetIndices(I, MeshTopology.Triangles, 0);
                m.RecalculateBounds(); m.UploadMeshData(true);
                return m;
            }
        }

        static Vector3 Ring(int i, int n, float r, float y) { float a = i * 2f * Mathf.PI / n; return new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r); }

        public static readonly Color32 Trunk = new Color32(82, 56, 36, 255), Crown = new Color32(34, 78, 30, 255), Leaf = new Color32(46, 92, 34, 255), Wall = new Color32(200, 190, 168, 255), Roof = new Color32(128, 52, 36, 255);

        /// <summary>Tree LOD1: octagonal trunk (16 tris) + three stacked octagonal cones with bases (48 tris) = 64 tris, about 8.5 m tall.</summary>
        public static Mesh TreeLod1()
        {
            var b = new B();
            b.Prism(8, 0.28f, 0f, 2.2f, Trunk);
            b.Cone(8, 2.1f, 1.6f, 5.2f, Crown, true);
            b.Cone(8, 1.6f, 3.6f, 7.0f, Crown, true);
            b.Cone(8, 1.0f, 5.6f, 8.6f, Crown, true);
            return b.ToMesh("scatter tree LOD1");
        }

        /// <summary>Tree LOD2: one hexagonal cone with base, 12 tris.</summary>
        public static Mesh TreeLod2()
        {
            var b = new B();
            b.Cone(6, 2.0f, 1.0f, 8.4f, Crown, true);
            return b.ToMesh("scatter tree LOD2");
        }

        /// <summary>Bush: 8-sided dome (base ring r 0.6, belly ring r 1.1 at 0.55 m, apex 1.1 m), 24 tris.</summary>
        public static Mesh Bush()
        {
            var b = new B(); var inside = new Vector3(0, 0.4f, 0); var apex = new Vector3(0, 1.1f, 0);
            for (int i = 0; i < 8; i++)
            {
                Vector3 b0 = Ring(i, 8, 0.6f, 0f), b1 = Ring(i + 1, 8, 0.6f, 0f), m0 = Ring(i, 8, 1.1f, 0.55f), m1 = Ring(i + 1, 8, 1.1f, 0.55f);
                b.Quad(b0, b1, m1, m0, Leaf, inside);
                b.Tri(m0, m1, apex, Leaf, inside);
            }
            return b.ToMesh("scatter bush");
        }

        /// <summary>RG-186 (planet demo, viewer only): boulder variant 0..2, a jittered icosahedron (20 tris), squashed in height, about 1.8 x 1.4 x 1.7 m at Scale 1, the lower third buried by the caller.</summary>
        public static Mesh Rock(int variant)
        {
            var b = new B(); float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] v = { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
            int[] f = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            for (int i = 0; i < v.Length; i++)
            {
                float j = 0.78f + 0.44f * Mathf.Abs(Mathf.Sin((i + 1) * 12.9898f + variant * 78.233f));   // deterministic radius jitter per vertex and variant
                Vector3 d = v[i].normalized * j; d.x *= variant == 1 ? 1.25f : 1.0f; d.z *= variant == 2 ? 1.2f : 1.0f; d.y *= 0.72f; v[i] = d * 0.9f + new Vector3(0, 0.45f, 0);
            }
            Color32 c = variant == 0 ? new Color32(112, 108, 100, 255) : variant == 1 ? new Color32(96, 94, 92, 255) : new Color32(124, 114, 98, 255);
            var inside = new Vector3(0, 0.45f, 0);
            for (int k = 0; k < f.Length; k += 3) b.Tri(v[f[k]], v[f[k + 1]], v[f[k + 2]], c, inside);
            return b.ToMesh("scatter rock " + variant);
        }

        /// <summary>House: 9 x 11 m footprint (X = width axis along the street, Z = depth), walls 5 m, gable roof with the ridge along X at 7.5 m, eaves 0.5 m; 14 tris (walls 10, roof 4).</summary>
        public static Mesh House()
        {
            var b = new B(); var inside = new Vector3(0, 3f, 0);
            const float hx = 4.5f, hz = 5.5f, wall = 5f, ridge = 7.5f, eave = 0.5f;
            // long walls (front and back, normal +-Z)
            b.Quad(new Vector3(-hx, 0, hz), new Vector3(hx, 0, hz), new Vector3(hx, wall, hz), new Vector3(-hx, wall, hz), Wall, inside);
            b.Quad(new Vector3(-hx, 0, -hz), new Vector3(hx, 0, -hz), new Vector3(hx, wall, -hz), new Vector3(-hx, wall, -hz), Wall, inside);
            // gable ends (normal +-X): rectangle + triangle
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * hx;
                b.Quad(new Vector3(x, 0, -hz), new Vector3(x, 0, hz), new Vector3(x, wall, hz), new Vector3(x, wall, -hz), Wall, inside);
                b.Tri(new Vector3(x, wall, -hz), new Vector3(x, wall, hz), new Vector3(x, ridge, 0), Wall, inside);
            }
            // roof slopes with an overhang over the eaves and the gables
            float ex = hx + eave, ez = hz + eave, ey = wall - 0.3f;
            b.Quad(new Vector3(-ex, ey, ez), new Vector3(ex, ey, ez), new Vector3(ex, ridge + 0.1f, 0), new Vector3(-ex, ridge + 0.1f, 0), Roof, inside);
            b.Quad(new Vector3(-ex, ey, -ez), new Vector3(ex, ey, -ez), new Vector3(ex, ridge + 0.1f, 0), new Vector3(-ex, ridge + 0.1f, 0), Roof, inside);
            return b.ToMesh("scatter house");
        }
    }
}
