using System;
using System.Collections.Generic;
using WhatIf.Planet;

// Dependency-free tests for WhatIf.Planet (RG-161): exit 0 = ALL PASSED, 1 = a check failed. Fast (< 10 s), no Unity, no files.
var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : "")}");
    if (!ok) failures++;
}

// ---- SplitMix64 ----
{
    ulong s = 0;
    Check("splitmix64 seed 0 first value", SplitMix64.Next(ref s) == 0xE220A8397B1DCDAFUL);
    Check("splitmix64 seed 0 second value", SplitMix64.Next(ref s) == 0x6E789E6AA1B965F4UL);
}

// ---- cube <-> sphere round trip ----
{
    Check("warp: a(u=1) = 1, a(0) = 0", Math.Abs(CubeSphere.Warp(1) - 1) < 1e-15 && CubeSphere.Warp(0) == 0);
    Check("warp round trip", Math.Abs(CubeSphere.Unwarp(CubeSphere.Warp(0.37)) - 0.37) < 1e-15);
    double worst = 0; ulong st = 7;
    var dirs = new List<Vec3>();
    for (int f = 0; f < 6; f++)
    {
        dirs.Add(CubeSphere.Normal(f));                                                      // face centres
        foreach (double e in new[] { -1.0, 1.0 })
        {
            dirs.Add((CubeSphere.Normal(f) + CubeSphere.AxisU(f) * e).Normalized());          // edge midpoints
            dirs.Add((CubeSphere.Normal(f) + CubeSphere.AxisV(f) * e).Normalized());
            foreach (double e2 in new[] { -1.0, 1.0 }) dirs.Add((CubeSphere.Normal(f) + CubeSphere.AxisU(f) * e + CubeSphere.AxisV(f) * e2).Normalized());   // corners
        }
    }
    for (int i = 0; i < 20000; i++) dirs.Add(new Vec3(SplitMix64.NextDouble(ref st) - 0.5, SplitMix64.NextDouble(ref st) - 0.5, SplitMix64.NextDouble(ref st) - 0.5).Normalized());
    foreach (var d in dirs)
    {
        int f; double a, b; CubeSphere.ToFaceAB(d, out f, out a, out b);
        worst = Math.Max(worst, (CubeSphere.FromFaceAB(f, a, b) - d).Length);
        if (Math.Abs(a) > 1 + 1e-12 || Math.Abs(b) > 1 + 1e-12) worst = 1;
    }
    Check("direction -> (face,a,b) -> direction, faces/edges/corners/20000 random", worst < 1e-14, worst.ToString("R"));
    Check("(1,1,1)/sqrt3 is face 0 corner a=b=1", CubeSphere.RegionOf(new Vec3(1, 1, 1).Normalized(), 10).Equals(new RegionId(0, 10, 1023, 1023)));
    double cellMin = 1e30, cellMax = 0;   // area spread of the equal-angle warp at level 6 is about 1.414:1
    {
        int n = 64;
        for (int r = 0; r < n; r++) for (int c = 0; c < n; c++)
            {
                var id = new RegionId(0, 6, r, c);
                Vec3 p00 = CubeSphere.RegionCorner(id, 0, 0), p10 = CubeSphere.RegionCorner(id, 1, 0), p01 = CubeSphere.RegionCorner(id, 0, 1), p11 = CubeSphere.RegionCorner(id, 1, 1);
                double area = 0.5 * Vec3.Cross(p10 - p00, p01 - p00).Length + 0.5 * Vec3.Cross(p10 - p11, p01 - p11).Length;   // two flat triangles
                cellMin = Math.Min(cellMin, area); cellMax = Math.Max(cellMax, area);
            }
    }
    Check("equal-angle area spread 1.35..1.45 : 1", cellMax / cellMin > 1.35 && cellMax / cellMin < 1.45, (cellMax / cellMin).ToString("F3"));
    var r10 = CubeSphere.RegionOf(new Vec3(1, 0, 0), 10);
    double sizeKm = (CubeSphere.RegionCorner(r10, 1, 0) - CubeSphere.RegionCorner(r10, 0, 0)).Length * CubeSphere.Radius / 1000;
    Check("level-10 region about 9.8 km at the face centre", sizeKm > 9.5 && sizeKm < 10.1, sizeKm.ToString("F2"));
}

