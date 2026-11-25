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

    private static (double Ms, ulong Chk) RunS1Ticks(SectorData sector, ulong ticks, ulong everyN)
    {
        var world = new SimWorld(0x1337_BEEF_CAFE_0001UL, sector);
        var sw = Stopwatch.StartNew();
        for (ulong t = 0; t < ticks; t++)
        {
            bool verify = (t % everyN) == 0;
            world.TickAuthority(sector, verify);
        }
        sw.Stop();
        return (sw.Elapsed.TotalMilliseconds, world.Checksum());
    }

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
            Console.Error.WriteLine("Usage: AbServer.Cs <mode> [warmup_ms] [rep_ms] [reps]");
            return 2;
        }
        string mode = args[0];
        double warmupMs = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 5000.0;
        double repMs = args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 550.0;
        int reps = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 15;

        SectorData sector = BuildAdaptedSector();

        if (mode == "checksum")
        {
            var (_, c1a) = RunS1Ticks(sector, 120, 1);
            var (_, c1b) = RunS1Ticks(sector, 120, 60);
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

        var (calMs, _) = RunS1Ticks(sector, 60, everyN);
        double ticksPerSec = 60.0 / Math.Max(calMs / 1000.0, 1e-6);
        ulong warmupTicks = Math.Max(60UL, (ulong)((warmupMs / 1000.0) * ticksPerSec));
        ulong repTicks = Math.Max(60UL, (ulong)((repMs / 1000.0) * ticksPerSec));

        var (_, wChk) = RunS1Ticks(sector, warmupTicks, everyN);
        var samples = new List<string>(reps);
        ulong lastChk = wChk;
        for (int r = 0; r < reps; r++)
        {
            var (ms, chk) = RunS1Ticks(sector, repTicks, everyN);
            lastChk = chk;
            samples.Add((ms / repTicks).ToString("F6", CultureInfo.InvariantCulture));
        }
        Console.WriteLine($"{{\"mode\":\"{mode}\",\"ticks_per_rep\":{repTicks},\"chk\":{lastChk},\"ms_per_tick\":[{string.Join(",", samples)}]}}");
        return 0;
    }
}
