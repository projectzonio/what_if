using System;
using System.Collections.Generic;

namespace WhatIf.Workshop
{
    /// <summary>
    /// Catalog of v0 element kinds generated inside outdoor site plots.
    /// </summary>
    public static class SiteElementKinds
    {
        public const string FiringLine = "firing-line";
        public const string TargetLine = "target-line";
        public const string BackstopBerm = "backstop-berm";
        public const string SideBerm = "side-berm";
        public const string Transformer = "transformer";
        public const string ControlHouse = "control-house";
        public const string GeneratorContainer = "generator-container";
        public const string Fence = "fence";
    }

    /// <summary>
    /// Axis-aligned box element placed in plot-local coordinates:
    /// [x, x + width] x [y, y + height] x [z, z + depth] (metres).
    /// Public camelCase fields + [Serializable] match the rest of WhatIf.Workshop DTOs.
    /// </summary>
    [Serializable]
    public sealed class SiteElementDef
    {
        public string plotId = "";
        public string kind = "";
        public double x;
        public double y;
        public double z;
        public double width;
        public double height;
        public double depth;
    }

    /// <summary>
    /// Deterministic generator of outdoor plot contents (300 m range, substation, generator yard)
    /// from plot rectangles in SiteDef. Unknown plot kinds produce no elements.
    /// </summary>
    public static class SiteLayoutGenerator
    {
        public const string Range300PlotKind = PlotKinds.Range300;

        // --- Shared perimeter fence dimensions (návrh, nezměřeno) ---
        private const double FenceThicknessMeters = 0.3; // návrh, nezměřeno
        private const double FenceHeightMeters = 2.5; // návrh, nezměřeno

        // --- 300 m outdoor range dimensions ---
        public const double RangeDistanceMeters = 300.0; // WI-016 ř. 1.4 (300 m ± 1,00 m)
        private const double RangeTargetCenterHeightMeters = 3.0; // WI-016 ř. 1.5 (300 m: 3,00 m)
        private const double RangeFiringMarginMeters = 6.0; // návrh, nezměřeno (>= 1,20 m z WI-016 ř. 1.6)
        private const double RangeLineThicknessMeters = 2.0; // návrh, nezměřeno
        private const double RangeFiringLineHeightMeters = 0.1; // návrh, nezměřeno
        private const double RangeBackstopDepthMeters = 8.0; // návrh, nezměřeno
        private const double RangeBackstopHeightMeters = 6.0; // návrh, nezměřeno
        private const double RangeSideBermThicknessMeters = 2.0; // návrh, nezměřeno
        private const double RangeSideBermHeightMeters = 3.5; // návrh, nezměřeno
        private const double RangeMinInnerSpanMeters = 1.0; // návrh, nezměřeno

        // --- Substation dimensions ---
        private const int SubstationTransformerCount = 4; // WI-016 ř. 1.14 (4 x 40 MVA, odhad)
        private const double TransformerWidthMeters = 8.0; // návrh, nezměřeno
        private const double TransformerDepthMeters = 10.0; // návrh, nezměřeno
        private const double TransformerHeightMeters = 4.5; // návrh, nezměřeno
        private const double ControlHouseWidthMeters = 12.0; // návrh, nezměřeno
        private const double ControlHouseDepthMeters = 8.0; // návrh, nezměřeno
        private const double ControlHouseHeightMeters = 4.0; // návrh, nezměřeno
        private const double SubstationMarginMeters = 4.0; // návrh, nezměřeno
        private const double SubstationTransformerInsetMeters = 2.0; // návrh, nezměřeno
        private const double SubstationControlToTransformerGapMeters = 6.0; // návrh, nezměřeno
        private const double SubstationTransformerGapMeters = 2.0; // návrh, nezměřeno

        // --- Generator yard dimensions ---
        private const int MaxGeneratorContainers = 27; // WI-016 ř. 1.15 (27 x 3,5 MW, odhad)
        private const double GeneratorContainerWidthMeters = 10.0; // návrh, nezměřeno
        private const double GeneratorContainerDepthMeters = 3.0; // návrh, nezměřeno
        private const double GeneratorContainerHeightMeters = 3.0; // návrh, nezměřeno
        private const double GeneratorColGapMeters = 5.0; // návrh, nezměřeno
        private const double GeneratorRowGapMeters = 3.0; // návrh, nezměřeno
        private const double GeneratorYardSideMarginMeters = 2.5; // návrh, nezměřeno
        private const double GeneratorYardEndMarginMeters = 4.0; // návrh, nezměřeno

