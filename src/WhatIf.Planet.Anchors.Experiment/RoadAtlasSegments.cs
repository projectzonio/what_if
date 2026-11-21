using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using WhatIf.Planet;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasFiles;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    sealed record PackedManifest(AtlasIdentity Identity, int Level, int SpatialLevel,
        SortedDictionary<int, PackedSegment> Segments, SortedDictionary<int, string> Errors)
    {
        public AtlasCoverage Coverage() => RoadAtlas.Coverage(Level,
            Segments.Values.Select(s => new AtlasBlock(s.Number, 0, checked((int)s.Bytes), s.Sha256, s.Totals)),
            Errors.Keys.ToArray());

        public string State(int shard) => Segments.TryGetValue(shard, out var s)
            ? s.Totals.Settlements == 0 ? "empty" : "closed"
            : Errors.ContainsKey(shard) ? "error" : "missing";
    }

    static class RoadAtlasSegments
    {
        public const int Version = 3; // Variant D
        const int ManifestMagic = 0x314D4152; // RAM1
        const int IndexMagic = 0x31494152; // RAI1
        const string ManifestFile = "manifest.ram";
        const string Staged = ".partial";

        static string ManifestPath(string folder) => Path.Combine(folder, ManifestFile);
        static string SegmentPath(string folder, int number) => Path.Combine(folder, $"{number:D7}.seg");
        static string IndexPath(string folder, int number) => Path.Combine(folder, $"{number:D7}.idx");

        static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

        static byte[] Frame<T>(int magic, T value)
        {
            using var framed = new MemoryStream();
            // Reserve space for the header, then hash only the compressed body.
            framed.Position = 40;
            using (var gzip = new GZipStream(framed, CompressionLevel.Fastest, leaveOpen: true))
                JsonSerializer.Serialize(gzip, value);
            int size = checked((int)framed.Length - 40);
            var hash = SHA256.HashData(framed.GetBuffer().AsSpan(40, size));
            framed.Position = 0;
            using var writer = new BinaryWriter(framed);
            writer.Write(magic);
            writer.Write(size);
            writer.Write(hash);
            return framed.ToArray();
        }

        static T ParseFrame<T>(Stream stream, int magic)
        {
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            Require(r.ReadInt32() == magic, "Unknown segmented atlas format.");
            int count = r.ReadInt32();
            byte[] sha = r.ReadBytes(32);
            Require(count > 0 && count <= 256 * 1024 * 1024 && count == stream.Length - stream.Position,
                "Invalid manifest or segment index length.");
            byte[] bytes = r.ReadBytes(count);
            Require(SHA256.HashData(bytes).AsSpan().SequenceEqual(sha), "Bad manifest or segment index checksum.");
            using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            return JsonSerializer.Deserialize<T>(gzip);
        }

        public static FileStream OpenManifest(string folder) => ReadFile(ManifestPath(folder));

        public static PackedManifest ReadManifest(Stream file)
        {
            var manifest = ParseFrame<PackedManifest>(file, ManifestMagic);
            Require(manifest?.Identity?.Format == Version && ValidLevel(manifest.Level)
                && manifest.SpatialLevel == Level && manifest.Segments != null && manifest.Errors != null,
                "Invalid segmented atlas manifest.");
            Require(manifest.Errors.Keys.All(n => n >= 0 && n < PartCount(manifest.Level) && !manifest.Segments.ContainsKey(n)),
                "Invalid error coverage.");
            Require(manifest.Segments.All(kv => kv.Key == kv.Value.Number && kv.Key >= 0 && kv.Key < PartCount(manifest.Level)
                && kv.Value.Totals?.Cells == RoadAtlasAudit.CandidateCells(manifest.Level) && kv.Value.Bytes >= 0
                && kv.Value.IndexBytes > 0 && ValidTiles(kv.Value.Tiles)), "Invalid segment coverage.");
            return manifest;
        }

        static bool ValidTiles(int[] tiles) => tiles != null && tiles.SequenceEqual(tiles.Distinct().Order())
            && tiles.All(n => n >= 0 && n < PartCount(Level));

        static (PackedIndex, PackedSegment) ReadIndex(string folder, PackedManifest manifest, int number,
            PackedSegment expected, string suffix = "")
        {
            using var file = ReadFile(IndexPath(folder, number) + suffix);
            Require(file.Length > 40 && file.Length <= 256 * 1024 * 1024, "Invalid segment index length.");
            var bytes = new byte[checked((int)file.Length)];
            file.ReadExactly(bytes);
            string sha = Hash(bytes);
            if (expected != null)
                Require(expected.IndexBytes == bytes.Length && expected.Sha256 == sha, "Bad immutable segment index checksum.");
            using var data = new MemoryStream(bytes);
            var index = ParseFrame<PackedIndex>(data, IndexMagic);
            Require(index?.Identity == manifest.Identity && index.Level == manifest.Level && index.Number == number
                && index.Totals?.Cells == RoadAtlasAudit.CandidateCells(manifest.Level) && index.Blocks != null,
                "Segment identity, address or coverage mismatch.");
            long offset = 0;
            var tiles = new SortedSet<int>();
            foreach (var b in index.Blocks)
            {
                Require(b.Offset == offset && b.Bytes > 0 && b.Bytes <= RoadAtlasPacked.Limit && b.DecodedBytes > 0
                    && ValidTiles(b.Tiles) && b.Ids != null && b.Ids.Length > 0, "Invalid packed block descriptor.");
                offset += b.Bytes;
                tiles.UnionWith(b.Tiles);
            }
            var found = new PackedSegment(number, offset, bytes.Length, sha, index.Totals, tiles.ToArray());
            if (expected != null)
                Require(expected.Bytes == offset && expected.Tiles.SequenceEqual(found.Tiles)
                    && JsonSerializer.Serialize(expected.Totals) == JsonSerializer.Serialize(found.Totals),
                    "Manifest differs from segment index.");
            return (index, found);
        }

        public static AtlasRecord[] Read(string folder, PackedManifest manifest, PackedSegment segment,
            RoadAtlasReadStats stats, int? tile = null, string id = null, bool verify = false)
        {
            var (index, _) = ReadIndex(folder, manifest, segment.Number, segment);
            stats.IndexBytes += segment.IndexBytes;
            var selection = index.Blocks.Where(b => (tile == null || Array.BinarySearch(b.Tiles, tile.Value) >= 0)
                && (id == null || b.Ids.Contains(id, StringComparer.Ordinal))).ToArray();
            if (selection.Length == 0 && !verify) return Array.Empty<AtlasRecord>();
            using var file = ReadFile(SegmentPath(folder, segment.Number));
            if (verify)
            {
                Require(file.Length == segment.Bytes, "Invalid segment payload length.");
                RoadAtlasPacked.VerifyRecords(Address(manifest.Level, segment.Number), index, file);
                return Array.Empty<AtlasRecord>();
            }
            return RoadAtlasPacked.Read(file, selection, stats, id);
        }

        static void Stage(string path, byte[] bytes)
        {
            using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            file.Write(bytes);
            file.Flush(flushToDisk: true);
        }

        public sealed class Writer : IDisposable
        {
            readonly string folder;
            readonly FileStream gate;
            readonly bool pause;
            public PackedManifest Manifest { get; }
            public long BytesWritten { get; private set; }
            public int MaxStagedManifestBytes { get; private set; }

            public Writer(string folder, AtlasIdentity identity, int level, bool pause)
            {
                this.folder = folder;
                this.pause = pause;
                Directory.CreateDirectory(folder);
                gate = new FileStream(Path.Combine(folder, "writer.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
                try
                {
                    File.Delete(ManifestPath(folder) + Staged);
                    File.Delete(Path.Combine(folder, "before-manifest.ready"));
                    if (File.Exists(ManifestPath(folder)))
                    {
                        using var read = OpenManifest(folder);
                        Manifest = ReadManifest(read);
                        Require(Manifest.Identity == identity && Manifest.Level == level, "Manifest world or level changed.");
                    }
                    else
                    {
                        Manifest = new PackedManifest(identity, level, Level, new SortedDictionary<int, PackedSegment>(),
                            new SortedDictionary<int, string>());
                    }
                }
                catch
                {
                    gate.Dispose();
                    throw;
                }
            }

            public PackedSegment Reuse(int number, out bool published)
            {
                PackedSegment expected;
                lock (gate) published = Manifest.Segments.TryGetValue(number, out expected);
                string dataPath = SegmentPath(folder, number), indexPath = IndexPath(folder, number);
                if (published || File.Exists(indexPath))
                {
                    // Final index is written last. If both files are present but still
                    // absent from the manifest they are a verified candidate for reuse.
                    var (index, segment) = ReadIndex(folder, Manifest, number, expected);
                    using var data = ReadFile(dataPath);
                    Require(data.Length == segment.Bytes, "Invalid segment data length on resume.");
                    RoadAtlasPacked.VerifyRecords(Address(Manifest.Level, number), index, data);
                    return segment;
                }
                File.Delete(dataPath + Staged);
                File.Delete(indexPath + Staged);
                File.Delete(dataPath);
                return null;
            }

            public (PackedSegment Segment, double EncodeMs, double WriteMs, double VerifyMs) Write(
                RegionId shard, AtlasTotals totals, PreparedRoad[] prepared)
            {
                int number = Number(shard);
                string dataPath = SegmentPath(folder, number), indexPath = IndexPath(folder, number);
                var encode = new Stopwatch();
                var write = Stopwatch.StartNew();
                var blocks = new List<PackedBlock>();
                using (var file = new FileStream(dataPath + Staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write.Stop();
                    encode.Start();
                    foreach (var block in RoadAtlasPacked.Encode(prepared))
                    {
                        blocks.Add(RoadAtlasPacked.Describe(block, file.Position));
                        encode.Stop();
                        write.Start();
                        file.Write(block.Bytes);
                        write.Stop();
                        encode.Start();
                    }
                    encode.Stop();
                    write.Start();
                    file.Flush(flushToDisk: true);
                }
                write.Stop();
                encode.Start();
                var index = new PackedIndex(Manifest.Identity, shard.Level, number, totals, blocks.ToArray());
                byte[] framed = Frame(IndexMagic, index);
                encode.Stop();
                write.Start();
                Stage(indexPath + Staged, framed);
                write.Stop();
                var verify = Stopwatch.StartNew();
                var (verifiedIndex, segment) = ReadIndex(folder, Manifest, number, null, Staged);
                using (var file = ReadFile(dataPath + Staged))
                {
                    Require(file.Length == segment.Bytes, "Invalid staged segment payload length.");
                    RoadAtlasPacked.VerifyRecords(shard, verifiedIndex, file);
                }
                verify.Stop();
                write.Start();
                File.Move(dataPath + Staged, dataPath);
                File.Move(indexPath + Staged, indexPath);
                write.Stop();
                lock (gate) BytesWritten += segment.Bytes + segment.IndexBytes;
                return (segment, encode.Elapsed.TotalMilliseconds, write.Elapsed.TotalMilliseconds, verify.Elapsed.TotalMilliseconds);
            }

            public (double EncodeMs, double WriteMs) Publish(int number, PackedSegment segment, string error = null)
            {
                lock (gate)
                {
                    var watch = Stopwatch.StartNew();
                    if (segment == null)
                    {
                        Require(!Manifest.Segments.ContainsKey(number), "Cannot replace a published segment with an error.");
                        Manifest.Errors[number] = error;
                    }
                    else
                    {
                        Manifest.Segments.Add(number, segment);
                        Manifest.Errors.Remove(number);
                    }
                    byte[] bytes = Frame(ManifestMagic, Manifest);
                    double encodeMs = watch.Elapsed.TotalMilliseconds;
                    watch.Restart();
                    string path = ManifestPath(folder);
                    Stage(path + Staged, bytes);
                    BytesWritten += bytes.Length;
                    MaxStagedManifestBytes = Math.Max(MaxStagedManifestBytes, bytes.Length);
                    if (pause)
                    {
                        File.WriteAllText(Path.Combine(folder, "before-manifest.ready"), number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        Thread.Sleep(Timeout.Infinite);
                    }
                    // Same-volume rename/replace. All old segment paths remain valid
                    // and readers open the manifest with FileShare.Delete on Windows.
                    if (File.Exists(path)) File.Replace(path + Staged, path, destinationBackupFileName: null);
                    else File.Move(path + Staged, path);
                    return (encodeMs, watch.Elapsed.TotalMilliseconds);
                }
            }

            public void Dispose() => gate.Dispose();
        }
    }
}
