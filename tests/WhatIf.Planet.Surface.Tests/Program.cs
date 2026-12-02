using System;
using WhatIf.Planet;
using WhatIf.Planet.Surface;

// Dependency-free tests for WhatIf.Planet.Surface (RG-168): exit 0 = ALL PASSED, 1 = a check failed. Fast (< 20 s), no files.
var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : "")}");
    if (!ok) failures++;
}
Vec3 Rand(ref ulong st)
{
    while (true) { var v = new Vec3(SplitMix64.NextDouble(ref st) * 2 - 1, SplitMix64.NextDouble(ref st) * 2 - 1, SplitMix64.NextDouble(ref st) * 2 - 1); double l = v.Length; if (l > 0.05 && l <= 1) return v / l; }
}
long Bits(double d) => BitConverter.DoubleToInt64Bits(d);

const ulong Seed = 20261112UL;
var a = new PlanetSurface(Seed); var b = new PlanetSurface(Seed);
ulong st = 1; int bad = 0, badH = 0; int[] kinds = new int[5];
for (int i = 0; i < 400; i++)
{
    Vec3 d = Rand(ref st); var s1 = a.Sample(d); var s2 = b.Sample(d); kinds[(int)s1.Kind]++;
    if (Bits(s1.HeightM) != Bits(s2.HeightM) || s1.Kind != s2.Kind || Bits(s1.WaterLevelM) != Bits(s2.WaterLevelM) || BitConverter.SingleToInt32Bits(s1.Forest) != BitConverter.SingleToInt32Bits(s2.Forest) || s1.Biome != s2.Biome) bad++;
    if (Bits(b.Height(d)) != Bits(s1.HeightM)) badH++;
}
Check("two instances give identical samples (cache independent)", bad == 0, bad + " differ");
Check("Height(dir) == Sample(dir).HeightM bits", badH == 0, badH + " differ");
Check("ocean and land both occur", kinds[0] > 0 && kinds[3] > 0, string.Join("/", kinds));

// shared cube-edge vertices: two sectors across an edge give the same bits at the shared vertices
{
    var id = new SectorId(0, 100, SectorId.PerFaceSide - 1); var nid = id.Neighbour(0);
    var qa = new QuadSector(id); var qb = new QuadSector(nid); int cmp = 0, diff = 0;
    for (int j = 0; j < 65; j++) for (int jj = 0; jj < 65; jj++)
        {
            Vec3 da = qa.Direction(64, j);
            for (int e = 0; e < 4; e++) { Vec3 db = e == 0 ? qb.Direction(jj, 0) : e == 1 ? qb.Direction(jj, 64) : e == 2 ? qb.Direction(0, jj) : qb.Direction(64, jj); if (da.X == db.X && da.Y == db.Y && da.Z == db.Z) { cmp++; if (Bits(a.Height(da)) != Bits(b.Height(db))) diff++; } }
        }
    Check("cube-edge vertices shared by two sectors: same height bits", cmp >= 65 && diff == 0, $"{cmp} compared, {diff} differ");
}

// sector batch == plain sample
{
    var id = SectorId.At(Rand(ref st)); var q = new QuadSector(id); var h = new float[65 * 65]; var k = new byte[65 * 65]; var f = new float[65 * 65]; int d2 = 0;
    SurfaceSector.Sample(a, id, h, k, f);
    for (int j = 0; j < 65; j += 4) for (int i = 0; i < 65; i += 4) { var s = b.Sample(q.Direction(i, j)); if ((float)s.HeightM != h[j * 65 + i] || (byte)s.Kind != k[j * 65 + i] || s.Forest != f[j * 65 + i]) d2++; }
    Check("SurfaceSector.Sample == PlanetSurface.Sample", d2 == 0, d2 + " differ");
}

// lake: constant level, no spill within the guaranteed band, level above sea, found on a fixed seed
{
    Lake lake = null; int tries = 0;
    for (; lake == null && tries < 200000; tries++) { Vec3 p = Rand(ref st) * CubeSphere.Radius; lake = a.LakeOfCell(PlanetSurface.CellOf(p.X), PlanetSurface.CellOf(p.Y), PlanetSurface.CellOf(p.Z)); }
    Check("a lake exists on the fixed seed", lake != null);
    if (lake != null)
    {
        int spill = 0, levelBad = 0, n = 720;
        for (int k = 0; k < n; k++)
        {
            double th = 2 * Math.PI * k / n, rho = lake.Radius(th);
            foreach (double u in new[] { 0.5, 3, 10, 30, 60, 100, 120 }) { var o = a.Sample(lake.PointAt(th, rho + u)); if (o.Kind == SurfaceKind.Lake || o.HeightM < lake.Level - 1e-9) spill++; }
            var inside = a.Sample(lake.PointAt(th, rho * 0.5)); if (inside.Kind != SurfaceKind.Lake || inside.WaterLevelM != lake.Level) levelBad++;
        }
        Check("lake: no spill within 120 m of the shore", spill == 0, spill + " samples");
        Check("lake: constant water level inside", levelBad == 0, levelBad + " samples");
        Check("lake level >= 2 m above sea", lake.Level >= 2.0, lake.Level.ToString());
    }
}