        public static SiteElementDef[] Generate(SiteDef site)
        {
            if (site == null)
            {
                throw new ArgumentNullException(nameof(site));
            }
            if (site.plots == null || site.plots.Length == 0)
            {
                return Array.Empty<SiteElementDef>();
            }

            var elements = new List<SiteElementDef>();
            for (int i = 0; i < site.plots.Length; i++)
            {
                PlotDef plot = site.plots[i];
                if (plot == null)
                {
                    continue;
                }

                string kind = plot.kind ?? "";
                if (string.Equals(kind, PlotKinds.Range300, StringComparison.Ordinal))
                {
                    ValidatePlotDimensions(plot);
                    GenerateRange300(plot, elements);
                }
                else if (string.Equals(kind, PlotKinds.Substation, StringComparison.Ordinal))
                {
                    ValidatePlotDimensions(plot);
                    GenerateSubstation(plot, elements);
                }
                else if (string.Equals(kind, PlotKinds.GeneratorYard, StringComparison.Ordinal))
                {
                    ValidatePlotDimensions(plot);
                    GenerateGeneratorYard(plot, elements);
                }
                // Unknown plot kinds (including "building", "street", "empty") return no elements.
            }

            return elements.ToArray();
        }

        private static void ValidatePlotDimensions(PlotDef plot)
        {
            if (!IsFinitePositive(plot.width) || !IsFinitePositive(plot.depth))
            {
                throw new ArgumentException(
                    $"Plot '{plot.id}' ({plot.kind}) must have finite positive width and depth.",
                    nameof(plot));
            }
        }

        private static bool IsFinitePositive(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value > 0.0;
        }

        private static void GenerateRange300(PlotDef plot, List<SiteElementDef> elements)
        {
            string plotId = plot.id ?? "";
            bool xMajor = plot.width >= plot.depth;
            double length = xMajor ? plot.width : plot.depth;
            double span = xMajor ? plot.depth : plot.width;

            double minRequiredLength = RangeFiringMarginMeters + RangeDistanceMeters + RangeLineThicknessMeters + RangeBackstopDepthMeters;
            double minRequiredSpan = 2.0 * RangeSideBermThicknessMeters + RangeMinInnerSpanMeters;
            if (length < minRequiredLength || span < minRequiredSpan)
            {
                throw new ArgumentException(
                    $"Plot '{plotId}' (range-300) is too small ({plot.width} x {plot.depth} m) for a 300 m range.",
                    nameof(plot));
            }

            double innerSpan = span - 2.0 * RangeSideBermThicknessMeters;
            double firingPos = RangeFiringMarginMeters;
            double targetPos = firingPos + RangeDistanceMeters;
            double backstopPos = length - RangeBackstopDepthMeters;

            // Side berms run along the full length on both sides; inner elements stay between them.
            AddOrientedBox(elements, plotId, SiteElementKinds.SideBerm, xMajor,
                0.0, 0.0, length, RangeSideBermThicknessMeters, RangeSideBermHeightMeters);
            AddOrientedBox(elements, plotId, SiteElementKinds.SideBerm, xMajor,
                0.0, span - RangeSideBermThicknessMeters, length, RangeSideBermThicknessMeters, RangeSideBermHeightMeters);

            AddOrientedBox(elements, plotId, SiteElementKinds.FiringLine, xMajor,
                firingPos, RangeSideBermThicknessMeters, RangeLineThicknessMeters, innerSpan, RangeFiringLineHeightMeters);
            AddOrientedBox(elements, plotId, SiteElementKinds.TargetLine, xMajor,
                targetPos, RangeSideBermThicknessMeters, RangeLineThicknessMeters, innerSpan, RangeTargetCenterHeightMeters);
            AddOrientedBox(elements, plotId, SiteElementKinds.BackstopBerm, xMajor,
                backstopPos, RangeSideBermThicknessMeters, RangeBackstopDepthMeters, innerSpan, RangeBackstopHeightMeters);
        }

        private static void GenerateSubstation(PlotDef plot, List<SiteElementDef> elements)
        {
            string plotId = plot.id ?? "";
            double minTransformersW = 2.0 * (SubstationMarginMeters + SubstationTransformerInsetMeters)
                + 2.0 * TransformerWidthMeters
                + SubstationTransformerGapMeters;
            double minControlHouseW = 2.0 * SubstationMarginMeters + ControlHouseWidthMeters;
            double minW = Math.Max(minTransformersW, minControlHouseW);

            double minTransformersD = SubstationMarginMeters
                + ControlHouseDepthMeters
                + SubstationControlToTransformerGapMeters
                + 2.0 * TransformerDepthMeters
                + SubstationTransformerGapMeters
                + SubstationTransformerInsetMeters
                + SubstationMarginMeters;
            double minControlHouseD = 2.0 * SubstationMarginMeters + ControlHouseDepthMeters;
            double minD = Math.Max(minTransformersD, minControlHouseD);

            if (plot.width < minW || plot.depth < minD)
            {
                throw new ArgumentException(
                    $"Plot '{plotId}' (substation) is too small ({plot.width} x {plot.depth} m).",
                    nameof(plot));
            }

            AddPerimeterFence(elements, plotId, plot.width, plot.depth);

            // Control house near the south edge.
            AddBox(elements, plotId, SiteElementKinds.ControlHouse,
                SubstationMarginMeters, 0.0, SubstationMarginMeters,
                ControlHouseWidthMeters, ControlHouseHeightMeters, ControlHouseDepthMeters);

            // 2x2 grid of 4 transformers in the northern part of the yard.
            double x0 = SubstationMarginMeters + SubstationTransformerInsetMeters;
            double x1 = plot.width - SubstationMarginMeters - SubstationTransformerInsetMeters - TransformerWidthMeters;
            double zStart = SubstationMarginMeters + ControlHouseDepthMeters + SubstationControlToTransformerGapMeters;
            double zEnd = plot.depth - SubstationMarginMeters - SubstationTransformerInsetMeters - TransformerDepthMeters;
            double[] xs = { x0, x1 };
            double[] zs = { zStart, zEnd };

            int placed = 0;
            for (int row = 0; row < zs.Length && placed < SubstationTransformerCount; row++)
            {
                for (int col = 0; col < xs.Length && placed < SubstationTransformerCount; col++)
                {
                    AddBox(elements, plotId, SiteElementKinds.Transformer,
                        xs[col], 0.0, zs[row],
                        TransformerWidthMeters, TransformerHeightMeters, TransformerDepthMeters);
                    placed++;
                }
            }
        }

