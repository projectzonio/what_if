using System;
using System.Collections.Generic;

namespace WhatIf.Workshop
{
    public interface IBuildingGenerator
    {
        BuildingDef Generate(BuildingSpec spec);
    }

    /// <summary>
    /// Deterministic bare-floor generator: validates BuildingSpec, resolves core/shafts/doors, floor bands and halls,
    /// per-floor perimeter/interior columns, and non-overlapping rectangular slots covering the floor area outside the core.
    /// </summary>
    public sealed class BuildingGenerator : IBuildingGenerator
    {
        private const double Eps = 1e-9;
        private const double MinCellMeters = 1e-6;
        private const double DefaultLandingOffsetMeters = 0.5;
        private const double DefaultColumnSizeMeters = 0.6;
        private static readonly string[] FallbackSlotKinds = { SlotKinds.Power, SlotKinds.Data, SlotKinds.Rack };

        BuildingDef IBuildingGenerator.Generate(BuildingSpec spec)
        {
            return Generate(spec);
        }

        public static BuildingDef Generate(BuildingSpec spec)
        {
            if (spec == null)
            {
                throw new ArgumentNullException(nameof(spec));
            }
            if (string.IsNullOrWhiteSpace(spec.id))
            {
                throw new ArgumentException("BuildingSpec.id must not be empty.", nameof(spec));
            }
            if (!IsFinitePositive(spec.width) || !IsFinitePositive(spec.depth))
            {
                throw new ArgumentException("BuildingSpec width and depth must be finite positive numbers.", nameof(spec));
            }
            if (spec.floorCount <= 0)
            {
                throw new ArgumentException("BuildingSpec.floorCount must be >= 1.", nameof(spec));
            }
            double baseFloorHeight = spec.floorHeight;
            double groundHeight = spec.groundFloorHeight > 0.0 ? spec.groundFloorHeight : baseFloorHeight;
            if (!IsFinitePositive(baseFloorHeight) || !IsFinitePositive(groundHeight))
            {
                throw new ArgumentException("BuildingSpec floor heights must be finite positive numbers.", nameof(spec));
            }
            if (!IsFinitePositive(spec.slabThickness) || spec.slabThickness >= baseFloorHeight || spec.slabThickness >= groundHeight)
            {
                throw new ArgumentException("BuildingSpec.slabThickness must be > 0 and smaller than floor heights.", nameof(spec));
            }
            if (spec.homeFloorplan != null)
                return GenerateHomeFloorplan(spec, groundHeight);

            if (double.IsNaN(spec.columnSpacing) || double.IsInfinity(spec.columnSpacing) || spec.columnSpacing < 0.0)
            {
                throw new ArgumentException("BuildingSpec.columnSpacing must be >= 0 (0 = hall without interior columns).", nameof(spec));
            }

            CoreDef core = ResolveCore(spec);
            FloorBandSpec[] floorBandMap = ResolveBands(spec);
            string[] defaultKinds = NormalizeKinds(spec.slotKinds, FallbackSlotKinds);

            var floors = new FloorDef[spec.floorCount];
            double elevation = 0.0;

            for (int f = 0; f < spec.floorCount; f++)
            {
                FloorBandSpec band = floorBandMap[f];
                double height = band != null ? band.floorHeight : (f == 0 ? groundHeight : baseFloorHeight);
                double spacing = band != null ? band.columnSpacing : spec.columnSpacing;
                string bandId = band != null ? (band.id ?? "") : "";
                string[] kinds = band != null && band.slotKinds != null && band.slotKinds.Length > 0
                    ? NormalizeKinds(band.slotKinds, defaultKinds)
                    : defaultKinds;

                ColumnDef[] columns = GenerateColumns(f, spec.width, spec.depth, spacing, spec.columnSpacing, core);
                SlotDef[] slots = GenerateSlots(f, spec.width, spec.depth, spacing, core, kinds);

                floors[f] = new FloorDef
                {
                    index = f,
                    elevation = elevation,
                    height = height,
                    slabThickness = spec.slabThickness,
                    bandId = bandId,
                    columns = columns,
                    slots = slots
                };

                elevation += height;
            }

            return new BuildingDef
            {
                id = spec.id,
                width = spec.width,
                depth = spec.depth,
                slabThickness = spec.slabThickness,
                totalHeight = elevation,
                floors = floors,
                core = core
            };
        }