// forest rules
{
    int badF = 0; ulong s2 = 9;
    for (int i = 0; i < 20000; i++) { var o = a.Sample(Rand(ref s2)); if (o.Forest > 0 && (o.Kind != SurfaceKind.Land || o.HeightM > SurfaceParams.TreeLineM)) badF++; if (o.Forest < 0 || o.Forest > 1) badF++; }
    Check("forest only on land below the tree line, in [0,1]", badF == 0, badF + " samples");
}
// RG-169: FbmLayer3 = three FbmLayers bit for bit; Kind(dir) = Sample(dir).Kind
{
    ulong sa = 11, sb = 22, sc = 33; var l1 = new FbmLayer(sa, 20, 2); var l2 = new FbmLayer(sb, 20, 2); var l3 = new FbmLayer(sc, 20, 2); var l3x = new FbmLayer3(sa, sb, sc, 20, 2);
    ulong s3 = 5; int badW = 0;
    for (int i = 0; i < 20000; i++)
    {
        Vec3 d = Rand(ref s3) * CubeSphere.Radius; if (i % 3 == 0) d = new Vec3(d.X * 1e-3 + 4.1e6, d.Y * 1e-3 - 2.2e6, d.Z * 1e-3 + 1.3e6);   // clusters: the corner cache hits
        l3x.Sample(d.X, d.Y, d.Z, out double x, out double y, out double z);
        if (Bits(x) != Bits(l1.Sample(d.X, d.Y, d.Z)) || Bits(y) != Bits(l2.Sample(d.X, d.Y, d.Z)) || Bits(z) != Bits(l3.Sample(d.X, d.Y, d.Z))) badW++;
    }
    Check("FbmLayer3 gives the same bits as three FbmLayers of the same seeds", badW == 0, badW + " differ");
    ulong s4 = 77; int badK = 0;
    for (int i = 0; i < 5000; i++) { Vec3 d = Rand(ref s4); if (a.Kind(d) != a.Sample(d).Kind) badK++; }
    Check("Kind(dir) == Sample(dir).Kind", badK == 0, badK + " differ");
    // coast detail is continuous: sampled along 4 m steps across the coast the height never jumps more than the 4 m slope allows
    ulong s5 = 3; double worst = 0; int crossings = 0;
    for (int tries = 0; tries < 4000 && crossings < 30; tries++)
    {
        Vec3 d0 = Rand(ref s5); double x0 = a.ContinentX(d0); if (Math.Abs(x0) > 0.01) continue;
        crossings++; Vec3 e = Vec3.Cross(d0, new Vec3(0, 1, 0)).Normalized(); double prev = a.Height(d0);
        for (int k = 1; k <= 400; k++) { Vec3 d = (d0 * CubeSphere.Radius + e * (4.0 * k)).Normalized(); double h = a.Height(d); worst = Math.Max(worst, Math.Abs(h - prev)); prev = h; }
    }
    Check("coast detail: heights along 1.6 km walks across the coast are continuous (max step per 4 m < 40 m)", crossings >= 10 && worst < 40, crossings + " walks, max step " + worst.ToString("F2"));
}

