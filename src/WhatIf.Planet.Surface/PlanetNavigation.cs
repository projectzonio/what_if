using System;
using System.Collections.Generic;
using WhatIf.Planet;

namespace WhatIf.Planet.Surface
{
    public struct PeakInfo
    {
        public Vec3 Dir;
        public double HeightM;
        public int Rank;
        public string Name;
    }

    public struct StripInfo
    {
        public bool Found;
        public Vec3 CenterDir;
        public Vec3 StartDir;
        public Vec3 EndDir;
        public Vec3 ForwardDir;
        public double HeadingDeg;
        public double ElevationM;
        public double Slope;
        public double MaxDeviationM;
        public double LengthM;
        public double DistanceFromCenterM;
    }

    public struct TerrainAheadSample
    {
        public double DistanceM;
        public double GroundM;
        public double ClearanceM;
    }

    public struct TerrainAheadResult
    {
        public double MinClearanceM;
        public double MinTimeToImpactS;
        public bool CfitAlert;
        public TerrainAheadSample[] Samples;
    }

    /// <summary>
    /// Unity-free spherical navigation, true-north tangent basis, peak catalogue,
    /// deterministic flat valley-strip probe, and CFIT terrain look-ahead (RG-197).
    /// </summary>
    public static class PlanetNavigation
    {
        public static readonly double[] LookAheadDistancesM = { 500.0, 1500.0, 3000.0, 5000.0 };

        /// <summary>
        /// Continuous true-north tangent basis at unit direction dir by projecting planet pole +Y
        /// (falls back to +Z at exact poles). Zero 90-degree cube-edge discontinuities.
        /// </summary>
        public static void TangentNorthEast(Vec3 dir, out Vec3 east, out Vec3 north)
        {
            Vec3 d = dir.Normalized();
            Vec3 pole = new Vec3(0.0, 1.0, 0.0);
            Vec3 nRaw = pole - d * Vec3.Dot(pole, d);
            if (nRaw.Length < 1e-8)
            {
                Vec3 fb = new Vec3(0.0, 0.0, 1.0);
                nRaw = fb - d * Vec3.Dot(fb, d);
            }
            north = nRaw.Normalized();
            east = Vec3.Cross(north, d).Normalized();
        }

        /// <summary>True-north azimuth (deg clockwise from north in [0, 360)) of forwardDir at dir.</summary>
        public static double TrueNorthHeadingDeg(Vec3 dir, Vec3 forwardDir)
        {
            TangentNorthEast(dir, out Vec3 east, out Vec3 north);
            Vec3 d = dir.Normalized();
            Vec3 f = forwardDir - d * Vec3.Dot(forwardDir, d);
            if (f.Length < 1e-9) return 0.0;
            f = f.Normalized();
            double h = Math.Atan2(Vec3.Dot(f, east), Vec3.Dot(f, north)) * (180.0 / Math.PI);
            return (h % 360.0 + 360.0) % 360.0;
        }

        public static double GreatCircleDistanceM(Vec3 a, Vec3 b)
        {
            return CubeSphere.Radius * Vec3.Angle(a.Normalized(), b.Normalized());
        }

        public static double GreatCircleBearingDeg(Vec3 fromDir, Vec3 toDir)
        {
            Vec3 a = fromDir.Normalized();
            Vec3 b = toDir.Normalized();
            Vec3 t = b - a * Vec3.Dot(b, a);
            if (t.Length < 1e-12) return 0.0;
            return TrueNorthHeadingDeg(a, t);
        }

        /// <summary>Signed cross-track error (m, + = right of start->end track, - = left).</summary>
        public static double CrossTrackErrorM(Vec3 curDir, Vec3 startDir, Vec3 endDir)
        {
            Vec3 a = startDir.Normalized();
            Vec3 b = endDir.Normalized();
            Vec3 c = curDir.Normalized();
            Vec3 n = Vec3.Cross(a, b);
            if (n.Length < 1e-12) return 0.0;
            n = n.Normalized();
            double sinXtk = Math.Max(-1.0, Math.Min(1.0, -Vec3.Dot(c, n)));
            return Math.Asin(sinXtk) * CubeSphere.Radius;
        }

