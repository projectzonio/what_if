using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NightRacer.WorldGen;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    sealed record AtlasIdentity(int Format, ulong Seed, string Profile, string Generator, string Rules, string Runtime)
    {
        public const int Version = 1;
        public string Key() => $"ra{Format}-{Profile}-s{Seed}-{Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this))).ToLowerInvariant()}";

        public static AtlasIdentity Current(ulong seed, PlanetTerrainProfile profile)
        {
            var generatorAssemblies = new[] { typeof(AnchorWorld), typeof(PlanetSurface), typeof(CubeSphere), typeof(Generator), typeof(SectorAdapter) };
            var hashes = generatorAssemblies.Select(t =>
            {
                using var file = File.OpenRead(t.Assembly.Location);
                return Convert.ToHexString(SHA256.HashData(file));
            });
            string revision = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join("/", hashes))));
            string runtime = $"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.RuntimeIdentifier} {RuntimeInformation.ProcessArchitecture}";
            return new AtlasIdentity(Version, seed, profile.ToString(), revision, new AnchorWorld(seed, profile).Rules.Sha256, runtime);
        }
    }

    sealed record AtlasPart(AtlasIdentity Identity, int Level, int Number, int Bytes, string Sha256, int[] Tiles, AtlasTotals Totals);
    sealed record AtlasBlock(int Number, long Offset, int Bytes, string Sha256, AtlasTotals Totals);
    sealed record AtlasFace(int Face, int Expected, int Closed, int Empty, int Errors, int Missing, long Bytes, AtlasTotals Totals);
    sealed record AtlasCoverage(string State, AtlasFace[] Faces, AtlasTotals Totals, int[] ErrorParts);
    sealed record AtlasIndex(AtlasIdentity Identity, int Level, int SpatialLevel, AtlasCoverage Coverage,
        AtlasBlock[] Blocks, SortedDictionary<int, int[]> Tiles,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        SortedDictionary<int, SortedDictionary<int, int[]>> SourceTiles = null);

    static class RoadAtlasFiles
    {
        const int PartMagic = 0x31504152; // RAP1
        const int FileMagic = 0x31414152; // RAA1
        const int CentimetreMagic = 0x32414152; // RAA2 (variant B)
        const int ShaBytes = 32;
        const int MaxPartMetadata = 4 * 1024 * 1024;
        public const int MinLevel = 7;
        public const int MaxLevel = 9;

        public static string PartPath(string folder, RegionId shard) => Path.Combine(folder, $"F{shard.Face}", $"{shard.Row}-{shard.Col}.part");
        public static int PartCount(int level) => 6 << (2 * level);
        public static bool ValidLevel(int level) => level >= MinLevel && level <= MaxLevel;

        public static FileStream ReadFile(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        static FileStream WriteFile(string path) => new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        static string Hex(byte[] hash) => Convert.ToHexString(hash);
        public static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }

        public static AtlasPart WritePart(string output, AtlasIdentity identity, RegionId shard)
        {
            string temporary = output + ".partial";
            var audit = new RoadAtlasAudit(shard);
            AtlasPart part;
            using (var file = WriteFile(temporary))
            {
                using (var gzip = new GZipStream(file, CompressionLevel.Fastest, leaveOpen: true))
                using (var writer = new BinaryWriter(gzip))
                    RoadAtlasGeneration.Write(writer, identity, shard, audit);
                int bytes = checked((int)file.Position);
                file.Position = 0;
                string checksum = Hex(SHA256.HashData(file));
                part = new AtlasPart(identity, shard.Level, Number(shard), bytes, checksum,
                    audit.Tiles.Order().ToArray(), audit.Totals);
                byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(part);
                using var footer = new BinaryWriter(file, Encoding.UTF8, leaveOpen: true);
                footer.Write(metadata);
                footer.Write(SHA256.HashData(metadata));
                footer.Write(metadata.Length);
                footer.Write(PartMagic);
                footer.Flush();
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, output, overwrite: true);
            return part;
        }

        public static AtlasPart ReadPart(Stream file, AtlasIdentity identity, RegionId shard)
        {
            using var footer = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
            Require(file.Length > ShaBytes + 8, "Truncated part.");
            file.Position = file.Length - 8;
            int size = footer.ReadInt32();
            Require(footer.ReadInt32() == PartMagic && size > 0 && size <= MaxPartMetadata
                && size < file.Length - ShaBytes - 8, "Invalid part footer.");
            file.Position = file.Length - ShaBytes - 8 - size;
            long bytes = file.Position;
            byte[] metadata = footer.ReadBytes(size);
            Require(SHA256.HashData(metadata).AsSpan().SequenceEqual(footer.ReadBytes(ShaBytes)), "Bad part metadata checksum.");
            var part = JsonSerializer.Deserialize<AtlasPart>(metadata);
            Require(part != null && part.Identity == identity && part.Level == shard.Level && part.Number == Number(shard),
                "Part identity or address mismatch.");
            Require(part.Bytes == bytes && part.Totals?.Cells == RoadAtlasAudit.CandidateCells(shard.Level)
                && part.Tiles != null && part.Tiles.SequenceEqual(part.Tiles.Distinct().Order())
                && part.Tiles.All(n => n >= 0 && n < PartCount(Level)), "Invalid part coverage or spatial addresses.");
            return part;
        }

        public static void CopyPayload(Stream file, int length, string checksum, byte[] buffer, Stream destination = null)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int remaining = length;
            while (remaining > 0)
            {
                int count = Math.Min(remaining, buffer.Length);
                file.ReadExactly(buffer.AsSpan(0, count));
                sha.AppendData(buffer.AsSpan(0, count));
                destination?.Write(buffer, 0, count);
                remaining -= count;
            }
            Require(Hex(sha.GetHashAndReset()) == checksum, "Bad block payload checksum.");
        }

        public static AtlasIndex MakeIndex(AtlasIdentity identity, int level, List<AtlasPart> parts, AtlasCoverage coverage)
        {
            var blocks = new List<AtlasBlock>(parts.Count);
            var tiles = new SortedDictionary<int, List<int>>();
            long offset = 0;
            foreach (var part in parts)
            {
                foreach (int tile in part.Tiles)
                {
                    if (!tiles.TryGetValue(tile, out var list)) tiles[tile] = list = new List<int>();
                    list.Add(blocks.Count);
                }
                blocks.Add(new AtlasBlock(part.Number, offset, part.Bytes, part.Sha256, part.Totals));
                offset += part.Bytes;
            }
            return new AtlasIndex(identity, level, Level, coverage, blocks.ToArray(),
                new SortedDictionary<int, int[]>(tiles.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray())));
        }

        public static void Assemble(string output, string folder, AtlasIndex index, List<AtlasPart> parts)
        {
            string temporary = output + ".partial";
            using (var file = WriteFile(temporary))
            {
                WriteIndex(file, index);
                var buffer = new byte[128 * 1024];
                foreach (var part in parts)
                {
                    using var source = ReadFile(PartPath(folder, Address(index.Level, part.Number)));
                    CopyPayload(source, part.Bytes, part.Sha256, buffer, file);
                }
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, output, overwrite: true);
        }

        public static void WriteIndex(Stream file, AtlasIndex index)
        {
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                JsonSerializer.Serialize(gzip, index);
            var bytes = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
            using var writer = new BinaryWriter(file, Encoding.UTF8, leaveOpen: true);
            writer.Write(index.Identity.Format == 2 ? CentimetreMagic : FileMagic);
            writer.Write(bytes.Length);
            writer.Write(SHA256.HashData(bytes));
            writer.Write(bytes);
        }

        public static AtlasIndex ReadIndex(Stream file)
        {
            using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
            int magic = reader.ReadInt32();
            Require(magic is FileMagic or CentimetreMagic, "Unknown atlas format.");
            int count = reader.ReadInt32();
            byte[] checksum = reader.ReadBytes(ShaBytes);
            Require(count > 0 && count <= 256 * 1024 * 1024 && count <= file.Length - file.Position, "Invalid index size.");
            byte[] bytes = reader.ReadBytes(count);
            Require(SHA256.HashData(bytes).AsSpan().SequenceEqual(checksum), "Bad atlas index checksum.");
            using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            var index = JsonSerializer.Deserialize<AtlasIndex>(gzip);
            Require(index?.Identity?.Format == (magic == FileMagic ? AtlasIdentity.Version : 2)
                && ValidLevel(index.Level) && index.SpatialLevel == Level,
                "Incompatible atlas identity or spatial level.");
            ValidateIndex(index, file.Length - file.Position);
            return index;
        }

        static void ValidateIndex(AtlasIndex index, long dataBytes)
        {
            int previous = -1;
            long offset = 0;
            foreach (var block in index.Blocks)
            {
                Require(block.Number > previous && block.Number < PartCount(index.Level)
                    && block.Offset == offset && block.Bytes > 0
                    && block.Totals?.Cells == RoadAtlasAudit.CandidateCells(index.Level), "Invalid block address, offset or coverage.");
                previous = block.Number;
                offset += block.Bytes;
            }
            Require(offset == dataBytes, "Atlas payload length mismatch.");
            bool complete = index.Blocks.Length == PartCount(index.Level);
            Require(index.Coverage.State == (complete ? "complete" : "incomplete"), "Invalid atlas coverage state.");
        }

        public static byte[] DecodeBlock(Stream file, long dataStart, AtlasBlock block)
        {
            file.Position = dataStart + block.Offset;
            var bytes = new byte[block.Bytes];
            file.ReadExactly(bytes);
            Require(Hex(SHA256.HashData(bytes)) == block.Sha256, "Bad block payload checksum.");
            using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var decoded = new MemoryStream();
            gzip.CopyTo(decoded);
            return decoded.ToArray();
        }

        public static IEnumerable<AtlasRecord> ReadBlock(Stream file, long dataStart, AtlasBlock block,
            bool centimetres = false, Action<int> decodedBytes = null)
        {
            file.Position = dataStart + block.Offset;
            var bytes = new byte[block.Bytes];
            file.ReadExactly(bytes);
            Require(Hex(SHA256.HashData(bytes)) == block.Sha256, "Bad block payload checksum.");
            using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var measured = decodedBytes == null ? null : new MemoryStream();
            if (measured != null)
            {
                gzip.CopyTo(measured);
                decodedBytes(checked((int)measured.Length));
                measured.Position = 0;
            }
            using var r = new BinaryReader((Stream)measured ?? gzip);
            foreach (var record in RoadAtlasRecords.Read(r, centimetres)) yield return record;
        }
    }
}
