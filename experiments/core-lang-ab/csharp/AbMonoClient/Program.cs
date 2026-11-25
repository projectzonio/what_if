using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
    private static extern int ab_snapshot_read_batch(IntPtr handle, [Out] float[] outPos, [Out] float[] outRot, int count);

    [DllImport("ab_core", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ab_snapshot_read_one(
        IntPtr handle, int index,
        out float px, out float py, out float pz,
        out float rx, out float ry, out float rz, out float rw);

    private static ulong ChecksumArrays(float[] pos, float[] rot)
    {
        ulong h = 0xcbf29ce484222325UL;
        for (int i = 0; i < 64; i++)
        {
            uint p = (uint)BitConverter.ToInt32(BitConverter.GetBytes(pos[i * 3]), 0);
            uint r = (uint)BitConverter.ToInt32(BitConverter.GetBytes(rot[i * 4]), 0);
            h = (h ^ p) * 0x100000001b3UL;
            h = (h ^ r) * 0x100000001b3UL;
        }
        return h;
    }

    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: AbMonoClient <arm: rust|cs|checksum> [warmup_ms] [rep_ms] [reps]");
            return 2;
        }
        string arm = args[0];
        double warmupMs = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 5000.0;
        double repMs = args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 550.0;
        int reps = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 15;

        var pos = new float[Count * 3];
        var rot = new float[Count * 4];

        if (arm == "checksum")
        {
            IntPtr h = ab_snapshot_create(Seed);
            ab_snapshot_read_batch(h, pos, rot, Count);
            ulong chkRust = ChecksumArrays(pos, rot);
            ab_snapshot_destroy(h);

            var buf = new SnapshotBuffer(Seed);
            buf.ReadBatch(pos, rot, Count);
            ulong chkCs = ChecksumArrays(pos, rot);

            Console.WriteLine($"{{\"s2_rust\":{chkRust},\"s2_cs\":{chkCs}}}");
            return chkRust == chkCs ? 0 : 1;
        }

        if (arm == "rust")
        {
            IntPtr h = ab_snapshot_create(Seed);
            try
            {
                var (batchSamples, chkBatch) = Measure(() => { ab_snapshot_read_batch(h, pos, rot, Count); return ChecksumArrays(pos, rot); }, warmupMs, repMs, reps);
                var (oneSamples, _) = Measure(() =>
                {
                    for (int i = 0; i < Count; i++)
                    {
                        ab_snapshot_read_one(h, i, out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float rw);
                        int p = i * 3; pos[p] = px; pos[p + 1] = py; pos[p + 2] = pz;
                        int r = i * 4; rot[r] = rx; rot[r + 1] = ry; rot[r + 2] = rz; rot[r + 3] = rw;
                    }
                    return ChecksumArrays(pos, rot);
                }, 1000.0, repMs, 5);
                Console.WriteLine($"{{\"arm\":\"rust\",\"chk\":{chkBatch},\"batch_ms\":[{batchSamples}],\"per_entity_ms\":[{oneSamples}]}}");
            }
            finally { ab_snapshot_destroy(h); }
        }
        else if (arm == "cs")
        {
            var buf = new SnapshotBuffer(Seed);
            var (batchSamples, chkBatch) = Measure(() => { buf.ReadBatch(pos, rot, Count); return ChecksumArrays(pos, rot); }, warmupMs, repMs, reps);
            var (oneSamples, _) = Measure(() =>
            {
                for (int i = 0; i < Count; i++)
                {
                    buf.ReadOne(i, out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float rw);
                    int p = i * 3; pos[p] = px; pos[p + 1] = py; pos[p + 2] = pz;
                    int r = i * 4; rot[r] = rx; rot[r + 1] = ry; rot[r + 2] = rz; rot[r + 3] = rw;
                }
                return ChecksumArrays(pos, rot);
            }, 1000.0, repMs, 5);
            Console.WriteLine($"{{\"arm\":\"cs\",\"chk\":{chkBatch},\"batch_ms\":[{batchSamples}],\"per_entity_ms\":[{oneSamples}]}}");
        }
        else return 2;

        return 0;
    }

    private static (string Samples, ulong Chk) Measure(Func<ulong> fn, double warmupMs, double repMs, int reps)
    {
        var wSw = Stopwatch.StartNew();
        ulong chk = 0;
        while (wSw.Elapsed.TotalMilliseconds < warmupMs) chk = fn();

        // Calibrate frames per rep
        var cSw = Stopwatch.StartNew();
        int calFrames = 0;
        while (cSw.Elapsed.TotalMilliseconds < 100.0) { chk = fn(); calFrames++; }
        int framesPerRep = Math.Max(100, (int)Math.Ceiling(calFrames * (repMs / Math.Max(cSw.Elapsed.TotalMilliseconds, 1.0))));

        var list = new List<string>(reps);
        for (int r = 0; r < reps; r++)
        {
            var sw = Stopwatch.StartNew();
            for (int f = 0; f < framesPerRep; f++) chk = fn();
            sw.Stop();
            list.Add((sw.Elapsed.TotalMilliseconds / framesPerRep).ToString("F6", CultureInfo.InvariantCulture));
        }
        return (string.Join(",", list), chk);
    }
}