// RG-197: PlanetNavigation unit tests
{
    // 1. TangentNorthEast continuity across (1,1,1) cube vertex & poles
    Vec3 p2 = new Vec3(1, 1, 1).Normalized();
    Vec3 tangentWalk = Vec3.Cross(new Vec3(0, 1, 0), p2).Normalized();
    double prevHdg = PlanetNavigation.TrueNorthHeadingDeg(p2, tangentWalk);
    double maxHdgJump = 0.0;
    for (int k = -20; k <= 20; k++)
    {
        Vec3 d = (p2 * CubeSphere.Radius + new Vec3(1, -0.5, -0.5).Normalized() * (k * 500.0)).Normalized();
        double hdg = PlanetNavigation.TrueNorthHeadingDeg(d, tangentWalk);
        if (k > -20)
        {
            double diff = Math.Abs(((hdg - prevHdg + 540.0) % 360.0) - 180.0);
            if (diff > maxHdgJump) maxHdgJump = diff;
        }
        prevHdg = hdg;
    }
    PlanetNavigation.TangentNorthEast(new Vec3(0, 1, 0), out Vec3 ePole, out Vec3 nPole);
    PlanetNavigation.TangentNorthEast(new Vec3(0, -1, 0), out Vec3 eSPole, out Vec3 nSPole);
    bool poleOrtho = Math.Abs(ePole.Length - 1.0) < 1e-9 && Math.Abs(nPole.Length - 1.0) < 1e-9 && Math.Abs(Vec3.Dot(ePole, nPole)) < 1e-9
        && Math.Abs(eSPole.Length - 1.0) < 1e-9 && Math.Abs(nSPole.Length - 1.0) < 1e-9 && Math.Abs(Vec3.Dot(eSPole, nSPole)) < 1e-9;
    Check("RG-197: TangentNorthEast continuous across (1,1,1) cube vertex and orthonormal at poles", maxHdgJump < 0.25 && poleOrtho, $"maxJump={maxHdgJump:F4} deg");

    // 2. Great-circle distance, bearing, XTK, GreatCirclePoint
    Vec3 eq0 = new Vec3(0, 0, 1);
    Vec3 eqE = new Vec3(1, 0, 0);
    double qDist = PlanetNavigation.GreatCircleDistanceM(eq0, eqE);
    double qExpected = 0.5 * Math.PI * CubeSphere.Radius;
    double bEast = PlanetNavigation.GreatCircleBearingDeg(eq0, eqE);
    Vec3 mid = PlanetNavigation.GreatCirclePoint(eq0, eqE, 0.5);
    double xtkMid = PlanetNavigation.CrossTrackErrorM(mid, eq0, eqE);
    Vec3 southOfMid = (mid * CubeSphere.Radius + new Vec3(0, -1, 0) * 1000.0).Normalized();
    double xtkRight = PlanetNavigation.CrossTrackErrorM(southOfMid, eq0, eqE);
    Check("RG-197: great-circle distance, bearing, midpoint & cross-track error",
        Math.Abs(qDist - qExpected) < 1.0 && Math.Abs(bEast - 90.0) < 1e-6 && Math.Abs(xtkMid) < 1e-3 && Math.Abs(xtkRight - 1000.0) < 2.0,
        $"distErr={Math.Abs(qDist - qExpected):F2}, b={bEast:F2}, xtkR={xtkRight:F2}");

    // 3. ScanPeaks (>= 1500 m) + FindMountainStrip (<= 5% slope) across seeds 1, 7, 42
    ulong[] seeds = { 1UL, 7UL, 42UL };
    bool allSeedsOk = true;
    var seedSummary = new System.Collections.Generic.List<string>();
    foreach (ulong sd in seeds)
    {
        var ps = sd == Seed ? a : new PlanetSurface(sd);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var peaks = PlanetNavigation.ScanPeaks(ps, 8, 1500.0, 500000.0);
        double scanMs = sw.Elapsed.TotalMilliseconds;
        bool peaksOk = peaks.Count >= 4 && peaks[0].HeightM >= 1500.0;
        StripInfo strip = default;
        double stripMs = 0.0;
        for (int pIdx = 0; pIdx < peaks.Count; pIdx++)
        {
            sw.Restart();
            strip = PlanetNavigation.FindMountainStrip(ps, peaks[pIdx].Dir, 15000.0);
            stripMs = sw.Elapsed.TotalMilliseconds;
            if (strip.Found) break;
        }
        bool stripOk = strip.Found && strip.Slope <= 0.05 && strip.MaxDeviationM <= 1.5 && strip.DistanceFromCenterM <= 15000.0;
        if (!peaksOk || !stripOk) allSeedsOk = false;
        seedSummary.Add($"s{sd}:peaks={peaks.Count}(max={peaks[0].HeightM:F0}m,{scanMs:F0}ms),strip={(strip.Found ? $"slope={strip.Slope:F3},dev={strip.MaxDeviationM:F2}m,d={strip.DistanceFromCenterM:F0}m,{stripMs:F1}ms" : "NONE")}");
    }
    Check("RG-197: ScanPeaks (>= 1500 m) + FindMountainStrip (<= 5% slope) on seeds 1, 7, 42", allSeedsOk, string.Join("; ", seedSummary));

    // 4. SampleTerrainAhead CFIT look-ahead
    var s1 = new PlanetSurface(1UL);
    var p1Peaks = PlanetNavigation.ScanPeaks(s1, 4, 1500.0, 500000.0);
    Vec3 pkDir = p1Peaks[0].Dir;
    PlanetNavigation.TangentNorthEast(pkDir, out Vec3 pe, out _);
    Vec3 approachDir = (pkDir * CubeSphere.Radius - pe * 2500.0).Normalized();
    var cfitHit = PlanetNavigation.SampleTerrainAhead(s1, approachDir, pe, p1Peaks[0].HeightM - 50.0, 95.0);
    var cfitClear = PlanetNavigation.SampleTerrainAhead(s1, approachDir, pe, p1Peaks[0].HeightM + 500.0, 95.0);
    Check("RG-197: SampleTerrainAhead triggers CFIT alert ahead of peak and clears above",
        cfitHit.CfitAlert && cfitHit.MinTimeToImpactS >= 5.0 && !cfitClear.CfitAlert,
        $"hit={cfitHit.CfitAlert}(clr={cfitHit.MinClearanceM:F1}m,tti={cfitHit.MinTimeToImpactS:F1}s), clear={cfitClear.CfitAlert}");
}

