using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using WhatIf.Planet;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasFiles;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    sealed record PackedBlock(long Offset, int Bytes, int DecodedBytes, string Sha256, int[] Tiles, string[] Ids);
    sealed record PackedIndex(AtlasIdentity Identity, int Level, int Number, AtlasTotals Totals, PackedBlock[] Blocks);
    sealed record PackedSegment(int Number, long Bytes, int IndexBytes, string Sha256, AtlasTotals Totals, int[] Tiles);
    sealed record PreparedRoad(int Ordinal, AtlasRecord Record, int[] Tiles);
    sealed record RoadFragment(int Ordinal, int Start, int Samples, AtlasRecord Record);
    sealed record EncodedBlock(byte[] Bytes, int DecodedBytes, int[] Tiles, string[] Ids);

    sealed class RoadAtlasReadStats
    {
        public long IndexBytes { get; set; }
        public long ManifestBytes { get; set; }
        public long PayloadBytes { get; set; }
        public long DecodedBytes { get; set; }
        public int Blocks { get; set; }
    }

    static class RoadAtlasPacked
    {
        public const int Target = 128 * 1024;
        public const int Limit = 256 * 1024;
        const int ChunkInputBytes = 320 * 1024;

        public static string Id(AtlasRecord record) => record switch
        {
            AtlasCorridor c => FormattableString.Invariant($"c:{c.A}:{c.B}:{c.Segment}"),
            AtlasStreet s => FormattableString.Invariant($"s:{s.Settlement}:{s.Edge}"),
            AtlasSettlement s => FormattableString.Invariant($"t:{s.Id}"),
            AtlasUnrouted u => FormattableString.Invariant($"u:{u.A}:{u.B}"),
            _ => throw new InvalidDataException("Record has no stable ID.")
        };

        public static Sample[] Points(AtlasAxis axis) => axis.Points.Select(p =>
            new Sample(RoadAtlasRecords.Metres(RoadAtlasRecords.Centimetres(p.X)),
                RoadAtlasRecords.Metres(RoadAtlasRecords.Centimetres(p.Z)),
                RoadAtlasRecords.Metres(RoadAtlasRecords.Centimetres(p.Y)))).ToArray();

        public static AtlasAxis WithPoints(AtlasAxis axis, Sample[] points) => axis switch
        {
            AtlasCorridor c => c with { Points = points },
            AtlasStreet s => s with { Points = points },
            _ => throw new InvalidDataException("Unknown profile.")
        };

        public static int[] TileSet(AtlasFrame chart, Sample[] points)
        {
            var tiles = new HashSet<int>();
            AddTiles(chart, points, tiles);
            return tiles.Order().ToArray();
        }

        public static (AtlasTotals, PreparedRoad[]) Prepare(RegionId shard, IEnumerable<AtlasRecord> records)
        {
            var audit = new RoadAtlasAudit(shard);
            var prepared = new List<PreparedRoad>();
            foreach (var r in records)
            {
                audit.Record(r, index: false);
                int[] tiles = r is AtlasAxis a ? TileSet(a.Chart, a.Points) : Array.Empty<int>();
                prepared.Add(new PreparedRoad(prepared.Count, r, tiles));
            }
            return (audit.Totals, prepared.ToArray());
        }

        record Entry(string Id, byte[] Data);

        public static IEnumerable<EncodedBlock> Encode(PreparedRoad[] prepared, int target = Target)
        {
            // Every profile in a block touches exactly the same L8 cells. A spill
            // into a neighbouring cell does not force a read of its owner's streets.
            foreach (var group in prepared.GroupBy(r => string.Join(",", r.Tiles), StringComparer.Ordinal))
            {
                int[] tiles = group.First().Tiles;
                var chunk = new List<Entry>();
                int rawBytes = 0;
                foreach (var road in group)
                {
                    foreach (var entry in EncodeRoad(road.Ordinal, road.Record, 0,
                        road.Record is AtlasAxis a ? a.Points.Length : 0, target))
                    {
                        if (rawBytes + entry.Data.Length > ChunkInputBytes && chunk.Count > 0)
                        {
                            foreach (var block in Pack(chunk, tiles, target)) yield return block;
                            chunk.Clear();
                            rawBytes = 0;
                        }
                        chunk.Add(entry);
                        rawBytes += entry.Data.Length;
                    }
                }
                if (chunk.Count > 0)
                    foreach (var block in Pack(chunk, tiles, target)) yield return block;
            }
        }

        static IEnumerable<Entry> EncodeRoad(int ordinal, AtlasRecord record, int start, int samples, int target)
        {
            using var raw = new MemoryStream();
            using var w = new BinaryWriter(raw);
            w.Write7BitEncodedInt(ordinal);
            w.Write7BitEncodedInt(start);
            w.Write7BitEncodedInt(samples);
            RoadAtlasRecords.Write(w, record, centimetres: true, independent: true);
            var entry = new Entry(Id(record), raw.ToArray());
            if (entry.Data.Length <= target / 2 || Compress(new[] { entry }).Length <= target)
            {
                yield return entry;
                yield break;
            }
            if (record is not AtlasAxis axis || axis.Points.Length < 4)
                throw new InvalidDataException("A record cannot fit in an independent block.");
            int mid = axis.Points.Length / 2;
            foreach (var part in EncodeRoad(ordinal, WithPoints(axis, axis.Points[..mid]), start, samples, target))
                yield return part;
            foreach (var part in EncodeRoad(ordinal, WithPoints(axis, axis.Points[mid..]), start + mid, samples, target))
                yield return part;
        }

        static byte[] Compress(IReadOnlyCollection<Entry> entries)
        {
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            using (var w = new BinaryWriter(gzip))
            {
                w.Write(entries.Count);
                foreach (var entry in entries) w.Write(entry.Data);
            }
            return buffer.ToArray();
        }

        static IEnumerable<EncodedBlock> Pack(List<Entry> entries, int[] tiles, int target)
        {
            byte[] compressed = Compress(entries);
            if (compressed.Length <= target)
            {
                yield return new EncodedBlock(compressed, sizeof(int) + entries.Sum(e => e.Data.Length), tiles,
                    entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).ToArray());
                yield break;
            }
            Require(entries.Count > 1, "Block exceeds the target after splitting profiles.");
            int middle = entries.Count / 2;
            foreach (var block in Pack(entries.GetRange(0, middle), tiles, target)) yield return block;
            foreach (var block in Pack(entries.GetRange(middle, entries.Count - middle), tiles, target)) yield return block;
        }

        public static PackedBlock Describe(EncodedBlock block, long offset) => new PackedBlock(offset,
            block.Bytes.Length, block.DecodedBytes, Convert.ToHexString(SHA256.HashData(block.Bytes)), block.Tiles, block.Ids);

        public static AtlasRecord[] Read(Stream file, IEnumerable<PackedBlock> selection, RoadAtlasReadStats stats, string id = null)
        {
            var fragments = new List<RoadFragment>();
            foreach (var block in selection)
            {
                stats.Blocks++;
                stats.PayloadBytes += block.Bytes;
                var decoded = DecodeBlock(file, 0, new AtlasBlock(0, block.Offset, block.Bytes, block.Sha256, null));
                stats.DecodedBytes += decoded.Length;
                Require(decoded.Length == block.DecodedBytes, "Decoded block size differs from index.");
                using var r = new BinaryReader(new MemoryStream(decoded));
                int count = r.ReadInt32();
                Require(count > 0 && count <= decoded.Length / 8, "Invalid record count.");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    int ordinal = r.Read7BitEncodedInt(), start = r.Read7BitEncodedInt(), samples = r.Read7BitEncodedInt();
                    var record = RoadAtlasRecords.ReadRecord(r, r.ReadByte(), default, centimetres: true);
                    string actual = Id(record);
                    ids.Add(actual);
                    if (id == null || id == actual)
                        fragments.Add(new RoadFragment(ordinal, start, samples, record));
                }
                Require(r.BaseStream.Position == r.BaseStream.Length && ids.SetEquals(block.Ids),
                    "Block contents differ from ID index.");
            }
            return fragments.GroupBy(f => f.Ordinal).OrderBy(g => g.Key).Select(Reassemble).ToArray();
        }

        static AtlasRecord Reassemble(IEnumerable<RoadFragment> fragments)
        {
            var ordered = fragments.OrderBy(f => f.Start).ToArray();
            var first = ordered[0];
            Require(first.Ordinal >= 0 && first.Start == 0, "Profile is missing its first fragment.");
            if (first.Record is not AtlasAxis axis)
            {
                Require(ordered.Length == 1 && first.Samples == 0, "Invalid non-profile record.");
                return first.Record;
            }
            Require(first.Samples >= 2 && first.Samples <= 10_000_000, "Invalid reassembled sample count.");
            if (ordered.Length == 1 && first.Samples == axis.Points.Length) return axis;
            var points = new Sample[first.Samples];
            int next = 0;
            foreach (var f in ordered)
            {
                Require(f.Record is AtlasAxis && f.Samples == first.Samples && f.Start == next,
                    "Missing or out-of-order profile fragment.");
                var part = (AtlasAxis)f.Record;
                Require(Id(part) == Id(axis) && part.Chart == axis.Chart && part.Length == axis.Length
                    && part.Points.Length <= points.Length - next, "Mismatched profile fragment.");
                part.Points.CopyTo(points, next);
                next += part.Points.Length;
            }
            Require(next == points.Length, "Profile is missing its last fragment.");
            return WithPoints(axis, points);
        }

        public static void VerifyRecords(RegionId shard, PackedIndex index, Stream file)
        {
            var audit = new RoadAtlasAudit(shard);
            var records = Read(file, index.Blocks, new RoadAtlasReadStats());
            foreach (var r in records) audit.Record(r, index: false);
            var expected = index.Totals;
            // The source jump heights are in the manifest; centimetres can coalesce
            // tiny jumps or change their magnitude by up to one centimetre.
            Require(Math.Abs(audit.Totals.MaxProfileJumpM - expected.MaxProfileJumpM) <= 0.010001,
                "Profile jump audit failed.");
            audit.Totals.ProfileJumps = expected.ProfileJumps;
            audit.Totals.MaxProfileJumpM = expected.MaxProfileJumpM;
            Require(JsonSerializer.Serialize(audit.Totals) == JsonSerializer.Serialize(expected), "Segment totals differ from records.");
        }

        public static int OwnerShard(string id, int level)
        {
            var fields = id.Split(':');
            if (fields.Length < 2 || !ulong.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out ulong owner))
                throw new ArgumentException("Use a stable t:, s:, c: or u: record ID.");
            int shift = (int)(owner >> 48) - level, face = (int)(owner >> 44 & 15);
            if (shift < 0 || shift > 4 || face > 5) throw new ArgumentException("Invalid settlement ID.");
            int row = (int)(owner >> 22 & 0x3fffff) >> shift, col = (int)(owner & 0x3fffff) >> shift;
            if (row >= 1 << level || col >= 1 << level) throw new ArgumentException("Invalid settlement ID coordinates.");
            return Number(new RegionId(face, level, row, col));
        }
    }
}
