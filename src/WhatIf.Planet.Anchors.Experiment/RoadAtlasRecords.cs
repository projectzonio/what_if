using System;
using System.Collections.Generic;
using System.IO;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using static WhatIf.Planet.Anchors.Experiment.RoadAtlasSpace;

namespace WhatIf.Planet.Anchors.Experiment
{
    abstract record AtlasRecord(ulong Owner)
    {
        public abstract object Json();

        protected static double[][] Basis(AtlasFrame frame) => new[] { Vector(frame.C), Vector(frame.E), Vector(frame.N) };
        static double[] Vector(Vec3 v) => new[] { v.X, v.Y, v.Z };
        protected static IEnumerable<double[]> Coordinates(Sample[] points)
        {
            foreach (var p in points) yield return new[] { p.X, p.Z, p.Y };
        }
    }

    sealed record AtlasSettlement(ulong Id, SettlementClass Class, AtlasFrame Chart) : AtlasRecord(Id)
    {
        public override object Json() => new { type = "settlement", id = Id, Class, chart = Basis(Chart) };
    }

    sealed record AtlasUnrouted(ulong A, ulong B, int Layer) : AtlasRecord(A)
    {
        public override object Json() => new { type = "unrouted", a = A, b = B, Layer };
    }

    abstract record AtlasAxis(ulong Id, AtlasFrame Chart, double Length, Sample[] Points) : AtlasRecord(Id);

    sealed record AtlasCorridor(ulong A, ulong B, int Layer, string RoadClass, int Segment,
        double Width, AtlasFrame Chart, int[][] Bridges, double Length, Sample[] Points) : AtlasAxis(A, Chart, Length, Points)
    {
        public override object Json() => new
        {
            type = "corridor",
            a = A,
            b = B,
            Layer,
            roadClass = RoadClass,
            segment = Segment,
            widthM = Width,
            chart = Basis(Chart),
            bridges = Bridges,
            points = Coordinates(Points)
        };
    }

    sealed record AtlasStreet(ulong Settlement, int Edge, int A, int B, string Class, string Span,
        int Layer, double WidthM, bool Oneway, AtlasFrame Chart, double Length, Sample[] Points) : AtlasAxis(Settlement, Chart, Length, Points)
    {
        public override object Json() => new
        {
            type = "street",
            settlement = Settlement,
            Id = Edge,
            A,
            B,
            Class,
            Span,
            Layer,
            WidthM,
            Oneway,
            chart = Basis(Chart),
            points = Coordinates(Points)
        };
    }

    static class RoadAtlasRecords
    {
        public static void Write(BinaryWriter w, AtlasRecord record, bool centimetres = false, bool independent = false)
        {
            switch (record)
            {
                case AtlasSettlement s:
                    w.Write((byte)1); w.Write(s.Id); w.Write((byte)s.Class); WriteFrame(w, s.Chart);
                    break;
                case AtlasUnrouted u:
                    w.Write((byte)2); w.Write(u.A); w.Write(u.B); w.Write(u.Layer);
                    break;
                case AtlasCorridor c:
                    w.Write((byte)3); w.Write(c.A); w.Write(c.B); w.Write(c.Layer); w.Write(c.RoadClass);
                    w.Write(c.Segment); w.Write(c.Width); WriteFrame(w, c.Chart);
                    w.Write(c.Bridges?.Length ?? -1);
                    if (c.Bridges != null)
                        foreach (var range in c.Bridges) { w.Write(range[0]); w.Write(range[1]); }
                    WriteAxis(w, c, centimetres);
                    break;
                case AtlasStreet s:
                    w.Write(independent ? (byte)5 : (byte)4); w.Write(s.Settlement); w.Write(s.Edge); w.Write(s.A); w.Write(s.B);
                    w.Write(s.Class); w.Write(s.Span); w.Write(s.Layer); w.Write(s.WidthM); w.Write(s.Oneway);
                    if (independent) WriteFrame(w, s.Chart);
                    WriteAxis(w, s, centimetres);
                    break;
                default:
                    throw new InvalidDataException("Unknown atlas record.");
            }
        }

        static void WriteFrame(BinaryWriter w, AtlasFrame f)
        {
            WriteVector(w, f.C); WriteVector(w, f.E); WriteVector(w, f.N);
        }