// ---- neighbour table ----
{
    var back = new Dictionary<string, int>();
    int bad = 0, undirected = 0;
    var seen = new HashSet<string>();
    for (int f = 0; f < 6; f++) for (int d = 0; d < 4; d++)
        {
            var r = new RegionId(f, 0, 0, 0); var nb = CubeSphere.Neighbour(r, d);
            bool symmetric = false;
            for (int d2 = 0; d2 < 4; d2++) if (CubeSphere.Neighbour(nb, d2).Equals(r)) symmetric = true;
            if (!symmetric || nb.Face == f) bad++;
            string key = Math.Min(f, nb.Face) + "-" + Math.Max(f, nb.Face);
            if (seen.Add(key)) undirected++;
        }
    Check("level 0: 24 directed relations, all symmetric, 12 distinct cube edges", bad == 0 && undirected == 12, bad + " bad, " + undirected + " edges");

    foreach (int level in new[] { 1, 2, 3, 5, 10 })
    {
        int n = 1 << level; int asym = 0, geom = 0, checkedCount = 0;
        for (int f = 0; f < 6; f++) for (int i = 0; i < n; i++) for (int d = 0; d < 4; d++)
                {
                    // cells on the face rim in direction d
                    int row = d == 3 ? 0 : d == 2 ? n - 1 : i, col = d == 1 ? 0 : d == 0 ? n - 1 : i;
                    var r = new RegionId(f, level, row, col); var nb = CubeSphere.Neighbour(r, d);
                    checkedCount++;
                    bool symmetric = false;
                    for (int d2 = 0; d2 < 4; d2++) if (CubeSphere.Neighbour(nb, d2).Equals(r)) symmetric = true;
                    if (!symmetric) asym++;
                    // geometric: neighbour centre is about one cell away (less than 1.6 cells), never a far jump
                    double cell = (CubeSphere.RegionCorner(r, 1, 0) - CubeSphere.RegionCorner(r, 0, 0)).Length;
                    if ((CubeSphere.RegionCentre(r) - CubeSphere.RegionCentre(nb)).Length > 1.7 * cell) geom++;
                    // the shared side: both regions have a corner pair that coincides
                    int shared = 0;
                    for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++)
                            if ((CubeSphere.RegionCorner(r, a & 1, a >> 1) - CubeSphere.RegionCorner(nb, b & 1, b >> 1)).Length < 1e-12) shared++;
                    if (shared != 2) geom++;
                }
        Check($"level {level}: neighbour of my neighbour is me, shared side has 2 common corners ({checkedCount} rim cells x 4)", asym == 0 && geom == 0, asym + " asym, " + geom + " geom");
    }

    // 8 cube corners: three regions meet, each pair adjacent
    int cornerBad = 0, corners = 0;
    for (int sx = -1; sx <= 1; sx += 2) for (int sy = -1; sy <= 1; sy += 2) for (int sz = -1; sz <= 1; sz += 2)
            {
                Vec3 c = new Vec3(sx, sy, sz).Normalized(); corners++;
                var set = new HashSet<RegionId>();
                for (int f = 0; f < 6; f++) for (int row = 0; row < 8; row++) for (int col = 0; col < 8; col++)
                        {
                            var r = new RegionId(f, 3, row, col);
                            for (int a = 0; a < 4; a++) if ((CubeSphere.RegionCorner(r, a & 1, a >> 1) - c).Length < 1e-12) set.Add(r);
                        }
                if (set.Count != 3) { cornerBad++; continue; }
                var arr = new List<RegionId>(set);
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (i != j)
                        {
                            bool adj = false;
                            for (int d = 0; d < 4; d++) if (CubeSphere.Neighbour(arr[i], d).Equals(arr[j])) adj = true;
                            if (!adj) cornerBad++;
                        }
            }
    Check("8 cube corners: 3 regions each, pairwise adjacent through the neighbour table", corners == 8 && cornerBad == 0, cornerBad.ToString());
}