        private static BuildingDef GenerateHomeFloorplan(BuildingSpec spec, double height)
        {
            HomeFloorplan scene = spec.homeFloorplan;
            if (spec.floorCount != 1 || scene.version != 1 || scene.boxes == null
                || scene.boxes.Length == 0 || scene.boxes.Length > 4096)
                throw new ArgumentException("Expected a version 1 Home Sim scene with one floor and 1–4096 boxes.", nameof(spec));

            foreach (HomeFloorplanBox box in scene.boxes)
            {
                if (box == null || string.IsNullOrWhiteSpace(box.id) || box.id.Length > 80
                    || (box.kind != "wall" && box.kind != "equipment")
                    || !InRange(box.x, 0, spec.width) || !InRange(box.z, 0, spec.depth)
                    || !InRange(box.bottom, 0, height) || !InRange(box.rotation, -360, 360)
                    || !IsFinitePositive(box.width) || box.width > spec.width + spec.depth
                    || !IsFinitePositive(box.depth) || box.depth > spec.width + spec.depth
                    || !IsFinitePositive(box.height) || box.height > 20)
                    throw new ArgumentException("Home Sim scene contains an invalid box.", nameof(spec));
            }

            return new BuildingDef
            {
                id = spec.id,
                width = spec.width,
                depth = spec.depth,
                totalHeight = height,
                slabThickness = spec.slabThickness,
                core = new CoreDef(),
                floors = new[]
                {
                    new FloorDef { height = height, slabThickness = spec.slabThickness, homeFloorplan = scene }
                },
            };
        }

        private static bool InRange(double value, double minimum, double maximum)
            => value >= minimum && value <= maximum;

        private static FloorBandSpec[] ResolveBands(BuildingSpec spec)
        {
            var map = new FloorBandSpec[spec.floorCount];
            if (spec.bands == null || spec.bands.Length == 0)
            {
                return map;
            }

            for (int i = 0; i < spec.bands.Length; i++)
            {
                FloorBandSpec band = spec.bands[i];
                string bandName = GetBandLabel(band, i);
                if (band == null)
                {
                    throw new ArgumentException($"Floor band '{bandName}' is null.", nameof(spec));
                }
                if (band.fromFloor < 0)
                {
                    throw new ArgumentException($"Floor band '{bandName}' has negative fromFloor ({band.fromFloor}).", nameof(spec));
                }
                if (band.floorCount <= 0)
                {
                    throw new ArgumentException($"Floor band '{bandName}' must have floorCount >= 1 (got {band.floorCount}).", nameof(spec));
                }
                long endFloor = (long)band.fromFloor + band.floorCount;
                if (endFloor > spec.floorCount)
                {
                    throw new ArgumentException(
                        $"Floor band '{bandName}' [{band.fromFloor}..{endFloor}) exceeds building floorCount ({spec.floorCount}).",
                        nameof(spec));
                }
                if (!IsFinitePositive(band.floorHeight) || band.floorHeight <= spec.slabThickness)
                {
                    throw new ArgumentException(
                        $"Floor band '{bandName}' must have floorHeight > slabThickness ({spec.slabThickness}).",
                        nameof(spec));
                }
                if (double.IsNaN(band.columnSpacing) || double.IsInfinity(band.columnSpacing) || band.columnSpacing < 0.0)
                {
                    throw new ArgumentException(
                        $"Floor band '{bandName}' has invalid columnSpacing ({band.columnSpacing}); must be >= 0.",
                        nameof(spec));
                }

                for (int f = band.fromFloor; f < band.fromFloor + band.floorCount; f++)
                {
                    if (map[f] != null)
                    {
                        string existingName = string.IsNullOrWhiteSpace(map[f].id) ? "unnamed-band" : map[f].id;
                        throw new ArgumentException(
                            $"Floor band '{bandName}' overlaps with band '{existingName}' at floor {f}.",
                            nameof(spec));
                    }
                    map[f] = band;
                }
            }

            return map;
        }

