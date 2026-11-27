using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlas;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasFiles;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    static partial class RoadAtlasPilot
    {
        public static int Run(string[] args)
        {
            switch (args.FirstOrDefault())
            {
                case "b" when args.Length == 3:
                    return Transcode(args[1], args[2]);
                case "import" when args.Length >= 3:
                    return Import(args[1], args[2], args[3..]);
                case "generate" when args.Length >= 7:
                    return Generate(args);
                case "census" when args.Length >= 5:
                    return Census(args);
                case "read" when args.Length >= 4:
                    return Read(args[1], args[2], args[3], args[4..]);
                case "manifest" when args.Length == 2:
                case "verify-d" when args.Length == 2:
                    return Inspect(args[1], args[0] == "verify-d");
                case "compare" when args.Length == 4:
                    return Compare(args[1], args[2], args[3]);
                case "split-check" when args.Length == 1:
                    return SplitCheck();
                default:
                    Console.WriteLine("""
                        road-atlas pilot b <atlas-A> <atlas-B>
                        road-atlas pilot import <atlas-A> <directory-D> [address ...] [--pause-before-manifest]
                        road-atlas pilot generate <directory-D> <seed> <V1|V2> <level> <jobs:1..2> <address>...
                        road-atlas pilot census <seed> <V1|V2> <level> <address>...
                        road-atlas pilot read <atlas-A|atlas-B|directory-D> <query|block|id> <address|stable-id> [--dump] [--repeat N] [--hold]
                        road-atlas pilot manifest <directory-D>
                        road-atlas pilot verify-d <directory-D>
                        road-atlas pilot compare <atlas-A> <atlas-B> <directory-D>
                        road-atlas pilot split-check
                        """);
                    return args.Length == 0 || args[0] == "--help" ? 0 : 2;
            }
        }

        static int Transcode(string source, string destination)
        {
            using var input = ReadFile(source);
            var index = ReadIndex(input);
            Require(index.Identity.Format == AtlasIdentity.Version, "Expected an RAA1 reference.");
            long dataStart = input.Position;
            // On this six-shard pilot the compact payload fits in memory. Write
            // the original owner-block layout with the centimetre codec.
            var blocks = new List<AtlasBlock>();
            var payloads = new List<byte[]>();
            var changes = new SortedDictionary<int, SortedDictionary<int, int[]>>();
            long offset = 0;
            foreach (var block in index.Blocks)
            {
                using var buffer = new MemoryStream();
                using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                using (var w = new BinaryWriter(gzip))
                {
                    int ordinal = 0;
                    foreach (var r in ReadBlock(input, dataStart, block))
                    {
                        if (r is AtlasAxis axis)
                        {
                            var original = RoadAtlasPacked.TileSet(axis.Chart, axis.Points);
                            var rounded = RoadAtlasPacked.TileSet(axis.Chart, RoadAtlasPacked.Points(axis));
                            if (!original.SequenceEqual(rounded))
                            {
                                if (!changes.TryGetValue(block.Number, out var changed))
                                    changes[block.Number] = changed = new SortedDictionary<int, int[]>();
                                changed.Add(ordinal, original);
                            }
                        }
                        RoadAtlasRecords.Write(w, r, centimetres: true);
                        ordinal++;
                    }
                    w.Write((byte)0);
                }
                var bytes = buffer.ToArray();
                payloads.Add(bytes);
                blocks.Add(block with
                {
                    Offset = offset,
                    Bytes = bytes.Length,
                    Sha256 = Convert.ToHexString(SHA256.HashData(bytes))
                });
                offset += bytes.Length;
            }
            var compact = index with
            {
                Identity = index.Identity with { Format = 2 },
                Blocks = blocks.ToArray(),
                Coverage = Coverage(index.Level, blocks, index.Coverage.ErrorParts),
                SourceTiles = changes.Count > 0 ? changes : null
            };
            string temporary = destination + ".partial";
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                WriteIndex(output, compact);
                foreach (byte[] bytes in payloads) output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination);
            Print(new
            {
                variant = "B",
                bytes = new FileInfo(destination).Length,
                blocks = blocks.Count,
                sourceMembershipOverrides = changes.Values.Sum(c => c.Count)
            });
            return 0;
        }

        static bool Reuse(RoadAtlasSegments.Writer writer, int number, RegionId shard)
        {
            var segment = writer.Reuse(number, out bool published);
            if (segment == null) return false;
            if (!published) writer.Publish(number, segment);
            Print(new
            {
                type = "part",
                shard = shard.ToString(),
                state = published ? "reused" : "recovered",
                segment.Bytes,
                segment.IndexBytes,
                segment.Sha256
            });
            return true;
        }

        static int Import(string source, string folder, string[] args)
        {
            using var input = ReadFile(source);
            var index = ReadIndex(input);
            Require(index.Identity.Format == AtlasIdentity.Version, "Use the unquantized reference for the spatial index.");
            long dataStart = input.Position;
            bool pause = args.Contains("--pause-before-manifest");
            var selected = args.Where(s => s != "--pause-before-manifest").Select(s => Number(ParseAddress(s, index.Level))).ToHashSet();
            var available = index.Blocks.Select(b => b.Number).Concat(index.Coverage.ErrorParts).ToHashSet();
            if (!selected.IsSubsetOf(available) || (pause && selected.Count != 1))
                throw new ArgumentException("Select stored addresses. Paused import requires one address.");
            using var writer = new RoadAtlasSegments.Writer(folder, index.Identity with { Format = RoadAtlasSegments.Version },
                index.Level, pause);
            foreach (var block in index.Blocks.Where(b => selected.Count == 0 || selected.Contains(b.Number)))
            {
                var shard = Address(index.Level, block.Number);
                if (Reuse(writer, block.Number, shard)) continue;
                var (totals, prepared) = RoadAtlasPacked.Prepare(shard, ReadBlock(input, dataStart, block));
                var result = writer.Write(shard, totals, prepared);
                writer.Publish(block.Number, result.Segment);
                Print(new
                {
                    type = "part",
                    shard = shard.ToString(),
                    state = writer.Manifest.State(block.Number),
                    result.Segment.Bytes,
                    result.Segment.IndexBytes,
                    result.Segment.Sha256
                });
            }
            foreach (int n in index.Coverage.ErrorParts.Where(n => selected.Count == 0 || selected.Contains(n)))
                writer.Publish(n, null, "Source RAA1 export recorded a batch error.");
            Print(new { type = "import", writer.BytesWritten });
            return 0;
        }

        static AtlasIdentity Identity(string seed, string profile)
        {
            if (!ulong.TryParse(seed, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out ulong value) || (profile != "V1" && profile != "V2"))
                throw new ArgumentException("Expected an unsigned seed and profile V1 or V2.");
            return AtlasIdentity.Current(value, Enum.Parse<PlanetTerrainProfile>(profile)) with { Format = RoadAtlasSegments.Version };
        }

        static int Census(string[] args)
        {
            var identity = Identity(args[1], args[2]);
            int level = Int(args[3], MinLevel, MaxLevel);
            var world = new AnchorWorld(identity.Seed, Enum.Parse<PlanetTerrainProfile>(identity.Profile));
            foreach (var shard in args[4..].Select(s => ParseAddress(s, level)))
            {
                int settlements = RoadAtlasGeneration.Settlements(world, shard).Count;
                Print(new { shard = shard.ToString(), shard.Face, shard.Row, shard.Col, settlements });
            }
            return 0;
        }

        static int Generate(string[] args)
        {
            var batchWatch = Stopwatch.StartNew();
            var identity = Identity(args[2], args[3]);
            int level = Int(args[4], MinLevel, MaxLevel), jobs = Int(args[5], 1, 2);
            var shards = args[6..].Select(s => ParseAddress(s, level)).Distinct().ToArray();
            using var writer = new RoadAtlasSegments.Writer(args[1], identity, level, pause: false);
            int failed = 0;
            Parallel.ForEach(shards, new ParallelOptions { MaxDegreeOfParallelism = jobs }, shard =>
            {
                int number = Number(shard);
                if (Reuse(writer, number, shard)) return;
                var watch = Stopwatch.StartNew();
                var records = new List<AtlasRecord>();
                Exception sourceError = null;
                // Generator memo tables are thread-local. End the thread at the
                // shard boundary to release them independently of worker count.
                var generator = new Thread(() =>
                {
                    try { RoadAtlasGeneration.Generate(identity, shard, records.Add); }
                    catch (Exception e) { sourceError = e; }
                });
                generator.Start();
                generator.Join();
                double generationMs = watch.Elapsed.TotalMilliseconds;
                if (sourceError != null)
                {
                    var (codeMs, ioMs) = writer.Publish(number, null, sourceError.ToString());
                    Interlocked.Increment(ref failed);
                    Print(new
                    {
                        type = "part",
                        shard = shard.ToString(),
                        state = "error",
                        generationMs,
                        preparationMs = 0,
                        encodeMs = codeMs,
                        writeMs = ioMs,
                        verifyMs = 0,
                        elapsedMs = watch.Elapsed.TotalMilliseconds,
                        error = sourceError.ToString()
                    });
                    return;
                }
                watch.Stop();
                var prepWatch = Stopwatch.StartNew();
                var (totals, prepared) = RoadAtlasPacked.Prepare(shard, records);
                double preparationMs = prepWatch.Elapsed.TotalMilliseconds;
                watch.Start();
                var staged = writer.Write(shard, totals, prepared);
                var commit = writer.Publish(number, staged.Segment);
                Print(new
                {
                    type = "part",
                    shard = shard.ToString(),
                    state = totals.Settlements == 0 ? "empty" : "closed",
                    generationMs,
                    preparationMs,
                    encodeMs = staged.EncodeMs + commit.EncodeMs,
                    writeMs = staged.WriteMs + commit.WriteMs,
                    staged.VerifyMs,
                    elapsedMs = watch.Elapsed.TotalMilliseconds + preparationMs,
                    staged.Segment.Bytes,
                    staged.Segment.IndexBytes,
                    staged.Segment.Sha256,
                    totals
                });
            });
            Print(new
            {
                type = "generate",
                jobs,
                requested = shards.Length,
                failed,
                writer.BytesWritten,
                writer.MaxStagedManifestBytes,
                elapsedMs = batchWatch.Elapsed.TotalMilliseconds
            });
            return failed == 0 ? 0 : 1;
        }
    }
}