        static void WriteVector(BinaryWriter w, Vec3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        static Vec3 ReadVector(BinaryReader r) => new Vec3(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        static AtlasFrame ReadFrame(BinaryReader r) => new AtlasFrame(ReadVector(r), ReadVector(r), ReadVector(r));

        public static long Centimetres(double value) => checked((long)Math.Floor(value / 0.01 + 0.5));
        public static double Metres(long value) => value * 0.01;

        static void WriteDelta(BinaryWriter w, double value, ref long previous)
        {
            long next = Centimetres(value);
            long delta = checked(next - previous);
            previous = next;
            w.Write7BitEncodedInt64(unchecked((long)((delta << 1) ^ (delta >> 63))));
        }

        static double ReadDelta(BinaryReader r, ref long previous)
        {
            ulong zigzag = unchecked((ulong)r.Read7BitEncodedInt64());
            long delta = (long)(zigzag >> 1) ^ -(long)(zigzag & 1);
            previous = checked(previous + delta);
            return Metres(previous);
        }

        static void WriteAxis(BinaryWriter w, AtlasAxis axis, bool centimetres)
        {
            w.Write(axis.Length);
            w.Write(axis.Points.Length);
            long x = 0, z = 0, y = 0;
            foreach (Sample p in axis.Points)
            {
                if (centimetres) { WriteDelta(w, p.X, ref x); WriteDelta(w, p.Z, ref z); WriteDelta(w, p.Y, ref y); }
                else { w.Write(p.X); w.Write(p.Z); w.Write(p.Y); }
            }
        }

        static Sample[] ReadPoints(BinaryReader r, bool centimetres)
        {
            int count = r.ReadInt32();
            if (count < 2 || count > 10_000_000) throw new InvalidDataException("Invalid axis sample count.");
            var points = new Sample[count];
            long x = 0, z = 0, y = 0;
            for (int i = 0; i < count; i++)
                points[i] = centimetres ? new Sample(ReadDelta(r, ref x), ReadDelta(r, ref z), ReadDelta(r, ref y))
                    : new Sample(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
            return points;
        }

        public static IEnumerable<AtlasRecord> Read(BinaryReader r, bool centimetres = false)
        {
            AtlasFrame town = default;
            for (byte tag = r.ReadByte(); tag != 0; tag = r.ReadByte())
            {
                var record = ReadRecord(r, tag, town, centimetres);
                if (record is AtlasSettlement settlement) town = settlement.Chart;
                yield return record;
            }
            if (r.BaseStream.ReadByte() != -1) throw new InvalidDataException("Data after atlas block terminator.");
        }

        public static AtlasRecord ReadRecord(BinaryReader r, byte tag, AtlasFrame town, bool centimetres)
        {
            ulong owner = r.ReadUInt64();
            return tag switch
            {
                1 => new AtlasSettlement(owner, (SettlementClass)r.ReadByte(), ReadFrame(r)),
                2 => new AtlasUnrouted(owner, r.ReadUInt64(), r.ReadInt32()),
                3 => ReadCorridor(r, owner, centimetres),
                4 or 5 => new AtlasStreet(owner, r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadString(),
                    r.ReadString(), r.ReadInt32(), r.ReadDouble(), r.ReadBoolean(), tag == 5 ? ReadFrame(r) : town,
                    r.ReadDouble(), ReadPoints(r, centimetres)),
                _ => throw new InvalidDataException($"Unknown atlas record tag {tag}.")
            };
        }

        static AtlasCorridor ReadCorridor(BinaryReader r, ulong owner, bool centimetres)
        {
            ulong b = r.ReadUInt64();
            int layer = r.ReadInt32();
            string cls = r.ReadString();
            int segment = r.ReadInt32();
            double width = r.ReadDouble();
            var chart = ReadFrame(r);
            int count = r.ReadInt32();
            if (count < -1 || count > 10000) throw new InvalidDataException("Invalid corridor bridge count.");
            int[][] bridges = count == -1 ? null : new int[count][];
            for (int i = 0; i < count; i++) bridges[i] = new[] { r.ReadInt32(), r.ReadInt32() };
            return new AtlasCorridor(owner, b, layer, cls, segment, width, chart, bridges, r.ReadDouble(), ReadPoints(r, centimetres));
        }
    }
}
