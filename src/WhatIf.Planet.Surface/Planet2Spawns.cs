using System;
using System.Collections.Generic;
using WhatIf.Planet;

namespace WhatIf.Planet.Surface
{
    public struct PlanetSpawnPoint
    {
        public string Id;
        public Vec3 Dir;
        public double GroundM;
        public double AltitudeMslM;
        public double MetricM;
        public string Note;
    }

    /// <summary>
    /// Deterministic Planet 2.0 (V2) landmark & spawn finder (p20_city, p20_mountains, p20_canyon, p20_river, p20_desert, p20_orbit).
    /// </summary>
    public static class Planet2Spawns
    {
        public const ulong DefaultSeedV2 = 202620UL;

        static Vec3 FibDir(int i, int n)
        {
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            double y = 1.0 - 2.0 * (i + 0.5) / n;
            double r = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
            double ph = i * golden;
            return new Vec3(r * Math.Cos(ph), y, r * Math.Sin(ph));
        }

        static double LocalRelief(PlanetSurface surf, Vec3 dir, double radiusM, out double minH, out double maxH)
        {
            PlanetNavigation.TangentNorthEast(dir, out Vec3 e, out Vec3 n);
            double h0 = surf.Height(dir);
            minH = h0;
            maxH = h0;
            for (int k = 0; k < 8; k++)
            {
                double ang = k * (Math.PI * 0.25);
                Vec3 p = (dir * CubeSphere.Radius + (e * Math.Cos(ang) + n * Math.Sin(ang)) * radiusM).Normalized();
                double h = surf.Height(p);
                if (h < minH) minH = h;
                if (h > maxH) maxH = h;
            }
            return maxH - minH;
        }

