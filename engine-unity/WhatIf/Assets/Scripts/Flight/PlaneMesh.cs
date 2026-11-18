using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NightRacer.Flight
{
    /// <summary>
    /// Procedural light jet trainer mesh (~1.7k tris): fuselage with nose cone &amp; canopy,
    /// tapered swept wings, H/V tail, side air intakes, exhaust nozzle, white with red stripe,
    /// shadow casting on, plus 3 retractable landing gear leg transforms.
    /// </summary>
    public static class PlaneMesh
    {
        public sealed class VisualRefs
        {
            public Transform Root;
            public Transform[] GearPivots = new Transform[3];
            public Vector3[] GearDownAngles = new Vector3[3];
            public Vector3[] GearUpAngles = new Vector3[3];
        }

        static Material MakeMat(string name, Color col)
        {
            Material tmpl = Resources.Load<Material>("Kn5/Kn5_Opaque");
            Material m;
            if (tmpl != null)
            {
                m = new Material(tmpl) { name = name };
            }
            else
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");
                m = new Material(sh) { name = name };
            }
            m.color = col;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.55f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.12f);
            return m;
        }

        public static VisualRefs Build(GameObject rootGo, int planeLayer)
        {
            var refs = new VisualRefs { Root = rootGo.transform };

            Material matWhite = MakeMat("plane-white", new Color(0.93f, 0.94f, 0.96f, 1f));
            Material matRed = MakeMat("plane-red", new Color(0.84f, 0.14f, 0.14f, 1f));
            Material matGlass = MakeMat("plane-canopy", new Color(0.11f, 0.16f, 0.24f, 1f));
            if (matGlass.HasProperty("_Smoothness")) matGlass.SetFloat("_Smoothness", 0.85f);
            Material matDark = MakeMat("plane-dark", new Color(0.14f, 0.15f, 0.18f, 1f));
            Material matStrut = MakeMat("plane-strut", new Color(0.72f, 0.75f, 0.79f, 1f));

            // 1. White airframe: fuselage + wings + tails
            var whiteParts = new MeshBuild();
            AddLoftedFuselage(whiteParts, 16);
            AddSweptWingPair(whiteParts, 0.65f, 5.30f, 1.35f, -1.15f, 0.06f, 0.22f, 0.14f, 0.06f, 0.24f, -0.55f);
            AddSweptWingPair(whiteParts, 0.28f, 2.15f, -3.70f, -4.95f, 0.10f, 0.16f, 0.08f, 0.04f, 0.00f, -0.85f);
            AddVerticalTail(whiteParts, -3.40f, -5.25f, 0.20f, 1.95f, 0.11f, 0.05f);
            AddPart(rootGo, "AirframeWhite", whiteParts.ToMesh("PlaneAirframe"), matWhite, true);

            // 2. Red livery stripe: fuselage flank stripes, wingtip stripes, fin tip
            var redParts = new MeshBuild();
            AddFuselageStripes(redParts);
            AddSweptWingPair(redParts, 5.15f, 5.35f, -0.50f, -1.15f, 0.29f, 0.30f, 0.065f, 0.06f, 0.01f, -0.02f);
            AddVerticalTail(redParts, -4.75f, -5.30f, 1.72f, 2.02f, 0.06f, 0.045f);
            AddPart(rootGo, "AirframeRed", redParts.ToMesh("PlaneStripe"), matRed, true);

            // 3. Canopy
            var canopyParts = new MeshBuild();
            AddCanopy(canopyParts, 12);
            AddPart(rootGo, "Canopy", canopyParts.ToMesh("PlaneCanopy"), matGlass, true);

            // 4. Side intakes + exhaust nozzle
            var darkParts = new MeshBuild();
            AddIntakePair(darkParts);
            AddExhaustNozzle(darkParts, -5.45f, -5.85f, 0.31f, 0.26f, 14);
            AddPart(rootGo, "IntakesNozzle", darkParts.ToMesh("PlaneDark"), matDark, true);

            // 5. Retractable landing gear legs (pivoted under root)
            Vector3[] mounts =
            {
                new Vector3( 0.00f, -0.35f,  3.30f),
                new Vector3(-1.35f, -0.35f, -0.55f),
                new Vector3( 1.35f, -0.35f, -0.55f),
            };
            Vector3[] upEulers =
            {
                new Vector3(-86f, 0f, 0f),
                new Vector3(0f, 0f, -86f),
                new Vector3(0f, 0f,  86f),
            };
            float[] wheelRadii = { 0.22f, 0.28f, 0.28f };
            for (int i = 0; i < 3; i++)
            {
                var pivot = new GameObject("GearLeg" + i).transform;
                pivot.SetParent(rootGo.transform, false);
                pivot.localPosition = mounts[i];
                refs.GearPivots[i] = pivot;
                refs.GearDownAngles[i] = Vector3.zero;
                refs.GearUpAngles[i] = upEulers[i];

                var strutMesh = new MeshBuild();
                AddBox(strutMesh, new Vector3(0f, -0.32f, 0f), new Vector3(0.08f, 0.68f, 0.09f));
                AddPart(pivot.gameObject, "Strut" + i, strutMesh.ToMesh("GearStrut" + i), matStrut, false);

                var wheelMesh = new MeshBuild();
                AddWheelDisc(wheelMesh, new Vector3(0f, -0.70f + wheelRadii[i], 0f), wheelRadii[i], 0.14f, 12);
                AddPart(pivot.gameObject, "Wheel" + i, wheelMesh.ToMesh("GearWheel" + i), matDark, false);
            }

            // 6. Colliders (on planeLayer, excluded from gear raycasts)
            var fuseCol = rootGo.AddComponent<BoxCollider>();
            fuseCol.center = new Vector3(0f, 0.22f, 0.35f);
            fuseCol.size = new Vector3(1.10f, 0.56f, 7.6f);

            var wingGo = new GameObject("WingCollider");
            wingGo.layer = planeLayer;
            wingGo.transform.SetParent(rootGo.transform, false);
            var wingCol = wingGo.AddComponent<BoxCollider>();
            wingCol.center = new Vector3(0f, 0.08f, -0.45f);
            wingCol.size = new Vector3(10.2f, 0.20f, 1.5f);

            SetLayerRecursive(rootGo, planeLayer);
            return refs;
        }

        public static void SetGearPose(VisualRefs refs, float deploy)
        {
            if (refs == null) return;
            for (int i = 0; i < 3; i++)
            {
                Transform t = refs.GearPivots[i];
                if (t == null) continue;
                t.gameObject.SetActive(deploy > 0.04f);
                if (deploy > 0.04f)
                {
                    t.localRotation = Quaternion.Euler(Vector3.Lerp(refs.GearUpAngles[i], refs.GearDownAngles[i], deploy));
                }
            }
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform ch in go.transform) SetLayerRecursive(ch.gameObject, layer);
        }

        static void AddPart(GameObject parent, string name, Mesh mesh, Material mat, bool castShadows)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        // ---- procedural geometry builders ----
        sealed class MeshBuild
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<int> T = new List<int>();

            public void AddTri(Vector3 a, Vector3 b, Vector3 c)
            {
                int i = V.Count;
                V.Add(a); V.Add(b); V.Add(c);
                T.Add(i); T.Add(i + 1); T.Add(i + 2);
            }

            public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                AddTri(a, b, c);
                AddTri(a, c, d);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(V);
                m.SetTriangles(T, 0);
                m.RecalculateNormals();
                m.RecalculateBounds();
                return m;
            }
        }

        // (z, rx, ry, yOffset) from nose (+5.25) to tail (-5.45)
        static readonly float[,] FuselageStations =
        {
            {  5.25f, 0.03f, 0.03f, -0.08f },
            {  4.70f, 0.22f, 0.20f, -0.06f },
            {  3.80f, 0.40f, 0.36f, -0.04f },
            {  2.60f, 0.54f, 0.48f, -0.01f },
            {  1.20f, 0.62f, 0.54f,  0.02f },
            { -0.40f, 0.64f, 0.56f,  0.02f },
            { -2.20f, 0.56f, 0.50f,  0.03f },
            { -4.00f, 0.44f, 0.42f,  0.04f },
            { -5.45f, 0.33f, 0.33f,  0.04f },
        };

        static void AddLoftedFuselage(MeshBuild mb, int radial)
        {
            int n = FuselageStations.GetLength(0);
            var rings = new Vector3[n][];
            for (int s = 0; s < n; s++)
            {
                rings[s] = new Vector3[radial];
                float z = FuselageStations[s, 0], rx = FuselageStations[s, 1], ry = FuselageStations[s, 2], yo = FuselageStations[s, 3];
                for (int r = 0; r < radial; r++)
                {
                    float a = 2f * Mathf.PI * r / radial;
                    rings[s][r] = new Vector3(Mathf.Sin(a) * rx, Mathf.Cos(a) * ry + yo, z);
                }
            }
            for (int s = 0; s < n - 1; s++)
            {
                for (int r = 0; r < radial; r++)
                {
                    int rn = (r + 1) % radial;
                    mb.AddQuad(rings[s][r], rings[s][rn], rings[s + 1][rn], rings[s + 1][r]);
                }
            }
            // Nose cap (+Z outward) & tail cap (-Z outward)
            Vector3 noseTip = new Vector3(0f, -0.08f, 5.35f);
            Vector3 tailCenter = new Vector3(0f, FuselageStations[n - 1, 3], FuselageStations[n - 1, 0]);
            for (int r = 0; r < radial; r++)
            {
                int rn = (r + 1) % radial;
                mb.AddTri(noseTip, rings[0][rn], rings[0][r]);
                mb.AddTri(tailCenter, rings[n - 1][r], rings[n - 1][rn]);
            }
        }

        static void AddCanopy(MeshBuild mb, int radial)
        {
            // Raised cockpit canopy along z = +2.85 .. +0.05
            float[,] st =
            {
                { 2.85f, 0.16f, 0.05f, 0.38f },
                { 2.25f, 0.34f, 0.24f, 0.46f },
                { 1.45f, 0.38f, 0.28f, 0.49f },
                { 0.65f, 0.32f, 0.22f, 0.47f },
                { 0.05f, 0.14f, 0.05f, 0.43f },
            };
            int n = st.GetLength(0);
            var rings = new Vector3[n][];
            for (int s = 0; s < n; s++)
            {
                rings[s] = new Vector3[radial];
                float z = st[s, 0], rx = st[s, 1], ry = st[s, 2], yo = st[s, 3];
                for (int r = 0; r < radial; r++)
                {
                    float a = Mathf.PI * ((float)r / (radial - 1) - 0.5f); // upper arch -pi/2 .. +pi/2
                    float y = (r == 0 || r == radial - 1) ? yo - 0.10f : Mathf.Cos(a) * ry + yo;
                    rings[s][r] = new Vector3(Mathf.Sin(a) * rx, y, z);
                }
            }
            for (int s = 0; s < n - 1; s++)
            {
                for (int r = 0; r < radial - 1; r++)
                {
                    mb.AddQuad(rings[s][r], rings[s][r + 1], rings[s + 1][r + 1], rings[s + 1][r]);
                }
            }
            Vector3 frontCenter = new Vector3(0f, st[0, 3] - 0.10f, st[0, 0]);
            Vector3 rearCenter = new Vector3(0f, st[n - 1, 3] - 0.10f, st[n - 1, 0]);
            for (int r = 0; r < radial - 1; r++)
            {
                mb.AddTri(frontCenter, rings[0][r + 1], rings[0][r]);
                mb.AddTri(rearCenter, rings[n - 1][r], rings[n - 1][r + 1]);
            }
        }

        static void AddSweptWingPair(MeshBuild mb, float xIn, float xOut, float zRootLead, float zRootTrail, float yRoot, float yTip, float thRoot, float thTip, float tipSweepZ, float tipTrailDelta)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side * xIn, x1 = side * xOut;
                float z0L = zRootLead, z0T = zRootTrail;
                float z1L = zRootLead - tipSweepZ;
                float z1T = zRootTrail - tipSweepZ - tipTrailDelta;
                // Ensure tip trail is behind tip lead
                if (z1T > z1L - 0.45f) z1T = z1L - 0.45f;

                Vector3 rLT = new Vector3(x0, yRoot + thRoot, z0L);
                Vector3 rLB = new Vector3(x0, yRoot - thRoot, z0L);
                Vector3 rTT = new Vector3(x0, yRoot + thRoot * 0.4f, z0T);
                Vector3 rTB = new Vector3(x0, yRoot - thRoot * 0.4f, z0T);

                Vector3 tLT = new Vector3(x1, yTip + thTip, z1L);
                Vector3 tLB = new Vector3(x1, yTip - thTip, z1L);
                Vector3 tTT = new Vector3(x1, yTip + thTip * 0.4f, z1T);
                Vector3 tTB = new Vector3(x1, yTip - thTip * 0.4f, z1T);

                if (side > 0)
                {
                    mb.AddQuad(rLT, tLT, tTT, rTT); // top
                    mb.AddQuad(rTB, tTB, tLB, rLB); // bottom
                    mb.AddQuad(rLB, tLB, tLT, rLT); // leading edge
                    mb.AddQuad(rTT, tTT, tTB, rTB); // trailing edge
                    mb.AddQuad(tLT, tLB, tTB, tTT); // tip cap
                    mb.AddQuad(rTT, rTB, rLB, rLT); // root cap
                }
                else
                {
                    mb.AddQuad(tLT, rLT, rTT, tTT);
                    mb.AddQuad(tTB, rTB, rLB, tLB);
                    mb.AddQuad(tLB, rLB, rLT, tLT);
                    mb.AddQuad(tTT, rTT, rTB, tTB);
                    mb.AddQuad(tTT, tTB, tLB, tLT);
                    mb.AddQuad(rLT, rLB, rTB, rTT);
                }
            }
        }

        static void AddVerticalTail(MeshBuild mb, float zRootLead, float zRootTrail, float yBase, float yTop, float thBase, float thTop)
        {
            float zTopLead = zRootLead - 0.85f;
            float zTopTrail = zRootTrail - 0.25f;

            Vector3 rL_L = new Vector3(-thBase, yBase, zRootLead), rL_R = new Vector3(thBase, yBase, zRootLead);
            Vector3 rT_L = new Vector3(-thBase * 0.4f, yBase, zRootTrail), rT_R = new Vector3(thBase * 0.4f, yBase, zRootTrail);
            Vector3 tL_L = new Vector3(-thTop, yTop, zTopLead), tL_R = new Vector3(thTop, yTop, zTopLead);
            Vector3 tT_L = new Vector3(-thTop * 0.4f, yTop, zTopTrail), tT_R = new Vector3(thTop * 0.4f, yTop, zTopTrail);

            mb.AddQuad(rL_L, tL_L, tT_L, rT_L);
            mb.AddQuad(rT_R, tT_R, tL_R, rL_R);
            mb.AddQuad(rL_R, tL_R, tL_L, rL_L);
            mb.AddQuad(rT_L, tT_L, tT_R, rT_R);
            mb.AddQuad(tL_L, tL_R, tT_R, tT_L);
        }

        static void AddFuselageStripes(MeshBuild mb)
        {
            int n = FuselageStations.GetLength(0);
            for (int side = -1; side <= 1; side += 2)
            {
                float aTop = side * (Mathf.PI * 0.5f - 0.15f);
                float aBot = side * (Mathf.PI * 0.5f + 0.15f);
                for (int s = 1; s < n - 2; s++)
                {
                    float z0 = FuselageStations[s, 0], rx0 = FuselageStations[s, 1] + 0.008f, ry0 = FuselageStations[s, 2] + 0.008f, yo0 = FuselageStations[s, 3];
                    float z1 = FuselageStations[s + 1, 0], rx1 = FuselageStations[s + 1, 1] + 0.008f, ry1 = FuselageStations[s + 1, 2] + 0.008f, yo1 = FuselageStations[s + 1, 3];

                    Vector3 t0 = new Vector3(Mathf.Sin(aTop) * rx0, Mathf.Cos(aTop) * ry0 + yo0, z0);
                    Vector3 b0 = new Vector3(Mathf.Sin(aBot) * rx0, Mathf.Cos(aBot) * ry0 + yo0, z0);
                    Vector3 t1 = new Vector3(Mathf.Sin(aTop) * rx1, Mathf.Cos(aTop) * ry1 + yo1, z1);
                    Vector3 b1 = new Vector3(Mathf.Sin(aBot) * rx1, Mathf.Cos(aBot) * ry1 + yo1, z1);
                    if (side > 0) mb.AddQuad(t0, b0, b1, t1);
                    else mb.AddQuad(t0, t1, b1, b0);
                }
            }
        }

        static void AddIntakePair(MeshBuild mb)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 center = new Vector3(side * 0.68f, 0.05f, 0.70f);
                AddBox(mb, center, new Vector3(0.28f, 0.34f, 1.35f));
            }
        }

        static void AddExhaustNozzle(MeshBuild mb, float zStart, float zEnd, float r0, float r1, int segs)
        {
            var rA = new Vector3[segs];
            var rB = new Vector3[segs];
            for (int i = 0; i < segs; i++)
            {
                float a = 2f * Mathf.PI * i / segs;
                rA[i] = new Vector3(Mathf.Sin(a) * r0, Mathf.Cos(a) * r0 + 0.04f, zStart);
                rB[i] = new Vector3(Mathf.Sin(a) * r1, Mathf.Cos(a) * r1 + 0.04f, zEnd);
            }
            Vector3 aftCenter = new Vector3(0f, 0.04f, zEnd);
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                mb.AddQuad(rA[i], rA[n], rB[n], rB[i]);
                mb.AddTri(aftCenter, rB[i], rB[n]);
            }
        }

        static void AddBox(MeshBuild mb, Vector3 c, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            Vector3 p000 = c + new Vector3(-h.x, -h.y, -h.z), p100 = c + new Vector3(h.x, -h.y, -h.z);
            Vector3 p010 = c + new Vector3(-h.x, h.y, -h.z), p110 = c + new Vector3(h.x, h.y, -h.z);
            Vector3 p001 = c + new Vector3(-h.x, -h.y, h.z), p101 = c + new Vector3(h.x, -h.y, h.z);
            Vector3 p011 = c + new Vector3(-h.x, h.y, h.z), p111 = c + new Vector3(h.x, h.y, h.z);
            mb.AddQuad(p001, p101, p111, p011); // +Z
            mb.AddQuad(p100, p000, p010, p110); // -Z
            mb.AddQuad(p101, p100, p110, p111); // +X
            mb.AddQuad(p000, p001, p011, p010); // -X
            mb.AddQuad(p011, p111, p110, p010); // +Y
            mb.AddQuad(p000, p100, p101, p001); // -Y
        }

        static void AddWheelDisc(MeshBuild mb, Vector3 center, float radius, float width, int segs)
        {
            float hw = width * 0.5f;
            var left = new Vector3[segs];
            var right = new Vector3[segs];
            for (int i = 0; i < segs; i++)
            {
                float a = 2f * Mathf.PI * i / segs;
                float y = Mathf.Cos(a) * radius, z = Mathf.Sin(a) * radius;
                left[i] = center + new Vector3(-hw, y, z);
                right[i] = center + new Vector3(hw, y, z);
            }
            for (int i = 0; i < segs; i++)
            {
                int n = (i + 1) % segs;
                mb.AddQuad(left[i], left[n], right[n], right[i]);
                mb.AddTri(center + new Vector3(-hw, 0f, 0f), left[n], left[i]);
                mb.AddTri(center + new Vector3(hw, 0f, 0f), right[i], right[n]);
            }
        }
    }
}
