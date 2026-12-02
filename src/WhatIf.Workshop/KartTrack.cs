using System;
using System.Collections.Generic;

namespace WhatIf.Workshop
{
    /// <summary>
    /// Rectangular pit box in building-local XZ metres plus the kart spawn pose.
    /// </summary>
    [Serializable]
    public sealed class PitBoxDef
    {
        public float x;
        public float z;
        public float width;
        public float depth;
        public float spawnX;
        public float spawnZ;
        public float spawnYawDeg;
    }

    /// <summary>
    /// Closed kart track centerline, width, barrier height, pit box, and measured centerline length.
    /// </summary>
    [Serializable]
    public sealed class KartTrackDef
    {
        public float[] centerlineX = Array.Empty<float>();
        public float[] centerlineZ = Array.Empty<float>();
        public float width = KartTrackGenerator.DefaultWidthMeters;
        public float barrierHeight = KartTrackGenerator.DefaultBarrierHeightMeters;
        public PitBoxDef pitBox = new PitBoxDef();
        public float lengthMeters;
        public float[] walkwayX = Array.Empty<float>();
        public float[] walkwayZ = Array.Empty<float>();
        public float pitEntryWidth = 3f;

        // v2 extensions (WI-080, backward-compatible defaults for v1)
        public float[] centerlineY = Array.Empty<float>();
        public string[] leftBarriers = Array.Empty<string>();
        public string[] rightBarriers = Array.Empty<string>();
        public KartBridgeDef[] bridges = Array.Empty<KartBridgeDef>();
        public KartTrackLevelDef[] levels = Array.Empty<KartTrackLevelDef>();
    }

    /// <summary>
    /// Deterministic kart track generator for a column-free hall floor.
    /// Produces a closed loop around the building core with a North-side serpentine to approach 800 m
    /// while respecting wall, core, and adjacent-segment clearances.
    /// </summary>
    public static partial class KartTrackGenerator
    {
        public const float DefaultWidthMeters = 6f;
        public const float DefaultBarrierHeightMeters = 1.5f;
        public const float DefaultExtraClearanceMeters = 1f;
        public const float TargetLengthMeters = 800f;

        private const int CornerArcSegments = 6;
        private const float MaxSegmentLengthMeters = 2f;

        public static KartTrackDef Generate(BuildingDef building, FloorDef hall)
        {
            if (building == null) throw new ArgumentNullException(nameof(building));
            if (hall == null) throw new ArgumentNullException(nameof(hall));

            double coreX = building.core != null ? building.core.x : 0.0;
            double coreZ = building.core != null ? building.core.z : 0.0;
            double coreW = building.core != null ? building.core.width : 0.0;
            double coreD = building.core != null ? building.core.depth : 0.0;
            KartTrackDef track = Generate(building.width, building.depth, coreX, coreZ, coreW, coreD);
            PopulateWalkway(track, building.core);
            return track;
        }

        private static void PopulateWalkway(KartTrackDef track, CoreDef core)
        {
            if (core == null || core.shafts == null) return;
            ShaftDef elev = null;
            foreach (ShaftDef s in core.shafts)
            {
                if (s == null || s.kind != ShaftKinds.Elevator) continue;
                if (s.id == "e1") { elev = s; break; }
                if (elev == null) elev = s;
            }
            if (elev == null) return;

            float lx = (float)elev.landingX;
            float lz = (float)elev.landingZ;
            float px = track.pitBox.spawnX;
            float pz = track.pitBox.spawnZ;
            float gateZ = track.pitBox.z + track.pitBox.depth;
            float midZ = Math.Max(gateZ + 2f, lz - 3f);

            track.walkwayX = new[] { lx, lx, px, px };
            track.walkwayZ = new[] { lz, midZ, midZ, pz };
        }

