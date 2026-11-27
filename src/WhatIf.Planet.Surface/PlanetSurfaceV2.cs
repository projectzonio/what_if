using System;
using WhatIf.Planet;

namespace WhatIf.Planet.Surface
{
    /// <summary>
    /// Planet 2.0 (V2) deterministic surface generator on the 3D int64 lattice:
    /// - Large alpine mountain ranges (~4200-4800 m) with multi-ridge spines and snowlines.
    /// - Continuous meandering river valleys with river water channels at the bed.
    /// - Deep stratified Grand Canyon gorges (~900-1500 m relief) with terraced rims across upland plateaus.
    /// - Expanded subtropical and continental interior deserts with sand-dune ripples and mesa plateaus.
    /// Zero cube-edge seams, allocation-free Eval, and V1 remains 100% bit-identical.
    /// </summary>
    internal sealed class TerrainV2
    {
        const ulong SaltA = 0xA1B2C3D4E5F60718UL;
        const ulong SaltV2 = 0xD4E5F60718A1B2C3UL;

        readonly FbmLayer3 warp, canyonWarp;
        readonly FbmLayer cont, coast, coast2, ridge, ridge2, orogeny, canyonMask, canyonField, riverField, moist, patch;
        readonly PlanetNoise.HeightSampler detail;
        readonly double thr;

        static ulong Salt(ulong seed, ulong k) => unchecked(seed ^ (SaltA * k));
        static ulong Salt2(ulong seed, ulong k) => unchecked(seed ^ (SaltV2 * k));

        public TerrainV2(ulong seed, double seaThreshold)
        {
            thr = seaThreshold;
            warp = new FbmLayer3(Salt(seed, 1), Salt(seed, 2), Salt(seed, 3), 20, 1);
            cont = new FbmLayer(Salt(seed, 4), 21, 4);
            coast = new FbmLayer(Salt(seed, 5), 14, 3);
            coast2 = new FbmLayer(Salt(seed, 9), 12, 3);
            ridge = new FbmLayer(Salt(seed, 6), 17, 3);
            moist = new FbmLayer(Salt(seed, 7), 19, 3);
            patch = new FbmLayer(Salt(seed, 8), 14, 2);
            detail = new PlanetNoise.HeightSampler(seed);

            // V2-specific layers
            ridge2 = new FbmLayer(Salt2(seed, 1), 15, 2);
            orogeny = new FbmLayer(Salt2(seed, 2), 18, 2);
            canyonMask = new FbmLayer(Salt2(seed, 3), 18, 1);
            canyonWarp = new FbmLayer3(Salt2(seed, 4), Salt2(seed, 5), Salt2(seed, 6), 14, 1);
            canyonField = new FbmLayer(Salt2(seed, 7), 16, 2);
            riverField = new FbmLayer(Salt2(seed, 8), 17, 2);
        }

        public double RawX(Vec3 p)
        {
            warp.Sample(p.X, p.Y, p.Z, out double a, out double b, out double c);
            double qx = p.X + SurfaceParams.WarpM * a;
            double qy = p.Y + SurfaceParams.WarpM * b;
            double qz = p.Z + SurfaceParams.WarpM * c;
            return cont.Sample(qx, qy, qz) + SurfaceParams.CoastRoughness * coast.Sample(p.X, p.Y, p.Z);
        }

        static double Sm(double e0, double e1, double v) => PlanetSurface.Sm(e0, e1, v);

        double Moisture(Vec3 p, double sinLat, double x)
        {
            double m = 0.53 + 0.95 * moist.Sample(p.X, p.Y, p.Z);
            double dz = (Math.Abs(sinLat) - 0.34) * (1.0 / 0.22);
            m -= 0.24 * Math.Exp(-dz * dz);
            m -= 0.14 * Sm(0.08, 0.35, x);
            if (m < 0) return 0;
            if (m > 1) return 1;
            return m;
        }