        private static string GetBandLabel(FloorBandSpec band, int index)
        {
            if (band != null && !string.IsNullOrWhiteSpace(band.id))
            {
                return band.id;
            }
            return "band[" + index + "]";
        }

        private static CoreDef ResolveCore(BuildingSpec spec)
        {
            CoreSpec c = spec.core;
            if (c == null)
            {
                throw new ArgumentException("BuildingSpec.core must not be null.", nameof(spec));
            }
            if (!IsFinitePositive(c.width) || !IsFinitePositive(c.depth))
            {
                throw new ArgumentException("CoreSpec width and depth must be > 0.", nameof(spec));
            }
            if (!RectInside(c.x, c.z, c.width, c.depth, 0.0, 0.0, spec.width, spec.depth))
            {
                throw new ArgumentException("CoreSpec must lie inside the building footprint [0, width] x [0, depth].", nameof(spec));
            }
            if (c.shafts == null || c.shafts.Length == 0)
            {
                throw new ArgumentException("CoreSpec.shafts must contain at least one shaft.", nameof(spec));
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var resolvedShafts = new ShaftDef[c.shafts.Length];

            for (int i = 0; i < c.shafts.Length; i++)
            {
                ShaftSpec s = c.shafts[i];
                if (s == null || string.IsNullOrWhiteSpace(s.id))
                {
                    throw new ArgumentException($"Shaft at index {i} must have a non-empty id.", nameof(spec));
                }
                if (!seenIds.Add(s.id))
                {
                    throw new ArgumentException($"Duplicate shaft id '{s.id}'.", nameof(spec));
                }
                if (s.kind != ShaftKinds.Elevator && s.kind != ShaftKinds.Stair)
                {
                    throw new ArgumentException($"Shaft '{s.id}' has unsupported kind '{s.kind}' (expected '{ShaftKinds.Elevator}' or '{ShaftKinds.Stair}').", nameof(spec));
                }
                if (!IsFinitePositive(s.width) || !IsFinitePositive(s.depth))
                {
                    throw new ArgumentException($"Shaft '{s.id}' width and depth must be > 0.", nameof(spec));
                }
                if (!RectInside(s.x, s.z, s.width, s.depth, c.x, c.z, c.width, c.depth))
                {
                    throw new ArgumentException($"Shaft '{s.id}' must lie inside CoreSpec.", nameof(spec));
                }

                for (int j = 0; j < i; j++)
                {
                    ShaftSpec prev = c.shafts[j];
                    if (RectsOverlap(s.x, s.z, s.width, s.depth, prev.x, prev.z, prev.width, prev.depth))
                    {
                        throw new ArgumentException($"Shaft '{s.id}' overlaps with shaft '{prev.id}'.", nameof(spec));
                    }
                }

                string side = string.IsNullOrWhiteSpace(s.doorSide) ? DoorSides.South : s.doorSide.Trim().ToLowerInvariant();
                double offset = s.landingOffset > 0.0 && !double.IsNaN(s.landingOffset) && !double.IsInfinity(s.landingOffset)
                    ? s.landingOffset
                    : DefaultLandingOffsetMeters;

                double doorX;
                double doorZ;
                double landingX;
                double landingZ;
                switch (side)
                {
                    case DoorSides.South:
                        doorX = s.x + s.width * 0.5;
                        doorZ = c.z;
                        landingX = doorX;
                        landingZ = doorZ - offset;
                        break;
                    case DoorSides.North:
                        doorX = s.x + s.width * 0.5;
                        doorZ = c.z + c.depth;
                        landingX = doorX;
                        landingZ = doorZ + offset;
                        break;
                    case DoorSides.West:
                        doorX = c.x;
                        doorZ = s.z + s.depth * 0.5;
                        landingX = doorX - offset;
                        landingZ = doorZ;
                        break;
                    case DoorSides.East:
                        doorX = c.x + c.width;
                        doorZ = s.z + s.depth * 0.5;
                        landingX = doorX + offset;
                        landingZ = doorZ;
                        break;
                    default:
                        throw new ArgumentException($"Shaft '{s.id}' has unknown doorSide '{s.doorSide}'.", nameof(spec));
                }

                if (landingX < -Eps || landingX > spec.width + Eps || landingZ < -Eps || landingZ > spec.depth + Eps)
                {
                    throw new ArgumentException(
                        $"Shaft '{s.id}' door landing ({landingX:F2}, {landingZ:F2}) lies outside the building footprint.",
                        nameof(spec));
                }

                resolvedShafts[i] = new ShaftDef
                {
                    id = s.id,
                    kind = s.kind,
                    x = s.x,
                    z = s.z,
                    width = s.width,
                    depth = s.depth,
                    doorSide = side,
                    doorX = doorX,
                    doorZ = doorZ,
                    landingX = landingX,
                    landingZ = landingZ,
                    fromFloor = 0,
                    floorCount = spec.floorCount
                };
            }

            return new CoreDef
            {
                x = c.x,
                z = c.z,
                width = c.width,
                depth = c.depth,
                fromFloor = 0,
                floorCount = spec.floorCount,
                shafts = resolvedShafts
            };
        }

        private static ColumnDef[] GenerateColumns(
            int floorIndex,
            double width,
            double depth,
            double floorSpacing,
            double defaultPerimeterSpacing,
            CoreDef core)
        {
            bool isHall = floorSpacing <= 0.0;
            double perimeterSpacing = isHall ? defaultPerimeterSpacing : floorSpacing;
            List<double> xLines = BuildAxisGrid(width, perimeterSpacing);
            List<double> zLines = BuildAxisGrid(depth, perimeterSpacing);

            var columns = new List<ColumnDef>(isHall ? (xLines.Count + zLines.Count) * 2 : xLines.Count * zLines.Count);
            int colIdx = 0;

            for (int iz = 0; iz < zLines.Count; iz++)
            {
                double z = zLines[iz];
                bool zEdge = iz == 0 || iz == zLines.Count - 1;
                for (int ix = 0; ix < xLines.Count; ix++)
                {
                    double x = xLines[ix];
                    bool xEdge = ix == 0 || ix == xLines.Count - 1;
                    bool isPerimeter = xEdge || zEdge;

                    if (isHall && !isPerimeter)
                    {
                        continue;
                    }
                    if (PointStrictlyInsideRect(x, z, core.x, core.z, core.width, core.depth))
                    {
                        continue;
                    }

                    columns.Add(new ColumnDef
                    {
                        id = "f" + floorIndex + "-c" + colIdx,
                        x = x,
                        z = z,
                        size = DefaultColumnSizeMeters,
                        isPerimeter = isPerimeter
                    });
                    colIdx++;
                }
            }

            return columns.ToArray();
        }

        private static SlotDef[] GenerateSlots(
            int floorIndex,
            double width,
            double depth,
            double floorSpacing,
            CoreDef core,
            string[] allowedKinds)
        {
            List<double> xLines = BuildAxisGrid(width, floorSpacing);
            List<double> zLines = BuildAxisGrid(depth, floorSpacing);

            double cx0 = core.x;
            double cz0 = core.z;
            double cx1 = core.x + core.width;
            double cz1 = core.z + core.depth;

            var slots = new List<SlotDef>((xLines.Count - 1) * (zLines.Count - 1) + 4);
            int slotIdx = 0;

            for (int iz = 0; iz < zLines.Count - 1; iz++)
            {
                double z0 = zLines[iz];
                double z1 = zLines[iz + 1];
                for (int ix = 0; ix < xLines.Count - 1; ix++)
                {
                    double x0 = xLines[ix];
                    double x1 = xLines[ix + 1];

                    double ix0 = Math.Max(x0, cx0);
                    double ix1 = Math.Min(x1, cx1);
                    double iz0 = Math.Max(z0, cz0);
                    double iz1 = Math.Min(z1, cz1);

                    if (ix1 - ix0 <= Eps || iz1 - iz0 <= Eps)
                    {
                        AddSlot(slots, floorIndex, ref slotIdx, x0, z0, x1 - x0, z1 - z0, allowedKinds);
                        continue;
                    }

                    // Canonical 4-way partition of [x0, x1] x [z0, z1] minus [ix0, ix1] x [iz0, iz1]:
                    // 1) South full-width strip [x0, x1] x [z0, iz0]
                    if (iz0 - z0 > MinCellMeters)
                    {
                        AddSlot(slots, floorIndex, ref slotIdx, x0, z0, x1 - x0, iz0 - z0, allowedKinds);
                    }
                    // 2) North full-width strip [x0, x1] x [iz1, z1]
                    if (z1 - iz1 > MinCellMeters)
                    {
                        AddSlot(slots, floorIndex, ref slotIdx, x0, iz1, x1 - x0, z1 - iz1, allowedKinds);
                    }
                    // 3) West middle strip [x0, ix0] x [iz0, iz1]
                    if (ix0 - x0 > MinCellMeters)
                    {
                        AddSlot(slots, floorIndex, ref slotIdx, x0, iz0, ix0 - x0, iz1 - iz0, allowedKinds);
                    }
                    // 4) East middle strip [ix1, x1] x [iz0, iz1]
                    if (x1 - ix1 > MinCellMeters)
                    {
                        AddSlot(slots, floorIndex, ref slotIdx, ix1, iz0, x1 - ix1, iz1 - iz0, allowedKinds);
                    }
                }
            }

            return slots.ToArray();
        }

        private static void AddSlot(
            List<SlotDef> slots,
            int floorIndex,
            ref int slotIdx,
            double x,
            double z,
            double width,
            double depth,
            string[] allowedKinds)
        {
            var kindsCopy = new string[allowedKinds.Length];
            Array.Copy(allowedKinds, kindsCopy, allowedKinds.Length);

            slots.Add(new SlotDef
            {
                id = "f" + floorIndex + "-s" + slotIdx,
                x = x,
                z = z,
                width = width,
                depth = depth,
                allowedKinds = kindsCopy
            });
            slotIdx++;
        }

        private static List<double> BuildAxisGrid(double length, double spacing)
        {
            var lines = new List<double> { 0.0 };
            if (spacing > 0.0)
            {
                for (double p = spacing; p < length - MinCellMeters; p += spacing)
                {
                    lines.Add(p);
                }
            }
            lines.Add(length);
            return lines;
        }

        private static string[] NormalizeKinds(string[] input, string[] fallback)
        {
            if (input == null || input.Length == 0)
            {
                var copy = new string[fallback.Length];
                Array.Copy(fallback, copy, fallback.Length);
                return copy;
            }
            var list = new List<string>(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(input[i]))
                {
                    list.Add(input[i]);
                }
            }
            if (list.Count == 0)
            {
                var copy = new string[fallback.Length];
                Array.Copy(fallback, copy, fallback.Length);
                return copy;
            }
            return list.ToArray();
        }

        private static bool IsFinitePositive(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v) && v > 0.0;
        }

        private static bool RectInside(double x, double z, double w, double d, double bx, double bz, double bw, double bd)
        {
            return x >= bx - Eps
                && z >= bz - Eps
                && x + w <= bx + bw + Eps
                && z + d <= bz + bd + Eps;
        }

        private static bool RectsOverlap(double ax, double az, double aw, double ad, double bx, double bz, double bw, double bd)
        {
            return ax < bx + bw - Eps
                && bx < ax + aw - Eps
                && az < bz + bd - Eps
                && bz < az + ad - Eps;
        }

        private static bool PointStrictlyInsideRect(double px, double pz, double rx, double rz, double rw, double rd)
        {
            return px > rx + Eps && px < rx + rw - Eps && pz > rz + Eps && pz < rz + rd - Eps;
        }
    }
}
