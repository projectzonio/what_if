using System;
using System.Collections.Generic;
using System.Diagnostics;
using WhatIf.Planet;

namespace WhatIf.Planet.Experiment
{
    /// <summary>One result row: check | region | seed | metric | measured | threshold | pass. Diag rows are reported but do not decide the verdict.</summary>
    public sealed class Row
    {
        public string Check, Region, Seed, Metric, Measured, Threshold; public bool Pass, Diag;
        public string Csv() => string.Join(",", Check, Region, Seed, Metric.Replace(',', ';'), Measured, Threshold.Replace(',', ';'), Pass ? "PASS" : "FAIL", Diag ? "diag" : "protocol");
    }

    public sealed class RegionCase
    {
        public string Name; public Vec3 Dir; public RegionId Id;
        public RegionCase(string name, Vec3 dir) { Name = name; Dir = dir.Normalized(); Id = CubeSphere.RegionOf(Dir, Level); }
        public const int Level = 10;
        public static RegionCase[] All()
        {
            double d = Math.PI / 180;
            return new[]
            {
                new RegionCase("R0", new Vec3(1, 0, 0)),
                new RegionCase("R45", new Vec3(Math.Cos(45 * d) * Math.Cos(20 * d), Math.Cos(45 * d) * Math.Sin(20 * d), Math.Sin(45 * d))),
                new RegionCase("R89", new Vec3(Math.Cos(89.99 * d), 0, Math.Sin(89.99 * d))),
                new RegionCase("RC", new Vec3(1, 1, 1)),
            };
        }
    }

    public static class Checks
    {
        public static readonly ulong[] Seeds = { 1, 42, 0x7FFFFFFF };
        static string Mm(double m) => (m * 1000).ToString("G6");

        static Row Mk(string check, string region, string seed, string metric, double value, string valueText, string thrText, bool pass, bool diag = false) =>
            new Row { Check = check, Region = region, Seed = seed, Metric = metric, Measured = valueText, Threshold = thrText, Pass = pass, Diag = diag };

        // ------------------------------------------------------------------ (a) shared-edge mismatch
        static Vec3[] Side(SectorFrame f, int side, ulong seed, bool terrain)
        {
            var p = new Vec3[SectorFrame.Verts];
            for (int i = 0; i < p.Length; i++)
            {
                double t = -128 + 4.0 * i, x = side == 0 ? -128 : side == 1 ? 128 : t, z = side == 2 ? -128 : side == 3 ? 128 : t;
                Vec3 d = f.Direction(x, z);
                p[i] = d * (CubeSphere.Radius + (terrain ? PlanetNoise.Height(seed, d * CubeSphere.Radius) : 0.0));
            }
            return p;
        }

        /// <summary>Pairs the nearest sides of two sectors (by midpoint) and returns max radial and max horizontal distance over the 65 edge vertices.</summary>
        public static void EdgeMismatch(SectorFrame a, SectorFrame b, ulong seed, bool terrain, out double vert, out double horiz)
        {
            int bestA = 0, bestB = 0; double best = double.MaxValue;
            for (int sa = 0; sa < 4; sa++) for (int sb = 0; sb < 4; sb++)
                {
                    double x = sa < 2 ? (sa == 0 ? -128 : 128) : 0, z = sa < 2 ? 0 : (sa == 2 ? -128 : 128);
                    double x2 = sb < 2 ? (sb == 0 ? -128 : 128) : 0, z2 = sb < 2 ? 0 : (sb == 2 ? -128 : 128);
                    double d = (a.World(x, z, 0) - b.World(x2, z2, 0)).Length;
                    if (d < best) { best = d; bestA = sa; bestB = sb; }
                }
            Vec3[] pa = Side(a, bestA, seed, terrain), pb = Side(b, bestB, seed, terrain);
            double fwd = 0, rev = 0; int n = pa.Length;
            for (int i = 0; i < n; i++) { fwd += (pa[i] - pb[i]).Length; rev += (pa[i] - pb[n - 1 - i]).Length; }
            vert = 0; horiz = 0;
            for (int i = 0; i < n; i++)
            {
                Vec3 q = rev < fwd ? pb[n - 1 - i] : pb[i], diff = pa[i] - q, up = (pa[i] + q).Normalized();
                double v = Math.Abs(Vec3.Dot(diff, up)); vert = Math.Max(vert, v);
                horiz = Math.Max(horiz, (diff - up * Vec3.Dot(diff, up)).Length);
            }
        }

