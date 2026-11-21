using System;
using WhatIf.Planet;
using WhatIf.Planet.Surface;

namespace WhatIf.Planet.Surface.Tests
{
    public static class PlanetPhenologyTests
    {
        public static void Run(Action<string, bool, string> check)
        {
            const double tilt = PlanetPhenology.EarthAxialTiltDeg;

            // 1. Determinism (bit-identical repeat)
            {
                Vec3 dir = new Vec3(0.4, 0.6, 0.692820323).Normalized();
                var surf = new SurfaceSample { HeightM = 350.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.8f, Biome = Biome.Temperate };
                var a = PlanetPhenology.Sample(dir, in surf, 0.37, tilt, 123456789UL);
                var b = PlanetPhenology.Sample(dir, in surf, 0.37, tilt, 123456789UL);
                bool eq = BitConverter.SingleToInt32Bits(a.Season) == BitConverter.SingleToInt32Bits(b.Season)
                    && BitConverter.SingleToInt32Bits(a.Growth) == BitConverter.SingleToInt32Bits(b.Growth)
                    && BitConverter.SingleToInt32Bits(a.WinterSnowFactor) == BitConverter.SingleToInt32Bits(b.WinterSnowFactor);
                check("RG-201: PlanetPhenology.Sample is bit-identical deterministic", eq, "");
            }

            // 2. Bounds sweep: Season in [0, 5), Growth in [0.15, 1], WinterSnowFactor in [0, 1]
            {
                byte[] biomes = { Biome.Ice, Biome.Tundra, Biome.Boreal, Biome.Temperate, Biome.Grassland, Biome.Desert, Biome.Tropical, Biome.Shore, Biome.Water };
                double[] heights = { -100.0, 0.0, 500.0, 2000.0, 3500.0 };
                double[] lats = { -0.95, -0.6, -0.2, 0.0, 0.2, 0.57, 0.85, 0.99 };
                double[] tilts = { 0.0, 10.0, 23.44, 45.0 };
                float[] forests = { 0.0f, 0.25f, 0.7f, 1.0f };
                int bad = 0;
                ulong st = 42UL;
                foreach (double t in tilts)
                    foreach (double y in lats)
                        foreach (double h in heights)
                            foreach (byte bio in biomes)
                                foreach (float f in forests)
                                {
                                    double xz = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
                                    Vec3 d = new Vec3(xz, y, 0.0);
                                    var s = new SurfaceSample { HeightM = h, Kind = h < 0 ? SurfaceKind.Sea : SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = f, Biome = bio };
                                    for (int p = 0; p < 12; p++)
                                    {
                                        var res = PlanetPhenology.Sample(d, in s, p / 12.0, t, SplitMix64.Next(ref st));
                                        if (float.IsNaN(res.Season) || res.Season < 0.0f || res.Season >= 5.0f
                                            || float.IsNaN(res.Growth) || res.Growth < 0.15f || res.Growth > 1.0f
                                            || float.IsNaN(res.WinterSnowFactor) || res.WinterSnowFactor < 0.0f || res.WinterSnowFactor > 1.0f)
                                        {
                                            bad++;
                                        }
                                    }
                                }
                check("RG-201: Season in [0,5), Growth in [0.15,1], WinterSnowFactor in [0,1] across sweep", bad == 0, bad + " out-of-range");
            }

            // 3. Wrap continuity at yearPhase 0/1 (and at threshold crossings)
            {
                Vec3 dir = new Vec3(Math.Sqrt(1.0 - 0.57 * 0.57), 0.57, 0.0);
                var s = new SurfaceSample { HeightM = 100.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.7f, Biome = Biome.Temperate };
                double maxStep = 0.0;
                const int n = 1000;
                PhenologySample prev = PlanetPhenology.Sample(dir, in s, (n - 1) / (double)n, tilt, 7UL);
                for (int i = 0; i < n; i++)
                {
                    PhenologySample cur = PlanetPhenology.Sample(dir, in s, i / (double)n, tilt, 7UL);
                    double ds = Math.Abs(cur.Season - prev.Season);
                    if (ds > 2.5) ds = 5.0 - ds; // cyclic distance mod 5
                    if (ds > maxStep) maxStep = ds;
                    prev = cur;
                }
                var at0 = PlanetPhenology.Sample(dir, in s, 0.0, tilt, 7UL);
                var at1 = PlanetPhenology.Sample(dir, in s, 1.0, tilt, 7UL);
                double wrapDiff = Math.Abs(at0.Season - at1.Season);
                if (wrapDiff > 2.5) wrapDiff = 5.0 - wrapDiff;
                check("RG-201: Season continuous across yearPhase 0/1 and year sweep", maxStep < 0.05 && wrapDiff < 1e-5, $"maxStep={maxStep:F4}, wrapDiff={wrapDiff:E2}");
            }

            // 4. North vs south opposite phase (~0.5 year shift)
            {
                double sinLat = 0.57;
                double xz = Math.Sqrt(1.0 - sinLat * sinLat);
                Vec3 north = new Vec3(xz, sinLat, 0.0);
                Vec3 south = new Vec3(xz, -sinLat, 0.0);
                var s = new SurfaceSample { HeightM = 100.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.7f, Biome = Biome.Temperate };
                double maxDiff = 0.0;
                for (int i = 0; i < 24; i++)
                {
                    double p = i / 24.0;
                    var pn = PlanetPhenology.Sample(north, in s, p, tilt, 99UL);
                    var ps = PlanetPhenology.Sample(south, in s, (p + 0.5) % 1.0, tilt, 99UL);
                    double diff = Math.Abs(pn.Season - ps.Season);
                    if (diff > 2.5) diff = 5.0 - diff;
                    if (diff > maxDiff) maxDiff = diff;
                }
                check("RG-201: North vs South hemisphere shifted by 0.5 year", maxDiff < 1e-4, $"maxDiff={maxDiff:E2}");
            }

            // 5. Alpine lag: at +2000 m vs 0 m (same latitude), spring leaf-out is later and autumn senescence is earlier
            {
                Vec3 dir = new Vec3(Math.Sqrt(1.0 - 0.57 * 0.57), 0.57, 0.0);
                var sLow = new SurfaceSample { HeightM = 0.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.8f, Biome = Biome.Temperate };
                var sHigh = new SurfaceSample { HeightM = 2000.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.8f, Biome = Biome.Boreal };

                double springLow = FindPhaseForSeason(dir, in sLow, tilt, 1.0, 0.0, 0.55);
                double springHigh = FindPhaseForSeason(dir, in sHigh, tilt, 1.0, 0.0, 0.55);
                double autumnLow = FindPhaseForSeason(dir, in sLow, tilt, 4.0, 0.55, 1.0);
                double autumnHigh = FindPhaseForSeason(dir, in sHigh, tilt, 4.0, 0.55, 1.0);

                bool lagOk = springHigh > springLow + 0.05 && autumnHigh < autumnLow - 0.03;
                check("RG-201: Alpine elevation lag (+2000m leafs out later and turns earlier)", lagOk,
                    $"spring 0m={springLow:F3} vs 2000m={springHigh:F3}; autumn 0m={autumnLow:F3} vs 2000m={autumnHigh:F3}");
            }

            // 6. Tropical swing smaller than temperate
            {
                Vec3 eq = new Vec3(Math.Sqrt(1.0 - 0.1 * 0.1), 0.1, 0.0);
                Vec3 temp = new Vec3(Math.Sqrt(1.0 - 0.57 * 0.57), 0.57, 0.0);
                var sTrop = new SurfaceSample { HeightM = 50.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.9f, Biome = Biome.Tropical };
                var sTemp = new SurfaceSample { HeightM = 50.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.9f, Biome = Biome.Temperate };

                float minTrop = 5f, maxTrop = 0f, minTemp = 5f, maxTemp = 0f;
                for (int i = 0; i < 48; i++)
                {
                    double p = i / 48.0;
                    float st = PlanetPhenology.Sample(eq, in sTrop, p, tilt, 1UL).Season;
                    float sm = PlanetPhenology.Sample(temp, in sTemp, p, tilt, 1UL).Season;
                    if (st < minTrop) minTrop = st; if (st > maxTrop) maxTrop = st;
                    if (sm < minTemp) minTemp = sm; if (sm > maxTemp) maxTemp = sm;
                }
                float tropSwing = maxTrop - minTrop;
                float tempSwing = maxTemp - minTemp;
                check("RG-201: Tropical annual swing smaller than temperate", tropSwing < 1.0f && tempSwing > 4.0f && minTrop >= 2.0f && maxTrop <= 4.0f,
                    $"trop=[{minTrop:F2},{maxTrop:F2}] (swing {tropSwing:F2}), temp=[{minTemp:F2},{maxTemp:F2}] (swing {tempSwing:F2})");
            }

            // 7. tilt = 0 -> no seasonal change over the year
            {
                Vec3 dir = new Vec3(Math.Sqrt(1.0 - 0.57 * 0.57), 0.57, 0.0);
                var s = new SurfaceSample { HeightM = 100.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.7f, Biome = Biome.Temperate };
                float first = PlanetPhenology.Sample(dir, in s, 0.0, 0.0, 5UL).Season;
                double maxDelta = 0.0;
                for (int i = 1; i < 24; i++)
                {
                    float cur = PlanetPhenology.Sample(dir, in s, i / 24.0, 0.0, 5UL).Season;
                    maxDelta = Math.Max(maxDelta, Math.Abs(cur - first));
                }
                check("RG-201: axialTiltDeg = 0 produces constant Season", maxDelta < 1e-6, $"maxDelta={maxDelta:E2}");
            }

            // 8. Edge saplings vs interior growth distribution
            {
                Vec3 dir = new Vec3(1, 0, 0);
                var sEdge = new SurfaceSample { HeightM = 50.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.0f, Biome = Biome.Temperate };
                var sInterior = new SurfaceSample { HeightM = 50.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 1.0f, Biome = Biome.Temperate };
                double sumEdge = 0.0, sumInt = 0.0;
                float minEdge = 1f, maxEdge = 0f, minInt = 1f, maxInt = 0f;
                const int n = 256;
                for (int i = 0; i < n; i++)
                {
                    ulong seed = (ulong)(i + 1) * 0x9E3779B97F4A7C15UL;
                    float ge = PlanetPhenology.Sample(dir, in sEdge, 0.5, tilt, seed).Growth;
                    float gi = PlanetPhenology.Sample(dir, in sInterior, 0.5, tilt, seed).Growth;
                    sumEdge += ge; sumInt += gi;
                    if (ge < minEdge) minEdge = ge; if (ge > maxEdge) maxEdge = ge;
                    if (gi < minInt) minInt = gi; if (gi > maxInt) maxInt = gi;
                }
                double meanEdge = sumEdge / n, meanInt = sumInt / n;
                bool distOk = minEdge >= 0.20f - 1e-5f && maxEdge <= 0.55f + 1e-5f
                    && minInt >= 0.75f - 1e-5f && maxInt <= 1.0f + 1e-5f
                    && meanInt > meanEdge + 0.35;
                check("RG-201: Edge saplings [0.20..0.55] vs mature interior [0.75..1.0] growth", distOk,
                    $"edge=[{minEdge:F2}..{maxEdge:F2}] mean={meanEdge:F2}, int=[{minInt:F2}..{maxInt:F2}] mean={meanInt:F2}");
            }

            // 9. WinterSnowFactor == 0 at warm equatorial sea-level, > 0 in cold temperate/boreal winter
            {
                Vec3 eq = new Vec3(0, 0, 1);
                var sEq = new SurfaceSample { HeightM = 0.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.9f, Biome = Biome.Tropical };
                float maxEqSnow = 0f;
                for (int i = 0; i < 12; i++)
                    maxEqSnow = Math.Max(maxEqSnow, PlanetPhenology.Sample(eq, in sEq, i / 12.0, tilt, 3UL).WinterSnowFactor);

                Vec3 bore = new Vec3(Math.Sqrt(1.0 - 0.7 * 0.7), 0.7, 0.0);
                var sBore = new SurfaceSample { HeightM = 500.0, Kind = SurfaceKind.Land, WaterLevelM = PlanetSurface.NoWater, Forest = 0.8f, Biome = Biome.Boreal };
                float winterSnow = PlanetPhenology.Sample(bore, in sBore, 0.05, tilt, 3UL).WinterSnowFactor;
                float summerSnow = PlanetPhenology.Sample(bore, in sBore, 0.55, tilt, 3UL).WinterSnowFactor;

                check("RG-201: WinterSnowFactor is 0 at equatorial sea level and >0 in cold winter",
                    maxEqSnow == 0.0f && winterSnow > 0.8f && summerSnow == 0.0f,
                    $"eqMax={maxEqSnow:F2}, boreWinter={winterSnow:F2}, boreSummer={summerSnow:F2}");
            }
        }

        static double FindPhaseForSeason(Vec3 dir, in SurfaceSample s, double tilt, double targetSeason, double pStart, double pEnd)
        {
            const int steps = 200;
            for (int i = 0; i < steps; i++)
            {
                double p0 = pStart + (pEnd - pStart) * i / steps;
                double p1 = pStart + (pEnd - pStart) * (i + 1) / steps;
                double s0 = PlanetPhenology.Sample(dir, in s, p0, tilt, 1UL).Season;
                double s1 = PlanetPhenology.Sample(dir, in s, p1, tilt, 1UL).Season;
                if ((s0 <= targetSeason && s1 >= targetSeason) || (s0 >= targetSeason && s1 <= targetSeason))
                    return 0.5 * (p0 + p1);
            }
            return double.NaN;
        }
    }
}