        /// <summary>
        /// Computes lake-free terrain height, continent coordinate x, and optional river water level (NoWater if dry).
        /// </summary>
        public double Height0(Vec3 p, double sinLat, out double x, out double riverWaterM)
        {
            riverWaterM = PlanetSurface.NoWater;
            x = RawX(p) - thr;
            double ax = x < 0 ? -x : x;
            if (ax < SurfaceParams.CoastBandOuter)
                x += SurfaceParams.CoastDetail * coast2.Sample(p.X, p.Y, p.Z) * (1.0 - Sm(SurfaceParams.CoastBandInner, SurfaceParams.CoastBandOuter, ax));

            if (x <= 0)
            {
                double u = -x;
                if (u < SurfaceParams.ShelfWidth) return -SurfaceParams.ShelfDepthM * Sm(0, 1, u / SurfaceParams.ShelfWidth);
                return -SurfaceParams.ShelfDepthM - (SurfaceParams.AbyssDepthM - SurfaceParams.ShelfDepthM) * Sm(0, 1, (u - SurfaceParams.ShelfWidth) / SurfaceParams.SlopeWidth);
            }

            // Base lowland
            double b = 340.0 * (1.0 - Math.Exp(-x / 0.11));
            double h = b;

            // Large alpine mountain ranges (~4200-4800 m)
            double mw = Sm(0.16, 0.55, x);
            if (mw > 0)
            {
                double r1 = 1.0 - Math.Min(1.0, Math.Abs(ridge.Sample(p.X, p.Y, p.Z)) * 2.6);
                r1 = r1 * r1 * (1.4 - 0.4 * r1);
                double r2 = 1.0 - Math.Min(1.0, Math.Abs(ridge2.Sample(p.X, p.Y, p.Z)) * 2.8);
                double belt = 0.55 + 0.45 * Sm(-0.2, 0.5, orogeny.Sample(p.X, p.Y, p.Z));
                h += 4500.0 * mw * belt * (0.72 * r1 + 0.28 * r1 * r2);
            }

            // Grand Canyon gorges & meandering riverbeds (land inland from immediate beach)
            if (x > 0.004)
            {
                canyonWarp.Sample(p.X, p.Y, p.Z, out double wa, out double wb, out double wc);
                double wx = p.X + 12000.0 * wa, wy = p.Y + 12000.0 * wb, wz = p.Z + 12000.0 * wc;

                // Grand Canyon plateau + stratified gorge incision (~900-1500 m relief)
                double cm = 0.0;
                if (x > 0.10 && mw < 0.65)
                {
                    cm = Sm(0.12, 0.42, canyonMask.Sample(p.X, p.Y, p.Z)) * Sm(0.10, 0.20, x) * (1.0 - Sm(0.38, 0.65, mw));
                    if (cm > 0)
                    {
                        double plateauH = 1350.0 * cm;
                        h += plateauH;

                        double cd = Math.Abs(canyonField.Sample(wx, wy, wz));
                        const double canyonHalfW = 0.085;
                        if (cd < canyonHalfW)
                        {
                            double cu = cd / canyonHalfW;
                            double carve;
                            if (cu < 0.14)
                            {
                                carve = 1.0;
                            }
                            else
                            {
                                double ct = (cu - 0.14) / 0.86;
                                double wall = Sm(0.0, 1.0, Math.Pow(ct, 0.72));
                                double strata = 0.045 * Math.Sin(wall * Math.PI * 6.0) * (1.0 - Math.Abs(2.0 * wall - 1.0));
                                carve = Math.Max(0.0, Math.Min(1.0, 1.0 - wall - strata));
                            }
                            h -= 1250.0 * cm * carve;

                            // Inner-gorge Colorado-style river channel
                            if (cu < 0.042 && cm > 0.40)
                            {
                                double wl = h + 4.0;
                                double edgeFade = Sm(0.042, 0.020, cu);
                                h = wl - 4.5 * edgeFade;
                                riverWaterM = wl;
                            }
                        }
                    }
                }

                // Meandering riverbeds flowing toward coast/lakes
                if (mw < 0.45 && cm < 0.30)
                {
                    double rd = Math.Abs(riverField.Sample(wx, wy, wz));
                    const double riverHalfW = 0.042;
                    if (rd < riverHalfW)
                    {
                        double ru = rd / riverHalfW;
                        double vcarve = 1.0 - Sm(0.0, 1.0, ru);
                        double thalweg = Math.Min(h, Math.Max(2.0, h * 0.42 + 6.0));
                        double coastBlend = Sm(0.004, 0.025, x);
                        h += (thalweg - h) * vcarve * coastBlend;

                        if (rd < 0.008 && x > 0.006 && h > 1.5 && cm < 0.25)
                        {
                            double wl = h + 2.5;
                            double edgeFade = Sm(0.008, 0.003, rd);
                            h = wl - 3.5 * edgeFade;
                            riverWaterM = wl;
                        }
                    }
                }
            }

            // Desert sand-dune macro ripples & mesa plateaus
            if (x > 0.02 && mw < 0.35)
            {
                double m = Moisture(p, sinLat, x);
                double arid = Sm(0.30, 0.18, m) * Sm(2.0, 25.0, h) * (1.0 - Sm(0.15, 0.35, mw));
                if (arid > 0)
                {
                    double pVal = patch.Sample(p.X, p.Y, p.Z);
                    double dune = Math.Sin((p.X * 0.7 + p.Z * 0.7 + 800.0 * pVal) * (2.0 * Math.PI / 450.0));
                    h += 18.0 * arid * (0.5 + 0.5 * dune);
                    if (pVal > 0.25)
                        h += 180.0 * arid * Sm(0.25, 0.38, pVal);
                }
            }

            // 150 m detail
            double df = Sm(0, SurfaceParams.DetailRampM, b);
            if (df > 0) h += df * detail.Sample(p);

            return h;
        }

        public void Climate(Vec3 p, double sinLat, double h, double x, double lakeU, out float forest, out byte biome)
        {
            double t = 30.0 - 55.0 * sinLat * sinLat - 6.5 * (h > 0 ? h : 0) * 0.001;
            double m = Moisture(p, sinLat, x);
            double f = Sm(-2, 5, t) * Sm(0.30, 0.52, m);
            if (f > 0)
            {
                f *= 0.4 + 0.6 * Sm(-0.3, 0.2, patch.Sample(p.X, p.Y, p.Z));
                f *= Sm(2, 40, h) * (1.0 - Sm(SurfaceParams.TreeLineM - SurfaceParams.TreeFadeM, SurfaceParams.TreeLineM, h)) * (1.0 - Sm(0.35, 0.6, x));
                if (lakeU < double.PositiveInfinity) f *= Sm(0, 200, lakeU);
            }
            forest = (float)f;
            biome = t < -10 ? Biome.Ice : t < 0 ? Biome.Tundra : t < 8 ? Biome.Boreal : m < 0.27 ? Biome.Desert : m < 0.45 ? Biome.Grassland : t > 22 ? Biome.Tropical : Biome.Temperate;
        }
    }
}
