using System;
using System.Collections.Generic;

namespace WhatIf.Workshop
{
    public static class KartBarrierKinds
    {
        public const string Tyres = "tyres";
        public const string Guardrail = "guardrail";
    }

    public static class KartTrackV2Defaults
    {
        public const float MinCeilingClearanceMeters = 2.5f;             // návrh, nezměřeno
        public const float MinUnderBridgeClearanceMeters = 3.0f;         // návrh, nezměřeno
        public const float DeckThicknessMeters = 0.6f;                   // návrh, nezměřeno
        public const float MinCrossingHeightDiffMeters = 3.6f;           // návrh, nezměřeno (3.0 m clear + 0.6 m deck)
        public const float MaxGrade = 0.12f;                             // návrh, nezměřeno (12 %)
        public const float MinVerticalCurveRadiusMeters = 60f;           // návrh, nezměřeno
        public const float DefaultVerticalCurveRadiusMeters = 75f;       // návrh, nezměřeno
        public const float TyreBarrierHeightMeters = 0.70f;              // návrh, nezměřeno
        public const float GuardrailBarrierHeightMeters = 0.75f;         // návrh, nezměřeno
        public const float TyreBarrierWidthMeters = 0.60f;               // návrh, nezměřeno
        public const float GuardrailBarrierWidthMeters = 0.35f;          // návrh, nezměřeno
        public const float ElevatedGuardrailMinY = 1.0f;                 // návrh, nezměřeno
        public const float BridgeDetectMinY = 1.0f;                      // návrh, nezměřeno
        public const float DefaultPillarRadiusMeters = 0.45f;            // návrh, nezměřeno
        public const float DefaultPillarSpacingMeters = 18.0f;           // návrh, nezměřeno
        public const float WalkwayBridgeClearanceMeters = 2.5f;          // návrh, nezměřeno
        public const float WalkwayWidthMeters = 2.0f;                    // návrh, nezměřeno
        public const float MinWallCoreClearanceMeters = 5.5f;            // návrh, nezměřeno (jako v1)
        public const float MinSameLevelCenterlineClearanceMeters = 8.2f; // návrh, nezměřeno (šířka 6 + bariéry + 1 m)
        public const float MinTrackLengthMeters = 800f;                  // návrh, nezměřeno
        public const float MaxResampleStepMeters = 1.9f;                 // návrh, nezměřeno (3D krok <= 2 m i při 12 % sklonu)
    }

    /// <summary>
    /// Data-driven control point for track v2: XZ corner coordinates, target elevation Y, corner fillet radius R,
    /// and outgoing barrier kinds on left/right sides.
    /// </summary>
    [Serializable]
    public sealed class KartControlPointDef
    {
        public float x;
        public float z;
        public float y;
        public float r;
        public string leftBarrier = KartBarrierKinds.Tyres;
        public string rightBarrier = KartBarrierKinds.Tyres;
    }

    /// <summary>
    /// Root JSON layout DTO for <c>data/workshop/kart-track.v2.json</c>.
    /// </summary>
    [Serializable]
    public sealed class KartTrackLayoutDef
    {
        public string id = "";
        public float width = KartTrackGenerator.DefaultWidthMeters;
        public float deckThickness = KartTrackV2Defaults.DeckThicknessMeters;
        public float verticalCurveRadius = KartTrackV2Defaults.DefaultVerticalCurveRadiusMeters;
        public PitBoxDef pitBox = new PitBoxDef();
        public float pitEntryWidth = 3f;
        public KartControlPointDef[] points = Array.Empty<KartControlPointDef>();
    }

    /// <summary>
    /// Bridge support pillar on floor 5 (never placed on lower asphalt, walkway, or core).
    /// </summary>
    [Serializable]
    public sealed class KartPillarDef
    {
        public float x;
        public float z;
        public float baseY;
        public float topY;
        public float radius = KartTrackV2Defaults.DefaultPillarRadiusMeters;
    }

    /// <summary>
    /// Contiguous elevated bridge span along centerline arc length [startMeters, endMeters].
    /// </summary>
    [Serializable]
    public sealed class KartBridgeDef
    {
        public string id = "";
        public float startMeters;
        public float endMeters;
        public float deckThickness = KartTrackV2Defaults.DeckThicknessMeters;
        public float deckBottomY;
        public float minDeckBottomY;
        public float maxDeckBottomY;
        public KartPillarDef[] pillars = Array.Empty<KartPillarDef>();
    }

    /// <summary>
    /// Summary of track length per elevation level for HUD/logging.
    /// </summary>
    [Serializable]
    public sealed class KartTrackLevelDef
    {
        public string name = "";
        public float elevationMeters;
        public float lengthMeters;
    }

    /// <summary>
    /// Detected grade-separated crossing between two track segments in plan (XZ) view.
    /// </summary>
    [Serializable]
    public sealed class KartTrackCrossingDef
    {
        public float x;
        public float z;
        public float lowY;
        public float highY;
        public float heightDiffMeters;
        public float clearUnderDeckMeters;
        public float lowArcMeters;
        public float highArcMeters;
    }

    /// <summary>
    /// Diagnostic geometry report produced by <see cref="KartTrackGenerator.AnalyzeV2"/>.
    /// </summary>
    [Serializable]
    public sealed class KartTrackV2Analysis
    {
        public float lengthMeters;
        public float clearHeightMeters;
        public float maxTrackY;
        public float minCeilingClearanceMeters;
        public float maxSegmentLength2DMeters;
        public float maxSegmentLength3DMeters;
        public float maxGrade;
        public float minVerticalRadiusMeters;
        public float minWallDistMeters;
        public float minCoreDistMeters;
        public float minSameLevelNonAdjDistMeters;
        public float minCrossingHeightDiffMeters;
        public float minBridgeWalkwayClearanceMeters;
        public float minWalkwayGroundTrackDistMeters;
        public float minWalkwayPitWallDistMeters;
        public float minPillarLowerTrackDistMeters;
        public float minPillarWalkwayDistMeters;
        public float minPillarCoreDistMeters;
        public float minPillarWallDistMeters;
        public bool walkwayEndpointsOk;
        public bool allElevatedUseGuardrail;
        public bool hasBothBarrierTypes;
        public int crossingCount;
        public int sameLevelIntersections;
        public KartTrackCrossingDef[] crossings = Array.Empty<KartTrackCrossingDef>();
    }