        public static PlanetSpawnPoint[] FindSpawns(PlanetSurface surf)
        {
            const int scanN = 16384;

            // 1. p20_mountains: major alpine range >= 3800 m
            var peaks = PlanetNavigation.ScanPeaks(surf, 4, 3800.0, 500000.0);
            PlanetSpawnPoint mtn = new PlanetSpawnPoint
            {
                Id = "p20_mountains",
                Dir = peaks.Count > 0 ? peaks[0].Dir : new Vec3(0, 1, 0),
                GroundM = peaks.Count > 0 ? peaks[0].HeightM : 0.0,
                AltitudeMslM = (peaks.Count > 0 ? peaks[0].HeightM : 0.0) + 500.0,
                MetricM = peaks.Count > 0 ? peaks[0].HeightM : 0.0,
                Note = peaks.Count > 0 ? peaks[0].Name : "none"
            };

            // 2. p20_city: coastal lowland (5..60 m, low relief)
            PlanetSpawnPoint city = new PlanetSpawnPoint { Id = "p20_city", Dir = new Vec3(1, 0, 0), Note = "none" };
            double bestCityScore = double.MaxValue;

            // 3. p20_canyon: deep Grand Canyon rim/gorge (>= 800 m relief over 4 km)
            PlanetSpawnPoint canyon = new PlanetSpawnPoint { Id = "p20_canyon", Dir = new Vec3(0, 0, 1), Note = "none" };
            double bestCanyonRelief = 0.0;

            // 4. p20_river: riverbed valley with water channel
            PlanetSpawnPoint river = new PlanetSpawnPoint { Id = "p20_river", Dir = new Vec3(-1, 0, 0), Note = "none" };
            bool foundRiver = false;

            // 5. p20_desert: wide desert erg/basin
            PlanetSpawnPoint desert = new PlanetSpawnPoint { Id = "p20_desert", Dir = new Vec3(0, 0, -1), Note = "none" };
            double bestDesertScore = -1.0;

            for (int i = 0; i < scanN; i++)
            {
                Vec3 d = FibDir(i, scanN);
                SurfaceSample s = surf.Sample(d);

                if (s.Kind == SurfaceKind.Land && s.HeightM >= 5.0 && s.HeightM <= 65.0 && s.Biome != Biome.Ice)
                {
                    double cx = surf.ContinentX(d);
                    if (cx > 0.001 && cx < 0.03)
                    {
                        double rel = LocalRelief(surf, d, 1500.0, out _, out _);
                        double score = rel + Math.Abs(s.HeightM - 25.0) * 0.5;
                        if (score < bestCityScore)
                        {
                            bestCityScore = score;
                            city = new PlanetSpawnPoint
                            {
                                Id = "p20_city",
                                Dir = d,
                                GroundM = s.HeightM,
                                AltitudeMslM = s.HeightM + 150.0,
                                MetricM = rel,
                                Note = $"coastal lowland h={s.HeightM:F1}m relief={rel:F1}m"
                            };
                        }
                    }
                }

                if (s.Kind == SurfaceKind.Land && s.HeightM >= 350.0 && s.HeightM <= 1900.0)
                {
                    double rel = LocalRelief(surf, d, 4500.0, out double minH, out double maxH);
                    if (rel > bestCanyonRelief && maxH < 2400.0)
                    {
                        bestCanyonRelief = rel;
                        canyon = new PlanetSpawnPoint
                        {
                            Id = "p20_canyon",
                            Dir = d,
                            GroundM = s.HeightM,
                            AltitudeMslM = maxH + 200.0,
                            MetricM = rel,
                            Note = $"gorge relief={rel:F0}m (floor={minH:F0}m, rim={maxH:F0}m)"
                        };
                    }
                }

                if (!foundRiver && s.Kind == SurfaceKind.Lake && s.WaterLevelM > 2.0 && s.WaterLevelM < 600.0)
                {
                    // Verify it is a river channel (not a small circular lake) or has a nearby bank
                    PlanetNavigation.TangentNorthEast(d, out Vec3 e, out _);
                    Vec3 bankDir = (d * CubeSphere.Radius + e * 600.0).Normalized();
                    SurfaceSample bs = surf.Sample(bankDir);
                    if (bs.Kind == SurfaceKind.Land && bs.HeightM > s.WaterLevelM)
                    {
                        foundRiver = true;
                        river = new PlanetSpawnPoint
                        {
                            Id = "p20_river",
                            Dir = bankDir,
                            GroundM = bs.HeightM,
                            AltitudeMslM = bs.HeightM + 150.0,
                            MetricM = bs.HeightM - s.HeightM,
                            Note = $"riverbed water={s.WaterLevelM:F1}m bank={bs.HeightM:F1}m"
                        };
                    }
                }

                if (s.Kind == SurfaceKind.Land && s.Biome == Biome.Desert && s.HeightM >= 15.0 && s.HeightM <= 900.0)
                {
                    PlanetNavigation.TangentNorthEast(d, out Vec3 e, out Vec3 n);
                    int desertNeighbours = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        Vec3 off = k == 0 ? e : k == 1 ? -e : k == 2 ? n : -n;
                        SurfaceSample ns = surf.Sample((d * CubeSphere.Radius + off * 5000.0).Normalized());
                        if (ns.Kind == SurfaceKind.Land && ns.Biome == Biome.Desert) desertNeighbours++;
                    }
                    double score = desertNeighbours * 100.0 + (1.0 - Math.Abs(d.Y)) * 10.0;
                    if (score > bestDesertScore)
                    {
                        bestDesertScore = score;
                        desert = new PlanetSpawnPoint
                        {
                            Id = "p20_desert",
                            Dir = d,
                            GroundM = s.HeightM,
                            AltitudeMslM = s.HeightM + 150.0,
                            MetricM = desertNeighbours,
                            Note = $"desert erg/basin h={s.HeightM:F1}m neighbours={desertNeighbours}/4"
                        };
                    }
                }
            }

            PlanetSpawnPoint orbit = new PlanetSpawnPoint
            {
                Id = "p20_orbit",
                Dir = city.Dir,
                GroundM = city.GroundM,
                AltitudeMslM = 20_000_000.0,
                MetricM = 20_000_000.0,
                Note = "20 000 km orbit over p20_city"
            };

            return new[] { city, mtn, canyon, river, desert, orbit };
        }
    }
}
