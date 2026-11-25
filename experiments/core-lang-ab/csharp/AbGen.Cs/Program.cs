using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using WhatIf.Core.Cs;
using WhatIf.Planet;
using WhatIf.Planet.WorldGen;

internal static class Program
{
    public static SectorData BuildAdaptedSector()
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

    private static int Main(string[] args)
    {
        if (args.Length < 1) return 2;
        string shmName = args[0];
        SectorData sector = BuildAdaptedSector();
        int shmBytes = 64 + SectorData.Count * 8;

        using var mmf = MemoryMappedFile.CreateOrOpen(shmName, shmBytes);
        using var acc = mmf.CreateViewAccessor(0, shmBytes);

        var proc = Process.GetCurrentProcess();
        acc.Write(48 + SectorData.Count * 8, proc.ProcessorAffinity.ToInt64());
        acc.Write(56 + SectorData.Count * 8, (int)proc.PriorityClass);

        void WriteSector()
        {
            acc.Write(0, sector.Version);
            acc.Write(8, sector.Hash);
            acc.Write(16, sector.X0);
            acc.Write(24, sector.Z0);
            acc.Write(32, sector.InvDx);
            acc.Write(40, sector.InvDz);
            acc.WriteArray(48, sector.Heights, 0, SectorData.Count);
            sector.Version++;
        }

        WriteSector();
        using var stdin = Console.OpenStandardInput();
        using var stdout = Console.OpenStandardOutput();
        stdout.WriteByte(1);
        stdout.Flush();

        var buf = new byte[1];
        while (stdin.Read(buf, 0, 1) == 1)
        {
            WriteSector();
            stdout.WriteByte(1);
            stdout.Flush();
        }
        return 0;
    }
}
