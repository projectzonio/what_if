using System;
using System.Collections.Generic;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;

static class TerrainStepDiag
{
    public struct SpawnCase
    {
        public string Name;
        public ulong Seed;
        public PlanetTerrainProfile Profile;
        public Vec3 Dir;
    }

    public static readonly SpawnCase[] Spawns =
    {
        new SpawnCase { Name = "p20_mountains", Seed = Planet2Spawns.DefaultSeedV2, Profile = PlanetTerrainProfile.V2, Dir = new Vec3(0.91453, -0.08786, -0.39487).Normalized() },
        new SpawnCase { Name = "p20_canyon",    Seed = Planet2Spawns.DefaultSeedV2, Profile = PlanetTerrainProfile.V2, Dir = new Vec3(0.90296, -0.22565, -0.36572).Normalized() },
        new SpawnCase { Name = "p20_river",     Seed = Planet2Spawns.DefaultSeedV2, Profile = PlanetTerrainProfile.V2, Dir = new Vec3(-0.07687, 0.28607, -0.95512).Normalized() },
        new SpawnCase { Name = "p20_desert",    Seed = Planet2Spawns.DefaultSeedV2, Profile = PlanetTerrainProfile.V2, Dir = new Vec3(0.99809, 0.00092, 0.06176).Normalized() },
        new SpawnCase { Name = "p20_city",      Seed = Planet2Spawns.DefaultSeedV2, Profile = PlanetTerrainProfile.V2, Dir = new Vec3(-0.29333, -0.64838, -0.70254).Normalized() },
        new SpawnCase { Name = "p1",            Seed = 1UL,                       Profile = PlanetTerrainProfile.V1, Dir = new Vec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151).Normalized() },
    };

    public struct SpawnReport
    {
        public string Name;
        public double MaxGridStepM;
        public int StepsOver12M;
        public int BoundaryMismatches;
        public double MaxBoundaryDiffM;
        public double MaxFarMismatchM;
        public double MaxBaseVsSurfaceM;
        public int SectorsChecked;
        public int SettlementsNear;
        public string WorstStepNote;
    }

    public static SpawnReport Analyze(SpawnCase sc, int halfGrid = 5)
    {
        var w = new AnchorWorld(sc.Seed, sc.Profile);
        var surf = new PlanetSurface(sc.Seed, sc.Profile);
        var center = SectorId.At(sc.Dir);
        int maxIdx = (1 << 15) - 1;
        var sectorList = new List<SectorId>();
        var regions = new HashSet<RegionId>();

        for (int dr = -halfGrid; dr <= halfGrid; dr++)
        {
            int r = center.Row + dr;
            if (r < 0 || r > maxIdx) continue;
            for (int dc = -halfGrid; dc <= halfGrid; dc++)
            {
                int c = center.Col + dc;
                if (c < 0 || c > maxIdx) continue;
                var id = new SectorId(center.Face, r, c);
                sectorList.Add(id);
                regions.Add(id.Region);
            }
        }

        // Also include sectors around any nearby settlement perimeter
        var nearSettlements = w.Field.Within(sc.Dir, 3500.0, 0);
        foreach (var s in nearSettlements)
        {
            var ch = new Chart(s.Dir);
            for (int a = 0; a < 8; a++)
            {
                double ang = a * Math.PI * 0.25;
                double rad = s.RadiusM + AnchorParams.BlendM * 0.5;
                var d = ch.ToDir(Math.Cos(ang) * rad, Math.Sin(ang) * rad);
                var sid = SectorId.At(d);
                if (!sectorList.Contains(sid))
                {
                    sectorList.Add(sid);
                    regions.Add(sid.Region);
                }
            }
        }

        foreach (var reg in regions) w.Prepare(reg);

        var built = new Dictionary<SectorId, double[]>();
        double maxStep = 0;
        int stepsOver12 = 0;
        double maxFarMismatch = 0;
        double maxBaseVsSurface = 0;
        string worstNote = "-";
        const int V = AdaptedSector.Verts;
        double R = CubeSphere.Radius;

        foreach (var id in sectorList)
        {
            var o = new AdaptedSector();
            AnchorSector.Build(w, new QuadSector(id), o);
            var hs = new double[AdaptedSector.Count];
            for (int n = 0; n < AdaptedSector.Count; n++)
            {
                double h = o.World[n].Length - R;
                hs[n] = h;
                Vec3 d = o.World[n].Normalized();
                double farH = surf.Height(d);
                double baseErr = Math.Abs(o.PlanetBase[n] - farH);
                if (baseErr > maxBaseVsSurface) maxBaseVsSurface = baseErr;
                if (o.Surface[n] == 0 && Math.Abs(o.Contribution[n]) < 1e-6)
                {
                    double diff = Math.Abs(h - farH);
                    if (diff > maxFarMismatch) maxFarMismatch = diff;
                }
            }
            built[id] = hs;

            for (int j = 0; j < V; j++)
            {
                for (int i = 0; i < V; i++)
                {
                    int n = j * V + i;
                    double h0 = hs[n];
                    if (i + 1 < V)
                    {
                        double dh = Math.Abs(hs[n + 1] - h0);
                        if (dh > 12.0) stepsOver12++;
                        if (dh > maxStep) { maxStep = dh; worstNote = $"{id} ({i},{j})->({i + 1},{j}) surf={o.Surface[n]}/{o.Surface[n + 1]}"; }
                    }
                    if (j + 1 < V)
                    {
                        double dh = Math.Abs(hs[n + V] - h0);
                        if (dh > 12.0) stepsOver12++;
                        if (dh > maxStep) { maxStep = dh; worstNote = $"{id} ({i},{j})->({i},{j + 1}) surf={o.Surface[n]}/{o.Surface[n + V]}"; }
                    }
                }
            }
        }

        int boundaryBad = 0;
        double maxBoundaryDiff = 0;
        foreach (var kv in built)
        {
            var id = kv.Key;
            var hs = kv.Value;
            var east = new SectorId(id.Face, id.Row, id.Col + 1);
            if (built.TryGetValue(east, out var ehs))
            {
                for (int j = 0; j < V; j++)
                {
                    double diff = Math.Abs(hs[j * V + (V - 1)] - ehs[j * V]);
                    if (diff > maxBoundaryDiff) maxBoundaryDiff = diff;
                    if (diff > 1e-4) boundaryBad++;
                }
            }
            var north = new SectorId(id.Face, id.Row + 1, id.Col);
            if (built.TryGetValue(north, out var nhs))
            {
                for (int i = 0; i < V; i++)
                {
                    double diff = Math.Abs(hs[(V - 1) * V + i] - nhs[i]);
                    if (diff > maxBoundaryDiff) maxBoundaryDiff = diff;
                    if (diff > 1e-4) boundaryBad++;
                }
            }
        }

        return new SpawnReport
        {
            Name = sc.Name,
            MaxGridStepM = maxStep,
            StepsOver12M = stepsOver12,
            BoundaryMismatches = boundaryBad,
            MaxBoundaryDiffM = maxBoundaryDiff,
            MaxFarMismatchM = maxFarMismatch,
            MaxBaseVsSurfaceM = maxBaseVsSurface,
            SectorsChecked = sectorList.Count,
            SettlementsNear = nearSettlements.Count,
            WorstStepNote = worstNote,
        };
    }

    public static bool Passes(SpawnReport r) =>
        r.MaxGridStepM <= 12.0 && r.BoundaryMismatches == 0 && r.MaxBaseVsSurfaceM <= 12.0 && r.MaxFarMismatchM <= 15.0;

    public static int RunCli()
    {
        int bad = 0;
        foreach (var sc in Spawns)
        {
            var r = Analyze(sc);
            bool ok = Passes(r);
            if (!ok) bad++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {r.Name,-14} sectors={r.SectorsChecked,3} settl={r.SettlementsNear} maxStep={r.MaxGridStepM,7:F2}m (>12m:{r.StepsOver12M}) bndDiff={r.MaxBoundaryDiffM:E2}m baseVsSurf={r.MaxBaseVsSurfaceM,6:F2}m farDiff={r.MaxFarMismatchM,6:F2}m [{r.WorstStepNote}]");
        }
        return bad == 0 ? 0 : 1;
    }

    public static void RunRegression(Action<string, bool, string> check)
    {
        foreach (var sc in Spawns)
        {
            var r = Analyze(sc, 3);
            check($"RG-210 terrain step diag ({sc.Name})", Passes(r),
                $"maxStep={r.MaxGridStepM:F2}m (>12m:{r.StepsOver12M}) bnd={r.BoundaryMismatches} baseVsSurf={r.MaxBaseVsSurfaceM:F2}m farDiff={r.MaxFarMismatchM:F2}m");
        }
    }
}