    public static partial class KartTrackGenerator
    {
        private struct PolyVertex
        {
            public double x;
            public double z;
            public int controlPointIndex;
            public int legIndex;
        }

        public static KartTrackDef GenerateV2(BuildingDef building, FloorDef hall, KartTrackLayoutDef layout)
        {
            if (building == null) throw new ArgumentNullException(nameof(building));
            if (hall == null) throw new ArgumentNullException(nameof(hall));
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (layout.points == null || layout.points.Length < 4)
                throw new ArgumentException("KartTrackLayoutDef.points must contain at least 4 control points.", nameof(layout));

            float trackWidth = layout.width > 0f ? layout.width : DefaultWidthMeters;
            float deckThickness = layout.deckThickness > 0f ? layout.deckThickness : KartTrackV2Defaults.DeckThicknessMeters;
            float verticalRadius = Math.Max(
                layout.verticalCurveRadius > 0f ? layout.verticalCurveRadius : KartTrackV2Defaults.DefaultVerticalCurveRadiusMeters,
                KartTrackV2Defaults.MinVerticalCurveRadiusMeters);

            List<PolyVertex> filleted = FilletClosedPolygonV2(layout.points);
            List<PolyVertex> sampled = ResampleClosedPolylineV2(filleted, KartTrackV2Defaults.MaxResampleStepMeters, out int[] cpSampleIdx);

            int n = sampled.Count;
            double[] cumS = new double[n + 1];
            double[] cum3D = new double[n + 1];
            float[] cx = new float[n + 1];
            float[] cz = new float[n + 1];
            for (int i = 0; i < n; i++)
            {
                cx[i] = (float)sampled[i].x;
                cz[i] = (float)sampled[i].z;
                if (i > 0)
                {
                    double dx = sampled[i].x - sampled[i - 1].x;
                    double dz = sampled[i].z - sampled[i - 1].z;
                    cumS[i] = cumS[i - 1] + Math.Sqrt(dx * dx + dz * dz);
                }
            }
            cx[n] = cx[0];
            cz[n] = cz[0];
            {
                double dx = sampled[0].x - sampled[n - 1].x;
                double dz = sampled[0].z - sampled[n - 1].z;
                cumS[n] = cumS[n - 1] + Math.Sqrt(dx * dx + dz * dz);
            }
            double totalLen2D = cumS[n];

            double[] cyDouble = ComputeSmoothElevations(layout.points, cpSampleIdx, cumS, n, totalLen2D, verticalRadius);
            float[] cy = new float[n + 1];
            string[] leftBarriers = new string[n + 1];
            string[] rightBarriers = new string[n + 1];

            for (int i = 0; i < n; i++)
            {
                cy[i] = (float)cyDouble[i];
                KartControlPointDef legPt = layout.points[sampled[i].legIndex];
                string lb = NormalizeBarrierKind(legPt.leftBarrier);
                string rb = NormalizeBarrierKind(legPt.rightBarrier);
                if (cy[i] > KartTrackV2Defaults.ElevatedGuardrailMinY)
                {
                    lb = KartBarrierKinds.Guardrail;
                    rb = KartBarrierKinds.Guardrail;
                }
                leftBarriers[i] = lb;
                rightBarriers[i] = rb;
            }
            cy[n] = cy[0];
            leftBarriers[n] = leftBarriers[0];
            rightBarriers[n] = rightBarriers[0];

            // Enforce guardrail on both sides of any segment whose endpoint exceeds ElevatedGuardrailMinY.
            for (int i = 0; i < n; i++)
            {
                if (cy[i] > KartTrackV2Defaults.ElevatedGuardrailMinY || cy[i + 1] > KartTrackV2Defaults.ElevatedGuardrailMinY)
                {
                    leftBarriers[i] = KartBarrierKinds.Guardrail;
                    rightBarriers[i] = KartBarrierKinds.Guardrail;
                }
                double dx = cx[i + 1] - cx[i];
                double dy = cy[i + 1] - cy[i];
                double dz = cz[i + 1] - cz[i];
                cum3D[i + 1] = cum3D[i] + Math.Sqrt(dx * dx + dy * dy + dz * dz);
            }
            leftBarriers[n] = leftBarriers[0];
            rightBarriers[n] = rightBarriers[0];

            PitBoxDef pit = ClonePitBoxOrDefault(layout.pitBox, building.width);
            var track = new KartTrackDef
            {
                centerlineX = cx,
                centerlineY = cy,
                centerlineZ = cz,
                width = trackWidth,
                barrierHeight = KartTrackV2Defaults.GuardrailBarrierHeightMeters,
                pitBox = pit,
                pitEntryWidth = layout.pitEntryWidth > 0f ? layout.pitEntryWidth : 3f,
                lengthMeters = (float)cum3D[n],
                leftBarriers = leftBarriers,
                rightBarriers = rightBarriers
            };

            PopulateWalkway(track, building.core);
            track.bridges = BuildBridgesAndPillars(building, track, cum3D, deckThickness);
            track.levels = BuildLevelsSummary(cx, cy, cz, n);
            return track;
        }

        private static string NormalizeBarrierKind(string value)
        {
            if (string.Equals(value, KartBarrierKinds.Guardrail, StringComparison.OrdinalIgnoreCase))
            {
                return KartBarrierKinds.Guardrail;
            }
            return KartBarrierKinds.Tyres;
        }

        private static PitBoxDef ClonePitBoxOrDefault(PitBoxDef src, double hallWidth)
        {
            if (src != null && src.width > 0f && src.depth > 0f)
            {
                return new PitBoxDef
                {
                    x = src.x,
                    z = src.z,
                    width = src.width,
                    depth = src.depth,
                    spawnX = src.spawnX,
                    spawnZ = src.spawnZ,
                    spawnYawDeg = src.spawnYawDeg
                };
            }

            // Same placement as v1 when layout omits pitBox.
            float pitWidth = Math.Min(24f, (float)hallWidth * 0.4f);
            float pitDepth = 6f;
            float pitX = (float)hallWidth * 0.5f - pitWidth * 0.5f;
            float pitZ = 13.5f;
            return new PitBoxDef
            {
                x = pitX,
                z = pitZ,
                width = pitWidth,
                depth = pitDepth,
                spawnX = pitX + pitWidth * 0.5f,
                spawnZ = pitZ + pitDepth * 0.5f,
                spawnYawDeg = 90f
            };
        }