        public static Vec3 GreatCirclePoint(Vec3 startDir, Vec3 endDir, double frac)
        {
            Vec3 a = startDir.Normalized();
            Vec3 b = endDir.Normalized();
            if (frac <= 0.0) return a;
            if (frac >= 1.0) return b;
            double theta = Vec3.Angle(a, b);
            if (theta < 1e-9) return a;
            double s = Math.Sin(theta);
            return (a * (Math.Sin((1.0 - frac) * theta) / s) + b * (Math.Sin(frac * theta) / s)).Normalized();
        }

        /// <summary>
        /// Deterministic Fibonacci scan finding up to maxPeaks mountain peaks (&gt;= minElevM)
        /// separated by at least minSepM great-circle distance.
        /// </summary>
        public static List<PeakInfo> ScanPeaks(PlanetSurface surf, int maxPeaks = 8, double minElevM = 1500.0, double minSepM = 500000.0)
        {
            const int n = 16384;
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            var cands = new List<PeakInfo>(256);

            double candidateFloorM = minElevM * 0.50;
            for (int i = 0; i < n; i++)
            {
                double y = 1.0 - 2.0 * (i + 0.5) / n;
                double r = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
                double ph = i * golden;
                var dir = new Vec3(r * Math.Cos(ph), y, r * Math.Sin(ph));
                double h = surf.Height0(dir);
                if (h >= candidateFloorM)
                {
                    cands.Add(new PeakInfo { Dir = dir, HeightM = h });
                }
            }

            cands.Sort((a, b) => b.HeightM.CompareTo(a.HeightM));

            // Refine top candidates locally to climb from massif shoulders onto true ridge crests
            int refineLimit = Math.Min(cands.Count, 128);
            double[] radii = { 24000.0, 8000.0, 2500.0, 800.0 };
            for (int c = 0; c < refineLimit; c++)
            {
                Vec3 bestD = cands[c].Dir;
                double bestH = cands[c].HeightM;
                for (int rIdx = 0; rIdx < radii.Length; rIdx++)
                {
                    double step = radii[rIdx];
                    TangentNorthEast(bestD, out Vec3 e, out Vec3 no);
                    Vec3 nextD = bestD;
                    double nextH = bestH;
                    for (int k = 0; k < 8; k++)
                    {
                        double ang = k * (Math.PI * 0.25);
                        Vec3 probe = (bestD * CubeSphere.Radius + (e * Math.Cos(ang) + no * Math.Sin(ang)) * step).Normalized();
                        double ph = surf.Height0(probe);
                        if (ph > nextH)
                        {
                            nextH = ph;
                            nextD = probe;
                        }
                    }
                    bestD = nextD;
                    bestH = nextH;
                }
                cands[c] = new PeakInfo { Dir = bestD, HeightM = bestH };
            }

            cands.Sort((a, b) => b.HeightM.CompareTo(a.HeightM));

            var picked = new List<PeakInfo>(maxPeaks);
            for (int pass = 0; pass < 2 && picked.Count < maxPeaks; pass++)
            {
                double thresh = pass == 0 ? minElevM : candidateFloorM;
                for (int i = 0; i < refineLimit && picked.Count < maxPeaks; i++)
                {
                    PeakInfo cand = cands[i];
                    if (cand.HeightM < thresh) break;
                    bool farEnough = true;
                    for (int j = 0; j < picked.Count; j++)
                    {
                        if (GreatCircleDistanceM(cand.Dir, picked[j].Dir) < minSepM)
                        {
                            farEnough = false;
                            break;
                        }
                    }
                    if (!farEnough) continue;
                    cand.Rank = picked.Count + 1;
                    cand.Name = "Peak " + cand.Rank + " (" + Math.Round(cand.HeightM) + " m)";
                    picked.Add(cand);
                }
            }
            return picked;
        }