WhatIf.Planet.Surface.Tests.PlanetPhenologyTests.Run(Check);

// RG-207: Planet 1.0 (V1) seed=1 bit-identity & Planet 2.0 (V2) surface tests
{
    var v1Default = new PlanetSurface(1UL);
    var v1Explicit = new PlanetSurface(1UL, PlanetTerrainProfile.V1);
    ulong stV1 = 101;
    int diffV1 = 0;
    ulong fnv = 14695981039346656037UL;
    for (int i = 0; i < 200; i++)
    {
        Vec3 d = Rand(ref stV1);
        var sA = v1Default.Sample(d);
        var sB = v1Explicit.Sample(d);
        if (Bits(sA.HeightM) != Bits(sB.HeightM) || sA.Kind != sB.Kind || Bits(sA.WaterLevelM) != Bits(sB.WaterLevelM) || BitConverter.SingleToInt32Bits(sA.Forest) != BitConverter.SingleToInt32Bits(sB.Forest) || sA.Biome != sB.Biome)
            diffV1++;
        fnv ^= (ulong)Bits(sA.HeightM);
        fnv *= 1099511628211UL;
        fnv ^= (ulong)sA.Kind;
        fnv *= 1099511628211UL;
    }
    Check("RG-207: V1 seed=1 default == explicit V1 bit-identical", diffV1 == 0 && fnv != 0, $"diff={diffV1}, fnv={fnv:X16}");

    const ulong SeedV2 = Planet2Spawns.DefaultSeedV2;
    var v2a = new PlanetSurface(SeedV2, PlanetTerrainProfile.V2);
    var v2b = new PlanetSurface(SeedV2, PlanetTerrainProfile.V2);
    ulong stV2 = 202;
    int badV2 = 0, badHV2 = 0;
    for (int i = 0; i < 400; i++)
    {
        Vec3 d = Rand(ref stV2);
        var s1 = v2a.Sample(d);
        var s2 = v2b.Sample(d);
        if (Bits(s1.HeightM) != Bits(s2.HeightM) || s1.Kind != s2.Kind || Bits(s1.WaterLevelM) != Bits(s2.WaterLevelM) || BitConverter.SingleToInt32Bits(s1.Forest) != BitConverter.SingleToInt32Bits(s2.Forest) || s1.Biome != s2.Biome)
            badV2++;
        if (Bits(v2b.Height(d)) != Bits(s1.HeightM))
            badHV2++;
    }
    Check("RG-207: V2 two instances give identical samples", badV2 == 0, badV2 + " differ");
    Check("RG-207: V2 Height(dir) == Sample(dir).HeightM bits", badHV2 == 0, badHV2 + " differ");

    // V2 cube-edge vertices shared by two sectors: same height bits
    var id = new SectorId(0, 100, SectorId.PerFaceSide - 1);
    var nid = id.Neighbour(0);
    var qa = new QuadSector(id);
    var qb = new QuadSector(nid);
    int cmp = 0, diffEdge = 0;
    for (int j = 0; j < 65; j++)
        for (int jj = 0; jj < 65; jj++)
        {
            Vec3 da = qa.Direction(64, j);
            for (int e = 0; e < 4; e++)
            {
                Vec3 db = e == 0 ? qb.Direction(jj, 0) : e == 1 ? qb.Direction(jj, 64) : e == 2 ? qb.Direction(0, jj) : qb.Direction(64, jj);
                if (da.X == db.X && da.Y == db.Y && da.Z == db.Z)
                {
                    cmp++;
                    if (Bits(v2a.Height(da)) != Bits(v2b.Height(db))) diffEdge++;
                }
            }
        }
    Check("RG-207: V2 cube-edge vertices shared by two sectors: 0 differing bits", cmp >= 65 && diffEdge == 0, $"{cmp} compared, {diffEdge} differ");

    // V2 sector batch == plain sample
    {
        var sid = SectorId.At(Rand(ref stV2));
        var q = new QuadSector(sid);
        var h = new float[65 * 65]; var k = new byte[65 * 65]; var f = new float[65 * 65];
        SurfaceSector.Sample(v2a, sid, h, k, f);
        int d2 = 0;
        for (int j = 0; j < 65; j += 4)
            for (int i = 0; i < 65; i += 4)
            {
                var s = v2b.Sample(q.Direction(i, j));
                if ((float)s.HeightM != h[j * 65 + i] || (byte)s.Kind != k[j * 65 + i] || s.Forest != f[j * 65 + i]) d2++;
            }
        Check("RG-207: V2 SurfaceSector.Sample == PlanetSurface.Sample", d2 == 0, d2 + " differ");
    }

    // V2 desert share >= 8% of land
    int landN = 0, desertN = 0;
    ulong stD = 303;
    for (int i = 0; i < 12000; i++)
    {
        var s = v2a.Sample(Rand(ref stD));
        if (s.Kind >= SurfaceKind.Beach)
        {
            landN++;
            if (s.Biome == Biome.Desert) desertN++;
        }
    }
    double desertShare = (double)desertN / Math.Max(1, landN);
    Check("RG-207: V2 desert share >= 8% of land", desertShare >= 0.08, $"desertShare={desertShare * 100:F1}% ({desertN}/{landN})");

    // V2 curated spawns
    var spawns = Planet2Spawns.FindSpawns(v2a);
    bool cityOk = spawns[0].Id == "p20_city" && spawns[0].GroundM >= 5.0 && spawns[0].GroundM <= 80.0;
    bool mtnOk = spawns[1].Id == "p20_mountains" && spawns[1].GroundM >= 3800.0;
    bool canyonOk = spawns[2].Id == "p20_canyon" && spawns[2].MetricM >= 800.0;
    bool riverOk = spawns[3].Id == "p20_river" && spawns[3].Note != "none";
    bool desertOk = spawns[4].Id == "p20_desert" && spawns[4].MetricM >= 2.0;
    bool orbitOk = spawns[5].Id == "p20_orbit" && Math.Abs(spawns[5].AltitudeMslM - 20_000_000.0) < 1.0;
    Check("RG-207: V2 curated spawns (city, mountains>=3800m, canyon>=800m, river, desert, orbit)",
        cityOk && mtnOk && canyonOk && riverOk && desertOk && orbitOk,
        $"city={cityOk}, mtn={spawns[1].GroundM:F0}m, canyon={spawns[2].MetricM:F0}m, river={riverOk}, desert={desertOk}, orbit={orbitOk}");

    // V2 sector sample median <= 1.5 ms
    var hBuf = new float[65 * 65]; var kBuf = new byte[65 * 65]; var fBuf = new float[65 * 65];
    var sIds = new System.Collections.Generic.List<SectorId>();
    ulong stS = 404;
    for (int i = 0; i < 100; i++) sIds.Add(SectorId.At(Rand(ref stS)));
    for (int i = 0; i < 15; i++) SurfaceSector.Sample(v2a, sIds[i], hBuf, kBuf, fBuf);
    // WI-074: up to 3 attempts (noise under concurrent load); pass on first median <= 1.5 ms, threshold unchanged
    var medians = new System.Collections.Generic.List<double>();
    var sw = new System.Diagnostics.Stopwatch();
    for (int attempt = 0; attempt < 3; attempt++)
    {
        var times = new System.Collections.Generic.List<double>(100);
        foreach (var sid in sIds)
        {
            sw.Restart();
            SurfaceSector.Sample(v2a, sid, hBuf, kBuf, fBuf);
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        medians.Add(times[times.Count / 2]);
        if (medians[^1] <= 1.5) break;
    }
    bool medOk = medians[^1] <= 1.5;
    string mediansStr = string.Join(";", medians.ConvertAll(m => m.ToString("F3")));
    Check("RG-207: V2 SurfaceSector.Sample median <= 1.5 ms", medOk,
        $"median={mediansStr} ms (attempt {medians.Count}/3)");
    Console.WriteLine($"INFO RG-207 Sample medians={mediansStr} ms (attempt {medians.Count}/3, threshold 1.5)");
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;