// ---- frame transport ----
{
    var f = Frame.At(new Vec3(0, 0, CubeSphere.Radius), new Vec3(1, 0, 0));
    Check("frame: initial frame orthonormal", f.Error() < 1e-15, f.Error().ToString("R"));
    double alpha = 1000.0 / CubeSphere.Radius; Vec3 ctr = new Vec3(1, 1, 1).Normalized();
    Vec3 e = Vec3.Cross(ctr, new Vec3(0, 0, 1)).Normalized(), nn = Vec3.Cross(ctr, e);
    int steps = 6280; double worst = 0, ang = 0;
    Frame fr = default; Frame prev = default;
    for (int i = 0; i <= steps; i++)
    {
        double phi = 2 * Math.PI * i / steps;
        Vec3 p = (ctr * Math.Cos(alpha) + (e * Math.Cos(phi) + nn * Math.Sin(phi)) * Math.Sin(alpha)) * CubeSphere.Radius;
        if (i == 0) { fr = Frame.At(p, nn); prev = fr; continue; }
        double th = fr.Transport(p);
        worst = Math.Max(worst, fr.Error()); ang = Math.Max(ang, Math.Abs(Frame.RotationAngle(prev, fr) - th)); prev = fr;
    }
    Check("frame: 6280 transport steps keep orthonormality and Up = radial", worst < 1e-12, worst.ToString("E2"));
    Check("frame: measured step rotation = transport angle", ang < 1e-12, ang.ToString("E2"));
    var start = Frame.At(new Vec3(0, 0, CubeSphere.Radius), new Vec3(1, 0, 0)); var same = start;
    Check("frame: transport to the same position is the identity", same.Transport(start.Position) == 0 && (same.Forward - start.Forward).Length == 0);
}

// ---- sector frame ----
{
    var id = new SectorId(CubeSphere.RegionOf(new Vec3(1, 1, 1).Normalized(), 10), 3, -2);
    var sf = SectorFrame.Create(id);
    Check("sector: centre on the sphere", Math.Abs(sf.Centre.Length - CubeSphere.Radius) < 1e-6);
    Check("sector: axes orthonormal, east x north = up", Math.Abs(Vec3.Dot(sf.East, sf.North)) < 1e-14 && Math.Abs(Vec3.Dot(sf.East, sf.Up)) < 1e-14 && (Vec3.Cross(sf.East, sf.North) - sf.Up).Length < 1e-14);
    Check("sector: local (0,0) maps to the centre; dropped point lies on the sphere", (sf.World(0, 0, 0) - sf.Centre).Length < 1e-6 && Math.Abs(sf.World(128, 128, 0).Length - CubeSphere.Radius) < 1e-6);
    double drop = (sf.World(128, 0, 0) - sf.Centre).Length; // sphere falls below the plane by 128^2/2R = 1.28 mm
    Check("sector: edge point is 128 m from the centre within 2 mm", Math.Abs(drop - 128) < 0.002, drop.ToString("R"));
    Check("sector: SectorAt(centre) returns the id", SectorFrame.SectorAt(sf.Up, 10).Equals(id));
    var mx = new float[65 * 65]; var my = new float[65 * 65]; var mz = new float[65 * 65];
    sf.Build(42, mx, my, mz);
    Check("sector: centre vertex local x,z = 0 and y within the height amplitude", Math.Abs(mx[32 * 65 + 32]) < 1e-3 && Math.Abs(mz[32 * 65 + 32]) < 1e-3 && Math.Abs(my[32 * 65 + 32]) < 200);
    var m2x = new float[65 * 65]; var m2y = new float[65 * 65]; var m2z = new float[65 * 65]; sf.Build(42, m2x, m2y, m2z);
    Check("sector: Build is deterministic", Array.Equals(my.Length, m2y.Length) && BitsEqual(my, m2y) && BitsEqual(mx, m2x));
}