        private static List<PolyVertex> FilletClosedPolygonV2(KartControlPointDef[] pts)
        {
            int m = pts.Length;
            var result = new List<PolyVertex>(m * 16);

            for (int i = 0; i < m; i++)
            {
                KartControlPointDef prev = pts[(i - 1 + m) % m];
                KartControlPointDef curr = pts[i];
                KartControlPointDef next = pts[(i + 1) % m];
                int prevLeg = (i - 1 + m) % m;

                double v1x = prev.x - curr.x, v1z = prev.z - curr.z;
                double len1 = Math.Sqrt(v1x * v1x + v1z * v1z);
                double v2x = next.x - curr.x, v2z = next.z - curr.z;
                double len2 = Math.Sqrt(v2x * v2x + v2z * v2z);

                if (curr.r <= 1e-3f || len1 < 1e-4 || len2 < 1e-4)
                {
                    result.Add(new PolyVertex { x = curr.x, z = curr.z, controlPointIndex = i, legIndex = i });
                    continue;
                }

                double u1x = v1x / len1, u1z = v1z / len1;
                double u2x = v2x / len2, u2z = v2z / len2;
                double dot = Math.Clamp(u1x * u2x + u1z * u2z, -1.0, 1.0);
                double angle = Math.Acos(dot);
                if (angle < 1e-3 || Math.Abs(Math.PI - angle) < 1e-3)
                {
                    result.Add(new PolyVertex { x = curr.x, z = curr.z, controlPointIndex = i, legIndex = i });
                    continue;
                }

                double tanHalf = Math.Tan(angle * 0.5);
                double dist = Math.Min(curr.r / tanHalf, Math.Min(len1 * 0.45, len2 * 0.45));
                double actualR = dist * tanHalf;
                double p1x = curr.x + u1x * dist, p1z = curr.z + u1z * dist;
                double p2x = curr.x + u2x * dist, p2z = curr.z + u2z * dist;

                double bx = u1x + u2x, bz = u1z + u2z;
                double blen = Math.Sqrt(bx * bx + bz * bz);
                if (blen < 1e-5)
                {
                    result.Add(new PolyVertex { x = curr.x, z = curr.z, controlPointIndex = i, legIndex = i });
                    continue;
                }
                bx /= blen;
                bz /= blen;

                double centerDist = actualR / Math.Sin(angle * 0.5);
                double cx = curr.x + bx * centerDist, cz = curr.z + bz * centerDist;
                double a1 = Math.Atan2(p1z - cz, p1x - cx);
                double a2 = Math.Atan2(p2z - cz, p2x - cx);
                double da = a2 - a1;
                while (da > Math.PI) da -= 2.0 * Math.PI;
                while (da < -Math.PI) da += 2.0 * Math.PI;

                double arcLen = Math.Abs(da) * actualR;
                int halfSegs = Math.Max(3, (int)Math.Ceiling(arcLen / 3.0));
                int arcSegments = halfSegs * 2;

                for (int s = 0; s <= arcSegments; s++)
                {
                    double a = a1 + da * ((double)s / arcSegments);
                    int cpIdx = (s == halfSegs) ? i : -1;
                    int legIdx = (s < halfSegs) ? prevLeg : i;
                    result.Add(new PolyVertex
                    {
                        x = cx + actualR * Math.Cos(a),
                        z = cz + actualR * Math.Sin(a),
                        controlPointIndex = cpIdx,
                        legIndex = legIdx
                    });
                }
            }

            return result;
        }

        private static List<PolyVertex> ResampleClosedPolylineV2(
            List<PolyVertex> pts, float maxStep, out int[] cpSampleIdx)
        {
            // Deduplicate consecutive near-identical vertices while preserving controlPointIndex tags.
            var clean = new List<PolyVertex>(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                PolyVertex cur = pts[i];
                if (clean.Count > 0)
                {
                    PolyVertex prev = clean[clean.Count - 1];
                    double dx = cur.x - prev.x, dz = cur.z - prev.z;
                    if (dx * dx + dz * dz < 0.04 * 0.04)
                    {
                        if (cur.controlPointIndex >= 0 && prev.controlPointIndex < 0)
                        {
                            prev.controlPointIndex = cur.controlPointIndex;
                            prev.legIndex = cur.legIndex;
                            clean[clean.Count - 1] = prev;
                        }
                        continue;
                    }
                }
                clean.Add(cur);
            }
            if (clean.Count > 1)
            {
                PolyVertex first = clean[0];
                PolyVertex last = clean[clean.Count - 1];
                double dx = first.x - last.x, dz = first.z - last.z;
                if (dx * dx + dz * dz < 0.04 * 0.04)
                {
                    if (last.controlPointIndex >= 0 && first.controlPointIndex < 0)
                    {
                        first.controlPointIndex = last.controlPointIndex;
                        clean[0] = first;
                    }
                    clean.RemoveAt(clean.Count - 1);
                }
            }

            int maxCp = -1;
            for (int i = 0; i < clean.Count; i++)
            {
                if (clean[i].controlPointIndex > maxCp) maxCp = clean[i].controlPointIndex;
            }
            cpSampleIdx = new int[maxCp + 1];
            for (int i = 0; i < cpSampleIdx.Length; i++) cpSampleIdx[i] = -1;

            int count = clean.Count;
            var resampled = new List<PolyVertex>(count * 4);
            for (int i = 0; i < count; i++)
            {
                PolyVertex a = clean[i];
                PolyVertex b = clean[(i + 1) % count];
                if (a.controlPointIndex >= 0)
                {
                    cpSampleIdx[a.controlPointIndex] = resampled.Count;
                }
                resampled.Add(a);

                double dx = b.x - a.x;
                double dz = b.z - a.z;
                double len = Math.Sqrt(dx * dx + dz * dz);
                if (len > maxStep)
                {
                    int steps = (int)Math.Ceiling(len / maxStep);
                    for (int s = 1; s < steps; s++)
                    {
                        double t = (double)s / steps;
                        resampled.Add(new PolyVertex
                        {
                            x = a.x + dx * t,
                            z = a.z + dz * t,
                            controlPointIndex = -1,
                            legIndex = a.legIndex
                        });
                    }
                }
            }
            return resampled;
        }