        static void Acc(ref double mv, ref double mh, SectorFrame a, SectorFrame b, ulong seed, bool terrain)
        {
            double v, h; EdgeMismatch(a, b, seed, terrain, out v, out h); mv = Math.Max(mv, v); mh = Math.Max(mh, h);
        }

        static void BlockPairs(RegionCase rc, int cx, int cz, ulong seed, bool terrain, ref double mv, ref double mh)
        {
            for (int iz = cz - 2; iz <= cz + 2; iz++) for (int ix = cx - 2; ix <= cx + 2; ix++)
                {
                    var f = SectorFrame.Create(new SectorId(rc.Id, ix, iz));
                    if (ix < cx + 2) Acc(ref mv, ref mh, f, SectorFrame.Create(new SectorId(rc.Id, ix + 1, iz)), seed, terrain);
                    if (iz < cz + 2) Acc(ref mv, ref mh, f, SectorFrame.Create(new SectorId(rc.Id, ix, iz + 1)), seed, terrain);
                }
        }

        static void BorderPairs(RegionCase rc, bool aligned, ref double mv, ref double mh, ref int pairs)
        {
            int n = 1 << RegionCase.Level; RegionId r = rc.Id; double R = CubeSphere.Radius;
            for (int dir = 0; dir < 4; dir++) foreach (double frac in new[] { 0.25, 0.5, 0.75 })
                {
                    double a, b;
                    if (dir < 2) { a = -1 + 2.0 * (r.Col + (dir == 0 ? 1 : 0)) / n; b = -1 + 2.0 * (r.Row + frac) / n; }
                    else { b = -1 + 2.0 * (r.Row + (dir == 2 ? 1 : 0)) / n; a = -1 + 2.0 * (r.Col + frac) / n; }
                    Vec3 p = CubeSphere.FromFaceAB(r.Face, a, b);
                    Vec3 axis = dir == 0 ? CubeSphere.AxisU(r.Face) : dir == 1 ? -CubeSphere.AxisU(r.Face) : dir == 2 ? CubeSphere.AxisV(r.Face) : -CubeSphere.AxisV(r.Face);
                    Vec3 t = (axis - p * Vec3.Dot(axis, p)).Normalized();
                    SectorId ia = SectorFrame.SectorAt((p * R - t * 130).Normalized(), RegionCase.Level), ib = SectorFrame.SectorAt((p * R + t * 130).Normalized(), RegionCase.Level);
                    if (ia.Equals(ib)) continue;
                    SectorFrame fa = SectorFrame.Create(ia), fb;
                    if (!aligned) fb = SectorFrame.Create(ib);
                    else
                    {
                        Vec3[] axes = { fa.East, -fa.East, fa.North, -fa.North }; Vec3 ta = axes[0];       // A's own axis closest to the outward direction
                        foreach (var ax in axes) if (Vec3.Dot(ax, t) > Vec3.Dot(ta, t)) ta = ax;
                        Vec3 cb = (fa.Centre + ta * SectorFrame.Size).Normalized();                    // step 256 m across the border from A's own centre
                        fb = SectorFrame.FromCentre(SectorFrame.RegionEast(CubeSphere.RegionOf(cb, RegionCase.Level)), cb);
                    }
                    Acc(ref mv, ref mh, fa, fb, 0, false); pairs++;
                }
        }