        private static KartTrackDef Generate(
            double hallWidth, double hallDepth, double coreX, double coreZ, double coreWidth, double coreDepth)
        {
            float w = (float)hallWidth, d = (float)hallDepth;
            if (w <= 0f || d <= 0f || float.IsNaN(w) || float.IsNaN(d) || float.IsInfinity(w) || float.IsInfinity(d))
                throw new ArgumentException("Hall width and depth must be finite positive numbers.");

            float trackWidth = DefaultWidthMeters, barrierH = DefaultBarrierHeightMeters;
            // Centerline clearance from core, perimeter, and adjacent segments >= width/2 + barrier + 1 m (5.5 m).
            float minClearance = trackWidth * 0.5f + barrierH + DefaultExtraClearanceMeters;
            float wallMargin = minClearance + 0.5f, coreMargin = minClearance + 0.5f;
            float minPitch = trackWidth + 2f * barrierH + 2.5f;

            float xMin = Math.Min(w * 0.25f, Math.Max(wallMargin, 10f)), xMax = w - xMin;
            float zSouth = wallMargin + 3f, zNorth = d - wallMargin;
            if (xMax - xMin < minPitch || zNorth - zSouth < minPitch)
                throw new ArgumentException("Hall footprint is too small for a closed 6 m kart track with required clearances.");

            bool hasCore = coreWidth > 0.0 && coreDepth > 0.0;
            float coreZ1 = hasCore ? (float)(coreZ + coreDepth) : (d * 0.5f);
            float northZoneMinZ = hasCore ? Math.Max(zSouth + minPitch, coreZ1 + coreMargin) : (zSouth + minPitch);
            float maxDip = Math.Max(0f, zNorth - northZoneMinZ);

            float spanX = xMax - xMin;
            float spanZ = zNorth - zSouth;
            float baseLoopLen = 2f * (spanX + spanZ);

            // Choose serpentine dip count k (2*k+1 horizontal segments across spanX) with pitch >= minPitch.
            int maxDips = (int)Math.Floor((spanX / minPitch - 1f) * 0.5f);
            int dips = 0;
            float dipDepth = 0f;

            if (maxDips >= 1 && maxDip >= 2f * 4f)
            {
                int bestDips = maxDips;
                for (int k = 1; k <= maxDips; k++)
                {
                    int cornerCount = 4 + 4 * k;
                    float estFilletLoss = cornerCount * 2.15f;
                    if (baseLoopLen + 2f * k * maxDip - estFilletLoss >= TargetLengthMeters)
                    {
                        bestDips = k;
                        break;
                    }
                }
                dips = bestDips;
                int corners = 4 + 4 * dips;
                float pitchEst = spanX / (2f * dips + 1f);
                float radiusEst = Math.Min(5f, Math.Min(pitchEst * 0.45f, maxDip * 0.45f));
                float filletLoss = corners * (2f - (float)(Math.PI * 0.5)) * radiusEst;
                float neededExtra = TargetLengthMeters - baseLoopLen + filletLoss;
                dipDepth = Math.Clamp(neededExtra / (2f * dips), 0f, maxDip);
                if (dipDepth < 2f * radiusEst)
                {
                    dips = 0;
                    dipDepth = 0f;
                }
            }

            // Build control polygon (CCW: South -> East -> North serpentine -> West -> South).
            var poly = new List<(float x, float z)>
            {
                (xMin, zSouth),
                (xMax, zSouth),
                (xMax, zNorth)
            };

            if (dips > 0)
            {
                float stepX = spanX / (2f * dips + 1f);
                float zDip = zNorth - dipDepth;
                for (int i = 0; i < dips; i++)
                {
                    float xRightLeg = xMax - (2 * i + 1) * stepX;
                    float xLeftLeg = xMax - (2 * i + 2) * stepX;
                    poly.Add((xRightLeg, zNorth));
                    poly.Add((xRightLeg, zDip));
                    poly.Add((xLeftLeg, zDip));
                    poly.Add((xLeftLeg, zNorth));
                }
            }

            poly.Add((xMin, zNorth));

            float cornerRadius = 5f;
            if (dips > 0)
            {
                float stepX = spanX / (2f * dips + 1f);
                cornerRadius = Math.Min(cornerRadius, Math.Min(stepX * 0.45f, dipDepth * 0.45f));
            }
            cornerRadius = Math.Max(2f, Math.Min(cornerRadius, Math.Min(spanX * 0.25f, spanZ * 0.25f)));

            List<(float x, float z)> filleted = FilletClosedPolygon(poly, cornerRadius, CornerArcSegments);
            List<(float x, float z)> sampled = ResampleClosedPolyline(filleted, MaxSegmentLengthMeters);

            int n = sampled.Count;
            float[] cx = new float[n + 1];
            float[] cz = new float[n + 1];
            for (int i = 0; i < n; i++)
            {
                cx[i] = sampled[i].x;
                cz[i] = sampled[i].z;
            }
            cx[n] = cx[0];
            cz[n] = cz[0];

            float totalLen = 0f;
            for (int i = 0; i < n; i++)
            {
                float dx = cx[i + 1] - cx[i];
                float dz = cz[i + 1] - cz[i];
                totalLen += (float)Math.Sqrt(dx * dx + dz * dz);
            }

            // Pit box on the inside (north) of the South straight, open toward the track at z = zSouth + trackWidth/2 + barrierH.
            float pitWidth = Math.Min(24f, spanX * 0.4f);
            float pitDepth = 6f;
            float pitZ = zSouth + trackWidth * 0.5f + barrierH;
            float pitX = (xMin + xMax) * 0.5f - pitWidth * 0.5f;

            return new KartTrackDef
            {
                centerlineX = cx,
                centerlineZ = cz,
                width = trackWidth,
                barrierHeight = barrierH,
                lengthMeters = totalLen,
                pitBox = new PitBoxDef
                {
                    x = pitX,
                    z = pitZ,
                    width = pitWidth,
                    depth = pitDepth,
                    spawnX = pitX + pitWidth * 0.5f,
                    spawnZ = pitZ + pitDepth * 0.5f,
                    spawnYawDeg = 90f // facing +X East along the South pit straight
                }
            };
        }

