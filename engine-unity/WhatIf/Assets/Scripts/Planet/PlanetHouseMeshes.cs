using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-194: deterministic procedural Central-European house generator (12 variants, LOD0 <= 1500 tris, LOD1 <= 200 tris).
    /// Submeshes: 0 = wall, 1 = roof, 2 = trim (plinth, sills, frames, fascia, door, step, chimney cap, fence), 3 = glass.
    /// Local frame: origin at ground level of lot centre, Y up, -Z faces the street. Plinth sinks to -0.45 m for slopes.
    /// </summary>
    public static class PlanetHouseMeshes
    {
        public const int VariantCount = 12;
        public const int SubWall = 0, SubRoof = 1, SubTrim = 2, SubGlass = 3, SubCount = 4;
        public const float FloorH = 2.8f, PlinthTop = 0.40f, PlinthBot = -0.45f, RecessM = 0.12f;

        public enum WallMatKind { Plaster, Brick }
        public enum RoofMatKind { Clay, Slate }

        public struct VariantSpec
        {
            public string Name;
            public float W, D;           // footprint width (X) and depth (Z) in m
            public bool LShape;
            public int WingSide;         // -1 = front-left, +1 = front-right
            public float WingW, WingD;   // protruding wing width and depth in m
            public int Floors;           // 1 or 2
            public bool HipRoof;
            public float PitchDeg;       // 30..44 deg
            public float EaveM;          // 0.40..0.55 m
            public bool Chimney;
            public bool FrontFence;
            public WallMatKind WallKind;
            public Color WallTint;
            public RoofMatKind RoofKind;
            public Color RoofTint;
            public Color TrimTint;
        }

        public static readonly VariantSpec[] Specs =
        {
            new VariantSpec { Name = "v00_cream_gable_1f",  W = 8.6f, D = 7.4f, LShape = false, Floors = 1, HipRoof = false, PitchDeg = 36f, EaveM = 0.45f, Chimney = true,  FrontFence = true,  WallKind = WallMatKind.Plaster, WallTint = new Color(0.88f, 0.84f, 0.75f), RoofKind = RoofMatKind.Clay,  RoofTint = new Color(0.86f, 0.82f, 0.78f), TrimTint = new Color(0.84f, 0.82f, 0.78f) },
            new VariantSpec { Name = "v01_grey_hip_2f",     W = 9.4f, D = 8.0f, LShape = false, Floors = 2, HipRoof = true,  PitchDeg = 32f, EaveM = 0.50f, Chimney = true,  FrontFence = false, WallKind = WallMatKind.Plaster, WallTint = new Color(0.80f, 0.79f, 0.76f), RoofKind = RoofMatKind.Slate, RoofTint = new Color(0.85f, 0.87f, 0.90f), TrimTint = new Color(0.86f, 0.85f, 0.82f) },
            new VariantSpec { Name = "v02_brick_hip_1f",    W = 8.0f, D = 7.2f, LShape = false, Floors = 1, HipRoof = true,  PitchDeg = 34f, EaveM = 0.45f, Chimney = false, FrontFence = true,  WallKind = WallMatKind.Brick,   WallTint = new Color(0.90f, 0.86f, 0.84f), RoofKind = RoofMatKind.Slate, RoofTint = new Color(0.82f, 0.84f, 0.88f), TrimTint = new Color(0.82f, 0.80f, 0.76f) },
            new VariantSpec { Name = "v03_L_ochre_2f",      W = 10.4f, D = 6.2f, LShape = true, WingSide = +1, WingW = 4.6f, WingD = 3.4f, Floors = 2, HipRoof = false, PitchDeg = 38f, EaveM = 0.48f, Chimney = true,  FrontFence = false, WallKind = WallMatKind.Plaster, WallTint = new Color(0.84f, 0.74f, 0.56f), RoofKind = RoofMatKind.Clay,  RoofTint = new Color(0.84f, 0.78f, 0.74f), TrimTint = new Color(0.84f, 0.81f, 0.76f) },
            new VariantSpec { Name = "v04_brick_gable_2f",  W = 9.8f, D = 8.2f, LShape = false, Floors = 2, HipRoof = false, PitchDeg = 40f, EaveM = 0.50f, Chimney = true,  FrontFence = false, WallKind = WallMatKind.Brick,   WallTint = new Color(0.88f, 0.84f, 0.82f), RoofKind = RoofMatKind.Clay,  RoofTint = new Color(0.82f, 0.80f, 0.78f), TrimTint = new Color(0.84f, 0.83f, 0.80f) },
            new VariantSpec { Name = "v05_L_cream_1f",      W = 9.8f, D = 6.0f, LShape = true, WingSide = -1, WingW = 4.4f, WingD = 3.2f, Floors = 1, HipRoof = false, PitchDeg = 35f, EaveM = 0.45f, Chimney = true,  FrontFence = true,  WallKind = WallMatKind.Plaster, WallTint = new Color(0.86f, 0.83f, 0.76f), RoofKind = RoofMatKind.Slate, RoofTint = new Color(0.88f, 0.88f, 0.90f), TrimTint = new Color(0.56f, 0.44f, 0.34f) },
            new VariantSpec { Name = "v06_sage_gable_1f",   W = 7.6f, D = 7.0f, LShape = false, Floors = 1, HipRoof = false, PitchDeg = 42f, EaveM = 0.42f, Chimney = true,  FrontFence = false, WallKind = WallMatKind.Plaster, WallTint = new Color(0.75f, 0.78f, 0.73f), RoofKind = RoofMatKind.Clay,  RoofTint = new Color(0.88f, 0.82f, 0.76f), TrimTint = new Color(0.85f, 0.84f, 0.80f) },
            new VariantSpec { Name = "v07_L_white_2f",      W = 10.8f, D = 6.4f, LShape = true, WingSide = +1, WingW = 4.8f, WingD = 3.4f, Floors = 2, HipRoof = true,  PitchDeg = 31f, EaveM = 0.52f, Chimney = false, FrontFence = false, WallKind = WallMatKind.Plaster, WallTint = new Color(0.86f, 0.85f, 0.82f), RoofKind = RoofMatKind.Slate, RoofTint = new Color(0.84f, 0.85f, 0.88f), TrimTint = new Color(0.52f, 0.42f, 0.34f) },
            new VariantSpec { Name = "v08_cream_slate_2f",  W = 9.0f, D = 7.6f, LShape = false, Floors = 2, HipRoof = false, PitchDeg = 35f, EaveM = 0.46f, Chimney = true,  FrontFence = true,  WallKind = WallMatKind.Plaster, WallTint = new Color(0.87f, 0.83f, 0.74f), RoofKind = RoofMatKind.Slate, RoofTint = new Color(0.86f, 0.87f, 0.89f), TrimTint = new Color(0.76f, 0.76f, 0.74f) },
            new VariantSpec { Name = "v09_ochre_gable_1f",  W = 8.8f, D = 7.6f, LShape = false, Floors = 1, HipRoof = false, PitchDeg = 38f, EaveM = 0.48f, Chimney = false, FrontFence = false, WallKind = WallMatKind.Plaster, WallTint = new Color(0.82f, 0.72f, 0.55f), RoofKind = RoofMatKind.Clay,  RoofTint = new Color(0.85f, 0.80f, 0.75f), TrimTint = new Color(0.82f, 0.80f, 0.75f) },
            new VariantSpec { Name = "v10_L_brick_2f",      W = 10.0f, D = 6.0f, LShape = true, WingSide = -1, WingW = 4.5f, WingD = 3.2f, Floors = 2, HipRoof = false, PitchDeg = 36f, EaveM = 0.46f, Chimney = true,  FrontFence = false, WallKind = WallMatKind.Brick,   WallTint = new Color(0.92f, 0.88f, 0.85f), RoofKind = RoofMatKind.Slate, RoofTint = new Color(0.84f, 0.86f, 0.90f), TrimTint = new Color(0.84f, 0.82f, 0.78f) },
            new VariantSpec { Name = "v11_white_tall_1f",   W = 10.4f, D = 8.2f, LShape = false, Floors = 1, HipRoof = false, PitchDeg = 44f, EaveM = 0.55f, Chimney = true,  FrontFence = true,  WallKind = WallMatKind.Plaster, WallTint = new Color(0.85f, 0.84f, 0.80f), RoofKind = RoofMatKind.Clay,  RoofTint = new Color(0.83f, 0.78f, 0.74f), TrimTint = new Color(0.54f, 0.43f, 0.34f) },
        };

        sealed class Builder
        {
            public readonly List<Vector3> V = new List<Vector3>(1024);
            public readonly List<Vector3> N = new List<Vector3>(1024);
            public readonly List<Vector4> T = new List<Vector4>(1024);
            public readonly List<Vector2> UV = new List<Vector2>(1024);
            public readonly List<Color32> C = new List<Color32>(1024);
            public readonly List<int>[] Sub = { new List<int>(1024), new List<int>(512), new List<int>(1024), new List<int>(256) };

            public void Tri(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 expN, Vector3 uDir, Vector3 vDir, Color32 col)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-10f) return;
                if (Vector3.Dot(n, expN) < 0f) { Vector3 tmp = b; b = c; c = tmp; n = -n; }
                n.Normalize();
                Vector3 t = uDir - n * Vector3.Dot(uDir, n);
                if (t.sqrMagnitude < 1e-8f) t = Vector3.Cross(n, Math.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right);
                t.Normalize();
                float w = Vector3.Dot(Vector3.Cross(n, t), vDir) >= 0f ? 1f : -1f;
                Vector4 tan = new Vector4(t.x, t.y, t.z, w);
                int o = V.Count;
                V.Add(a); V.Add(b); V.Add(c);
                N.Add(n); N.Add(n); N.Add(n);
                T.Add(tan); T.Add(tan); T.Add(tan);
                UV.Add(new Vector2(Vector3.Dot(a, uDir), Vector3.Dot(a, vDir)));
                UV.Add(new Vector2(Vector3.Dot(b, uDir), Vector3.Dot(b, vDir)));
                UV.Add(new Vector2(Vector3.Dot(c, uDir), Vector3.Dot(c, vDir)));
                C.Add(col); C.Add(col); C.Add(col);
                var idx = Sub[sub]; idx.Add(o); idx.Add(o + 1); idx.Add(o + 2);
            }

            public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 expN, Vector3 uDir, Vector3 vDir, Color32 col)
            {
                Tri(sub, a, b, c, expN, uDir, vDir, col);
                Tri(sub, a, c, d, expN, uDir, vDir, col);
            }

            public void Box(int sub, float x0, float x1, float y0, float y1, float z0, float z1, Color32 col, bool bottom = false)
            {
                Vector3 up = Vector3.up, rx = Vector3.right, rz = Vector3.forward;
                // +Z, -Z
                Quad(sub, new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), rz, rx, up, col);
                Quad(sub, new Vector3(x1, y0, z0), new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), -rz, -rx, up, col);
                // +X, -X
                Quad(sub, new Vector3(x1, y0, z1), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), rx, -rz, up, col);
                Quad(sub, new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0), -rx, rz, up, col);
                // +Y
                Quad(sub, new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), up, rx, rz, col);
                if (bottom) Quad(sub, new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y0, z0), new Vector3(x0, y0, z0), -up, rx, -rz, col);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(V);
                m.SetNormals(N);
                m.SetTangents(T);
                m.SetUVs(0, UV);
                m.SetColors(C);
                m.subMeshCount = SubCount;
                for (int s = 0; s < SubCount; s++) m.SetTriangles(Sub[s], s, true);
                m.RecalculateBounds();
                return m;
            }
        }

        static readonly Color32 White = new Color32(255, 255, 255, 255);
        static readonly Color32 Concrete = new Color32(162, 160, 156, 255);
        static readonly Color32 DoorCol = new Color32(115, 92, 74, 255);

        public static void BuildAll(out Mesh[] lod0, out Mesh[] lod1)
        {
            lod0 = new Mesh[VariantCount];
            lod1 = new Mesh[VariantCount];
            for (int v = 0; v < VariantCount; v++)
            {
                lod0[v] = BuildVariant(Specs[v], false);
                lod1[v] = BuildVariant(Specs[v], true);
            }
        }

        static Mesh BuildVariant(VariantSpec s, bool isLod1)
        {
            var b = new Builder();
            float yTop = PlinthTop + s.Floors * FloorH;
            Color32 trimCol = s.TrimTint;

            if (!s.LShape)
            {
                float hx = s.W * 0.5f, hz = s.D * 0.5f;
                // Plinth (sunk to -0.45 m)
                b.Box(SubTrim, -hx - 0.04f, hx + 0.04f, PlinthBot, PlinthTop, -hz - 0.04f, hz + 0.04f, Concrete);
                if (isLod1)
                {
                    b.Box(SubWall, -hx, hx, PlinthTop, yTop, -hz, hz, White);
                    AddSimpleFacadeOpenings(b, new Vector3(hx, 0, -hz), Vector3.left, -Vector3.forward, s.W, PlinthTop, s.Floors, true);
                    AddSimpleFacadeOpenings(b, new Vector3(-hx, 0, hz), Vector3.right, Vector3.forward, s.W, PlinthTop, s.Floors, false);
                    AddSimpleFacadeOpenings(b, new Vector3(hx, 0, hz), -Vector3.forward, Vector3.right, s.D, PlinthTop, s.Floors, false);
                    AddSimpleFacadeOpenings(b, new Vector3(-hx, 0, -hz), Vector3.forward, Vector3.left, s.D, PlinthTop, s.Floors, false);
                }
                else
                {
                    BuildFacade(b, new Vector3(hx, 0, -hz), Vector3.left, -Vector3.forward, s.W, PlinthTop, s.Floors, true, trimCol);
                    BuildFacade(b, new Vector3(-hx, 0, hz), Vector3.right, Vector3.forward, s.W, PlinthTop, s.Floors, false, trimCol);
                    BuildFacade(b, new Vector3(hx, 0, hz), -Vector3.forward, Vector3.right, s.D, PlinthTop, s.Floors, false, trimCol);
                    BuildFacade(b, new Vector3(-hx, 0, -hz), Vector3.forward, Vector3.left, s.D, PlinthTop, s.Floors, false, trimCol);
                }

                float ridgeH = hz * Mathf.Tan(s.PitchDeg * Mathf.Deg2Rad);
                BuildRoof(b, -hx, hx, -hz, hz, yTop, ridgeH, s.EaveM, s.HipRoof, true, trimCol, isLod1);
                if (s.Chimney) BuildChimney(b, hx * 0.45f, -hz * 0.25f, yTop + ridgeH * 0.65f, yTop + ridgeH + 0.75f, isLod1);
                if (!isLod1 && s.FrontFence) BuildFrontFence(b, -hx, hx, -hz - 1.6f, Concrete);
            }
            else
            {
                // L-shape: main wing centred slightly back (+Z), protruding wing towards street (-Z) on WingSide
                float hx = s.W * 0.5f;
                float zBack = (s.D + s.WingD) * 0.5f;
                float zMid = zBack - s.D;
                float zFront = zMid - s.WingD;
                float wx0 = s.WingSide < 0 ? -hx : hx - s.WingW;
                float wx1 = s.WingSide < 0 ? -hx + s.WingW : hx;

                // Plinths (2 abutting boxes)
                b.Box(SubTrim, -hx - 0.04f, hx + 0.04f, PlinthBot, PlinthTop, zMid - 0.04f, zBack + 0.04f, Concrete);
                b.Box(SubTrim, wx0 - 0.04f, wx1 + 0.04f, PlinthBot, PlinthTop, zFront - 0.04f, zMid + 0.04f, Concrete);

                float mainExposedW = s.W - s.WingW;
                float mainExposedStartX = s.WingSide < 0 ? hx : wx0;

                if (isLod1)
                {
                    b.Box(SubWall, -hx, hx, PlinthTop, yTop, zMid, zBack, White);
                    b.Box(SubWall, wx0, wx1, PlinthTop, yTop, zFront, zMid, White);
                    AddSimpleFacadeOpenings(b, new Vector3(wx1, 0, zFront), Vector3.left, -Vector3.forward, s.WingW, PlinthTop, s.Floors, true);
                    AddSimpleFacadeOpenings(b, new Vector3(mainExposedStartX, 0, zMid), Vector3.left, -Vector3.forward, mainExposedW, PlinthTop, s.Floors, false);
                    AddSimpleFacadeOpenings(b, new Vector3(-hx, 0, zBack), Vector3.right, Vector3.forward, s.W, PlinthTop, s.Floors, false);
                }
                else
                {
                    // Front of wing (has door)
                    BuildFacade(b, new Vector3(wx1, 0, zFront), Vector3.left, -Vector3.forward, s.WingW, PlinthTop, s.Floors, true, trimCol);
                    // Exposed front of main wing
                    BuildFacade(b, new Vector3(mainExposedStartX, 0, zMid), Vector3.left, -Vector3.forward, mainExposedW, PlinthTop, s.Floors, false, trimCol);
                    // Back of main wing
                    BuildFacade(b, new Vector3(-hx, 0, zBack), Vector3.right, Vector3.forward, s.W, PlinthTop, s.Floors, false, trimCol);
                    // Outer sides
                    float rightLen = s.WingSide > 0 ? (zBack - zFront) : s.D;
                    float leftLen = s.WingSide < 0 ? (zBack - zFront) : s.D;
                    BuildFacade(b, new Vector3(hx, 0, zBack), -Vector3.forward, Vector3.right, rightLen, PlinthTop, s.Floors, false, trimCol);
                    BuildFacade(b, new Vector3(-hx, 0, s.WingSide < 0 ? zFront : zMid), Vector3.forward, Vector3.left, leftLen, PlinthTop, s.Floors, false, trimCol);
                    // Inner wing side
                    if (s.WingSide < 0)
                        BuildFacade(b, new Vector3(wx1, 0, zMid), -Vector3.forward, Vector3.right, s.WingD, PlinthTop, s.Floors, false, trimCol);
                    else
                        BuildFacade(b, new Vector3(wx0, 0, zFront), Vector3.forward, Vector3.left, s.WingD, PlinthTop, s.Floors, false, trimCol);
                }

                float tanP = Mathf.Tan(s.PitchDeg * Mathf.Deg2Rad);
                float ridgeMain = (s.D * 0.5f) * tanP;
                float ridgeWing = (s.WingW * 0.5f) * tanP;
                BuildRoof(b, -hx, hx, zMid, zBack, yTop, ridgeMain, s.EaveM, s.HipRoof, true, trimCol, isLod1);
                BuildRoof(b, wx0, wx1, zFront, zMid + s.D * 0.5f, yTop, Mathf.Min(ridgeWing, ridgeMain - 0.05f), s.EaveM, s.HipRoof, false, trimCol, isLod1);
                if (s.Chimney) BuildChimney(b, (s.WingSide > 0 ? -hx : hx) * 0.45f, (zMid + zBack) * 0.5f, yTop + ridgeMain * 0.65f, yTop + ridgeMain + 0.75f, isLod1);
                if (!isLod1 && s.FrontFence) BuildFrontFence(b, -hx, hx, zFront - 1.5f, Concrete);
            }

            return b.ToMesh(s.Name + (isLod1 ? "_lod1" : "_lod0"));
        }

        static void BuildFacade(Builder b, Vector3 origin, Vector3 right, Vector3 normal, float width, float y0, int floors, bool hasDoor, Color32 trimCol)
        {
            int nBays = width >= 7.2f ? 3 : (width >= 4.2f ? 2 : 1);
            float bayW = width / nBays;
            int doorBay = hasDoor ? nBays / 2 : -1;

            for (int f = 0; f < floors; f++)
            {
                float fy = y0 + f * FloorH;
                float fyTop = fy + FloorH;
                float xCur = 0f;
                for (int i = 0; i < nBays; i++)
                {
                    float bx0 = i * bayW, bx1 = (i + 1) * bayW, bc = (bx0 + bx1) * 0.5f;
                    bool isDoor = (f == 0 && i == doorBay);
                    float ow = isDoor ? Mathf.Min(1.05f, bayW * 0.55f) : Mathf.Min(1.15f, bayW * 0.52f);
                    float oy0 = isDoor ? fy : fy + 0.85f;
                    float oy1 = isDoor ? fy + 2.15f : fy + 2.20f;
                    float ox0 = bc - ow * 0.5f, ox1 = bc + ow * 0.5f;

                    // Left pier
                    if (ox0 > xCur + 0.01f)
                        WallQuad(b, origin, right, normal, xCur, ox0, fy, fyTop);
                    // Below opening
                    if (oy0 > fy + 0.01f)
                        WallQuad(b, origin, right, normal, ox0, ox1, fy, oy0);
                    // Above opening
                    if (fyTop > oy1 + 0.01f)
                        WallQuad(b, origin, right, normal, ox0, ox1, oy1, fyTop);

                    if (isDoor)
                        BuildDoor(b, origin, right, normal, ox0, ox1, oy0, oy1, trimCol);
                    else
                        BuildWindow(b, origin, right, normal, ox0, ox1, oy0, oy1, trimCol);

                    xCur = ox1;
                }
                if (width > xCur + 0.01f)
                    WallQuad(b, origin, right, normal, xCur, width, fy, fyTop);
            }
        }

        static void WallQuad(Builder b, Vector3 o, Vector3 r, Vector3 n, float x0, float x1, float y0, float y1)
        {
            Vector3 p0 = o + r * x0 + Vector3.up * y0;
            Vector3 p1 = o + r * x1 + Vector3.up * y0;
            Vector3 p2 = o + r * x1 + Vector3.up * y1;
            Vector3 p3 = o + r * x0 + Vector3.up * y1;
            b.Quad(SubWall, p0, p1, p2, p3, n, r, Vector3.up, White);
        }

        static void BuildWindow(Builder b, Vector3 o, Vector3 r, Vector3 n, float x0, float x1, float y0, float y1, Color32 trimCol)
        {
            Vector3 dIn = -n * RecessM;
            Vector3 p0 = o + r * x0 + Vector3.up * y0, p1 = o + r * x1 + Vector3.up * y0;
            Vector3 p2 = o + r * x1 + Vector3.up * y1, p3 = o + r * x0 + Vector3.up * y1;
            // Reveals
            b.Quad(SubWall, p0, p0 + dIn, p3 + dIn, p3, r, -n, Vector3.up, White);
            b.Quad(SubWall, p1 + dIn, p1, p2, p2 + dIn, -r, n, Vector3.up, White);
            b.Quad(SubWall, p3, p3 + dIn, p2 + dIn, p2, -Vector3.up, r, -n, White);
            b.Quad(SubWall, p0 + dIn, p0, p1, p1 + dIn, Vector3.up, r, n, White);
            // Glass at back of recess
            b.Quad(SubGlass, p0 + dIn, p1 + dIn, p2 + dIn, p3 + dIn, n, r, Vector3.up, White);
            // Frame strips (0.065 m wide) slightly in front of glass
            float fw = 0.065f;
            Vector3 fg = -n * (RecessM - 0.03f);
            FrameStrip(b, o, r, n, fg, x0, x0 + fw, y0, y1, trimCol);
            FrameStrip(b, o, r, n, fg, x1 - fw, x1, y0, y1, trimCol);
            FrameStrip(b, o, r, n, fg, x0 + fw, x1 - fw, y1 - fw, y1, trimCol);
            FrameStrip(b, o, r, n, fg, x0 + fw, x1 - fw, y0, y0 + fw, trimCol);
            // Central mullion
            float xm = (x0 + x1) * 0.5f;
            FrameStrip(b, o, r, n, fg, xm - 0.024f, xm + 0.024f, y0 + fw, y1 - fw, trimCol);
            // Projecting concrete sill
            float sx0 = x0 - 0.05f, sx1 = x1 + 0.05f, sy0 = y0 - 0.05f, sy1 = y0 + 0.005f;
            Vector3 sp = n * 0.06f, sb = dIn * 0.5f;
            Vector3 a0 = o + r * sx0 + Vector3.up * sy0, a1 = o + r * sx1 + Vector3.up * sy0;
            Vector3 a2 = o + r * sx1 + Vector3.up * sy1, a3 = o + r * sx0 + Vector3.up * sy1;
            b.Quad(SubTrim, a0 + sp, a1 + sp, a2 + sp, a3 + sp, n, r, Vector3.up, Concrete);
            b.Quad(SubTrim, a3 + sp, a2 + sp, a2 + sb, a3 + sb, Vector3.up, r, -n, Concrete);
        }

        static void FrameStrip(Builder b, Vector3 o, Vector3 r, Vector3 n, Vector3 off, float x0, float x1, float y0, float y1, Color32 col)
        {
            Vector3 q0 = o + r * x0 + Vector3.up * y0 + off;
            Vector3 q1 = o + r * x1 + Vector3.up * y0 + off;
            Vector3 q2 = o + r * x1 + Vector3.up * y1 + off;
            Vector3 q3 = o + r * x0 + Vector3.up * y1 + off;
            b.Quad(SubTrim, q0, q1, q2, q3, n, r, Vector3.up, col);
        }

        static void BuildDoor(Builder b, Vector3 o, Vector3 r, Vector3 n, float x0, float x1, float y0, float y1, Color32 trimCol)
        {
            Vector3 dIn = -n * RecessM;
            Vector3 p0 = o + r * x0 + Vector3.up * y0, p1 = o + r * x1 + Vector3.up * y0;
            Vector3 p2 = o + r * x1 + Vector3.up * y1, p3 = o + r * x0 + Vector3.up * y1;
            b.Quad(SubWall, p0, p0 + dIn, p3 + dIn, p3, r, -n, Vector3.up, White);
            b.Quad(SubWall, p1 + dIn, p1, p2, p2 + dIn, -r, n, Vector3.up, White);
            b.Quad(SubWall, p3, p3 + dIn, p2 + dIn, p2, -Vector3.up, r, -n, White);
            // Door panel
            b.Quad(SubTrim, p0 + dIn, p1 + dIn, p2 + dIn, p3 + dIn, n, r, Vector3.up, DoorCol);
            // Frame
            float fw = 0.06f; Vector3 fg = -n * (RecessM - 0.02f);
            FrameStrip(b, o, r, n, fg, x0, x0 + fw, y0, y1, trimCol);
            FrameStrip(b, o, r, n, fg, x1 - fw, x1, y0, y1, trimCol);
            FrameStrip(b, o, r, n, fg, x0 + fw, x1 - fw, y1 - fw, y1, trimCol);
            // Step (sunk to PlinthBot so it never floats)
            float sx0 = x0 - 0.15f, sx1 = x1 + 0.15f;
            Vector3 s0 = o + r * sx0, s1 = o + r * sx1, fwd = n * 0.65f;
            float sy0 = PlinthBot, sy1 = y0 - 0.02f;
            b.Quad(SubTrim, s0 + fwd + Vector3.up * sy0, s1 + fwd + Vector3.up * sy0, s1 + fwd + Vector3.up * sy1, s0 + fwd + Vector3.up * sy1, n, r, Vector3.up, Concrete);
            b.Quad(SubTrim, s0 + fwd + Vector3.up * sy1, s1 + fwd + Vector3.up * sy1, s1 + Vector3.up * sy1, s0 + Vector3.up * sy1, Vector3.up, r, -n, Concrete);
            b.Quad(SubTrim, s0 + Vector3.up * sy0, s0 + fwd + Vector3.up * sy0, s0 + fwd + Vector3.up * sy1, s0 + Vector3.up * sy1, -r, n, Vector3.up, Concrete);
            b.Quad(SubTrim, s1 + fwd + Vector3.up * sy0, s1 + Vector3.up * sy0, s1 + Vector3.up * sy1, s1 + fwd + Vector3.up * sy1, r, -n, Vector3.up, Concrete);
        }

        static void AddSimpleFacadeOpenings(Builder b, Vector3 o, Vector3 r, Vector3 n, float width, float y0, int floors, bool hasDoor)
        {
            int nBays = width >= 7.2f ? 3 : (width >= 4.2f ? 2 : 1);
            float bayW = width / nBays;
            int doorBay = hasDoor ? nBays / 2 : -1;
            Vector3 off = n * 0.02f;
            for (int f = 0; f < floors; f++)
            {
                float fy = y0 + f * FloorH;
                for (int i = 0; i < nBays; i++)
                {
                    float bc = (i + 0.5f) * bayW;
                    bool isDoor = (f == 0 && i == doorBay);
                    float ow = isDoor ? Mathf.Min(1.05f, bayW * 0.55f) : Mathf.Min(1.15f, bayW * 0.52f);
                    float oy0 = isDoor ? fy : fy + 0.85f;
                    float oy1 = isDoor ? fy + 2.15f : fy + 2.20f;
                    Vector3 q0 = o + r * (bc - ow * 0.5f) + Vector3.up * oy0 + off;
                    Vector3 q1 = o + r * (bc + ow * 0.5f) + Vector3.up * oy0 + off;
                    Vector3 q2 = o + r * (bc + ow * 0.5f) + Vector3.up * oy1 + off;
                    Vector3 q3 = o + r * (bc - ow * 0.5f) + Vector3.up * oy1 + off;
                    b.Quad(isDoor ? SubTrim : SubGlass, q0, q1, q2, q3, n, r, Vector3.up, isDoor ? DoorCol : White);
                }
            }
        }

        static void BuildRoof(Builder b, float x0, float x1, float z0, float z1, float yWall, float ridgeH, float eave, bool hip, bool ridgeAlongX, Color32 trimCol, bool isLod1)
        {
            float ex0 = x0 - eave, ex1 = x1 + eave, ez0 = z0 - eave, ez1 = z1 + eave;
            float span = ridgeAlongX ? (z1 - z0) * 0.5f : (x1 - x0) * 0.5f;
            float drop = eave * (ridgeH / Mathf.Max(0.5f, span));
            float yEave = yWall - drop, yRidge = yWall + ridgeH, fh = 0.14f;

            if (ridgeAlongX)
            {
                float zc = (z0 + z1) * 0.5f;
                float rx0 = hip ? Mathf.Min(x0 + span * 0.65f, (x0 + x1) * 0.5f) : ex0;
                float rx1 = hip ? Mathf.Max(x1 - span * 0.65f, (x0 + x1) * 0.5f) : ex1;

                // Slopes
                Vector3 nF = new Vector3(0f, span, -ridgeH).normalized;
                Vector3 nB = new Vector3(0f, span, ridgeH).normalized;
                Vector3 uX = Vector3.right, vF = Vector3.Cross(uX, nF).normalized, vB = Vector3.Cross(-uX, nB).normalized;

                b.Quad(SubRoof, new Vector3(ex0, yEave, ez0), new Vector3(ex1, yEave, ez0), new Vector3(rx1, yRidge, zc), new Vector3(rx0, yRidge, zc), nF, uX, vF, White);
                b.Quad(SubRoof, new Vector3(ex1, yEave, ez1), new Vector3(ex0, yEave, ez1), new Vector3(rx0, yRidge, zc), new Vector3(rx1, yRidge, zc), nB, -uX, vB, White);

                if (hip)
                {
                    Vector3 nL = new Vector3(-ridgeH, span * 0.65f, 0f).normalized;
                    Vector3 nR = new Vector3(ridgeH, span * 0.65f, 0f).normalized;
                    b.Tri(SubRoof, new Vector3(ex0, yEave, ez1), new Vector3(ex0, yEave, ez0), new Vector3(rx0, yRidge, zc), nL, Vector3.forward, Vector3.up, White);
                    b.Tri(SubRoof, new Vector3(ex1, yEave, ez0), new Vector3(ex1, yEave, ez1), new Vector3(rx1, yRidge, zc), nR, -Vector3.forward, Vector3.up, White);
                }
                else
                {
                    // Gable end triangles
                    b.Tri(SubWall, new Vector3(x0, yWall, z0), new Vector3(x0, yWall, z1), new Vector3(x0, yRidge, zc), Vector3.left, Vector3.forward, Vector3.up, White);
                    b.Tri(SubWall, new Vector3(x1, yWall, z1), new Vector3(x1, yWall, z0), new Vector3(x1, yRidge, zc), Vector3.right, -Vector3.forward, Vector3.up, White);
                }

                if (!isLod1)
                {
                    // Eave fascia
                    b.Quad(SubTrim, new Vector3(ex0, yEave - fh, ez0), new Vector3(ex1, yEave - fh, ez0), new Vector3(ex1, yEave, ez0), new Vector3(ex0, yEave, ez0), -Vector3.forward, Vector3.right, Vector3.up, trimCol);
                    b.Quad(SubTrim, new Vector3(ex1, yEave - fh, ez1), new Vector3(ex0, yEave - fh, ez1), new Vector3(ex0, yEave, ez1), new Vector3(ex1, yEave, ez1), Vector3.forward, -Vector3.right, Vector3.up, trimCol);
                    if (hip)
                    {
                        b.Quad(SubTrim, new Vector3(ex0, yEave - fh, ez1), new Vector3(ex0, yEave - fh, ez0), new Vector3(ex0, yEave, ez0), new Vector3(ex0, yEave, ez1), Vector3.left, Vector3.forward, Vector3.up, trimCol);
                        b.Quad(SubTrim, new Vector3(ex1, yEave - fh, ez0), new Vector3(ex1, yEave - fh, ez1), new Vector3(ex1, yEave, ez1), new Vector3(ex1, yEave, ez0), Vector3.right, -Vector3.forward, Vector3.up, trimCol);
                    }
                }
            }
            else
            {
                float xc = (x0 + x1) * 0.5f;
                float rz0 = hip ? Mathf.Min(z0 + span * 0.65f, (z0 + z1) * 0.5f) : ez0;
                float rz1 = z1; // connects into main roof

                Vector3 nL = new Vector3(-span, ridgeH, 0f).normalized;
                Vector3 nR = new Vector3(span, ridgeH, 0f).normalized;
                b.Quad(SubRoof, new Vector3(ex0, yEave, ez0), new Vector3(ex0, yEave, rz1), new Vector3(xc, yRidge, rz1), new Vector3(xc, yRidge, rz0), nL, Vector3.forward, Vector3.up, White);
                b.Quad(SubRoof, new Vector3(ex1, yEave, rz1), new Vector3(ex1, yEave, ez0), new Vector3(xc, yRidge, rz0), new Vector3(xc, yRidge, rz1), nR, -Vector3.forward, Vector3.up, White);

                if (hip)
                {
                    Vector3 nF = new Vector3(0f, span * 0.65f, -ridgeH).normalized;
                    b.Tri(SubRoof, new Vector3(ex0, yEave, ez0), new Vector3(ex1, yEave, ez0), new Vector3(xc, yRidge, rz0), nF, Vector3.right, Vector3.up, White);
                }
                else
                {
                    b.Tri(SubWall, new Vector3(x1, yWall, z0), new Vector3(x0, yWall, z0), new Vector3(xc, yRidge, z0), -Vector3.forward, Vector3.left, Vector3.up, White);
                }

                if (!isLod1)
                {
                    b.Quad(SubTrim, new Vector3(ex0, yEave - fh, rz1), new Vector3(ex0, yEave - fh, ez0), new Vector3(ex0, yEave, ez0), new Vector3(ex0, yEave, rz1), Vector3.left, Vector3.forward, Vector3.up, trimCol);
                    b.Quad(SubTrim, new Vector3(ex1, yEave - fh, ez0), new Vector3(ex1, yEave - fh, rz1), new Vector3(ex1, yEave, rz1), new Vector3(ex1, yEave, ez0), Vector3.right, -Vector3.forward, Vector3.up, trimCol);
                    if (hip)
                        b.Quad(SubTrim, new Vector3(ex0, yEave - fh, ez0), new Vector3(ex1, yEave - fh, ez0), new Vector3(ex1, yEave, ez0), new Vector3(ex0, yEave, ez0), -Vector3.forward, Vector3.right, Vector3.up, trimCol);
                }
            }
        }

        static void BuildChimney(Builder b, float cx, float cz, float yBot, float yTop, bool isLod1)
        {
            float r = 0.28f;
            b.Box(SubTrim, cx - r, cx + r, yBot, yTop, cz - r, cz + r, new Color32(150, 125, 115, 255));
            if (!isLod1)
                b.Box(SubTrim, cx - r - 0.06f, cx + r + 0.06f, yTop, yTop + 0.08f, cz - r - 0.06f, cz + r + 0.06f, Concrete);
        }

        static void BuildFrontFence(Builder b, float x0, float x1, float z, Color32 col)
        {
            // Low stone/concrete garden wall with coping cap and a 1.7 m central gate opening
            float gap = 0.85f;
            if (x1 - x0 < 3.0f) return;
            b.Box(SubTrim, x0, -gap, -0.35f, 0.62f, z - 0.06f, z + 0.06f, col);
            b.Box(SubTrim, x0 - 0.03f, -gap + 0.03f, 0.62f, 0.68f, z - 0.09f, z + 0.09f, new Color32(190, 186, 180, 255));
            b.Box(SubTrim, gap, x1, -0.35f, 0.62f, z - 0.06f, z + 0.06f, col);
            b.Box(SubTrim, gap - 0.03f, x1 + 0.03f, 0.62f, 0.68f, z - 0.09f, z + 0.09f, new Color32(190, 186, 180, 255));
        }
    }
}