        static void VertexPairs(RegionCase rc, ref double mv, ref double mh, ref int pairs)
        {
            double R = CubeSphere.Radius;
            for (int cu = 0; cu < 2; cu++) for (int cv = 0; cv < 2; cv++)
                {
                    Vec3 v = CubeSphere.RegionCorner(rc.Id, cu, cv), e, nn; CubeSphere.TangentAxes(rc.Id.Face, v, out e, out nn);
                    var ids = new List<SectorId>();
                    foreach (double sx in new[] { -130.0, 130.0 }) foreach (double sz in new[] { -130.0, 130.0 })
                        {
                            var id = SectorFrame.SectorAt((v * R + e * sx + nn * sz).Normalized(), RegionCase.Level);
                            if (!ids.Contains(id)) ids.Add(id);
                        }
                    for (int i = 0; i < ids.Count; i++) for (int j = i + 1; j < ids.Count; j++)
                        {
                            SectorFrame fa = SectorFrame.Create(ids[i]), fb = SectorFrame.Create(ids[j]);
                            if ((fa.Centre - fb.Centre).Length > 300) continue;                           // diagonal sectors only touch in a point
                            Acc(ref mv, ref mh, fa, fb, 0, false); pairs++;
                        }
                }
        }

        public static List<Row> CheckA(RegionCase rc)
        {
            var rows = new List<Row>(); string thr = "< 1 mm";
            double mv = 0, mh = 0;
            BlockPairs(rc, 0, 0, 0, false, ref mv, ref mh); BlockPairs(rc, 17, 17, 0, false, ref mv, ref mh);
            rows.Add(Mk("a", rc.Name, "all", "in-region 5x5 blocks (centre + far corner) max vertical mm", mv, Mm(mv), thr, mv < 1e-3));
            rows.Add(Mk("a", rc.Name, "all", "in-region 5x5 blocks (centre + far corner) max horizontal mm", mh, Mm(mh), thr, mh < 1e-3));
            mv = 0; mh = 0; int np = 0; BorderPairs(rc, false, ref mv, ref mh, ref np);
            rows.Add(Mk("a", rc.Name, "all", $"region-border sector pairs ({np}) max vertical mm", mv, Mm(mv), thr, mv < 1e-3));
            rows.Add(Mk("a", rc.Name, "all", $"region-border sector pairs ({np}) max horizontal mm", mh, Mm(mh), thr, mh < 1e-3));
            mv = 0; mh = 0; np = 0; VertexPairs(rc, ref mv, ref mh, ref np);
            rows.Add(Mk("a", rc.Name, "all", $"region-border/cube-corner vertex sector pairs ({np}) max vertical mm", mv, Mm(mv), thr, mv < 1e-3));
            rows.Add(Mk("a", rc.Name, "all", $"region-border/cube-corner vertex sector pairs ({np}) max horizontal mm", mh, Mm(mh), thr, mh < 1e-3));
            mv = 0; mh = 0; np = 0; BorderPairs(rc, true, ref mv, ref mh, ref np);
            rows.Add(Mk("a", rc.Name, "all", $"diag: region-border pairs ({np}), B placed 256 m across A (frame effect only) max vertical mm", mv, Mm(mv), thr, mv < 1e-3, true));
            rows.Add(Mk("a", rc.Name, "all", $"diag: same, max horizontal mm", mh, Mm(mh), thr, mh < 1e-3, true));
            foreach (ulong seed in Seeds)
            {
                mv = 0; mh = 0;
                BlockPairs(rc, 0, 0, seed, true, ref mv, ref mh); BlockPairs(rc, 17, 17, seed, true, ref mv, ref mh);
                rows.Add(Mk("a", rc.Name, seed.ToString(), "in-region 5x5 blocks with terrain height max vertical mm", mv, Mm(mv), thr, mv < 1e-3));
            }
            return rows;
        }