        /// <summary>
        /// Deterministic spiral search on a 250 m grid within searchRadiusM of centerDir,
        /// testing 900 m strips (100 m step) along 8 headings for Land, slope &lt;= 0.05, deviation &lt;= 1.5 m.
        /// </summary>
        public static StripInfo FindMountainStrip(PlanetSurface surf, Vec3 centerDir, double searchRadiusM = 15000.0)
        {
            Vec3 cDir = centerDir.Normalized();
            TangentNorthEast(cDir, out Vec3 east, out Vec3 north);

            const double gridStepM = 250.0;
            const double stripLenM = 900.0;
            const double halfLenM = stripLenM * 0.5;
            const int sampleCount = 10; // -450, -350, ..., +450 (100 m spacing)
            const double sampleStepM = stripLenM / (sampleCount - 1);

            int maxCells = (int)Math.Ceiling(searchRadiusM / gridStepM);
            var offsets = new List<(int ix, int iz, double d2)>();
            double maxR2 = searchRadiusM * searchRadiusM;
            for (int iz = -maxCells; iz <= maxCells; iz++)
            {
                double z = iz * gridStepM;
                for (int ix = -maxCells; ix <= maxCells; ix++)
                {
                    double x = ix * gridStepM;
                    double d2 = x * x + z * z;
                    if (d2 <= maxR2) offsets.Add((ix, iz, d2));
                }
            }
            offsets.Sort((a, b) => a.d2.CompareTo(b.d2));

            var dirCos = new double[8];
            var dirSin = new double[8];
            for (int h = 0; h < 8; h++)
            {
                double rad = h * (Math.PI / 8.0); // 0..157.5 deg (bidirectional symmetry)
                dirCos[h] = Math.Cos(rad);
                dirSin[h] = Math.Sin(rad);
            }

            var heights = new double[sampleCount];
            StripInfo best = default;
            double bestScore = double.MaxValue;

            for (int idx = 0; idx < offsets.Count; idx++)
            {
                var off = offsets[idx];
                double gx = off.ix * gridStepM;
                double gz = off.iz * gridStepM;
                Vec3 pCenter = (cDir * CubeSphere.Radius + east * gx + north * gz).Normalized();
                double hC = surf.HeightKind(pCenter, out SurfaceKind kC);
                if (kC != SurfaceKind.Land) continue;

                // Quick 4-axis endpoint screen before testing all 10 samples per heading
                for (int h = 0; h < 8; h++)
                {
                    Vec3 axis = (east * dirSin[h] + north * dirCos[h]).Normalized();
                    Vec3 pA = (pCenter * CubeSphere.Radius - axis * halfLenM).Normalized();
                    Vec3 pB = (pCenter * CubeSphere.Radius + axis * halfLenM).Normalized();
                    double hA = surf.HeightKind(pA, out SurfaceKind kA);
                    if (kA != SurfaceKind.Land) continue;
                    double hB = surf.HeightKind(pB, out SurfaceKind kB);
                    if (kB != SurfaceKind.Land) continue;
                    if (Math.Abs(hB - hA) / stripLenM > 0.055) continue;

                    bool allLand = true;
                    double sumH = 0.0;
                    double sumSH = 0.0;
                    double sumS2 = 0.0;
                    for (int s = 0; s < sampleCount; s++)
                    {
                        double distAlong = -halfLenM + s * sampleStepM;
                        Vec3 sp = (pCenter * CubeSphere.Radius + axis * distAlong).Normalized();
                        double sh = surf.HeightKind(sp, out SurfaceKind sk);
                        if (sk != SurfaceKind.Land) { allLand = false; break; }
                        heights[s] = sh;
                        sumH += sh;
                        sumSH += distAlong * sh;
                        sumS2 += distAlong * distAlong;
                    }
                    if (!allLand) continue;

                    double meanH = sumH / sampleCount;
                    double lineSlope = sumSH / sumS2;
                    double absSlope = Math.Abs(lineSlope);
                    double maxSegSlope = 0.0;
                    double maxDev = 0.0;
                    for (int s = 0; s < sampleCount; s++)
                    {
                        double distAlong = -halfLenM + s * sampleStepM;
                        double fitH = meanH + lineSlope * distAlong;
                        double dev = Math.Abs(heights[s] - fitH);
                        if (dev > maxDev) maxDev = dev;
                        if (s > 0)
                        {
                            double segSlope = Math.Abs(heights[s] - heights[s - 1]) / sampleStepM;
                            if (segSlope > maxSegSlope) maxSegSlope = segSlope;
                        }
                    }

                    double effSlope = Math.Max(absSlope, maxSegSlope);
                    if (effSlope <= 0.05 && maxDev <= 1.5)
                    {
                        // Orient strip forward uphill or along positive axis
                        Vec3 fwd = lineSlope >= 0 ? axis : -axis;
                        Vec3 startD = lineSlope >= 0 ? pA : pB;
                        Vec3 endD = lineSlope >= 0 ? pB : pA;
                        double distFromC = Math.Sqrt(off.d2);
                        double score = effSlope * 100.0 + maxDev + distFromC * 0.0001;
                        if (!best.Found || score < bestScore)
                        {
                            bestScore = score;
                            best = new StripInfo
                            {
                                Found = true,
                                CenterDir = pCenter,
                                StartDir = startD,
                                EndDir = endD,
                                ForwardDir = fwd,
                                HeadingDeg = TrueNorthHeadingDeg(pCenter, fwd),
                                ElevationM = meanH,
                                Slope = effSlope,
                                MaxDeviationM = maxDev,
                                LengthM = stripLenM,
                                DistanceFromCenterM = distFromC
                            };
                        }
                        if (effSlope <= 0.025 && maxDev <= 0.8 && distFromC <= 8000.0)
                        {
                            return best;
                        }
                    }
                }
            }
            return best;
        }

