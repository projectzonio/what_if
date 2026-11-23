using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Runtime;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    // RG-179: What If planet viewer v0. Planet side = double Vec3 (planet fixed, metres); Unity side = float, relative to a floating origin.

    /// <summary>The Unity world: origin point O on the sea-level sphere, axes x = east, y = up, z = north of the tangent frame at O. Rigid image of the planet (no scaling).</summary>
    public sealed class PlanetFrame
    {
        public readonly PVec3 O, E, U, N; public readonly int Id;
        static int counter;
        public PlanetFrame(PVec3 dirAtO)
        {
            Id = ++counter;
            PVec3 d = dirAtO.Normalized(); O = d * CubeSphere.Radius; U = d;
            CubeSphere.TangentAxes(SectorId.At(d).Face, d, out E, out N);
        }
        public Vector3 ToUnity(PVec3 p) { PVec3 r = p - O; return new Vector3((float)PVec3.Dot(r, E), (float)PVec3.Dot(r, U), (float)PVec3.Dot(r, N)); }
        public PVec3 FromUnity(Vector3 u) => O + E * (double)u.x + U * (double)u.y + N * (double)u.z;
        /// <summary>A planet direction (vector, not a position) in Unity axes.</summary>
        public Vector3 DirToUnity(PVec3 v) => new Vector3((float)PVec3.Dot(v, E), (float)PVec3.Dot(v, U), (float)PVec3.Dot(v, N));
        public PVec3 DirFromUnity(Vector3 u) => E * (double)u.x + U * (double)u.y + N * (double)u.z;
        /// <summary>Rotation that maps an object's local axes (x = ex, y = ey, z = ez as planet vectors) into this frame.</summary>
        public Quaternion RotationOf(PVec3 ey, PVec3 ez) => Quaternion.LookRotation(DirToUnity(ez), DirToUnity(ey));
        /// <summary>Rotation that maps old-frame Unity vectors into this frame (car / camera at a rebase).</summary>
        public static Quaternion Between(PlanetFrame from, PlanetFrame to) => Quaternion.LookRotation(to.DirToUnity(from.N), to.DirToUnity(from.U));
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PVert { public Vector3 pos; public Vector3 nrm; public Color32 col; }

    /// <summary>Colour classification of a vertex: the planet surface kinds, forest density and "built / carved ground" (the anchor content changed the height).</summary>
    public static class PlanetColors
    {
        public static PlanetTerrainProfile ActiveProfile = PlanetTerrainProfile.V1;
        public static ulong ActiveSeed = 1UL;
        [ThreadStatic] static PlanetSurface surf; [ThreadStatic] static ulong surfSeed; [ThreadStatic] static PlanetTerrainProfile surfProfile;
        public static PlanetSurface Surface(ulong seed) => Surface(seed, ActiveProfile);
        public static PlanetSurface Surface(ulong seed, PlanetTerrainProfile profile)
        {
            if (surf == null || surfSeed != seed || surfProfile != profile)
            {
                surf = new PlanetSurface(seed, profile);
                surfSeed = seed;
                surfProfile = profile;
            }
            return surf;
        }

        public static readonly Color32 Ocean = new Color32(14, 46, 100, 255), Sea = new Color32(26, 84, 140, 255), Beach = new Color32(204, 190, 132, 255),
            Grass = new Color32(94, 132, 60, 255), Forest = new Color32(28, 78, 34, 255), Rock = new Color32(122, 112, 98, 255), Snow = new Color32(232, 236, 240, 255),
            Built = new Color32(88, 88, 92, 255), Lake = new Color32(40, 100, 150, 255), Water = new Color32(30, 92, 150, 255),
            DesertSand = new Color32(214, 174, 114, 255), DesertOchre = new Color32(194, 134, 86, 255), DesertCanyonRock = new Color32(168, 96, 68, 255);

        static Color32 Lerp(Color32 a, Color32 b, float t) { t = t < 0 ? 0 : (t > 1 ? 1 : t); return new Color32((byte)(a.r + (b.r - a.r) * t), (byte)(a.g + (b.g - a.g) * t), (byte)(a.b + (b.b - a.b) * t), 255); }

        // RG-183: alpha is the slope-tint flag read by SectorMesh.Finish / FarMeshBuild: 255 = natural ground (slope may turn it to rock), 254 = fixed colour (sea, road, street, shoulder)
        public static readonly Color32 Road = new Color32(52, 52, 56, 254), Street = new Color32(84, 82, 84, 254), Shoulder = new Color32(104, 100, 86, 254);

        /// <summary>RG-183: colour of a road surface code (1 road, 2 street, 3 shoulder).</summary>
        public static Color32 OfCode(byte code) { return code == 1 ? Road : (code == 2 ? Street : Shoulder); }

        static float Smooth(float a, float b, float x) { float t = (x - a) / (b - a); t = t < 0 ? 0 : (t > 1 ? 1 : t); return t * t * (3 - 2 * t); }

        /// <summary>RG-183: colour from height (m above sea), forest density 0..1 and |latitude| 0..1 (planet Y axis): snow line falls from 2600 m at the equator to 200 m at the poles.</summary>
        public static Color32 Of(double h, float forest, float lat) => Of(h, forest, lat, Biome.Grassland);

        /// <summary>RG-208: biome-aware colour (Biome.Desert renders warm sand/ochre/red canyon rock; Planet 1.0 stays identical).</summary>
        public static Color32 Of(double h, float forest, float lat, byte biome)
        {
            Color32 c;
            if (h < -SurfaceParams.ShelfDepthM) c = Ocean;
            else if (h < 0) c = Lerp(Sea, Ocean, (float)(-h / SurfaceParams.ShelfDepthM));
            else if (h < 2.0) c = Beach;
            else if (biome == Biome.Desert)
            {
                float snowH = 3400f - 2400f * lat * lat;
                c = Lerp(DesertSand, DesertOchre, Smooth(120f, 900f, (float)h));
                c = Lerp(c, DesertCanyonRock, Smooth(900f, 2200f, (float)h));
                c = Lerp(c, Snow, Smooth(snowH, snowH + 350f, (float)h));
                c.a = 255; return c;
            }
            else
            {
                float snowH = 2600f - 2400f * lat * lat;
                c = Lerp(Grass, Forest, forest);
                c = Lerp(c, Rock, Smooth(0.45f * snowH, snowH, (float)h));
                c = Lerp(c, Snow, Smooth(snowH, snowH + 300f, (float)h));
                c.a = 255; return c;
            }
            c.a = 254; return c;
        }

        /// <summary>Slope tint applied after the normal is known: nrm.y (cosine of the slope against up) below 0.9 turns natural ground towards rock, below 0.65 fully.</summary>
        public static Color32 SlopeTint(Color32 c, float ny)
        {
            if (c.a != 255) return c;
            float t = Smooth(0.9f, 0.65f, ny); if (t <= 0) return c;
            bool isDesert = c.r > c.g + 20 && c.g > c.b + 20;
            Color32 r = Lerp(c, isDesert ? DesertCanyonRock : Rock, t * 0.85f); r.a = 255; return r;
        }
    }

    /// <summary>Anchor content adapter (copy of the console experiment's 3-liner; the Experiment assembly is not referenced).</summary>
    public sealed class AnchorContent : ISectorContent
    {
        readonly AnchorWorld w; public AnchorContent(AnchorWorld world) { w = world; }
        public void Build(QuadSector sec, AdaptedSector o) => AnchorSector.Build(w, sec, o);
    }

    /// <summary>Named spawns of the brief (directions found with the RG-169 block search + the anchor settlement field, seed 1; see the viewer doc).</summary>
    public struct PlanetSpawn
    {
        public string Name; public PVec3 Dir; public double HeadingDeg; public double AltitudeM; public string Why;
        public static readonly PlanetSpawn[] All =
        {
            // P1: City (r 1400 m) 8 km from the block A centre (coast + lake block); sea lies 4 km away at heading 158 deg (east = 0, counter-clockwise towards north)
            new PlanetSpawn { Name = "p1", Dir = new PVec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151), HeadingDeg = 158, AltitudeM = 2, Why = "block A city, sea 4 km ahead" },
            // P1c: coastal village (sea 1.6 km at heading 225)
            new PlanetSpawn { Name = "p1c", Dir = new PVec3(0.13979881853000312, 0.956146391408813, 0.25737204303016364), HeadingDeg = 225, AltitudeM = 2, Why = "block A coastal village, sea 1.6 km ahead" },
            // P2: the cube vertex (1,1,1)/sqrt 3: land, forest 1.0, 75 m; the block B centre lies on an edge with no land vertex within 1350 km (nearest vertex is ocean)
            new PlanetSpawn { Name = "p2", Dir = new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258), HeadingDeg = 45, AltitudeM = 2, Why = "cube vertex (1,1,1): three faces meet, forest" },
            // P2e: a point exactly on the cube edge inside the block B centre region (F0.r160.c1023, Lattice I = N): forest 0.5, 300 m; the block B town lies 2.5 km away
            new PlanetSpawn { Name = "p2e", Dir = Lattice.Direction(0, Lattice.N, 160 * 2048 + 1024), HeadingDeg = 0, AltitudeM = 2, Why = "block B cube edge (exact lattice edge)" },
            // RG-187 rework 1: the forest road of P2 (a routed corridor) and the shore of the nearest lakes (found by the roadcheck run, PlanetView.CorridorSpot / LakeSpot), the user falls / drives into the water 40 m ahead
            new PlanetSpawn { Name = "p2road", Dir = new PVec3(0.57838441874164692, 0.57606007688317251, 0.57760388847223043), HeadingDeg = 109.1, AltitudeM = 2, Why = "P2 forest road (corridor)" },
            new PlanetSpawn { Name = "p2lake", Dir = new PVec3(0.57844790892337172, 0.57860291452214541, 0.57499276862292581), HeadingDeg = -177.8, AltitudeM = 2, Why = "P2 lake shore, water 40 m ahead" },
            // RG-223: the RG-220 exit of Town F2.L10.r1021.c1022 (pinned entrance ent0), heading along the corridor out of the town (entrance road direction 55.2 deg points into the town, +180)
            new PlanetSpawn { Name = "p2exit", Dir = new PVec3(0.574964313, 0.580279095, 0.576794773), HeadingDeg = -124.8, AltitudeM = 2, Why = "Town F2.L10.r1021.c1022 ent0: settlement exit, corridor out of town" },
            new PlanetSpawn { Name = "p1lake", Dir = new PVec3(0.13910968416157973, 0.95597142566723348, 0.25839336113805755), HeadingDeg = 34.5, AltitudeM = 2, Why = "P1 lake shore, water 40 m ahead" },
            // RG-183: orbit descent onto P1 (20 000 km), run --stream-run orbit
            new PlanetSpawn { Name = "orbit", Dir = new PVec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151), HeadingDeg = 158, AltitudeM = 2e7, Why = "20 000 km over P1" },
            new PlanetSpawn { Name = "p3", Dir = new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258), HeadingDeg = 45, AltitudeM = 1000, Why = "1000 m over P2: horizon + far layer" },
            new PlanetSpawn { Name = "p3k", Dir = new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258), HeadingDeg = 45, AltitudeM = 5000, Why = "5 km over P2" },
            // site of the v4 face centre: face 2 centre (the block A face), nothing on it but the planet base
            new PlanetSpawn { Name = "fc", Dir = new PVec3(0.0, 1.0, 0.0), HeadingDeg = 0, AltitudeM = 2, Why = "face centre (+Y face)" },
            // RG-208: Planet 2.0 (V2, seed 202620) curated spawns
            new PlanetSpawn { Name = "p20_city", Dir = new PVec3(-0.29333, -0.64838, -0.70254).Normalized(), HeadingDeg = 45, AltitudeM = 2, Why = "Planet 2.0 coastal lowland city" },
            new PlanetSpawn { Name = "p20_mountains", Dir = new PVec3(0.91453, -0.08786, -0.39487).Normalized(), HeadingDeg = 0, AltitudeM = 500, Why = "Planet 2.0 alpine range (4352 m)" },
            new PlanetSpawn { Name = "p20_canyon", Dir = new PVec3(0.90296, -0.22565, -0.36572).Normalized(), HeadingDeg = 20, AltitudeM = 311, Why = "Planet 2.0 Grand Canyon gorge (1356 m relief)" },
            new PlanetSpawn { Name = "p20_river", Dir = new PVec3(-0.07687, 0.28607, -0.95512).Normalized(), HeadingDeg = 90, AltitudeM = 150, Why = "Planet 2.0 riverbed valley" },
            new PlanetSpawn { Name = "p20_desert", Dir = new PVec3(0.99809, 0.00092, 0.06176).Normalized(), HeadingDeg = 45, AltitudeM = 2, Why = "Planet 2.0 desert erg/basin" },
            new PlanetSpawn { Name = "p20_orbit", Dir = new PVec3(-0.29333, -0.64838, -0.70254).Normalized(), HeadingDeg = 45, AltitudeM = 2e7, Why = "Planet 2.0 20 000 km orbit over p20_city" },
        };
        public static bool Find(string name, out PlanetSpawn s) { foreach (var x in All) if (string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) { s = x; return true; } s = default(PlanetSpawn); return false; }

        /// <summary>Heading unit vector (planet frame, tangent at Dir): east * cos + north * sin.</summary>
        public PVec3 Heading() { PVec3 d = Dir.Normalized(); PVec3 e, n; CubeSphere.TangentAxes(SectorId.At(d).Face, d, out e, out n); double a = HeadingDeg * Math.PI / 180.0; return (e * Math.Cos(a) + n * Math.Sin(a)).Normalized(); }
    }

    /// <summary>Everything the worker thread precomputes for one sector: the colour + the position source. Positions and normals are emitted into a PVert array per frame id.</summary>
    public sealed class SectorMeshData
    {
        public const int V = AdaptedSector.Verts, Count = AdaptedSector.Count;
        public SectorId Id; public QuadSector Sec;
        public readonly PVec3[] World = new PVec3[Count];
        public readonly float[] Lx = new float[Count], Ly = new float[Count], Lz = new float[Count];
        public readonly Color32[] Col = new Color32[Count];
        public double BuildMs; public UnityEngine.Bounds Bnd;
        // the emitted vertex array (own mode: sector frame; shared mode: the frame of FrameId) incl. skirt
        public readonly PVert[] Verts = new PVert[Count + SectorMesh.SkirtCount];
        public int FrameId; public bool Emitted, SharedEmit; public Vector3 SharedT;   // SharedT = snapped translation of the shared emit (Unity units)
    }
}
