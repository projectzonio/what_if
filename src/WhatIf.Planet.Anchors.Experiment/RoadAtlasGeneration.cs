using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    sealed class AtlasTotals
    {
        public long Cells { get; set; }
        public long Settlements { get; set; }
        public long Corridors { get; set; }
        public long Segments { get; set; }
        public long Unrouted { get; set; }
        public long CrossFaceCorridors { get; set; }
        public long StreetEdges { get; set; }
        public long Samples { get; set; }
        public long ProfileJumps { get; set; }
        public double MaxProfileJumpM { get; set; }
        public double CorridorM { get; set; }
        public double StreetM { get; set; }
        public double Km => (CorridorM + StreetM) / 1000;

        public void Add(AtlasTotals other)
        {
            Cells += other.Cells;
            Settlements += other.Settlements;
            Corridors += other.Corridors;
            Segments += other.Segments;
            Unrouted += other.Unrouted;
            CrossFaceCorridors += other.CrossFaceCorridors;
            StreetEdges += other.StreetEdges;
            Samples += other.Samples;
            ProfileJumps += other.ProfileJumps;
            MaxProfileJumpM = Math.Max(MaxProfileJumpM, other.MaxProfileJumpM);
            CorridorM += other.CorridorM;
            StreetM += other.StreetM;
        }
    }

    sealed class RoadAtlasAudit
    {
        readonly RegionId shard;
        readonly HashSet<int> streets = new HashSet<int>();
        ulong owner, partner;
        int nextSegment;
        Sample end;
        public AtlasTotals Totals { get; } = new AtlasTotals();
        public HashSet<int> Tiles { get; } = new HashSet<int>();

        public RoadAtlasAudit(RegionId shard)
        {
            this.shard = shard;
            Totals.Cells = CandidateCells(shard.Level);
        }

        public static int CandidateCells(int level) => AnchorParams.Level.Sum(l => 1 << (2 * (l - level)));
        static int Face(ulong id) => (int)(id >> 44 & 15);

        public static bool Owns(RegionId shard, ulong id)
        {
            int level = (int)(id >> 48);
            if (Array.IndexOf(AnchorParams.Level, level) < 0 || Face(id) != shard.Face) return false;
            int shift = level - shard.Level;
            int row = (int)(id >> 22 & 0x3fffff), col = (int)(id & 0x3fffff);
            return shift >= 0 && (row >> shift) == shard.Row && (col >> shift) == shard.Col;
        }

        public void Record(AtlasRecord record, bool index = true)
        {
            if (record is AtlasSettlement settlement)
            {
                if (settlement.Id <= owner || !Owns(shard, settlement.Id)
                    || (byte)settlement.Class >= AnchorParams.Level.Length
                    || AnchorParams.Level[(int)settlement.Class] != (int)(settlement.Id >> 48))
                    throw new InvalidDataException($"Duplicate or misplaced settlement {settlement.Id}.");
                owner = settlement.Id;
                partner = 0;
                nextSegment = 0;
                streets.Clear();
                Totals.Settlements++;
                return;
            }

            if (owner == 0 || record.Owner != owner) throw new InvalidDataException("Missing record owner.");
            switch (record)
            {
                case AtlasUnrouted u:
                    StartLink(u.B);
                    Totals.Unrouted++;
                    break;
                case AtlasCorridor c:
                    if (c.Segment == 0)
                    {
                        StartLink(c.B);
                        Totals.Corridors++;
                        if (Face(owner) != Face(c.B)) Totals.CrossFaceCorridors++;
                    }
                    if (partner != c.B || nextSegment != c.Segment)
                        throw new InvalidDataException("Corridor segments are unordered or repeated.");
                    if (c.Points.Length < 2) throw new InvalidDataException("Corridor segment has fewer than two points.");
                    if (nextSegment > 0)
                    {
                        if (end.X != c.Points[0].X || end.Z != c.Points[0].Z)
                            throw new InvalidDataException("Corridor profiles do not meet in plan.");
                        double jump = Math.Abs(end.Y - c.Points[0].Y);
                        if (jump > 1e-6)
                        {
                            Totals.ProfileJumps++;
                            Totals.MaxProfileJumpM = Math.Max(Totals.MaxProfileJumpM, jump);
                        }
                    }
                    end = c.Points[^1];
                    nextSegment++;
                    Totals.Segments++;
                    Totals.CorridorM += c.Length;
                    break;
                case AtlasStreet s:
                    if (!streets.Add(s.Edge)) throw new InvalidDataException($"Duplicate edge {s.Edge} in settlement {owner}.");
                    Totals.StreetEdges++;
                    Totals.StreetM += s.Length;
                    break;
            }
            if (record is AtlasAxis axis)
            {
                if (!double.IsFinite(axis.Length) || axis.Length < 0 || axis.Points.Length < 2
                    || axis.Points.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Z) || !double.IsFinite(p.Y)))
                    throw new InvalidDataException($"Invalid axis in settlement {owner}.");
                Totals.Samples += axis.Points.Length;
                if (index) AddTiles(axis.Chart, axis.Points, Tiles);
            }
        }

        void StartLink(ulong b)
        {
            if (b <= owner || b <= partner) throw new InvalidDataException("Link IDs must be unique and sorted by partner.");
            partner = b;
            nextSegment = 0;
        }
    }

    static class RoadAtlasGeneration
    {
        static AtlasFrame Basis(Chart chart) => new AtlasFrame(chart.C, chart.E, chart.N);

        public static void Write(BinaryWriter writer, AtlasIdentity identity, RegionId shard, RoadAtlasAudit audit)
        {
            Generate(identity, shard, record =>
            {
                audit.Record(record);
                RoadAtlasRecords.Write(writer, record);
            });
            writer.Write((byte)0);
        }

        public static List<Settlement> Settlements(AnchorWorld world, RegionId shard)
        {
            var field = world.Field;
            var settlements = new List<Settlement>();
            int cells = 0;
            foreach (int level in AnchorParams.Level)
            {
                int side = 1 << (level - shard.Level);
                for (int r = shard.Row * side; r < (shard.Row + 1) * side; r++)
                    for (int c = shard.Col * side; c < (shard.Col + 1) * side; c++)
                    {
                        var s = field.Cell(new RegionId(shard.Face, level, r, c));
                        if (s != null) settlements.Add(s);
                        cells++;
                    }
            }
            if (cells != RoadAtlasAudit.CandidateCells(shard.Level)) throw new InvalidDataException("Unexpected number of evaluated cells.");
            return settlements;
        }

        public static void Generate(AtlasIdentity identity, RegionId shard, Action<AtlasRecord> emit)
        {
            var world = new AnchorWorld(identity.Seed, Enum.Parse<PlanetTerrainProfile>(identity.Profile)) { KeepRoadGraphs = true };
            if (world.Rules.Sha256 != identity.Rules) throw new InvalidDataException("Loaded WorldRules changed.");
            foreach (var s in Settlements(world, shard).OrderBy(s => s.Id))
            {
                try
                {
                    var town = world.World(s);
                    if (!town.Ok || town.Roads == null)
                        throw new InvalidDataException(town.Failed ?? "No road graph.");
                    AtlasFrame frame = Basis(town.Chart);
                    emit(new AtlasSettlement(s.Id, s.Class, frame));
                    foreach (var edge in town.Roads.Edges)
                    {
                        var points = new Sample[edge.Pts.Length];
                        for (int k = 0; k < points.Length; k++) points[k] = new Sample(edge.Pts[k].X, edge.Pts[k].Z, edge.H[k]);
                        emit(new AtlasStreet(s.Id, edge.Id, edge.A, edge.B, edge.Class, edge.Span,
                            edge.Layer, edge.WidthM, edge.Oneway, frame, edge.LengthM, points));
                    }
                    world.Forget(s.Id);
                    foreach (var link in world.Field.LinksOf(s).Where(l => l.A.Id == s.Id))
                    {
                        var route = world.Route(link);
                        if (route == null) emit(new AtlasUnrouted(s.Id, link.B.Id, link.Layer));
                        else foreach (var axis in Axes(route)) emit(axis);
                    }
                }
                catch (Exception e) when (e is InvalidDataException or ArgumentException or InvalidOperationException or ArithmeticException)
                {
                    throw new InvalidDataException($"Settlement {s.Id} ({s.Cell}): {e.Message}", e);
                }
            }
        }

        static IEnumerable<AtlasCorridor> Axes(RoutedLink route)
        {
            var c = route.C;
            for (int i = 0; i < route.SegmentCount; i++)
            {
                var segment = route.Seg(i);
                var points = new Sample[segment.I1 - segment.I0 + 1];
                double length = 0;
                for (int k = 0; k < points.Length; k++)
                {
                    int station = segment.I0 + k;
                    points[k] = new Sample(c.X[station], c.Z[station], segment.Y[k]);
                    if (k > 0)
                    {
                        double dx = points[k].X - points[k - 1].X, dz = points[k].Z - points[k - 1].Z;
                        length += Math.Sqrt(dx * dx + dz * dz);
                    }
                }
                yield return new AtlasCorridor(c.Link.A.Id, c.Link.B.Id, c.Link.Layer, c.Link.RoadClass, i,
                    2 * route.HalfWidthM, Basis(c.Chart), segment.Bridges?.ToArray(), length, points);
            }
        }
    }
}