        private static double[] ComputeSmoothElevations(
            KartControlPointDef[] pts, int[] cpSampleIdx, double[] cumS, int n, double totalLen, float minRv)
        {
            int m = pts.Length;
            double[] stationS = new double[m];
            for (int i = 0; i < m; i++)
            {
                int idx = i < cpSampleIdx.Length ? cpSampleIdx[i] : -1;
                if (idx < 0 || idx >= n)
                    throw new InvalidOperationException($"Control point {i} has no mapped sample index.");
                stationS[i] = cumS[idx];
            }

            double[] legLen = new double[m];
            double[] legSlope = new double[m];
            for (int i = 0; i < m; i++)
            {
                int next = (i + 1) % m;
                double ds = next == 0 ? (totalLen - stationS[i] + stationS[0]) : (stationS[next] - stationS[i]);
                if (ds <= 1e-4) throw new InvalidOperationException($"Zero-length leg at control point {i}.");
                legLen[i] = ds;
                legSlope[i] = (pts[next].y - pts[i].y) / ds;
            }

            double[] dg = new double[m];
            double[] transL = new double[m];
            for (int i = 0; i < m; i++)
            {
                int prev = (i - 1 + m) % m;
                dg[i] = legSlope[i] - legSlope[prev];
                transL[i] = Math.Abs(dg[i]) > 1e-6 ? minRv * Math.Abs(dg[i]) : 0.0;
            }

            // Ensure adjacent parabolic transitions never overlap on a leg.
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < m; i++)
                {
                    int next = (i + 1) % m;
                    double halfSum = 0.5 * (transL[i] + transL[next]);
                    if (halfSum > legLen[i] * 0.96 && halfSum > 1e-6)
                    {
                        double scale = (legLen[i] * 0.96) / halfSum;
                        transL[i] *= scale;
                        transL[next] *= scale;
                    }
                }
            }

