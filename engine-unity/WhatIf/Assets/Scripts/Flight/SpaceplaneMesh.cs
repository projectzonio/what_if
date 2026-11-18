using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NightRacer.Flight
{
    /// <summary>
    /// RG-190 procedural low-poly delta-wing spaceplane mesh (~2k tris):
    /// white upper hull, dark thermal-protection belly/nose/leading-edges, delta wings,
    /// vertical tail, cockpit canopy, twin exhaust nozzles, 3 retractable gear legs,
    /// and an outer additive plasma sheath shell for hypersonic reentry.
    /// </summary>
    public static class SpaceplaneMesh
    {
        static Material MakeMat(string name, Color col, float smoothness = 0.50f, float metallic = 0.10f)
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
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            return m;
        }

        public static PlaneMesh.VisualRefs Build(GameObject rootGo, int planeLayer, out MeshRenderer plasmaRenderer, out Material plasmaMat)
        {
            var refs = new PlaneMesh.VisualRefs { Root = rootGo.transform };

            Material matWhite = MakeMat("spaceplane-white", new Color(0.92f, 0.93f, 0.96f, 1f), 0.55f, 0.10f);
            Material matTile = MakeMat("spaceplane-tps", new Color(0.11f, 0.11f, 0.13f, 1f), 0.25f, 0.05f);
            Material matGlass = MakeMat("spaceplane-canopy", new Color(0.08f, 0.13f, 0.22f, 1f), 0.88f, 0.20f);
            Material matAccent = MakeMat("spaceplane-accent", new Color(0.84f, 0.18f, 0.14f, 1f), 0.50f, 0.10f);
            Material matStrut = MakeMat("spaceplane-strut", new Color(0.72f, 0.75f, 0.79f, 1f), 0.45f, 0.35f);

            // 1. White upper fuselage + delta wings + vertical tail
            var whiteParts = new MeshBuild();
            AddLoftedFuselage(whiteParts, 16, 1.0f, 0f);
            // Delta wing: root z=+2.0..-4.6, tip z=-2.2..-4.6, half-span 5.7 m
            AddDeltaWingPair(whiteParts, 0.72f, 5.70f, 2.00f, -4.60f, -2.20f, -4.60f, 0.18f, 0.07f, -0.08f);
            AddVerticalTail(whiteParts, -2.40f, -5.00f, 0.45f, 2.55f, 0.14f, 0.05f);
            AddPart(rootGo, "SpaceplaneWhite", whiteParts.ToMesh("SpaceplaneWhite"), matWhite, true);

            // 2. Dark thermal-protection tiles: belly shield, nose cap, wing leading edges
            var tpsParts = new MeshBuild();
            AddBellyShield(tpsParts, 12);
            AddLeadingEdgePair(tpsParts, 0.75f, 5.72f, 2.06f, -2.18f, 0.13f, 0.06f, -0.09f);
            AddExhaustPair(tpsParts);
            AddPart(rootGo, "SpaceplaneTPS", tpsParts.ToMesh("SpaceplaneTPS"), matTile, true);

            // 3. Red orbital stripe & fin tip
            var accentParts = new MeshBuild();
            AddVerticalTail(accentParts, -4.45f, -5.05f, 2.25f, 2.60f, 0.06f, 0.045f);
            AddDeltaWingPair(accentParts, 5.45f, 5.72f, -2.45f, -4.62f, -2.22f, -4.62f, 0.09f, 0.075f, -0.06f);
            AddPart(rootGo, "SpaceplaneAccent", accentParts.ToMesh("SpaceplaneAccent"), matAccent, true);

            // 4. Cockpit canopy
            var canopyParts = new MeshBuild();
            AddCanopy(canopyParts, 12);
            AddPart(rootGo, "SpaceplaneCanopy", canopyParts.ToMesh("SpaceplaneCanopy"), matGlass, true);

            // 5. Retractable landing gear (3-point, matches PlaneGear offsets)
            Vector3[] mounts =
            {
                new Vector3( 0.00f, -0.40f,  3.50f),
                new Vector3(-1.55f, -0.40f, -0.80f),
                new Vector3( 1.55f, -0.40f, -0.80f),
            };
            Vector3[] upEulers =
            {
                new Vector3(-86f, 0f, 0f),
                new Vector3(0f, 0f, -86f),
                new Vector3(0f, 0f,  86f),
            };
            float[] wheelRadii = { 0.24f, 0.30f, 0.30f };
            for (int i = 0; i < 3; i++)
            {
                var pivot = new GameObject("GearLeg" + i).transform;
                pivot.SetParent(rootGo.transform, false);
                pivot.localPosition = mounts[i];
                refs.GearPivots[i] = pivot;
                refs.GearDownAngles[i] = Vector3.zero;
                refs.GearUpAngles[i] = upEulers[i];

                var strutMesh = new MeshBuild();
                AddBox(strutMesh, new Vector3(0f, -0.34f, 0f), new Vector3(0.09f, 0.70f, 0.10f));
                AddPart(pivot.gameObject, "Strut" + i, strutMesh.ToMesh("GearStrut" + i), matStrut, false);

                var wheelMesh = new MeshBuild();
                AddWheelDisc(wheelMesh, new Vector3(0f, -0.72f + wheelRadii[i], 0f), wheelRadii[i], 0.15f, 12);
                AddPart(pivot.gameObject, "Wheel" + i, wheelMesh.ToMesh("GearWheel" + i), matTile, false);
            }

            // 6. Plasma sheath shell (inflated fuselage nose/belly + delta leading edge bow-shock)
            Shader plasmaSh = Resources.Load<Shader>("Planet/PlasmaSheath");
            if (plasmaSh == null) plasmaSh = Shader.Find("NightRacer/PlasmaSheath") ?? Shader.Find("Sprites/Default");
            plasmaMat = new Material(plasmaSh) { name = "PlasmaSheathRuntime" };
            if (plasmaMat.HasProperty("_Intensity")) plasmaMat.SetFloat("_Intensity", 0f);

            var plasmaParts = new MeshBuild();
            AddLoftedFuselage(plasmaParts, 16, 1.24f, 0.14f);
            AddLeadingEdgePair(plasmaParts, 0.65f, 5.88f, 2.28f, -2.10f, 0.28f, 0.16f, -0.09f);
            var plasmaGo = new GameObject("PlasmaSheath");
            plasmaGo.transform.SetParent(rootGo.transform, false);
            plasmaGo.AddComponent<MeshFilter>().sharedMesh = plasmaParts.ToMesh("SpaceplanePlasma");
            plasmaRenderer = plasmaGo.AddComponent<MeshRenderer>();
            plasmaRenderer.sharedMaterial = plasmaMat;
            plasmaRenderer.shadowCastingMode = ShadowCastingMode.Off;
            plasmaRenderer.receiveShadows = false;
            plasmaRenderer.enabled = false;

            // 7. Colliders (on planeLayer, excluded from gear raycasts)
            var fuseCol = rootGo.AddComponent<BoxCollider>();
            fuseCol.center = new Vector3(0f, 0.20f, 0.30f);
            fuseCol.size = new Vector3(1.30f, 0.68f, 9.2f);

            var wingGo = new GameObject("WingCollider");
            wingGo.layer = planeLayer;
            wingGo.transform.SetParent(rootGo.transform, false);
            var wingCol = wingGo.AddComponent<BoxCollider>();
            wingCol.center = new Vector3(0f, 0.05f, -1.6f);
            wingCol.size = new Vector3(11.0f, 0.20f, 4.2f);

            SetLayerRecursive(rootGo, planeLayer);
            return refs;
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

        // (z, rx, ry, yOffset) from blunt reentry nose (+5.7) to aft (-5.1)
        static readonly float[,] FuselageStations =
        {
            {  5.70f, 0.14f, 0.12f, -0.08f },
            {  5.10f, 0.36f, 0.30f, -0.05f },
            {  4.00f, 0.58f, 0.48f, -0.02f },
            {  2.60f, 0.76f, 0.62f,  0.02f },
            {  0.80f, 0.84f, 0.66f,  0.04f },
            { -1.60f, 0.84f, 0.64f,  0.04f },
            { -3.80f, 0.80f, 0.58f,  0.04f },
            { -5.10f, 0.72f, 0.50f,  0.04f },
        };

        static void AddLoftedFuselage(MeshBuild mb, int radial, float radialScale, float zNoseExtend)
        {
            int n = FuselageStations.GetLength(0);
            var rings = new Vector3[n][];
            for (int s = 0; s < n; s++)
            {
                rings[s] = new Vector3[radial];
                float z = FuselageStations[s, 0] + (s == 0 ? zNoseExtend : 0f);
                float rx = FuselageStations[s, 1] * radialScale;
                float ry = FuselageStations[s, 2] * radialScale;
                float yo = FuselageStations[s, 3];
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
            Vector3 noseTip = new Vector3(0f, -0.08f, 5.88f + zNoseExtend);
            Vector3 tailCenter = new Vector3(0f, FuselageStations[n - 1, 3], FuselageStations[n - 1, 0]);
            for (int r = 0; r < radial; r++)
            {
                int rn = (r + 1) % radial;
                mb.AddTri(noseTip, rings[0][rn], rings[0][r]);
                mb.AddTri(tailCenter, rings[n - 1][r], rings[n - 1][rn]);
            }
        }

        static void AddBellyShield(MeshBuild mb, int halfRadial)
        {
            int n = FuselageStations.GetLength(0);
            var rings = new Vector3[n][];
            for (int s = 0; s < n; s++)
            {
                rings[s] = new Vector3[halfRadial + 1];
                float z = FuselageStations[s, 0];
                float rx = FuselageStations[s, 1] * 1.015f;
                float ry = FuselageStations[s, 2] * 1.02f;
                float yo = FuselageStations[s, 3] - 0.01f;
                for (int r = 0; r <= halfRadial; r++)
                {
                    // Bottom arc from +90 deg (+X) through 180 deg (-Y) to 270 deg (-X)
                    float a = Mathf.PI * 0.5f + Mathf.PI * r / halfRadial;
                    rings[s][r] = new Vector3(Mathf.Sin(a) * rx, Mathf.Cos(a) * ry + yo, z);
                }
            }
            for (int s = 0; s < n - 1; s++)
            {
                for (int r = 0; r < halfRadial; r++)
                {
                    mb.AddQuad(rings[s][r], rings[s][r + 1], rings[s + 1][r + 1], rings[s + 1][r]);
                }
            }
            Vector3 noseTip = new Vector3(0f, -0.09f, 5.91f);
            for (int r = 0; r < halfRadial; r++)
                mb.AddTri(noseTip, rings[0][r + 1], rings[0][r]);
        }

        static void AddCanopy(MeshBuild mb, int radial)
        {
            float[,] st =
            {
                { 3.30f, 0.22f, 0.06f, 0.45f },
                { 2.55f, 0.42f, 0.26f, 0.56f },
                { 1.55f, 0.46f, 0.30f, 0.60f },
                { 0.55f, 0.38f, 0.24f, 0.58f },
                { -0.25f, 0.16f, 0.06f, 0.53f },
            };
            int n = st.GetLength(0);
            var rings = new Vector3[n][];
            for (int s = 0; s < n; s++)
            {
                rings[s] = new Vector3[radial];
                float z = st[s, 0], rx = st[s, 1], ry = st[s, 2], yo = st[s, 3];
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
            Vector3 frontCap = new Vector3(0f, st[0, 3], st[0, 0] + 0.10f);
            Vector3 backCap = new Vector3(0f, st[n - 1, 3], st[n - 1, 0] - 0.10f);
            for (int r = 0; r < radial; r++)
            {
                int rn = (r + 1) % radial;
                mb.AddTri(frontCap, rings[0][rn], rings[0][r]);
                mb.AddTri(backCap, rings[n - 1][r], rings[n - 1][rn]);
            }
        }

        static void AddDeltaWingPair(MeshBuild mb, float x0, float x1, float z0L, float z0T, float z1L, float z1T, float t0, float t1, float y)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                float sx0 = side * x0, sx1 = side * x1;
                Vector3 rLT = new Vector3(sx0, y + t0, z0L), rTT = new Vector3(sx0, y + t0 * 0.4f, z0T);
                Vector3 rLB = new Vector3(sx0, y - t0, z0L), rTB = new Vector3(sx0, y - t0 * 0.4f, z0T);
                Vector3 tLT = new Vector3(sx1, y + t1, z1L), tTT = new Vector3(sx1, y + t1 * 0.4f, z1T);
                Vector3 tLB = new Vector3(sx1, y - t1, z1L), tTB = new Vector3(sx1, y - t1 * 0.4f, z1T);

                if (side > 0)
                {
                    mb.AddQuad(rLT, tLT, tTT, rTT);
                    mb.AddQuad(rTB, tTB, tLB, rLB);
                    mb.AddQuad(rLB, tLB, tLT, rLT);
                    mb.AddQuad(rTT, tTT, tTB, rTB);
                    mb.AddQuad(tLT, tLB, tTB, tTT);
                }
                else
                {
                    mb.AddQuad(rTT, tTT, tLT, rLT);
                    mb.AddQuad(rLB, tLB, tTB, rTB);
                    mb.AddQuad(rLT, tLT, tLB, rLB);
                    mb.AddQuad(rTB, tTB, tTT, rTT);
                    mb.AddQuad(tTT, tTB, tLB, tLT);
                }
            }
        }

        static void AddLeadingEdgePair(MeshBuild mb, float x0, float x1, float z0, float z1, float r0, float r1, float y)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 p0 = new Vector3(side * x0, y, z0);
                Vector3 p1 = new Vector3(side * x1, y, z1);
                Vector3 f0 = p0 + new Vector3(0f, 0f, r0);
                Vector3 u0 = p0 + new Vector3(0f, r0, -r0 * 0.4f);
                Vector3 d0 = p0 + new Vector3(0f, -r0, -r0 * 0.4f);
                Vector3 f1 = p1 + new Vector3(0f, 0f, r1);
                Vector3 u1 = p1 + new Vector3(0f, r1, -r1 * 0.4f);
                Vector3 d1 = p1 + new Vector3(0f, -r1, -r1 * 0.4f);

                if (side > 0)
                {
                    mb.AddQuad(u0, u1, f1, f0);
                    mb.AddQuad(f0, f1, d1, d0);
                    mb.AddQuad(d0, d1, u1, u0);
                    mb.AddTri(f1, u1, d1);
                }
                else
                {
                    mb.AddQuad(f0, f1, u1, u0);
                    mb.AddQuad(d0, d1, f1, f0);
                    mb.AddQuad(u0, u1, d1, d0);
                    mb.AddTri(f1, d1, u1);
                }
            }
        }

        static void AddVerticalTail(MeshBuild mb, float zL0, float zT0, float y0, float y1, float t0, float t1)
        {
            float zL1 = zL0 - (y1 - y0) * 0.85f;
            float zT1 = zT0 - 0.15f;
            Vector3 bFL = new Vector3(-t0, y0, zL0), bFR = new Vector3(t0, y0, zL0);
            Vector3 bBL = new Vector3(-t0 * 0.4f, y0, zT0), bBR = new Vector3(t0 * 0.4f, y0, zT0);
            Vector3 tFL = new Vector3(-t1, y1, zL1), tFR = new Vector3(t1, y1, zL1);
            Vector3 tBL = new Vector3(-t1 * 0.4f, y1, zT1), tBR = new Vector3(t1 * 0.4f, y1, zT1);

            mb.AddQuad(bFL, tFL, tBL, bBL);
            mb.AddQuad(bBR, tBR, tFR, bFR);
            mb.AddQuad(bFR, tFR, tFL, bFL);
            mb.AddQuad(bBL, tBL, tBR, bBR);
            mb.AddQuad(tFL, tFR, tBR, tBL);
        }

        static void AddExhaustPair(MeshBuild mb)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                AddBox(mb, new Vector3(side * 0.28f, 0.02f, -5.22f), new Vector3(0.42f, 0.42f, 0.45f));
            }
        }

        static void AddBox(MeshBuild mb, Vector3 c, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            Vector3 p000 = c + new Vector3(-h.x, -h.y, -h.z), p100 = c + new Vector3(h.x, -h.y, -h.z);
            Vector3 p110 = c + new Vector3(h.x, h.y, -h.z), p010 = c + new Vector3(-h.x, h.y, -h.z);
            Vector3 p001 = c + new Vector3(-h.x, -h.y, h.z), p101 = c + new Vector3(h.x, -h.y, h.z);
            Vector3 p111 = c + new Vector3(h.x, h.y, h.z), p011 = c + new Vector3(-h.x, h.y, h.z);

            mb.AddQuad(p001, p101, p111, p011);
            mb.AddQuad(p100, p000, p010, p110);
            mb.AddQuad(p101, p100, p110, p111);
            mb.AddQuad(p000, p001, p011, p010);
            mb.AddQuad(p011, p111, p110, p010);
            mb.AddQuad(p000, p100, p101, p001);
        }

        static void AddWheelDisc(MeshBuild mb, Vector3 c, float r, float w, int segs)
        {
            float hw = w * 0.5f;
            for (int i = 0; i < segs; i++)
            {
                float a0 = 2f * Mathf.PI * i / segs;
                float a1 = 2f * Mathf.PI * ((i + 1) % segs) / segs;
                float y0 = Mathf.Cos(a0) * r, z0 = Mathf.Sin(a0) * r;
                float y1 = Mathf.Cos(a1) * r, z1 = Mathf.Sin(a1) * r;
                Vector3 l0 = c + new Vector3(-hw, y0, z0), l1 = c + new Vector3(-hw, y1, z1);
                Vector3 r0 = c + new Vector3(hw, y0, z0), r1 = c + new Vector3(hw, y1, z1);
                mb.AddQuad(l0, r0, r1, l1);
                mb.AddTri(c + new Vector3(-hw, 0f, 0f), l0, l1);
                mb.AddTri(c + new Vector3(hw, 0f, 0f), r1, r0);
            }
        }
    }
}
