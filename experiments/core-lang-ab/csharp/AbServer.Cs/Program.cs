using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using WhatIf.Core.Cs;
using WhatIf.Planet;
using WhatIf.Planet.WorldGen;

internal static class Program
{
    private static SectorData BuildAdaptedSector()
    {
        var id = new SectorId(0, SectorId.PerFaceSide / 2, SectorId.PerFaceSide / 2);
        var input = SectorPlanetInput.Build(id, 42UL);
        var adapted = new AdaptedSector();
        SectorAdapter.Build(input, SectorAdapter.Model(input), adapted);

        var data = new SectorData { Version = 1 };
        double minX = double.MaxValue, maxX = double.MinValue;
        double minZ = double.MaxValue, maxZ = double.MinValue;
        for (int i = 0; i < SectorData.Count; i++)
        {
            if (adapted.X[i] < minX) minX = adapted.X[i];
            if (adapted.X[i] > maxX) maxX = adapted.X[i];
            if (adapted.Z[i] < minZ) minZ = adapted.Z[i];
            if (adapted.Z[i] > maxZ) maxZ = adapted.Z[i];
            data.Heights[i] = adapted.Taper[i] == 0.0
                ? adapted.PlanetBase[i]
                : adapted.PlanetBase[i] + adapted.Taper[i] * adapted.Contribution[i];
        }
        data.X0 = minX;
        data.Z0 = minZ;
        data.InvDx = 64.0 / (maxX - minX);
        data.InvDz = 64.0 / (maxZ - minZ);
        data.Hash = SectorData.ComputeHash(data.Heights);
        return data;
    }

    private static (double Ms, ulong Chk, WorkloadStats Wl) RunS1Rep(
        SectorData sector, ulong ticks, ulong everyN, int worldsPerRep, double[]? tickMs, int tickOffset)
    {
        var worlds = new SimWorld[worldsPerRep];
        for (int w = 0; w < worldsPerRep; w++)
            worlds[w] = new SimWorld(0x1337_BEEF_CAFE_0001UL + (ulong)w, sector);

        double tickToMs = 1000.0 / Stopwatch.Frequency;
        int idx = tickOffset;
        long repT0 = Stopwatch.GetTimestamp();
        for (int w = 0; w < worldsPerRep; w++)
        {
            var world = worlds[w];
            for (ulong t = 0; t < ticks; t++)
            {
                bool verify = (t % everyN) == 0;
                long t0 = Stopwatch.GetTimestamp();
                world.TickAuthority(sector, verify);
                if (tickMs != null) tickMs[idx++] = (Stopwatch.GetTimestamp() - t0) * tickToMs;
            }
        }
        double elapsedMs = (Stopwatch.GetTimestamp() - repT0) * tickToMs;
        return (elapsedMs, worlds[worldsPerRep - 1].Checksum(), worlds[0].ComputeWorkloadStats(sector));
    }

    private static string WlJson(WorkloadStats w) =>
        $"{{\"max_cell_occupancy\":{w.MaxCellOccupancy},\"out_of_sector\":{w.OutOfSector},\"collision_pairs\":{w.CollisionPairs}}}";