        private static List<(float x, float z)> FilletClosedPolygon(List<(float x, float z)> poly, float radius, int arcSegments)
        {
            int m = poly.Count;
            var result = new List<(float x, float z)>(m * (arcSegments + 1));

            for (int i = 0; i < m; i++)
            {
                var prev = poly[(i - 1 + m) % m];
                var curr = poly[i];
                var next = poly[(i + 1) % m];

                float v1x = prev.x - curr.x, v1z = prev.z - curr.z, len1 = (float)Math.Sqrt(v1x * v1x + v1z * v1z);
                float v2x = next.x - curr.x, v2z = next.z - curr.z, len2 = (float)Math.Sqrt(v2x * v2x + v2z * v2z);
                if (len1 < 1e-4f || len2 < 1e-4f) { result.Add(curr); continue; }

                float r = Math.Min(radius, Math.Min(len1 * 0.45f, len2 * 0.45f));
                float u1x = v1x / len1, u1z = v1z / len1, u2x = v2x / len2, u2z = v2z / len2;
                float angle = (float)Math.Acos(Math.Clamp(u1x * u2x + u1z * u2z, -1f, 1f));
                if (angle < 1e-3f || Math.Abs((float)Math.PI - angle) < 1e-3f) { result.Add(curr); continue; }

                float tanHalf = (float)Math.Tan(angle * 0.5f);
                float dist = Math.Min(r / tanHalf, Math.Min(len1 * 0.45f, len2 * 0.45f));
                float actualR = dist * tanHalf;
                float p1x = curr.x + u1x * dist, p1z = curr.z + u1z * dist;
                float p2x = curr.x + u2x * dist, p2z = curr.z + u2z * dist;

                float bx = u1x + u2x, bz = u1z + u2z, blen = (float)Math.Sqrt(bx * bx + bz * bz);
                if (blen < 1e-5f) { result.Add(curr); continue; }
                bx /= blen; bz /= blen;

                float centerDist = actualR / (float)Math.Sin(angle * 0.5f);
                float cx = curr.x + bx * centerDist, cz = curr.z + bz * centerDist;
                float a1 = (float)Math.Atan2(p1z - cz, p1x - cx), a2 = (float)Math.Atan2(p2z - cz, p2x - cx);
                float da = a2 - a1;
                while (da > (float)Math.PI) da -= 2f * (float)Math.PI;
                while (da < -(float)Math.PI) da += 2f * (float)Math.PI;

                for (int s = 0; s <= arcSegments; s++)
                {
                    float a = a1 + da * ((float)s / arcSegments);
                    result.Add((cx + actualR * (float)Math.Cos(a), cz + actualR * (float)Math.Sin(a)));
                }
            }

            return result;
        }

        private static List<(float x, float z)> ResampleClosedPolyline(List<(float x, float z)> pts, float maxStep)
        {
            int count = pts.Count;
            var resampled = new List<(float x, float z)>(count * 4);
            for (int i = 0; i < count; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % count];
                resampled.Add(a);

                float dx = b.x - a.x;
                float dz = b.z - a.z;
                float len = (float)Math.Sqrt(dx * dx + dz * dz);
                if (len > maxStep)
                {
                    int steps = (int)Math.Ceiling(len / maxStep);
                    for (int s = 1; s < steps; s++)
                    {
                        float t = (float)s / steps;
                        resampled.Add((a.x + dx * t, a.z + dz * t));
                    }
                }
            }
            return resampled;
        }
    }
}