        private static void GenerateGeneratorYard(PlotDef plot, List<SiteElementDef> elements)
        {
            string plotId = plot.id ?? "";
            double innerW = plot.width - 2.0 * GeneratorYardSideMarginMeters;
            double innerD = plot.depth - 2.0 * GeneratorYardEndMarginMeters;
            if (innerW < GeneratorContainerWidthMeters || innerD < GeneratorContainerDepthMeters)
            {
                throw new ArgumentException(
                    $"Plot '{plotId}' (generator-yard) is too small ({plot.width} x {plot.depth} m).",
                    nameof(plot));
            }

            AddPerimeterFence(elements, plotId, plot.width, plot.depth);

            int cols = (int)Math.Floor((innerW + GeneratorColGapMeters) / (GeneratorContainerWidthMeters + GeneratorColGapMeters));
            int rows = (int)Math.Floor((innerD + GeneratorRowGapMeters) / (GeneratorContainerDepthMeters + GeneratorRowGapMeters));
            if (cols < 1) cols = 1;
            if (rows < 1) rows = 1;

            int placed = 0;
            for (int r = 0; r < rows && placed < MaxGeneratorContainers; r++)
            {
                double z = GeneratorYardEndMarginMeters + r * (GeneratorContainerDepthMeters + GeneratorRowGapMeters);
                for (int c = 0; c < cols && placed < MaxGeneratorContainers; c++)
                {
                    double x = GeneratorYardSideMarginMeters + c * (GeneratorContainerWidthMeters + GeneratorColGapMeters);
                    AddBox(elements, plotId, SiteElementKinds.GeneratorContainer,
                        x, 0.0, z,
                        GeneratorContainerWidthMeters, GeneratorContainerHeightMeters, GeneratorContainerDepthMeters);
                    placed++;
                }
            }
        }

        private static void AddPerimeterFence(List<SiteElementDef> elements, string plotId, double width, double depth)
        {
            // Four non-overlapping segments along the plot boundary.
            AddBox(elements, plotId, SiteElementKinds.Fence, 0.0, 0.0, 0.0, width, FenceHeightMeters, FenceThicknessMeters);
            AddBox(elements, plotId, SiteElementKinds.Fence, 0.0, 0.0, depth - FenceThicknessMeters, width, FenceHeightMeters, FenceThicknessMeters);
            double sideDepth = depth - 2.0 * FenceThicknessMeters;
            if (sideDepth > 0.0)
            {
                AddBox(elements, plotId, SiteElementKinds.Fence, 0.0, 0.0, FenceThicknessMeters, FenceThicknessMeters, FenceHeightMeters, sideDepth);
                AddBox(elements, plotId, SiteElementKinds.Fence, width - FenceThicknessMeters, 0.0, FenceThicknessMeters, FenceThicknessMeters, FenceHeightMeters, sideDepth);
            }
        }

        private static void AddOrientedBox(
            List<SiteElementDef> elements,
            string plotId,
            string kind,
            bool xMajor,
            double along,
            double across,
            double alongSize,
            double acrossSize,
            double height)
        {
            AddBox(elements, plotId, kind,
                xMajor ? along : across,
                0.0,
                xMajor ? across : along,
                xMajor ? alongSize : acrossSize,
                height,
                xMajor ? acrossSize : alongSize);
        }

        private static void AddBox(
            List<SiteElementDef> elements,
            string plotId,
            string kind,
            double x,
            double y,
            double z,
            double width,
            double height,
            double depth)
        {
            elements.Add(new SiteElementDef
            {
                plotId = plotId,
                kind = kind,
                x = x,
                y = y,
                z = z,
                width = width,
                height = height,
                depth = depth
            });
        }
    }
}