    private static string MeasureKernel(string name, Func<ulong> fn, double warmupMs, double repMs, int reps)
    {
        var wSw = Stopwatch.StartNew();
        ulong chk = 0;
        while (wSw.Elapsed.TotalMilliseconds < warmupMs) chk ^= fn();

        var times = new List<string>(reps);
        for (int r = 0; r < reps; r++)
        {
            ulong count = 0;
            var rSw = Stopwatch.StartNew();
            while (rSw.Elapsed.TotalMilliseconds < repMs)
            {
                chk ^= fn();
                count++;
            }
            double msPerOp = rSw.Elapsed.TotalMilliseconds / count;
            times.Add(msPerOp.ToString("F6", CultureInfo.InvariantCulture));
        }
        return $"\"{name}\":{{\"chk\":{chk},\"ms\":[{string.Join(",", times)}]}}";
    }

    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: AbServer.Cs <mode> [warmup_ms] [ticks_or_rep_ms] [reps] [worlds_per_rep]");
            return 2;
        }
        string mode = args[0];
        double warmupMs = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 5000.0;
        double arg2 = args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 240.0;
        int reps = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 15;
        int worldsPerRep = args.Length > 4 ? int.Parse(args[4], CultureInfo.InvariantCulture) : 1;

        SectorData sector = BuildAdaptedSector();

        if (mode == "checksum")
        {
            var (_, c1a, _) = RunS1Rep(sector, 120, 1, 1, null, 0);
            var (_, c1b, _) = RunS1Rep(sector, 120, 60, 1, null, 0);
            ulong k1 = Kernels.K1Time();
            ulong k2 = Kernels.K2Normalize();
            ulong k3 = Kernels.K3Revision64();
            ulong k4 = Kernels.K4Island(sector);
            ulong k6 = Kernels.K6Soa1M();
            Console.WriteLine($"{{\"s1a\":{c1a},\"s1b\":{c1b},\"k1\":{k1},\"k2\":{k2},\"k3\":{k3},\"k4\":{k4},\"k6\":{k6}}}");
            return 0;
        }

        if (mode == "kernels")
        {
            double repMs = args.Length > 2 ? arg2 : 550.0;
            var items = new[]
            {
                MeasureKernel("k1", Kernels.K1Time, warmupMs, repMs, reps),
                MeasureKernel("k2", Kernels.K2Normalize, warmupMs, repMs, reps),
                MeasureKernel("k3", Kernels.K3Revision64, warmupMs, repMs, reps),
                MeasureKernel("k6", Kernels.K6Soa1M, warmupMs, repMs, reps),
                MeasureKernel("k4", () => Kernels.K4Island(sector), warmupMs, repMs, reps),
            };
            Console.WriteLine("{" + string.Join(",", items) + "}");
            return 0;
        }

        ulong everyN = mode switch
        {
            "s1a" => 1UL,
            "s1b" => 60UL,
            _ => throw new ArgumentException($"Unknown mode: {mode}"),
        };

        ulong ticksPerRep = (ulong)Math.Max(1.0, arg2);
        int totalTicksPerRep = (int)ticksPerRep * worldsPerRep;
        WorkloadStats wlStart = new SimWorld(0x1337_BEEF_CAFE_0001UL, sector).ComputeWorkloadStats(sector);

        var wSw = Stopwatch.StartNew();
        ulong lastChk = 0;
        while (wSw.Elapsed.TotalMilliseconds < warmupMs)
        {
            var (_, chk, _) = RunS1Rep(sector, ticksPerRep, everyN, worldsPerRep, null, 0);
            lastChk = chk;
        }

        double[] tickMs = new double[reps * totalTicksPerRep];
        var samples = new List<string>(reps);
        var repTotals = new List<string>(reps);
        WorkloadStats wlEnd = default;
        for (int r = 0; r < reps; r++)
        {
            var (ms, chk, wl) = RunS1Rep(sector, ticksPerRep, everyN, worldsPerRep, tickMs, r * totalTicksPerRep);
            lastChk = chk;
            wlEnd = wl;
            samples.Add((ms / totalTicksPerRep).ToString("F6", CultureInfo.InvariantCulture));
            repTotals.Add(ms.ToString("F3", CultureInfo.InvariantCulture));
        }

        var tickStrs = new string[tickMs.Length];
        for (int i = 0; i < tickMs.Length; i++) tickStrs[i] = tickMs[i].ToString("F5", CultureInfo.InvariantCulture);
        var proc = Process.GetCurrentProcess();
        long aff = OperatingSystem.IsWindows() ? proc.ProcessorAffinity.ToInt64() : 0;
        Console.WriteLine(
            $"{{\"mode\":\"{mode}\",\"ticks_per_rep\":{ticksPerRep},\"worlds_per_rep\":{worldsPerRep},\"chk\":{lastChk}," +
            $"\"affinity\":{aff},\"priority\":{(int)proc.PriorityClass},\"peak_ws_bytes\":{proc.PeakWorkingSet64}," +
            $"\"workload_start\":{WlJson(wlStart)},\"workload_end\":{WlJson(wlEnd)}," +
            $"\"ms_per_tick\":[{string.Join(",", samples)}],\"rep_total_ms\":[{string.Join(",", repTotals)}]," +
            $"\"tick_ms\":[{string.Join(",", tickStrs)}]}}");
        return 0;
    }
}
