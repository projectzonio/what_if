using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using WhatIf.Core.Cs;

internal static class Program
{
    private const int Count = SimWorld.SphereCount;
    private const ulong Seed = 0x5152_5354_5556_5758UL;

    [DllImport("ab_core", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr ab_snapshot_create(ulong seed);
    [DllImport("ab_core", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ab_snapshot_destroy(IntPtr handle);
    [DllImport("ab_core", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ab_snapshot_read_batch(IntPtr handle, IntPtr outPos, IntPtr outRot, int count);
    [DllImport("ab_core", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ab_snapshot_read_one(
        IntPtr handle, int index,
        out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float rw);

    private static ulong ChecksumArrays(float[] pos, float[] rot)
    {
        ulong h = 0xcbf29ce484222325UL;
        for (int i = 0; i < Count; i++)
        {
            h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(pos[i * 3])) * 0x100000001b3UL;
            h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(rot[i * 4])) * 0x100000001b3UL;
        }
        return h;
    }

    private static int Main(string[] args)
    {
        if (args.Length < 1) return 2;
        string arm = args[0];
        double warmupMs = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 5000.0;
        int framesPerRep = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 100000;
        int reps = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 15;
        string rawOut = args.Length > 4 ? args[4] : "";

        var pos = new float[Count * 3];
        var rot = new float[Count * 4];
        if (arm == "checksum")
        {
            IntPtr h = ab_snapshot_create(Seed);
            var hPos = GCHandle.Alloc(pos, GCHandleType.Pinned);
            var hRot = GCHandle.Alloc(rot, GCHandleType.Pinned);
            ulong chkRust;
            try { ab_snapshot_read_batch(h, hPos.AddrOfPinnedObject(), hRot.AddrOfPinnedObject(), Count); chkRust = ChecksumArrays(pos, rot); }
            finally { hPos.Free(); hRot.Free(); ab_snapshot_destroy(h); }
            Array.Clear(pos, 0, pos.Length); Array.Clear(rot, 0, rot.Length);
            new SnapshotBuffer(Seed).ReadBatch(pos, rot, Count);
            ulong chkCs = ChecksumArrays(pos, rot);
            Console.WriteLine($"{{\"s2_rust\":{chkRust},\"s2_cs\":{chkCs}}}");
            return chkRust == chkCs ? 0 : 1;
        }

        double[] frameMs = new double[reps * framesPerRep];
        int oneFrames = Math.Min(framesPerRep, 10000);
        double[] oneMs = new double[5 * oneFrames];
        if (arm == "rust")
        {
            IntPtr h = ab_snapshot_create(Seed);
            var hPos = GCHandle.Alloc(pos, GCHandleType.Pinned);
            var hRot = GCHandle.Alloc(rot, GCHandleType.Pinned);
            IntPtr pPos = hPos.AddrOfPinnedObject(), pRot = hRot.AddrOfPinnedObject();
            try
            {
                var (batchSamples, chkBatch) = Measure(() => ab_snapshot_read_batch(h, pPos, pRot, Count), pos, rot, warmupMs, framesPerRep, reps, frameMs);
                var (oneSamples, _) = Measure(() =>
                {
                    for (int i = 0; i < Count; i++)
                    {
                        ab_snapshot_read_one(h, i, out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float rw);
                        int p = i * 3; pos[p] = px; pos[p + 1] = py; pos[p + 2] = pz;
                        int r = i * 4; rot[r] = rx; rot[r + 1] = ry; rot[r + 2] = rz; rot[r + 3] = rw;
                    }
                }, pos, rot, 1000.0, oneFrames, 5, oneMs);
                if (!string.IsNullOrEmpty(rawOut)) WriteRawDoubles(rawOut, frameMs);
                Console.WriteLine($"{{\"arm\":\"rust\",\"frames_per_rep\":{framesPerRep},\"chk\":{chkBatch},\"batch_ms\":[{batchSamples}],\"per_entity_ms\":[{oneSamples}]}}");
            }
            finally { hPos.Free(); hRot.Free(); ab_snapshot_destroy(h); }
        }
        else if (arm == "cs")
        {
            var buf = new SnapshotBuffer(Seed);
            var (batchSamples, chkBatch) = Measure(() => buf.ReadBatch(pos, rot, Count), pos, rot, warmupMs, framesPerRep, reps, frameMs);
            var (oneSamples, _) = Measure(() =>
            {
                for (int i = 0; i < Count; i++)
                {
                    buf.ReadOne(i, out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float rw);
                    int p = i * 3; pos[p] = px; pos[p + 1] = py; pos[p + 2] = pz;
                    int r = i * 4; rot[r] = rx; rot[r + 1] = ry; rot[r + 2] = rz; rot[r + 3] = rw;
                }
            }, pos, rot, 1000.0, oneFrames, 5, oneMs);
            if (!string.IsNullOrEmpty(rawOut)) WriteRawDoubles(rawOut, frameMs);
            Console.WriteLine($"{{\"arm\":\"cs\",\"frames_per_rep\":{framesPerRep},\"chk\":{chkBatch},\"batch_ms\":[{batchSamples}],\"per_entity_ms\":[{oneSamples}]}}");
        }
        else return 2;
        return 0;
    }

    private static void WriteRawDoubles(string path, double[] data)
    {
        byte[] bytes = new byte[data.Length * 8];
        Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
    }

    private static (string Samples, ulong Chk) Measure(Action fn, float[] pos, float[] rot, double warmupMs, int framesPerRep, int reps, double[] frameMs)
    {
        Array.Clear(pos, 0, pos.Length); Array.Clear(rot, 0, rot.Length);
        fn();
        ulong chkBefore = ChecksumArrays(pos, rot);
        double tickToMs = 1000.0 / Stopwatch.Frequency;
        long wStart = Stopwatch.GetTimestamp();
        while ((Stopwatch.GetTimestamp() - wStart) * tickToMs < warmupMs)
            for (int f = 0; f < framesPerRep; f++) fn();
        var list = new List<string>(reps);
        int idx = 0;
        for (int r = 0; r < reps; r++)
        {
            long repT0 = Stopwatch.GetTimestamp();
            for (int f = 0; f < framesPerRep; f++)
            {
                long t0 = Stopwatch.GetTimestamp();
                fn();
                frameMs[idx++] = (Stopwatch.GetTimestamp() - t0) * tickToMs;
            }
            list.Add((((Stopwatch.GetTimestamp() - repT0) * tickToMs) / framesPerRep).ToString("F6", CultureInfo.InvariantCulture));
        }
        ulong chkAfter = ChecksumArrays(pos, rot);
        if (chkAfter != chkBefore) throw new InvalidOperationException($"S2 checksum changed: {chkBefore} vs {chkAfter}");
        return (string.Join(",", list), chkAfter);
    }
}
