using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasFiles;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    static class RoadAtlas
    {
        const string Usage = """
            road-atlas export <root> <seed> <V1|V2> <batch-level:7..9> <face:row:col>... [--jobs N] [--force]
            road-atlas export <root> <seed> <V1|V2> <batch-level:7..9> --range <first> <count> [--jobs N] [--force]
            road-atlas export <root> <seed> <V1|V2> <batch-level:7..9> --all [--jobs N]
            road-atlas status <root> <seed> <V1|V2> <batch-level>
            road-atlas assemble <root> <seed> <V1|V2> <batch-level> [--partial]
            road-atlas query <atlas> <face:row:col at L8> [--json]
            road-atlas block <atlas> <face:row:col at batch level> [--json]
            road-atlas verify <atlas>
            road-atlas pilot ...
            """;

        public static int Run(string[] args)
        {
            try
            {
                if (args.Length == 0 || args[0] == "--help") { Console.WriteLine(Usage); return 0; }
                switch (args[0])
                {
                    case "pilot":
                        return RoadAtlasPilot.Run(args[1..]);
                    case "query":
                    case "block":
                        if (args.Length is < 3 or > 4 || (args.Length == 4 && args[3] != "--json"))
                            throw new ArgumentException("Expected atlas, address and optional --json.");
                        return Read(args[1], args[2], query: args[0] == "query", dump: args.Length == 4);
                    case "verify":
                        if (args.Length != 2) throw new ArgumentException("Expected one atlas path.");
                        return Verify(args[1]);
                    case "export":
                    case "status":
                    case "assemble":
                        return Work(args);
                    default:
                        throw new ArgumentException($"Unknown road atlas command {args[0]}.");
                }
            }
            catch (ArgumentException e) { Console.Error.WriteLine(e.Message); Console.Error.WriteLine(Usage); return 2; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                Console.Error.WriteLine(e.Message);
                return 1;
            }
        }

        internal static int Int(string value, int min, int max) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= min && n <= max
                ? n : throw new ArgumentException($"Expected an integer in {min}..{max}, got '{value}'.");

        internal static RegionId ParseAddress(string value, int level)
        {
            var parts = value.Split(':');
            if (parts.Length != 3) throw new ArgumentException($"Expected face:row:col, got '{value}'.");
            int max = (1 << level) - 1;
            return new RegionId(Int(parts[0], 0, 5), level, Int(parts[1], 0, max), Int(parts[2], 0, max));
        }

        static int Work(string[] args)
        {
            if (args.Length < 5 || !ulong.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out ulong seed)
                || (args[3] != "V1" && args[3] != "V2"))
                throw new ArgumentException("Expected root, unsigned seed, profile and batch level.");
            var identity = AtlasIdentity.Current(seed, Enum.Parse<PlanetTerrainProfile>(args[3]));
            int level = Int(args[4], MinLevel, MaxLevel);
            string folder = Path.Combine(Path.GetFullPath(args[1]), identity.Key(), $"L{level}");

            if (args[0] == "status")
            {
                if (args.Length != 5) throw new ArgumentException("Unexpected status arguments.");
                var (coverage, _) = Collect(folder, identity, level);
                Print(new { identity, folder, coverage });
                return 0;
            }

            Directory.CreateDirectory(folder);
            // Exclude other writers and assemblers for this exact identity/partition. Readers can
            // still use the last atomically published atlas.
            using var gate = new FileStream(Path.Combine(folder, "writer.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            if (args[0] == "export") return Export(folder, identity, level, args[5..]);
            bool partial = args.Length == 6 && args[5] == "--partial";
            if (args.Length > 5 && !partial) throw new ArgumentException("Expected the optional --partial flag.");
            var (manifest, parts) = Collect(folder, identity, level);
            Print(new { identity, folder, coverage = manifest });
            if (manifest.State != "complete" && !partial)
            {
                Console.Error.WriteLine("Incomplete coverage. Use --partial to publish a preview.");
                return 1;
            }
            var index = MakeIndex(identity, level, parts, manifest);
            string output = Path.Combine(folder, manifest.State == "complete" ? "planet.atlas" : "partial.atlas");
            Assemble(output, folder, index, parts);
            Print(new { type = "atlas", output, blocks = parts.Count, tiles = index.Tiles.Count, bytes = new FileInfo(output).Length });
            return 0;
        }

        static int Export(string folder, AtlasIdentity identity, int level, string[] args)
        {
            var watch = Stopwatch.StartNew();
            int jobs = 1;
            bool force = false;
            IEnumerable<int> range = null;
            var addresses = new List<int>();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--force": force = true; break;
                    case "--jobs" when i + 1 < args.Length: jobs = Int(args[++i], 1, Environment.ProcessorCount); break;
                    case "--all" when range == null: range = Enumerable.Range(0, PartCount(level)); break;
                    case "--range" when range == null && i + 2 < args.Length:
                        int start = Int(args[++i], 0, PartCount(level) - 1);
                        range = Enumerable.Range(start, Int(args[++i], 1, PartCount(level) - start));
                        break;
                    default: addresses.Add(Number(ParseAddress(args[i], level))); break;
                }
            }
            if ((range == null) == (addresses.Count == 0))
                throw new ArgumentException("Select explicit addresses, --range or --all.");
            var selection = range ?? addresses.Distinct();
            int failed = 0, written = 0, reused = 0;
            var results = Parallel.ForEach(selection, new ParallelOptions { MaxDegreeOfParallelism = jobs }, n =>
            {
                var shard = Address(level, n);
                var elapsed = Stopwatch.StartNew();
                string path = PartPath(folder, shard);
                string errorPath = path + ".error.json";
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    if (!force && TryReuse(path, identity, shard, out var previous))
                    {
                        File.Delete(errorPath);
                        File.Delete(path + ".partial");
                        Interlocked.Increment(ref reused);
                        Report("reused", shard, previous, path, elapsed);
                        return;
                    }
                    // AnchorWorld stores its settlement/terrain memo in thread-static fields.
                    // A fresh thread per bounded shard releases even those source caches at exit.
                    AtlasPart part = null;
                    Exception error = null;
                    var worker = new Thread(() =>
                    {
                        try { part = WritePart(path, identity, shard); }
                        catch (Exception e) { error = e; }
                    });
                    worker.Start();
                    worker.Join();
                    if (error != null) throw new InvalidDataException(error.Message, error);
                    File.Delete(errorPath);
                    Interlocked.Increment(ref written);
                    Report(part.Totals.Settlements == 0 ? "empty" : "closed", shard, part, path, elapsed);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    Interlocked.Increment(ref failed);
                    var record = new { type = "error", shard = shard.ToString(), error = e.Message };
                    Print(record);
                    try
                    {
                        File.WriteAllText(errorPath, JsonSerializer.Serialize(new { record.type, record.shard, record.error, stack = e.ToString() }));
                    }
                    catch (IOException journalError) { Console.Error.WriteLine(journalError.Message); }
                    catch (UnauthorizedAccessException journalError) { Console.Error.WriteLine(journalError.Message); }
                }
            });
            using var process = Process.GetCurrentProcess();
            Print(new
            {
                type = "export",
                identity,
                folder,
                written,
                reused,
                failed,
                jobs,
                seconds = watch.Elapsed.TotalSeconds,
                peakWorkingSetBytes = process.PeakWorkingSet64
            });
            return results.IsCompleted && failed == 0 ? 0 : 1;
        }

        static bool TryReuse(string path, AtlasIdentity identity, RegionId shard, out AtlasPart part)
        {
            part = null;
            if (!File.Exists(path)) return false;
            try
            {
                using var file = ReadFile(path);
                part = ReadPart(file, identity, shard);
                file.Position = 0;
                CopyPayload(file, part.Bytes, part.Sha256, new byte[Math.Min(part.Bytes, 64 * 1024)]);
                return true;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
            {
                Console.Error.WriteLine($"Regenerating {shard}: {e.Message}");
                return false;
            }
        }

        static void Report(string state, RegionId shard, AtlasPart part, string path, Stopwatch elapsed) =>
            Print(new
            {
                type = "part",
                state,
                shard = shard.ToString(),
                path,
                part.Sha256,
                part.Totals,
                bytes = new FileInfo(path).Length,
                seconds = elapsed.Elapsed.TotalSeconds
            });

        static (AtlasCoverage, List<AtlasPart>) Collect(string folder, AtlasIdentity identity, int level)
        {
            var parts = new List<AtlasPart>();
            var errors = new List<int>();
            foreach (int n in StoredAddresses(folder, level))
            {
                var shard = Address(level, n);
                string path = PartPath(folder, shard);
                try
                {
                    if (File.Exists(path))
                    {
                        using var file = ReadFile(path);
                        parts.Add(ReadPart(file, identity, shard));
                    }
                    else if (File.Exists(path + ".error.json")) errors.Add(n);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or JsonException)
                {
                    Console.Error.WriteLine($"{shard}: {e.Message}");
                    errors.Add(n);
                }
            }
            var blocks = parts.Select(p => new AtlasBlock(p.Number, 0, p.Bytes, p.Sha256, p.Totals));
            return (Coverage(level, blocks, errors.ToArray()), parts);
        }

        static IEnumerable<int> StoredAddresses(string folder, int level)
        {
            int side = 1 << level;
            for (int face = 0; face < 6; face++)
            {
                string directory = Path.Combine(folder, $"F{face}");
                if (!Directory.Exists(directory)) continue;
                var numbers = new SortedSet<int>();
                foreach (string path in Directory.EnumerateFiles(directory, "*.part*"))
                {
                    string name = Path.GetFileName(path);
                    int dot = name.IndexOf('.');
                    int dash = name.IndexOf('-');
                    if (dash <= 0 || dot <= dash || (name[dot..] != ".part" && name[dot..] != ".part.error.json")) continue;
                    if (int.TryParse(name.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out int row)
                        && int.TryParse(name.AsSpan(dash + 1, dot - dash - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int col)
                        && row < side && col < side)
                        numbers.Add(Number(new RegionId(face, level, row, col)));
                }
                foreach (int n in numbers) yield return n;
            }
        }

        internal static AtlasCoverage Coverage(int level, IEnumerable<AtlasBlock> blocks, int[] errors)
        {
            int expected = PartCount(level) / 6;
            var faces = Enumerable.Range(0, 6).Select(f => new AtlasFace(f, expected, 0, 0, 0, expected, 0, new AtlasTotals())).ToArray();
            foreach (var block in blocks)
            {
                int f = block.Number / expected;
                var face = faces[f];
                face.Totals.Add(block.Totals);
                faces[f] = face with
                {
                    Closed = face.Closed + 1,
                    Empty = face.Empty + (block.Totals.Settlements == 0 ? 1 : 0),
                    Missing = face.Missing - 1,
                    Bytes = face.Bytes + block.Bytes
                };
            }
            foreach (int number in errors)
            {
                if (number < 0 || number >= PartCount(level))
                    throw new InvalidDataException("Invalid error part address.");
                int f = number / expected;
                var face = faces[f];
                faces[f] = face with { Errors = face.Errors + 1, Missing = face.Missing - 1 };
            }
            var totals = new AtlasTotals();
            foreach (var face in faces) totals.Add(face.Totals);
            return new AtlasCoverage(faces.All(f => f.Closed == f.Expected) ? "complete" : "incomplete", faces, totals, errors);
        }

        static int Read(string path, string address, bool query, bool dump)
        {
            using var file = ReadFile(path);
            var index = ReadIndex(file);
            Require(index.Identity.Format == 1, "Use 'road-atlas pilot read' for RAA2.");
            long dataStart = file.Position;
            var shard = ParseAddress(address, query ? index.SpatialLevel : index.Level);
            int n = Number(shard);
            IEnumerable<int> selected;
            if (query) selected = index.Tiles.TryGetValue(n, out var found) ? found : Array.Empty<int>();
            else
            {
                int ordinal = Array.BinarySearch(index.Blocks, new AtlasBlock(n, 0, 0, null, null),
                    Comparer<AtlasBlock>.Create((a, b) => a.Number.CompareTo(b.Number)));
                if (ordinal < 0)
                {
                    Print(new { type = "block", state = Array.BinarySearch(index.Coverage.ErrorParts, n) >= 0 ? "error" : "missing" });
                    return 1;
                }
                selected = new[] { ordinal };
            }

            long records = 0, bytes = 0, foreign = 0;
            int count = 0;
            foreach (int i in selected)
            {
                var block = index.Blocks[i];
                count++;
                bytes += block.Bytes;
                foreach (var record in ReadBlock(file, dataStart, block))
                {
                    if (query && (record is not AtlasAxis axis || !Touches(axis.Chart, axis.Points, shard))) continue;
                    if (query && !RoadAtlasAudit.Owns(shard, record.Owner)) foreign++;
                    records++;
                    if (dump) Print(record.Json());
                }
            }
            string state = count == 0 ? "no-indexed-blocks" : records == 0 ? "empty" : "present";
            Print(new
            {
                type = query ? "query" : "block",
                address = shard.ToString(),
                state,
                coverage = index.Coverage.State,
                records,
                foreign,
                blocksRead = count,
                totalBlocks = index.Blocks.Length,
                payloadBytesRead = bytes,
                indexBytesRead = dataStart,
                atlasBytes = file.Length
            });
            return 0;
        }

        static int Verify(string path)
        {
            using var file = ReadFile(path);
            var index = ReadIndex(file);
            Require(index.Identity.Format == 1, "Use 'road-atlas pilot compare' for RAA2.");
            long dataStart = file.Position;
            var expectedTiles = new Dictionary<int, List<int>>();
            for (int i = 0; i < index.Blocks.Length; i++)
            {
                var block = index.Blocks[i];
                var audit = new RoadAtlasAudit(Address(index.Level, block.Number));
                foreach (var record in ReadBlock(file, dataStart, block)) audit.Record(record);
                if (JsonSerializer.Serialize(audit.Totals) != JsonSerializer.Serialize(block.Totals))
                    throw new InvalidDataException($"Block {block.Number} totals differ from its records.");
                foreach (int tile in audit.Tiles)
                {
                    if (!expectedTiles.TryGetValue(tile, out var entries)) expectedTiles[tile] = entries = new List<int>();
                    entries.Add(i);
                }
            }
            if (expectedTiles.Count != index.Tiles.Count || expectedTiles.Any(t =>
                !index.Tiles.TryGetValue(t.Key, out var actual) || !t.Value.SequenceEqual(actual)))
                throw new InvalidDataException("Spatial index differs from the geometry.");
            var coverage = Coverage(index.Level, index.Blocks, index.Coverage.ErrorParts);
            if (JsonSerializer.Serialize(coverage) != JsonSerializer.Serialize(index.Coverage))
                throw new InvalidDataException("Manifest differs from verified block coverage.");
            Print(new
            {
                type = "verify",
                index.Identity,
                coverage,
                blocks = index.Blocks.Length,
                tiles = index.Tiles.Count,
                bytes = file.Length,
                complete = coverage.State == "complete"
            });
            return coverage.State == "complete" ? 0 : 3;
        }

        internal static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value));
    }
}