        /// <summary>Zero-allocation CFIT terrain look-ahead at 0.5, 1.5, 3.0, 5.0 km ahead.</summary>
        public static void SampleTerrainAhead(
            PlanetSurface surf,
            Vec3 dir,
            Vec3 fwdDir,
            double altMslM,
            double speedMs,
            TerrainAheadSample[] buf,
            out double minClearanceM,
            out double minTimeToImpactS,
            out bool cfitAlert)
        {
            Vec3 d = dir.Normalized();
            Vec3 f = fwdDir - d * Vec3.Dot(fwdDir, d);
            if (f.Length < 1e-9)
            {
                TangentNorthEast(d, out _, out f);
            }
            else
            {
                f = f.Normalized();
            }

            double spd = Math.Max(speedMs, 1.0);
            minClearanceM = double.MaxValue;
            minTimeToImpactS = double.MaxValue;
            int n = Math.Min(buf.Length, LookAheadDistancesM.Length);

            for (int i = 0; i < n; i++)
            {
                double dist = LookAheadDistancesM[i];
                Vec3 probe = (d * CubeSphere.Radius + f * dist).Normalized();
                double gh = Math.Max(0.0, surf.Height(probe));
                double clr = altMslM - gh;
                buf[i] = new TerrainAheadSample
                {
                    DistanceM = dist,
                    GroundM = gh,
                    ClearanceM = clr
                };
                if (clr < minClearanceM) minClearanceM = clr;
                if (clr < 100.0)
                {
                    double tti = dist / spd;
                    if (tti < minTimeToImpactS) minTimeToImpactS = tti;
                }
            }
            cfitAlert = minClearanceM < 100.0;
        }

        public static TerrainAheadResult SampleTerrainAhead(PlanetSurface surf, Vec3 dir, Vec3 fwdDir, double altMslM, double speedMs)
        {
            var buf = new TerrainAheadSample[LookAheadDistancesM.Length];
            SampleTerrainAhead(surf, dir, fwdDir, altMslM, speedMs, buf, out double minClr, out double minTti, out bool alert);
            return new TerrainAheadResult
            {
                MinClearanceM = minClr,
                MinTimeToImpactS = minTti,
                CfitAlert = alert,
                Samples = buf
            };
        }
    }
}