            double[] yOut = new double[n];
            for (int k = 0; k < n; k++)
            {
                double s = cumS[k];
                double yRaw = EvalPiecewiseLinearY(pts, stationS, legLen, legSlope, totalLen, s);
                double delta = 0.0;
                for (int i = 0; i < m; i++)
                {
                    double L = transL[i];
                    if (L <= 1e-6) continue;
                    double h = 0.5 * L;
                    double t = WrappedSignedDelta(s, stationS[i], totalLen);
                    double absT = Math.Abs(t);
                    if (absT < h)
                    {
                        double rem = h - absT;
                        delta += (dg[i] / (4.0 * h)) * rem * rem;
                    }
                }
                yOut[k] = yRaw + delta;
            }
            return yOut;
        }

        private static double EvalPiecewiseLinearY(
            KartControlPointDef[] pts, double[] stationS, double[] legLen, double[] legSlope, double totalLen, double s)
        {
            int m = pts.Length;
            for (int i = 0; i < m; i++)
            {
                double offset = (s - stationS[i] + totalLen) % totalLen;
                if (offset <= legLen[i] + 1e-9)
                {
                    return pts[i].y + legSlope[i] * Math.Min(offset, legLen[i]);
                }
            }
            return pts[0].y;
        }

        private static double WrappedSignedDelta(double s, double sRef, double totalLen)
        {
            double d = (s - sRef) % totalLen;
            if (d > totalLen * 0.5) d -= totalLen;
            if (d < -totalLen * 0.5) d += totalLen;
            return d;
        }

        private static KartBridgeDef[] BuildBridgesAndPillars(
            BuildingDef building, KartTrackDef track, double[] cumS, float deckThickness)
        {
            float[] cx = track.centerlineX;
            float[] cy = track.centerlineY;
            float[] cz = track.centerlineZ;
            int n = cx.Length - 1;

            var spans = new List<(int startIdx, int endIdx)>();
            int idx = 0;
            while (idx < n)
            {
                if (cy[idx] >= KartTrackV2Defaults.BridgeDetectMinY)
                {
                    int start = idx;
                    while (idx + 1 < n && cy[idx + 1] >= KartTrackV2Defaults.BridgeDetectMinY)
                    {
                        idx++;
                    }
                    spans.Add((start, idx));
                }
                idx++;
            }

            var bridges = new List<KartBridgeDef>(spans.Count);
            var allPlacedPillars = new List<(float x, float z)>();
            float totalLen = (float)cumS[n];

            for (int b = 0; b < spans.Count; b++)
            {
                int i0 = spans[b].startIdx;
                int i1 = spans[b].endIdx;
                float minDeckBot = float.MaxValue;
                float maxDeckBot = float.MinValue;
                for (int k = i0; k <= i1; k++)
                {
                    float db = cy[k] - deckThickness;
                    if (db < minDeckBot) minDeckBot = db;
                    if (db > maxDeckBot) maxDeckBot = db;
                }

                float sStart = (float)cumS[i0];
                float sEnd = (float)cumS[Math.Min(i1 + 1, n)];
                var pillars = new List<KartPillarDef>();

                // Walk along the bridge placing left/right support pillar pairs where clear of lower road, walkway, core, and walls.
                float nextS = sStart + 6f;
                while (nextS <= sEnd - 4f)
                {
                    TryPlacePillarPairAt(
                        building, track, cumS, n, totalLen, deckThickness, nextS,
                        sStart, sEnd, allPlacedPillars, pillars);
                    nextS += KartTrackV2Defaults.DefaultPillarSpacingMeters;
                }

                bridges.Add(new KartBridgeDef
                {
                    id = "bridge-" + (b + 1),
                    startMeters = sStart,
                    endMeters = sEnd,
                    deckThickness = deckThickness,
                    deckBottomY = maxDeckBot,
                    minDeckBottomY = minDeckBot,
                    maxDeckBottomY = maxDeckBot,
                    pillars = pillars.ToArray()
                });
            }

            return bridges.ToArray();
        }

        private static void TryPlacePillarPairAt(
            BuildingDef building,
            KartTrackDef track,
            double[] cumS,
            int n,
            float totalLen,
            float deckThickness,
            float targetS,
            float bridgeStartS,
            float bridgeEndS,
            List<(float x, float z)> allPlacedPillars,
            List<KartPillarDef> bridgePillars)
        {
            float[] offsets = { 0f, 3f, -3f, 6f, -6f };
            float radius = KartTrackV2Defaults.DefaultPillarRadiusMeters;
            float lateralOffset = track.width * 0.5f + 0.70f; // návrh, nezměřeno (vně vozovky a svodidla)

            foreach (float off in offsets)
            {
                float s = targetS + off;
                if (s < bridgeStartS + 3f || s > bridgeEndS - 3f) continue;
                SampleAtArcLength(track, cumS, n, s, out float px, out float py, out float pz, out float lx, out float lz);
                float topY = py - deckThickness;
                if (topY < 1.2f) continue;

                float p1x = px + lx * lateralOffset, p1z = pz + lz * lateralOffset;
                float p2x = px - lx * lateralOffset, p2z = pz - lz * lateralOffset;
                bool ok1 = IsValidPillarPos(building, track, cumS, n, totalLen, p1x, p1z, py, s, radius, allPlacedPillars);
                bool ok2 = IsValidPillarPos(building, track, cumS, n, totalLen, p2x, p2z, py, s, radius, allPlacedPillars);
                if (ok1 && ok2)
                {
                    bridgePillars.Add(new KartPillarDef { x = p1x, z = p1z, baseY = 0f, topY = topY, radius = radius });
                    bridgePillars.Add(new KartPillarDef { x = p2x, z = p2z, baseY = 0f, topY = topY, radius = radius });
                    allPlacedPillars.Add((p1x, p1z));
                    allPlacedPillars.Add((p2x, p2z));
                    return;
                }
            }
        }

        private static void SampleAtArcLength(
            KartTrackDef track, double[] cumS, int n, float s,
            out float px, out float py, out float pz, out float lx, out float lz)
        {
            int idx = Array.BinarySearch(cumS, 0, n + 1, s);
            if (idx < 0) idx = ~idx - 1;
            idx = Math.Clamp(idx, 0, n - 1);
            double segLen = Math.Max(1e-6, cumS[idx + 1] - cumS[idx]);
            float t = (float)Math.Clamp((s - cumS[idx]) / segLen, 0.0, 1.0);

            px = track.centerlineX[idx] + (track.centerlineX[idx + 1] - track.centerlineX[idx]) * t;
            py = track.centerlineY[idx] + (track.centerlineY[idx + 1] - track.centerlineY[idx]) * t;
            pz = track.centerlineZ[idx] + (track.centerlineZ[idx + 1] - track.centerlineZ[idx]) * t;

            float tx = track.centerlineX[idx + 1] - track.centerlineX[idx];
            float tz = track.centerlineZ[idx + 1] - track.centerlineZ[idx];
            float len = (float)Math.Sqrt(tx * tx + tz * tz);
            if (len < 1e-5f) { lx = 0f; lz = 1f; return; }
            tx /= len;
            tz /= len;
            lx = -tz;
            lz = tx;
        }

        private static bool IsValidPillarPos(
            BuildingDef building,
            KartTrackDef track,
            double[] cumS,
            int n,
            float totalLen,
            float px,
            float pz,
            float bridgeY,
            float ownS,
            float radius,
            List<(float x, float z)> existing)
        {
            float margin = radius + 0.6f;
            if (px < margin || px > (float)building.width - margin || pz < margin || pz > (float)building.depth - margin)
                return false;

            if (building.core != null && building.core.width > 0.0 && building.core.depth > 0.0)
            {
                float cx0 = (float)building.core.x, cz0 = (float)building.core.z;
                float cx1 = cx0 + (float)building.core.width, cz1 = cz0 + (float)building.core.depth;
                if (px >= cx0 - margin && px <= cx1 + margin && pz >= cz0 - margin && pz <= cz1 + margin)
                    return false;
            }

            PitBoxDef pit = track.pitBox;
            if (pit != null && pit.width > 0f && pit.depth > 0f)
            {
                if (px >= pit.x - margin && px <= pit.x + pit.width + margin
                    && pz >= pit.z - 2.0f - margin && pz <= pit.z + pit.depth + margin)
                    return false;
            }

            if (track.walkwayX != null && track.walkwayX.Length >= 2)
            {
                float minWalkDist = KartTrackV2Defaults.WalkwayWidthMeters * 0.5f + radius + 0.6f;
                for (int w = 0; w < track.walkwayX.Length - 1; w++)
                {
                    if (PointSegDist2D(px, pz, track.walkwayX[w], track.walkwayZ[w], track.walkwayX[w + 1], track.walkwayZ[w + 1]) < minWalkDist)
                        return false;
                }
            }

            float minTrackDist = track.width * 0.5f + radius + 0.8f;
            for (int i = 0; i < n; i++)
            {
                float si = (float)(0.5 * (cumS[i] + cumS[i + 1]));
                float arcDiff = Math.Min(Math.Abs(si - ownS), totalLen - Math.Abs(si - ownS));
                float segY = 0.5f * (track.centerlineY[i] + track.centerlineY[i + 1]);
                // Must stay off ALL non-local track segments (especially lower asphalt beneath bridges).
                if (arcDiff > 8f || segY < bridgeY - 1.2f)
                {
                    float d = PointSegDist2D(px, pz, track.centerlineX[i], track.centerlineZ[i], track.centerlineX[i + 1], track.centerlineZ[i + 1]);
                    if (d < minTrackDist) return false;
                }
            }

            foreach (var p in existing)
            {
                float dx = px - p.x, dz = pz - p.z;
                if (dx * dx + dz * dz < 2.0f * 2.0f) return false;
            }

            return true;
        }

        private static KartTrackLevelDef[] BuildLevelsSummary(float[] cx, float[] cy, float[] cz, int n)
        {
            float lenGround = 0f, lenMid = 0f, lenUpper = 0f;
            for (int i = 0; i < n; i++)
            {
                float dx = cx[i + 1] - cx[i];
                float dy = cy[i + 1] - cy[i];
                float dz = cz[i + 1] - cz[i];
                float ds = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                float midY = 0.5f * (cy[i] + cy[i + 1]);
                if (midY < 2.25f) lenGround += ds;
                else if (midY < 6.75f) lenMid += ds;
                else lenUpper += ds;
            }

            return new[]
            {
                new KartTrackLevelDef { name = "ground", elevationMeters = 0f, lengthMeters = lenGround },
                new KartTrackLevelDef { name = "mid", elevationMeters = 4.5f, lengthMeters = lenMid },
                new KartTrackLevelDef { name = "upper", elevationMeters = 9.0f, lengthMeters = lenUpper }
            };
        }

        public static KartTrackV2Analysis AnalyzeV2(
            BuildingDef building, FloorDef hall, KartTrackDef track, float deckThickness = KartTrackV2Defaults.DeckThicknessMeters)
        {
            if (building == null) throw new ArgumentNullException(nameof(building));
            if (hall == null) throw new ArgumentNullException(nameof(hall));
            if (track == null) throw new ArgumentNullException(nameof(track));

            float[] cx = track.centerlineX;
            float[] cy = track.centerlineY;
            float[] cz = track.centerlineZ;
            int n = cx.Length - 1;

            double slab = hall.slabThickness > 0.0 ? hall.slabThickness : building.slabThickness;
            float clearHeight = (float)(hall.height - slab);

            float maxY = float.MinValue;
            float minWallDist = float.MaxValue;
            float minCoreDist = float.MaxValue;
            bool hasCore = building.core != null && building.core.width > 0.0 && building.core.depth > 0.0;
            double cx0 = hasCore ? building.core.x : 0.0, cz0 = hasCore ? building.core.z : 0.0;
            double cx1 = hasCore ? cx0 + building.core.width : 0.0, cz1 = hasCore ? cz0 + building.core.depth : 0.0;

            for (int i = 0; i <= n; i++)
            {
                if (cy[i] > maxY) maxY = cy[i];
                float dw = Math.Min(Math.Min(cx[i], (float)building.width - cx[i]), Math.Min(cz[i], (float)building.depth - cz[i]));
                if (dw < minWallDist) minWallDist = dw;

                if (hasCore)
                {
                    float dxCore = (float)Math.Max(0.0, Math.Max(cx0 - cx[i], cx[i] - cx1));
                    float dzCore = (float)Math.Max(0.0, Math.Max(cz0 - cz[i], cz[i] - cz1));
                    float dCore = (float)Math.Sqrt(dxCore * dxCore + dzCore * dzCore);
                    if (dCore < minCoreDist) minCoreDist = dCore;
                }
            }

            float[] cum2D = new float[n + 1];
            float[] cum3D = new float[n + 1];
            float maxSeg2D = 0f, maxSeg3D = 0f, maxGrade = 0f;
            for (int i = 0; i < n; i++)
            {
                float dx = cx[i + 1] - cx[i];
                float dy = cy[i + 1] - cy[i];
                float dz = cz[i + 1] - cz[i];
                float ds2 = (float)Math.Sqrt(dx * dx + dz * dz);
                float ds3 = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (ds2 > maxSeg2D) maxSeg2D = ds2;
                if (ds3 > maxSeg3D) maxSeg3D = ds3;
                if (ds2 > 1e-4f)
                {
                    float grade = Math.Abs(dy) / ds2;
                    if (grade > maxGrade) maxGrade = grade;
                }
                cum2D[i + 1] = cum2D[i] + ds2;
                cum3D[i + 1] = cum3D[i] + ds3;
            }

            float minRv = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int iPrev = (i - 1 + n) % n;
                int iNext = (i + 1) % n;
                float dsPrev = (float)Math.Sqrt(
                    (cx[i] - cx[iPrev]) * (cx[i] - cx[iPrev]) + (cz[i] - cz[iPrev]) * (cz[i] - cz[iPrev]));
                float dsNext = (float)Math.Sqrt(
                    (cx[iNext] - cx[i]) * (cx[iNext] - cx[i]) + (cz[iNext] - cz[i]) * (cz[iNext] - cz[i]));
                if (dsPrev < 1e-3f || dsNext < 1e-3f) continue;

                double ax = dsPrev, ay = cy[i] - cy[iPrev];
                double bx = dsNext, by = cy[iNext] - cy[i];
                double abx = ax + bx, aby = ay + by;
                double cross = Math.Abs(ax * by - ay * bx);
                if (cross > 1e-7)
                {
                    double la = Math.Sqrt(ax * ax + ay * ay);
                    double lb = Math.Sqrt(bx * bx + by * by);
                    double lab = Math.Sqrt(abx * abx + aby * aby);
                    double r = (la * lb * lab) / (2.0 * cross);
                    if (r < minRv) minRv = (float)r;
                }
            }

            float total2D = cum2D[n];
            float minSameLevelNonAdj = float.MaxValue;
            float minCrossDiff = float.MaxValue;
            int sameLevelIntersections = 0;
            var rawCrossings = new List<KartTrackCrossingDef>();

            for (int i = 0; i < n; i++)
            {
                float si = 0.5f * (cum2D[i] + cum2D[i + 1]);
                float si3 = 0.5f * (cum3D[i] + cum3D[i + 1]);
                float yi = 0.5f * (cy[i] + cy[i + 1]);
                for (int j = i + 1; j < n; j++)
                {
                    float sj = 0.5f * (cum2D[j] + cum2D[j + 1]);
                    float sj3 = 0.5f * (cum3D[j] + cum3D[j + 1]);
                    float arcDiff = Math.Min(sj - si, total2D - (sj - si));
                    if (arcDiff <= 12f) continue;

                    float yj = 0.5f * (cy[j] + cy[j + 1]);
                    float yDiff = Math.Abs(yi - yj);

                    if (TryIntersectSegments2D(
                        cx[i], cz[i], cx[i + 1], cz[i + 1],
                        cx[j], cz[j], cx[j + 1], cz[j + 1],
                        out float ix, out float iz, out float ti, out float tj))
                    {
                        float yAtI = cy[i] + (cy[i + 1] - cy[i]) * ti;
                        float yAtJ = cy[j] + (cy[j + 1] - cy[j]) * tj;
                        float diff = Math.Abs(yAtI - yAtJ);
                        if (diff < minCrossDiff) minCrossDiff = diff;
                        if (diff < KartTrackV2Defaults.MinCrossingHeightDiffMeters) sameLevelIntersections++;

                        rawCrossings.Add(new KartTrackCrossingDef
                        {
                            x = ix,
                            z = iz,
                            lowY = Math.Min(yAtI, yAtJ),
                            highY = Math.Max(yAtI, yAtJ),
                            heightDiffMeters = diff,
                            clearUnderDeckMeters = diff - deckThickness,
                            lowArcMeters = yAtI <= yAtJ ? si3 : sj3,
                            highArcMeters = yAtI > yAtJ ? si3 : sj3
                        });
                    }
                    else if (yDiff < KartTrackV2Defaults.MinCrossingHeightDiffMeters)
                    {
                        float d = SegmentDist2D(
                            cx[i], cz[i], cx[i + 1], cz[i + 1],
                            cx[j], cz[j], cx[j + 1], cz[j + 1]);
                        if (d < minSameLevelNonAdj) minSameLevelNonAdj = d;
                    }
                }
            }

            List<KartTrackCrossingDef> crossings = ClusterCrossings(rawCrossings);

            bool allElevGuardrail = track.leftBarriers.Length == cx.Length && track.rightBarriers.Length == cx.Length;
            bool seenTyres = false, seenGuardrail = false;
            for (int i = 0; allElevGuardrail && i < cx.Length; i++)
            {
                string lb = track.leftBarriers[i];
                string rb = track.rightBarriers[i];
                if ((lb != KartBarrierKinds.Tyres && lb != KartBarrierKinds.Guardrail)
                    || (rb != KartBarrierKinds.Tyres && rb != KartBarrierKinds.Guardrail))
                {
                    allElevGuardrail = false;
                    break;
                }
                if (cy[i] > KartTrackV2Defaults.ElevatedGuardrailMinY
                    && (lb != KartBarrierKinds.Guardrail || rb != KartBarrierKinds.Guardrail))
                {
                    allElevGuardrail = false;
                    break;
                }
                if (lb == KartBarrierKinds.Tyres || rb == KartBarrierKinds.Tyres) seenTyres = true;
                if (lb == KartBarrierKinds.Guardrail || rb == KartBarrierKinds.Guardrail) seenGuardrail = true;
            }

            AnalyzeWalkwayAndPillars(
                building, track, cum3D, n, cum3D[n], deckThickness,
                out bool walkEndpointsOk, out float minWalkGroundDist, out float minWalkPitWallDist,
                out float minBridgeWalkClear, out float minPillarLowerDist, out float minPillarWalkDist,
                out float minPillarCoreDist, out float minPillarWallDist);

            return new KartTrackV2Analysis
            {
                lengthMeters = track.lengthMeters,
                clearHeightMeters = clearHeight,
                maxTrackY = maxY,
                minCeilingClearanceMeters = clearHeight - maxY,
                maxSegmentLength2DMeters = maxSeg2D,
                maxSegmentLength3DMeters = maxSeg3D,
                maxGrade = maxGrade,
                minVerticalRadiusMeters = minRv,
                minWallDistMeters = minWallDist,
                minCoreDistMeters = minCoreDist,
                minSameLevelNonAdjDistMeters = minSameLevelNonAdj,
                minCrossingHeightDiffMeters = crossings.Count > 0 ? minCrossDiff : 0f,
                minBridgeWalkwayClearanceMeters = minBridgeWalkClear,
                minWalkwayGroundTrackDistMeters = minWalkGroundDist,
                minWalkwayPitWallDistMeters = minWalkPitWallDist,
                minPillarLowerTrackDistMeters = minPillarLowerDist,
                minPillarWalkwayDistMeters = minPillarWalkDist,
                minPillarCoreDistMeters = minPillarCoreDist,
                minPillarWallDistMeters = minPillarWallDist,
                walkwayEndpointsOk = walkEndpointsOk,
                allElevatedUseGuardrail = allElevGuardrail,
                hasBothBarrierTypes = seenTyres && seenGuardrail,
                crossingCount = crossings.Count,
                sameLevelIntersections = sameLevelIntersections,
                crossings = crossings.ToArray()
            };
        }

        private static void AnalyzeWalkwayAndPillars(
            BuildingDef building,
            KartTrackDef track,
            float[] cum2D,
            int n,
            float total2D,
            float deckThickness,
            out bool walkEndpointsOk,
            out float minWalkGroundDist,
            out float minWalkPitWallDist,
            out float minBridgeWalkClear,
            out float minPillarLowerDist,
            out float minPillarWalkDist,
            out float minPillarCoreDist,
            out float minPillarWallDist)
        {
            walkEndpointsOk = false;
            minWalkGroundDist = float.MaxValue;
            minWalkPitWallDist = float.MaxValue;
            minBridgeWalkClear = float.MaxValue;
            minPillarLowerDist = float.MaxValue;
            minPillarWalkDist = float.MaxValue;
            minPillarCoreDist = float.MaxValue;
            minPillarWallDist = float.MaxValue;

            PitBoxDef pit = track.pitBox;
            ShaftDef e1 = null;
            if (building.core != null && building.core.shafts != null)
            {
                foreach (ShaftDef s in building.core.shafts)
                {
                    if (s.kind == ShaftKinds.Elevator && (s.id == "e1" || e1 == null))
                    {
                        e1 = s;
                        if (s.id == "e1") break;
                    }
                }
            }

            bool hasWalk = e1 != null && track.walkwayX != null && track.walkwayX.Length >= 2
                && track.walkwayX.Length == track.walkwayZ.Length;
            if (hasWalk && pit != null)
            {
                int wn = track.walkwayX.Length;
                walkEndpointsOk = Math.Abs(track.walkwayX[0] - (float)e1.landingX) < 1e-3f
                    && Math.Abs(track.walkwayZ[0] - (float)e1.landingZ) < 1e-3f
                    && track.walkwayX[wn - 1] >= pit.x && track.walkwayX[wn - 1] <= pit.x + pit.width
                    && track.walkwayZ[wn - 1] >= pit.z && track.walkwayZ[wn - 1] <= pit.z + pit.depth;

                float doorHalf = track.pitEntryWidth * 0.5f;
                float doorCenter = pit.spawnX;
                float gateZ = pit.z + pit.depth;
                (float x0, float z0, float x1, float z1)[] pitWalls =
                {
                    (pit.x, gateZ, Math.Max(pit.x, doorCenter - doorHalf), gateZ),
                    (Math.Min(pit.x + pit.width, doorCenter + doorHalf), gateZ, pit.x + pit.width, gateZ),
                    (pit.x, pit.z - 1.5f, pit.x, gateZ),
                    (pit.x + pit.width, pit.z - 1.5f, pit.x + pit.width, gateZ)
                };

                float walkCoverRadius = track.width * 0.5f + KartTrackV2Defaults.WalkwayWidthMeters * 0.5f;
                for (int w = 0; w < wn - 1; w++)
                {
                    float wx0 = track.walkwayX[w], wz0 = track.walkwayZ[w];
                    float wx1 = track.walkwayX[w + 1], wz1 = track.walkwayZ[w + 1];
                    for (int i = 0; i < n; i++)
                    {
                        float d = SegmentDist2D(wx0, wz0, wx1, wz1,
                            track.centerlineX[i], track.centerlineZ[i], track.centerlineX[i + 1], track.centerlineZ[i + 1]);
                        float segMinY = Math.Min(track.centerlineY[i], track.centerlineY[i + 1]);
                        if (segMinY < KartTrackV2Defaults.WalkwayBridgeClearanceMeters + deckThickness)
                        {
                            if (d < minWalkGroundDist) minWalkGroundDist = d;
                        }
                        if (d < walkCoverRadius)
                        {
                            float clearUnder = segMinY - deckThickness;
                            if (clearUnder < minBridgeWalkClear) minBridgeWalkClear = clearUnder;
                        }
                    }
                    foreach (var pw in pitWalls)
                    {
                        float d = SegmentDist2D(wx0, wz0, wx1, wz1, pw.x0, pw.z0, pw.x1, pw.z1);
                        if (d < minWalkPitWallDist) minWalkPitWallDist = d;
                    }
                }
            }

            if (track.bridges != null)
            {
                bool hasCore = building.core != null && building.core.width > 0.0 && building.core.depth > 0.0;
                double cx0 = hasCore ? building.core.x : 0.0, cz0 = hasCore ? building.core.z : 0.0;
                double cx1 = hasCore ? cx0 + building.core.width : 0.0, cz1 = hasCore ? cz0 + building.core.depth : 0.0;

                foreach (KartBridgeDef br in track.bridges)
                {
                    if (br.pillars == null) continue;
                    foreach (KartPillarDef p in br.pillars)
                    {
                        float dw = Math.Min(Math.Min(p.x, (float)building.width - p.x), Math.Min(p.z, (float)building.depth - p.z));
                        if (dw < minPillarWallDist) minPillarWallDist = dw;

                        if (hasCore)
                        {
                            float dxc = (float)Math.Max(0.0, Math.Max(cx0 - p.x, p.x - cx1));
                            float dzc = (float)Math.Max(0.0, Math.Max(cz0 - p.z, p.z - cz1));
                            float dc = (float)Math.Sqrt(dxc * dxc + dzc * dzc);
                            if (dc < minPillarCoreDist) minPillarCoreDist = dc;
                        }

                        if (hasWalk)
                        {
                            for (int w = 0; w < track.walkwayX.Length - 1; w++)
                            {
                                float d = PointSegDist2D(p.x, p.z,
                                    track.walkwayX[w], track.walkwayZ[w], track.walkwayX[w + 1], track.walkwayZ[w + 1]);
                                if (d < minPillarWalkDist) minPillarWalkDist = d;
                            }
                        }

                        for (int i = 0; i < n; i++)
                        {
                            float si = 0.5f * (cum2D[i] + cum2D[i + 1]);
                            float segY = 0.5f * (track.centerlineY[i] + track.centerlineY[i + 1]);
                            bool onSameBridgeSpan = si >= br.startMeters - 2f && si <= br.endMeters + 2f && segY >= p.topY - 0.5f;
                            if (onSameBridgeSpan) continue;

                            float d = PointSegDist2D(p.x, p.z,
                                track.centerlineX[i], track.centerlineZ[i], track.centerlineX[i + 1], track.centerlineZ[i + 1]);
                            if (d < minPillarLowerDist) minPillarLowerDist = d;
                        }
                    }
                }
            }
        }

        private static List<KartTrackCrossingDef> ClusterCrossings(List<KartTrackCrossingDef> raw)
        {
            var clustered = new List<KartTrackCrossingDef>();
            foreach (KartTrackCrossingDef c in raw)
            {
                bool merged = false;
                for (int i = 0; i < clustered.Count; i++)
                {
                    float dx = clustered[i].x - c.x;
                    float dz = clustered[i].z - c.z;
                    if (dx * dx + dz * dz < 6.0f * 6.0f)
                    {
                        if (c.heightDiffMeters < clustered[i].heightDiffMeters)
                        {
                            clustered[i] = c;
                        }
                        merged = true;
                        break;
                    }
                }
                if (!merged) clustered.Add(c);
            }
            return clustered;
        }

        private static bool TryIntersectSegments2D(
            float ax, float az, float bx, float bz,
            float cx, float cz, float dx, float dz,
            out float ix, out float iz, out float ta, out float tc)
        {
            float rx = bx - ax, rz = bz - az;
            float sx = dx - cx, sz = dz - cz;
            float denom = rx * sz - rz * sx;
            ix = 0f; iz = 0f; ta = 0f; tc = 0f;
            if (Math.Abs(denom) < 1e-6f) return false;

            float qpx = cx - ax, qpz = cz - az;
            float t = (qpx * sz - qpz * sx) / denom;
            float u = (qpx * rz - qpz * rx) / denom;
            if (t >= -1e-4f && t <= 1f + 1e-4f && u >= -1e-4f && u <= 1f + 1e-4f)
            {
                ta = Math.Clamp(t, 0f, 1f);
                tc = Math.Clamp(u, 0f, 1f);
                ix = ax + rx * ta;
                iz = az + rz * ta;
                return true;
            }
            return false;
        }

        private static float SegmentDist2D(
            float ax, float az, float bx, float bz, float cx, float cz, float dx, float dz)
        {
            if (TryIntersectSegments2D(ax, az, bx, bz, cx, cz, dx, dz, out _, out _, out _, out _))
                return 0f;
            float minD = PointSegDist2D(ax, az, cx, cz, dx, dz);
            minD = Math.Min(minD, PointSegDist2D(bx, bz, cx, cz, dx, dz));
            minD = Math.Min(minD, PointSegDist2D(cx, cz, ax, az, bx, bz));
            minD = Math.Min(minD, PointSegDist2D(dx, dz, ax, az, bx, bz));
            return minD;
        }

        private static float PointSegDist2D(float px, float pz, float ax, float az, float bx, float bz)
        {
            float vx = bx - ax, vz = bz - az;
            float lenSq = vx * vx + vz * vz;
            float t = lenSq > 1e-9f ? Math.Clamp(((px - ax) * vx + (pz - az) * vz) / lenSq, 0f, 1f) : 0f;
            float qx = ax + vx * t - px;
            float qz = az + vz * t - pz;
            return (float)Math.Sqrt(qx * qx + qz * qz);
        }
    }
}
