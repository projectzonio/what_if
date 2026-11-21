using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using WhatIf.Planet;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlas;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasFiles;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    static partial class RoadAtlasPilot
    {
        sealed record ReadResult(string operation, string address, string state, string[] coverage, long records,
            long foreign, long otherFace, long unrouted, double lengthM, RoadAtlasReadStats io);

        static int[] Owners(RegionId tile, int level)
        {
            if (tile.Level >= level)
            {
                int shift = tile.Level - level;
                return new[] { Number(new RegionId(tile.Face, level, tile.Row >> shift, tile.Col >> shift)) };
            }
            int side = 1 << (level - tile.Level);
            return (from r in Enumerable.Range(tile.Row * side, side)
                    from c in Enumerable.Range(tile.Col * side, side)
                    select Number(new RegionId(tile.Face, level, r, c))).ToArray();
        }

        static (ReadResult, AtlasRecord[]) Report(string operation, string address, RegionId tile,
            string[] coverage, RoadAtlasReadStats stats, IEnumerable<AtlasRecord> records)
        {
            var result = records.ToArray();
            long foreign = operation == "query" ? result.Count(r => !RoadAtlasAudit.Owns(tile, r.Owner)) : 0;
            long otherFace = operation == "query" ? result.Count(r => (int)(r.Owner >> 44 & 15) != tile.Face) : 0;
            long unrouted = result.Count(r => r is AtlasUnrouted);
            string state = result.Length == 0 ? operation == "id" && coverage[0] == "closed" ? "not-found" : "no-records"
                : unrouted == result.Length ? "unrouted" : "present";
            return (new ReadResult(operation, address, state, coverage, result.LongLength, foreign, otherFace,
                unrouted, result.OfType<AtlasAxis>().Sum(a => a.Length), stats), result);
        }

        static (ReadResult, AtlasRecord[]) ReadAB(string path, string op, string address)
        {
            using var file = ReadFile(path);
            var index = ReadIndex(file);
            long dataStart = file.Position;
            bool query = op == "query", byId = op == "id";
            int level = query ? index.SpatialLevel : index.Level;
            var tile = byId ? Address(level, RoadAtlasPacked.OwnerShard(address, level)) : ParseAddress(address, level);
            int n = Number(tile);
            var blocks = index.Blocks.ToDictionary(b => b.Number);
            var coverage = Owners(tile, index.Level).Select(owner => blocks.TryGetValue(owner, out var block)
                ? block.Totals.Settlements == 0 ? "empty" : "closed"
                : Array.BinarySearch(index.Coverage.ErrorParts, owner) >= 0 ? "error" : "missing").ToArray();
            var selection = query ? index.Tiles.TryGetValue(n, out var found) ? found.Select(i => index.Blocks[i])
                    : Array.Empty<AtlasBlock>()
                : blocks.TryGetValue(n, out var own) ? new[] { own } : Array.Empty<AtlasBlock>();
            var stats = new RoadAtlasReadStats { IndexBytes = dataStart };
            var result = new List<AtlasRecord>();
            foreach (var block in selection)
            {
                stats.Blocks++;
                stats.PayloadBytes += block.Bytes;
                SortedDictionary<int, int[]> overrides = null;
                index.SourceTiles?.TryGetValue(block.Number, out overrides);
                int ordinal = 0;
                foreach (var r in ReadBlock(file, dataStart, block, index.Identity.Format == 2, b => stats.DecodedBytes += b))
                {
                    int current = ordinal++;
                    if (query && (r is not AtlasAxis a || !(overrides != null && overrides.TryGetValue(current, out var original)
                        ? Array.BinarySearch(original, n) >= 0 : Touches(a.Chart, a.Points, tile)))) continue;
                    if (!byId || RoadAtlasPacked.Id(r) == address) result.Add(r);
                }
            }
            return Report(op, address, tile, coverage, stats, result);
        }

        static (ReadResult, AtlasRecord[]) ReadD(string folder, PackedManifest manifest, long manifestBytes, string op, string address)
        {
            bool query = op == "query", byId = op == "id";
            int level = query ? manifest.SpatialLevel : manifest.Level;
            var tile = byId ? Address(level, RoadAtlasPacked.OwnerShard(address, level)) : ParseAddress(address, level);
            int n = Number(tile);
            var coverage = Owners(tile, manifest.Level).Select(manifest.State).ToArray();
            var selection = query ? manifest.Segments.Values.Where(s => Array.BinarySearch(s.Tiles, n) >= 0)
                : manifest.Segments.TryGetValue(n, out var own) ? new[] { own } : Array.Empty<PackedSegment>();
            var stats = new RoadAtlasReadStats { ManifestBytes = manifestBytes };
            var result = selection.SelectMany(s => RoadAtlasSegments.Read(folder, manifest, s, stats,
                query ? n : null, byId ? address : null));
            return Report(op, address, tile, coverage, stats, result);
        }

        static int Read(string path, string op, string address, string[] options)
        {
            if (op is not ("block" or "query" or "id")) throw new ArgumentException("Expected query, block or id.");
            bool hold = false, dump = false;
            int repeat = 1;
            for (int i = 0; i < options.Length; i++)
                switch (options[i])
                {
                    case "--dump": dump = true; break;
                    case "--hold": hold = true; break;
                    case "--repeat" when i + 1 < options.Length: repeat = Int(options[++i], 1, 100); break;
                    default: throw new ArgumentException($"Unknown read option {options[i]}.");
                }
            bool segmented = Directory.Exists(path);
            if (hold && (!segmented || repeat != 1)) throw new ArgumentException("Hold one D manifest snapshot.");
            if (hold)
            {
                var watch = Stopwatch.StartNew();
                using var file = RoadAtlasSegments.OpenManifest(path);
                var manifest = RoadAtlasSegments.ReadManifest(file);
                long bytes = file.Length;
                Output(ReadD(path, manifest, bytes, op, address), 0, watch, dump);
                while (Console.ReadLine() == "read")
                    Output(ReadD(path, manifest, bytes, op, address), 1, Stopwatch.StartNew(), dump);
                return 0;
            }

            for (int i = 0; i < repeat; i++)
            {
                var watch = Stopwatch.StartNew();
                if (!segmented)
                {
                    Output(ReadAB(path, op, address), i, watch, dump);
                    continue;
                }
                using var file = RoadAtlasSegments.OpenManifest(path);
                var manifest = RoadAtlasSegments.ReadManifest(file);
                Output(ReadD(path, manifest, file.Length, op, address), i, watch, dump);
            }
            return 0;
        }

        static void Output((ReadResult Result, AtlasRecord[] Records) read, int run, Stopwatch watch, bool dump)
        {
            double elapsedMs = watch.Elapsed.TotalMilliseconds;
            if (dump)
                foreach (var record in read.Records)
                    Print(new { id = RoadAtlasPacked.Id(record), lengthM = (record as AtlasAxis)?.Length, record = record.Json() });
            Print(new { type = "read", run, elapsedMs, read.Result });
        }

        static int Inspect(string folder, bool verify)
        {
            using var file = RoadAtlasSegments.OpenManifest(folder);
            var manifest = RoadAtlasSegments.ReadManifest(file);
            long payloadBytes = 0, indexBytes = file.Length;
            foreach (var segment in manifest.Segments.Values)
            {
                payloadBytes += segment.Bytes;
                indexBytes += segment.IndexBytes;
                if (verify) RoadAtlasSegments.Read(folder, manifest, segment, new RoadAtlasReadStats(), verify: true);
            }
            var coverage = manifest.Coverage();
            Print(new
            {
                type = verify ? "verify-d" : "manifest",
                manifest.Identity,
                manifest.Level,
                manifest.SpatialLevel,
                manifest.Errors,
                segments = manifest.Segments.Count,
                payloadBytes,
                indexBytes,
                manifestBytes = file.Length,
                coverage
            });
            return 0;
        }

        static byte[] RecordBytes(AtlasRecord record, bool centimetres)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            RoadAtlasRecords.Write(writer, record, centimetres, independent: true);
            return stream.ToArray();
        }

        static int Compare(string source, string compact, string folder)
        {
            using var a = ReadFile(source);
            using var b = ReadFile(compact);
            using var manifestFile = RoadAtlasSegments.OpenManifest(folder);
            var ia = ReadIndex(a);
            var ib = ReadIndex(b);
            var manifest = RoadAtlasSegments.ReadManifest(manifestFile);
            long da = a.Position, db = b.Position;
            Require(ia.Identity.Format == 1 && ib.Identity == ia.Identity with { Format = 2 }
                && manifest.Identity == ia.Identity with { Format = RoadAtlasSegments.Version }
                && ia.Level == ib.Level && ia.Level == manifest.Level && ia.Blocks.Select(x => x.Number).SequenceEqual(ib.Blocks.Select(x => x.Number))
                && ia.Blocks.Select(x => x.Number).SequenceEqual(manifest.Segments.Keys)
                && ia.Coverage.ErrorParts.SequenceEqual(ib.Coverage.ErrorParts) && ia.Coverage.ErrorParts.SequenceEqual(manifest.Errors.Keys)
                && ia.Tiles.Count == ib.Tiles.Count && ia.Tiles.All(x => ib.Tiles.TryGetValue(x.Key, out var stored) && stored.SequenceEqual(x.Value)),
                "Source and compact world identities, coverage or owner blocks differ.");

            double maxB = 0, maxD = 0, maxJumpDiff = 0;
            long samples = 0, records = 0, jumps = 0, preserved = 0;
            for (int i = 0; i < ia.Blocks.Length; i++)
            {
                var aa = ReadBlock(a, da, ia.Blocks[i]).ToArray();
                var bb = ReadBlock(b, db, ib.Blocks[i], centimetres: true).ToArray();
                var dd = RoadAtlasSegments.Read(folder, manifest, manifest.Segments[ia.Blocks[i].Number], new RoadAtlasReadStats());
                Require(aa.Length == bb.Length && aa.Length == dd.Length, "Record counts differ.");
                AtlasCorridor previousA = null, previousD = null;
                for (int j = 0; j < aa.Length; j++)
                {
                    var expected = RecordBytes(aa[j], true);
                    Require(expected.AsSpan().SequenceEqual(RecordBytes(bb[j], true))
                        && expected.AsSpan().SequenceEqual(RecordBytes(dd[j], true)), "Record order, points or metadata differ.");
                    records++;
                    if (aa[j] is not AtlasAxis axis) continue;
                    CheckPoints(axis, (AtlasAxis)bb[j], ref maxB);
                    CheckPoints(axis, (AtlasAxis)dd[j], ref maxD);
                    samples += axis.Points.Length;
                    if (axis is not AtlasCorridor c) continue;
                    var d = (AtlasCorridor)dd[j];
                    if (c.Segment > 0)
                    {
                        double original = c.Points[0].Y - previousA.Points[^1].Y;
                        double encoded = d.Points[0].Y - previousD.Points[^1].Y;
                        if (Math.Abs(original) > 1e-6)
                        {
                            jumps++;
                            if (Math.Sign(original) == Math.Sign(encoded)) preserved++;
                            maxJumpDiff = Math.Max(maxJumpDiff, Math.Abs(original - encoded));
                        }
                    }
                    previousA = c;
                    previousD = d;
                }
            }
            Require(Math.Max(maxB, maxD) <= 0.00867, "3D centimetre error exceeds 8.67 mm.");
            Require(preserved == jumps, "A source profile jump was lost.");
            Print(new
            {
                type = "compare",
                records,
                samples,
                maxBmm = 1000 * maxB,
                maxDmm = 1000 * maxD,
                sourceJumps = jumps,
                preservedJumps = preserved,
                maxJumpDifferenceMm = 1000 * maxJumpDiff
            });
            return 0;
        }

        static void CheckPoints(AtlasAxis source, AtlasAxis compact, ref double max)
        {
            Require(source.Points.Length == compact.Points.Length, "Profile sample count changed.");
            for (int i = 0; i < source.Points.Length; i++)
            {
                Sample a = source.Points[i], b = compact.Points[i];
                double x = a.X - b.X, y = a.Y - b.Y, z = a.Z - b.Z;
                max = Math.Max(max, Math.Sqrt(x * x + y * y + z * z));
            }
        }

        static int SplitCheck()
        {
            var random = new Random(212);
            var points = Enumerable.Range(0, 130_000).Select(_ => new Sample(
                random.Next(-1000000, 1000001), random.Next(-1000000, 1000001), random.Next(-1000000, 1000001))).ToArray();
            var chart = new AtlasFrame(new Vec3(1, 0, 0), new Vec3(0, 1, 0), new Vec3(0, 0, 1));
            var street = new AtlasStreet(3096224743817216UL, 42, 11, 12, "fixture", "bridge", 1, 8.0, true, chart, 4321, points);
            int[] tiles = { 0, 1, 2 };
            var blocks = RoadAtlasPacked.Encode(new[] { new PreparedRoad(0, street, tiles) }).ToArray();
            using var file = new MemoryStream();
            var descriptors = new List<PackedBlock>();
            foreach (var b in blocks)
            {
                descriptors.Add(RoadAtlasPacked.Describe(b, file.Position));
                file.Write(b.Bytes);
            }
            var read = RoadAtlasPacked.Read(file, descriptors, new RoadAtlasReadStats(), RoadAtlasPacked.Id(street));
            Require(blocks.Length > 1 && blocks.All(b => b.Bytes.Length <= RoadAtlasPacked.Limit && b.Tiles.SequenceEqual(tiles))
                && read.Length == 1 && RecordBytes(street, true).AsSpan().SequenceEqual(RecordBytes(read[0], true)),
                "Oversized profile did not reassemble exactly once.");

            // A 4 mm offset from a closed cell edge rounds onto that edge.
            // The packed lookup must follow the source side of the boundary.
            var nearEdge = street with { Points = new[] { new Sample(0.004, 100, 0), new Sample(0.004, 150, 0) } };
            int[] sourceTiles = RoadAtlasPacked.TileSet(chart, nearEdge.Points);
            int[] roundedTiles = RoadAtlasPacked.TileSet(chart, RoadAtlasPacked.Points(nearEdge));
            var edgeBlock = RoadAtlasPacked.Encode(new[] { new PreparedRoad(0, nearEdge, sourceTiles) }).Single();
            Require(sourceTiles.Length == 1 && roundedTiles.Length == 2 && edgeBlock.Tiles.SequenceEqual(sourceTiles),
                "Packed cell membership followed quantized points.");
            Print(new
            {
                type = "split-check",
                count = read.Length,
                samples = points.Length,
                blocks = blocks.Length,
                maxBlockBytes = blocks.Max(b => b.Bytes.Length),
                sourceTiles,
                roundedTiles,
                packedTiles = edgeBlock.Tiles
            });
            return 0;
        }
    }
}
