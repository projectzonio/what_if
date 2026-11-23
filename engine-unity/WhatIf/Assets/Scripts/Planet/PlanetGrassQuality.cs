using System;
using System.IO;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    public enum GrassLevel { Low = 0, Medium = 1, High = 2, Ultra = 3 }

    /// <summary>
    /// RG-225: one data table for the grass quality levels (density, radius, fade, instance cap, height and
    /// patchiness variation, colour variation). The level follows the graphics preset (low preset -> Low,
    /// otherwise Medium) and can be overridden with --grass-quality low|medium|high|ultra or switched at run time
    /// from the Vegetation panel (PlanetAtmosphere). Changing the level bumps Version; PlanetGrassLayer reacts.
    /// </summary>
    public static class PlanetGrassQuality
    {
        public struct Params
        {
            public string Name;
            public int PerCell;           // candidate tufts per ground cell (before density modifiers)
            public float Radius;          // draw radius (m)
            public float Fade0, Fade1;    // shader shrink-out range (m), Fade1 <= Radius
            public int MaxInstances;      // hard cap of submitted tufts
            public float NearM;           // near band (m): every candidate is kept; beyond it only FarKeep of them (two density bands)
            public float FarKeep;         // 0..1 share of candidates kept beyond NearM
            public float ScaleXZMin, ScaleXZMax;
            public float ScaleYMin, ScaleYMax;
            public float HeightPatch;     // 0..1 amplitude of the low-frequency height modulation (tall / short patches)
            public float DensityPatch;    // 0..1 amplitude of the low-frequency density modulation (bare / lush patches)
            public float TallBand;        // extra height factor of tall-tuft belts (noise > 0.62), 0 = none
            public float ColorVar;        // 0..1.5 per-tuft colour variation (shader _ColVar)
        }

        // RG-225 rework 1: the eye judges 0..25 m. Medium (default) keeps the pre-ticket near field (PerCell 24) and saves with the radius and
        // a thinned far band; high / ultra are visibly denser and taller in the near field and mix tall belts into the meadow.
        public static readonly Params[] Table =
        {
            new Params { Name = "low",    PerCell = 12, Radius = 40f, Fade0 = 26f, Fade1 = 40f, MaxInstances = 2000, NearM = 18f, FarKeep = 0.50f,
                         ScaleXZMin = 1.90f, ScaleXZMax = 2.30f, ScaleYMin = 0.90f, ScaleYMax = 1.20f, HeightPatch = 0.15f, DensityPatch = 0.20f, TallBand = 0f, ColorVar = 0.5f },
            new Params { Name = "medium", PerCell = 24, Radius = 38f, Fade0 = 26f, Fade1 = 38f, MaxInstances = 6000, NearM = 25f, FarKeep = 0.12f,
                         ScaleXZMin = 1.70f, ScaleXZMax = 2.35f, ScaleYMin = 0.80f, ScaleYMax = 1.50f, HeightPatch = 0.45f, DensityPatch = 0.15f, TallBand = 0.20f, ColorVar = 1.0f },
            new Params { Name = "high",   PerCell = 40, Radius = 64f, Fade0 = 42f, Fade1 = 64f, MaxInstances = 10000, NearM = 30f, FarKeep = 0.35f,
                         ScaleXZMin = 1.60f, ScaleXZMax = 2.35f, ScaleYMin = 0.80f, ScaleYMax = 2.00f, HeightPatch = 0.70f, DensityPatch = 0.55f, TallBand = 0.55f, ColorVar = 1.2f },
            new Params { Name = "ultra",  PerCell = 64, Radius = 80f, Fade0 = 52f, Fade1 = 80f, MaxInstances = 16000, NearM = 40f, FarKeep = 0.40f,
                         ScaleXZMin = 1.50f, ScaleXZMax = 2.40f, ScaleYMin = 0.80f, ScaleYMax = 2.40f, HeightPatch = 0.85f, DensityPatch = 0.65f, TallBand = 0.90f, ColorVar = 1.5f },
        };

        /// <summary>--grass-draw 0: candidates and culling run, RenderMeshInstanced is not called (cost breakdown CPU vs GPU).</summary>
        public static bool DrawOn { get { Init(); return drawOn; } }
        static bool drawOn = true;

        public const GrassLevel DefaultLevel = GrassLevel.Medium;

        static GrassLevel level = DefaultLevel;
        static bool inited;
        public static int Version { get; private set; }

        public static GrassLevel Level { get { Init(); return level; } }
        public static Params Current { get { Init(); return Table[(int)level]; } }

        public static void Set(GrassLevel l)
        {
            Init();
            if (l == level) return;
            level = l;
            Version++;
        }

        public static void Cycle(int dir)
        {
            int n = Table.Length;
            Set((GrassLevel)(((int)Level + dir % n + n) % n));
        }

        static void Init()
        {
            if (inited) return;
            inited = true;
            string[] a = Environment.GetCommandLineArgs();
            string preset = null, cli = null;
            for (int i = 0; i + 1 < a.Length; i++)
            {
                if (a[i] == "--graphics-lab") preset = a[i + 1];
                else if (a[i] == "--grass-quality") cli = a[i + 1];
                else if (a[i] == "--grass-draw") drawOn = a[i + 1] != "0";
            }
            if (preset != null && Path.GetFileNameWithoutExtension(preset).ToLowerInvariant().Contains("low")) level = GrassLevel.Low;
            if (cli != null)
            {
                for (int i = 0; i < Table.Length; i++)
                    if (string.Equals(Table[i].Name, cli, StringComparison.OrdinalIgnoreCase)) level = (GrassLevel)i;
            }
        }

        // Smooth value noise in 0..1 on an integer lattice (used for patchy density / height; deterministic, thread-safe)
        public static float Noise2(float x, float y, uint seed)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float a = Lat(xi, yi, seed), b = Lat(xi + 1, yi, seed), c = Lat(xi, yi + 1, seed), d = Lat(xi + 1, yi + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static float Lat(int x, int y, uint seed)
        {
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (seed * 83492791u);
            h ^= h >> 16; h *= 0x7feb352dU; h ^= h >> 15; h *= 0x846ca68bU; h ^= h >> 16;
            return (h & 0xffff) / 65535f;
        }
    }
}