// ---- noise ----
{
    ulong st = 3; int detBad = 0, rangeBad = 0; double minV = 1, maxV = -1;
    for (int i = 0; i < 20000; i++)
    {
        Vec3 p = new Vec3((SplitMix64.NextDouble(ref st) - 0.5) * 1.2e7, (SplitMix64.NextDouble(ref st) - 0.5) * 1.2e7, (SplitMix64.NextDouble(ref st) - 0.5) * 1.2e7);
        float a = PlanetNoise.Fbm(42, p.X, p.Y, p.Z, 12, 4), b = PlanetNoise.Fbm(42, p.X, p.Y, p.Z, 12, 4);
        if (BitConverter.SingleToInt32Bits(a) != BitConverter.SingleToInt32Bits(b)) detBad++;
        if (a < -1.0001f || a > 1.0001f) rangeBad++;
        minV = Math.Min(minV, a); maxV = Math.Max(maxV, a);
    }
    Check("noise: deterministic for the same double input, in [-1,1]", detBad == 0 && rangeBad == 0 && minV < -0.3 && maxV > 0.3);
    var smp = new PlanetNoise.HeightSampler(42); int smpBad = 0; ulong st2 = 11;
    for (int i = 0; i < 20000; i++)   // walk like a sector build (cells repeat) and jump (cells change): bits must equal PlanetNoise.Height
    {
        Vec3 p = i % 50 == 0 ? new Vec3((SplitMix64.NextDouble(ref st2) - 0.5) * 1.2e7, (SplitMix64.NextDouble(ref st2) - 0.5) * 1.2e7, 4e6) : new Vec3(3e6 + i * 4.0, -2e6, 4e6 + i * 0.5);
        if (BitConverter.SingleToInt32Bits(smp.Sample(p)) != BitConverter.SingleToInt32Bits(PlanetNoise.Height(42, p))) smpBad++;
    }
    Check("noise: HeightSampler (corner cache) is bit-identical to PlanetNoise.Height", smpBad == 0, smpBad.ToString());
    Vec3 q = new Vec3(4.5e6, 3.1e6, 2.9e6);
    Check("noise: seed changes the value", PlanetNoise.Fbm(1, q.X, q.Y, q.Z, 12, 4) != PlanetNoise.Fbm(2, q.X, q.Y, q.Z, 12, 4));
    // continuity across a lattice cell boundary (cell 4096 m): value noise is continuous
    double x0 = 4096.0 * 1000; double d = Math.Abs(PlanetNoise.Value(5, x0 - 1e-6, 17.3, 5.1, 12) - PlanetNoise.Value(5, x0 + 1e-6, 17.3, 5.1, 12));
    Check("noise: continuous across a cell boundary", d < 1e-6, d.ToString("E2"));
    // x rebuilt as origin + local differs by at most 1 ulp(double) in position => at most a few float ulp in value
    Vec3 org = new Vec3(4.5e6, 3.1e6, 2.9e6), loc = new Vec3(123.456789, -78.9, 45.678);
    float v0 = PlanetNoise.Height(9, org + loc), v1 = PlanetNoise.HeightFromOrigin(9, org, loc);
    Check("noise: HeightFromOrigin(origin, local) = Height(origin + local) bit for bit", BitConverter.SingleToInt32Bits(v0) == BitConverter.SingleToInt32Bits(v1));
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;

static bool BitsEqual(float[] a, float[] b)
{
    for (int i = 0; i < a.Length; i++) if (BitConverter.SingleToInt32Bits(a[i]) != BitConverter.SingleToInt32Bits(b[i])) return false;
    return true;
}