        // ------------------------------------------------------------------ (b) noise from two origins
        public static List<Row> CheckB(RegionCase rc)
        {
            var rows = new List<Row>(); double R = CubeSphere.Radius;
            Vec3 c = CubeSphere.RegionCentre(rc.Id), e, nn; CubeSphere.TangentAxes(rc.Id.Face, c, out e, out nn);
            Vec3 oA = SectorFrame.Create(new SectorId(rc.Id, 0, 0)).Centre, oB = SectorFrame.Create(new SectorId(rc.Id, 1, 0)).Centre, oC = SectorFrame.Create(new SectorId(rc.Id, 391, 0)).Centre;
            Vec3[] origins = { oA, oB, oC };
            foreach (ulong seed in Seeds)
            {
                ulong st = SplitMix64.Mix(seed ^ 0xB5297A4D); long sameDiff = 0, rebuiltDiff = 0, floatDiff = 0; int rebuiltUlp = 0; double floatMax = 0; int total = 1000000;
                for (int i = 0; i < total; i++)
                {
                    double ox = (SplitMix64.NextDouble(ref st) - 0.5) * 10000, oz = (SplitMix64.NextDouble(ref st) - 0.5) * 10000;
                    Vec3 x = (c * R + e * ox + nn * oz).Normalized() * R;
                    int rb = BitConverter.SingleToInt32Bits(PlanetNoise.Height(seed, x));
                    foreach (Vec3 o in origins)
                    {
                        if (BitConverter.SingleToInt32Bits(PlanetNoise.Height(seed, x)) != rb) sameDiff++;
                        Vec3 local = x - o;
                        int rebuilt = BitConverter.SingleToInt32Bits(PlanetNoise.HeightFromOrigin(seed, o, local));
                        if (rebuilt != rb) { rebuiltDiff++; rebuiltUlp = Math.Max(rebuiltUlp, Math.Abs(rebuilt - rb)); }
                        Vec3 lf = new Vec3((float)local.X, (float)local.Y, (float)local.Z);       // what a float-local consumer would do
                        float fl = PlanetNoise.HeightFromOrigin(seed, o, lf), ref0 = PlanetNoise.Height(seed, x);
                        if (BitConverter.SingleToInt32Bits(fl) != rb) { floatDiff++; floatMax = Math.Max(floatMax, Math.Abs((double)fl - ref0)); }
                    }
                }
                string s = seed.ToString();
                rows.Add(Mk("b", rc.Name, s, "same double x from origins A, B (256 m), C (100 km): differing float bits of 3e6", sameDiff, sameDiff.ToString(), "= 0", sameDiff == 0));
                rows.Add(Mk("b", rc.Name, s, "x rebuilt as origin + local (double): differing results of 3e6", rebuiltDiff, rebuiltDiff.ToString(), "report", true));
                rows.Add(Mk("b", rc.Name, s, "x rebuilt as origin + local (double): max difference in float ulp", rebuiltUlp, rebuiltUlp.ToString(), "<= 1 ulp", rebuiltUlp <= 1));
                rows.Add(Mk("b", rc.Name, s, "diag: local rounded to float before the rebuild: differing results of 3e6", floatDiff, floatDiff.ToString(), "report", true, true));
                rows.Add(Mk("b", rc.Name, s, "diag: local rounded to float: max height difference mm", floatMax, Mm(floatMax), "report", true, true));
            }
            return rows;
        }

