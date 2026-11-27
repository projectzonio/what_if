using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NightRacer.Audio
{
    public enum Fsb5Status
    {
        Ok,
        /// <summary>No FSB5 block in the stream (also what an encrypted or foreign container looks like: nothing is decrypted or guessed).</summary>
        NotFound,
        /// <summary>The block is cut off or its tables point outside the stream.</summary>
        Truncated,
        UnsupportedVersion,
        /// <summary>Anything but PCM16 (Vorbis, ADPCM, ...): the caller falls back to the procedural voice.</summary>
        UnsupportedCodec,
        Malformed,
    }

    /// <summary>One sample entry of an FSB5 table. <see cref="DataOffset"/> is absolute in the stream.</summary>
    public sealed class Fsb5Sample
    {
        public string Name = "";
        public int SampleRate;
        public int Channels;
        public int Frames;
        public long DataOffset;
        public long ByteLength => (long)Frames * Channels * 2;
    }

    /// <summary>
    /// RG-035 minimal FSB5 reader: finds the plain FSB5 block inside a stream (an FMOD .bank is a RIFF container that embeds it), parses the header, the
    /// sample table and the name table, and reads PCM16 sample data on demand. It supports exactly codec mode 2 (PCM16); every other, unknown or malformed
    /// input is a typed <see cref="Status"/> and never an exception. No FMOD runtime, no decryption, no event logic.
    /// Layout (little endian): "FSB5", version, samples, sample-header bytes, name-table bytes, data bytes, mode, 8 zero, 16 hash, 8 dummy = 60 bytes;
    /// then per sample a u64 (bit0 extra chunks follow, bits1-4 frequency index, bit5 two channels, bits6-33 data offset/16, bits34-63 frames) and optional
    /// chunks (u32: bit0 more, bits1-24 size, bits25-31 type; type 1 = channels, type 2 = frequency; other types are skipped).
    /// </summary>
    public sealed class Fsb5Bank
    {
        public const int HeaderBytes = 60;
        public const int CodecPcm16 = 2;
        const int MaxSamples = 65535;
        const int MaxTableBytes = 16 * 1024 * 1024;
        static readonly int[] Rates = { 0, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000 };

        readonly Stream _stream;
        readonly List<Fsb5Sample> _samples = new List<Fsb5Sample>();

        public Fsb5Status Status { get; private set; } = Fsb5Status.NotFound;
        public string Detail { get; private set; } = "";
        /// <summary>FSB5 codec mode as stored (2 = PCM16); -1 when no header was read.</summary>
        public int Codec { get; private set; } = -1;
        public long BlockOffset { get; private set; } = -1;
        public IReadOnlyList<Fsb5Sample> Samples => _samples;
        public bool Ok => Status == Fsb5Status.Ok;

        Fsb5Bank(Stream s) { _stream = s; }

        /// <summary>Parses the first valid FSB5 block of a seekable stream. The stream must stay open for <see cref="TryReadMono"/>. Never throws for bad data.</summary>
        public static Fsb5Bank Open(Stream stream)
        {
            var bank = new Fsb5Bank(stream);
            try { bank.Parse(); }
            catch (EndOfStreamException) { bank.Fail(Fsb5Status.Truncated, "stream ended inside the FSB5 tables"); }
            catch (IOException e) { bank.Fail(Fsb5Status.Truncated, "read failed: " + e.Message); }
            return bank;
        }

        void Fail(Fsb5Status s, string why) { Status = s; Detail = why; _samples.Clear(); }

        void Parse()
        {
            long at = FindMagic();
            if (at < 0) { Fail(Fsb5Status.NotFound, "no FSB5 block (not an FSB5 / unreadable container)"); return; }
            BlockOffset = at;
            byte[] h = ReadAt(at, HeaderBytes);
            uint version = U32(h, 4), count = U32(h, 8), sampleHdr = U32(h, 12), nameBytes = U32(h, 16), dataBytes = U32(h, 20), mode = U32(h, 24);
            Codec = (int)mode;
            if (version != 0 && version != 1) { Fail(Fsb5Status.UnsupportedVersion, "FSB5 version " + version); return; }
            if (mode != CodecPcm16) { Fail(Fsb5Status.UnsupportedCodec, "FSB5 codec mode " + mode + " (only PCM16 = 2 is read)"); return; }
            if (count == 0 || count > MaxSamples || sampleHdr > MaxTableBytes || nameBytes > MaxTableBytes || sampleHdr < count * 8u)
            { Fail(Fsb5Status.Malformed, "implausible table sizes (samples " + count + ", header " + sampleHdr + ", names " + nameBytes + ")"); return; }

            long tableStart = at + HeaderBytes;
            long dataStart = tableStart + sampleHdr + nameBytes;
            if (dataStart + dataBytes > _stream.Length) { Fail(Fsb5Status.Truncated, "data block ends beyond the stream"); return; }

            byte[] t = ReadAt(tableStart, (int)sampleHdr);
            int p = 0;
            var rows = new List<Fsb5Sample>((int)count);
            for (int i = 0; i < count; i++)
            {
                if (p + 8 > t.Length) { Fail(Fsb5Status.Malformed, "sample table ends early at entry " + i); return; }
                ulong v = U64(t, p); p += 8;
                bool extra = (v & 1) != 0;
                int rate = (int)((v >> 1) & 0xF);
                int channels = ((v >> 5) & 1) != 0 ? 2 : 1;
                long offset = (long)((v >> 6) & 0x0FFFFFFF) * 16;
                long frames = (long)(v >> 34);
                int hz = rate < Rates.Length && rate > 0 ? Rates[rate] : 0;
                while (extra)
                {
                    if (p + 4 > t.Length) { Fail(Fsb5Status.Malformed, "chunk header beyond the table at entry " + i); return; }
                    uint c = U32(t, p); p += 4;
                    extra = (c & 1) != 0;
                    int size = (int)((c >> 1) & 0xFFFFFF), type = (int)(c >> 25);
                    if (p + size > t.Length) { Fail(Fsb5Status.Malformed, "chunk beyond the table at entry " + i); return; }
                    if (type == 1 && size >= 1) channels = t[p];
                    else if (type == 2 && size >= 4) hz = (int)U32(t, p);
                    p += size;
                }
                if (hz < 4000 || hz > 192000 || channels < 1 || channels > 2) { Fail(Fsb5Status.Malformed, "entry " + i + " has rate " + hz + " / channels " + channels); return; }
                long abs = dataStart + offset;
                if (frames <= 0 || abs + frames * channels * 2 > dataStart + dataBytes) { Fail(Fsb5Status.Truncated, "entry " + i + " data lies outside the data block"); return; }
                rows.Add(new Fsb5Sample { SampleRate = hz, Channels = channels, Frames = (int)frames, DataOffset = abs });
            }

            // name table: u32 offsets (relative to the table) followed by zero-terminated names
            if (nameBytes >= count * 4u)
            {
                byte[] n = ReadAt(tableStart + sampleHdr, (int)nameBytes);
                for (int i = 0; i < count; i++)
                {
                    uint o = U32(n, i * 4);
                    if (o >= n.Length) continue;
                    int e = (int)o;
                    while (e < n.Length && n[e] != 0) e++;
                    rows[i].Name = Encoding.ASCII.GetString(n, (int)o, e - (int)o);
                }
            }
            _samples.AddRange(rows);
            Status = Fsb5Status.Ok;
            Detail = count + " samples, PCM16, FSB5 v" + version + " at offset " + at;
        }

        /// <summary>Reads one sample as mono float (-1..1); stereo is averaged. False when the bank is not Ok or the read fails.</summary>
        public bool TryReadMono(Fsb5Sample s, out float[] data)
        {
            data = null;
            if (!Ok || s == null) return false;
            try
            {
                byte[] raw = ReadAt(s.DataOffset, (int)s.ByteLength);
                data = new float[s.Frames];
                int ch = s.Channels;
                for (int i = 0; i < s.Frames; i++)
                {
                    int sum = 0;
                    for (int c = 0; c < ch; c++) { int o = (i * ch + c) * 2; sum += (short)(raw[o] | (raw[o + 1] << 8)); }
                    data[i] = sum / (32768f * ch);
                }
                return true;
            }
            catch (Exception e) when (e is IOException || e is EndOfStreamException) { data = null; return false; }
        }

        public Fsb5Sample Find(string name)
        {
            for (int i = 0; i < _samples.Count; i++) if (string.Equals(_samples[i].Name, name, StringComparison.OrdinalIgnoreCase)) return _samples[i];
            return null;
        }

        // Scans for "FSB5" in 64 KiB blocks (overlapping by 3 bytes) and accepts the first candidate whose header fields are plausible.
        long FindMagic()
        {
            const int Block = 64 * 1024;
            var buf = new byte[Block + 3];
            long pos = 0, len = _stream.Length;
            while (pos + HeaderBytes <= len)
            {
                _stream.Position = pos;
                int n = ReadFully(buf, 0, (int)Math.Min(buf.Length, len - pos));
                for (int i = 0; i + 4 <= n; i++)
                {
                    if (buf[i] != (byte)'F' || buf[i + 1] != (byte)'S' || buf[i + 2] != (byte)'B' || buf[i + 3] != (byte)'5') continue;
                    long cand = pos + i;
                    if (cand + HeaderBytes > len) continue;
                    byte[] h = ReadAt(cand, HeaderBytes);
                    uint version = U32(h, 4), count = U32(h, 8);
                    if (version <= 1 && count > 0 && count <= MaxSamples && U32(h, 24) <= 32) return cand;
                    _stream.Position = pos + n;   // continue scanning after the false hit
                }
                if (n < buf.Length) break;
                pos += Block;
            }
            return -1;
        }

        byte[] ReadAt(long offset, int count)
        {
            var b = new byte[count];
            _stream.Position = offset;
            if (ReadFully(b, 0, count) != count) throw new EndOfStreamException();
            return b;
        }

        int ReadFully(byte[] b, int off, int count)
        {
            int total = 0;
            while (total < count)
            {
                int r = _stream.Read(b, off + total, count - total);
                if (r <= 0) break;
                total += r;
            }
            return total;
        }

        static uint U32(byte[] b, int o) { return (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24)); }
        static ulong U64(byte[] b, int o) { return U32(b, o) | ((ulong)U32(b, o + 4) << 32); }
    }
}
