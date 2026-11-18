using System;
using WhatIf.Planet;

namespace WhatIf.Planet.Surface
{
    /// <summary>
    /// Instantaneous phenology state of a vegetation instance at a planetary point.
    /// </summary>
    public struct PhenologySample
    {
        /// <summary>Continuous cyclic season in [0, 5): 0..1 bare winter, 1..2 buds, 2..3 blossoms, 3..4 fruits, 4..5 autumn senescence.</summary>
        public float Season;
        /// <summary>Continuous stand-age / growth factor in [0.15, 1.0].</summary>
        public float Growth;
        /// <summary>Snow cover factor on the plant in [0, 1].</summary>
        public float WinterSnowFactor;
    }

    /// <summary>
    /// Pure, deterministic, allocation-free planetary phenology model (RG-201).
    /// Portable netstandard2.1 C# 8 with zero Unity dependencies.
    /// </summary>
    public static class PlanetPhenology
    {
        // Climate constants mirrored from PlanetSurface.Climate (PlanetSurface.cs).
        public const double EquatorTempC = 30.0;
        public const double LatTempDropC = 55.0;
        public const double LapseRateCPerKm = 6.5;
        public const double IceThresholdC = -10.0;
        public const double TundraThresholdC = 0.0;
        public const double BorealThresholdC = 8.0;
        public const double TropicalThresholdC = 22.0;

        // Annual thermal cycle constants.
        public const double EarthAxialTiltDeg = 23.44;
        public const double MaxAnnualAmplitudeC = 24.0;
        public const double LatitudeAmplitudeExponent = 0.75;
        public const double NorthWarmestYearPhase = 0.55;
        public const double LeafOutTempC = 5.0;
        public const double SnowStartTempC = 2.0;
        public const double SnowFullTempC = -6.0;

        static readonly double InvSinEarthTilt = 1.0 / Math.Sin(EarthAxialTiltDeg * (Math.PI / 180.0));

        /// <summary>
        /// Evaluates seasonal phenology, stand growth, and snow cover for a vegetation instance.
        /// </summary>
        public static PhenologySample Sample(Vec3 dir, in SurfaceSample s, double yearPhase, double axialTiltDeg, ulong seed)
        {
            double sinLat = Clamp(dir.Y, -1.0, 1.0);
            double h = s.HeightM > 0.0 ? s.HeightM : 0.0;
            double tMean = EquatorTempC - LatTempDropC * sinLat * sinLat - LapseRateCPerKm * h * 0.001;

            double phase = Wrap01(yearPhase);
            double phi = sinLat >= 0.0 ? NorthWarmestYearPhase : Wrap01(NorthWarmestYearPhase + 0.5);

            double tiltRad = Clamp(Math.Abs(axialTiltDeg), 0.0, 90.0) * (Math.PI / 180.0);
            double tiltRatio = Math.Sin(tiltRad) * InvSinEarthTilt;
            double latFactor = Math.Pow(Math.Abs(sinLat), LatitudeAmplitudeExponent);
            double amplitude = MaxAnnualAmplitudeC * tiltRatio * latFactor * BiomeAmplitudeFactor(s.Biome);

            double u = Wrap01(phase - phi);
            double cosU = Math.Cos(2.0 * Math.PI * u);
            double tempC = tMean + amplitude * cosU;

            double season = ComputeSeason(tMean, amplitude, u, cosU);
            double growth = ComputeGrowth(s.Forest, seed);
            double snow = Smooth01((SnowStartTempC - tempC) / (SnowStartTempC - SnowFullTempC));

            PhenologySample result;
            result.Season = WrapSeason(season);
            result.Growth = (float)Clamp(growth, 0.15, 1.0);
            result.WinterSnowFactor = (float)Clamp(snow, 0.0, 1.0);
            return result;
        }

        static double BiomeAmplitudeFactor(byte biome)
        {
            switch (biome)
            {
                case Biome.Tropical: return 0.25;
                case Biome.Desert:
                case Biome.Grassland:
                case Biome.Shore:
                case Biome.Water: return 0.85;
                default: return 1.0;
            }
        }

        static double ComputeSeason(double tMean, double amplitude, double u, double cosU)
        {
            if (amplitude <= 1e-6)
                return tMean >= LeafOutTempC ? 3.0 : 0.5;

            double c = (LeafOutTempC - tMean) / amplitude;
            if (c <= -1.0)
            {
                // Always above leaf-out threshold (e.g. tropics): narrow evergreen band inside [2, 4].
                return 3.0 + 0.35 * cosU;
            }
            if (c >= 1.0)
            {
                // Always below leaf-out threshold (e.g. ice caps): stay bare inside [0, 1).
                return 0.5 + 0.35 * cosU;
            }

            // Seasonal crossing: u=0 is warmest, u=0.5 is coldest.
            double uFall = Math.Acos(c) / (2.0 * Math.PI);
            double warmWidth = 2.0 * uFall;
            double uRise = 1.0 - uFall;

            if (u >= uRise || u < uFall)
            {
                double sWarm = u >= uRise ? (u - uRise) / warmWidth : (u + uFall) / warmWidth;
                return 1.0 + 4.0 * Clamp(sWarm, 0.0, 1.0);
            }

            double coldWidth = 1.0 - warmWidth;
            double sCold = (u - uFall) / coldWidth;
            return Clamp(sCold, 0.0, 1.0);
        }

        static double ComputeGrowth(float forest, ulong seed)
        {
            ulong st = seed;
            double u = SplitMix64.NextDouble(ref st);
            double w = Smooth01(forest);
            double gEdge = 0.20 + 0.35 * u;
            double gInterior = 0.75 + 0.25 * u;
            return gEdge + w * (gInterior - gEdge);
        }

        static float WrapSeason(double s)
        {
            double w = s - 5.0 * Math.Floor(s * 0.2);
            float f = (float)w;
            if (f < 0.0f || f >= 5.0f) return 0.0f;
            return f;
        }

        static double Wrap01(double v) => v - Math.Floor(v);

        static double Smooth01(double t)
        {
            if (t <= 0.0) return 0.0;
            if (t >= 1.0) return 1.0;
            return t * t * (3.0 - 2.0 * t);
        }

        static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