        // ------------------------------------------------------------------ (c) frame transport
        public static List<Row> CheckC(RegionCase rc)
        {
            double R = CubeSphere.Radius; double alpha = 1000.0 / R; Vec3 ctr = rc.Dir; string what = "1 km loop around the region centre";
            if (rc.Name == "R89") { ctr = new Vec3(0, 0, 1); alpha = 0.01 * Math.PI / 180; what = "circle of latitude 89.99 deg (radius " + (alpha * R).ToString("F0") + " m)"; }
            if (rc.Name == "RC") { what = "1 km loop around the cube corner (1,1,1)/sqrt3"; }
            Vec3 e = Vec3.Cross(ctr, Math.Abs(ctr.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0)).Normalized(), nn = Vec3.Cross(ctr, e);   // e x nn = ctr: counter-clockwise from outside
            int steps = (int)Math.Round(2 * Math.PI * Math.Sin(alpha) * R / 1.0);
            double worstDev = 0, worstErr = 0; var angles = new double[steps]; Frame fr = default, prev = default; Vec3 prevDir = default;
            Frame first = default;
            for (int i = 0; i <= steps; i++)
            {
                double phi = 2 * Math.PI * i / steps;
                Vec3 p = (ctr * Math.Cos(alpha) + (e * Math.Cos(phi) + nn * Math.Sin(phi)) * Math.Sin(alpha)) * R;
                if (i == 0) { fr = Frame.At(p, nn); first = fr; prev = fr; prevDir = p.Normalized(); continue; }
                fr.Transport(p);
                double analytic = Vec3.Angle(prevDir, p.Normalized()), measured = Frame.RotationAngle(prev, fr);
                worstDev = Math.Max(worstDev, Math.Abs(measured - analytic)); angles[i - 1] = measured;
                worstErr = Math.Max(worstErr, fr.Error()); prev = fr; prevDir = p.Normalized();
            }
            var sorted = (double[])angles.Clone(); Array.Sort(sorted); double median = sorted[sorted.Length / 2], max = sorted[sorted.Length - 1];
            double hol = Math.Atan2(Vec3.Dot(Vec3.Cross(first.Forward, fr.Forward), first.Up), Vec3.Dot(first.Forward, fr.Forward));
            double expect = 2 * Math.PI * (1 - Math.Cos(alpha));          // spherical cap area / R^2
            string m = $" ({what}, {steps} steps)";
            return new List<Row>
            {
                Mk("c", rc.Name, "all", "max |per-step rotation - analytic| rad" + m, worstDev, worstDev.ToString("E2"), "< 1e-9", worstDev < 1e-9),
                Mk("c", rc.Name, "all", "max step rotation / median step rotation", max / median, (max / median).ToString("F6"), "<= 2", max / median <= 2),
                Mk("c", rc.Name, "all", $"closing holonomy {hol:E6} rad vs cap area/R^2 {expect:E6}: |difference| rad", Math.Abs(hol - expect), Math.Abs(hol - expect).ToString("E2"), "< 1e-9", Math.Abs(hol - expect) < 1e-9),
                Mk("c", rc.Name, "all", "max frame orthonormality / up=radial error after the loop", worstErr, worstErr.ToString("E2"), "report < 1e-9", worstErr < 1e-9),
            };
        }

        // ------------------------------------------------------------------ (d) cost; returns (median ms, P95 ms) per region x seed
        public static void CostRun(RegionCase rc, ulong seed, out double medianMs, out double p95Ms)
        {
            var lx = new float[65 * 65]; var ly = new float[65 * 65]; var lz = new float[65 * 65];
            for (int i = 0; i < 300; i++) SectorFrame.Create(new SectorId(rc.Id, -20 + i % 20, -20 + i / 20)).Build(seed, lx, ly, lz);   // warm (JIT + caches), untimed
            var ms = new double[1000]; int k = 0; double sink = 0;
            for (int iz = -16; iz < 16 && k < 1000; iz++) for (int ix = -16; ix < 16 && k < 1000; ix++)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    var f = SectorFrame.Create(new SectorId(rc.Id, ix, iz)); f.Build(seed, lx, ly, lz);
                    long t1 = Stopwatch.GetTimestamp(); ms[k++] = (t1 - t0) * 1000.0 / Stopwatch.Frequency; sink += ly[2113];
                }
            if (sink == double.MinValue) Console.WriteLine();      // keep the work observable
            Array.Sort(ms); medianMs = ms[500]; p95Ms = ms[(int)(ms.Length * 0.95)];
        }
    }
}
