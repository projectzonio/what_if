using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using WG = NightRacer.WorldGen;

public static class Rg206Scan
{
    public static int Run()
    {
        Console.WriteLine("=== RG-206 EXACT QUAD-CLIPPING OVERLAP & CROSSING SCAN ===");
        ScanPlanetSite("p1", new Vec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151), 1);
        ScanPlanetSite("p1c", new Vec3(0.13979881853000312, 0.956146391408813, 0.25737204303016364), 1);
        ScanPlanetSite("p2road", new Vec3(0.57838441874164692, 0.57606007688317251, 0.57760388847223043), 1);
        ScanPlanetSite("p2", new Vec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258), 1);

        // Also scan region F2.L10.r605.c684 explicitly (reported by user in RG-202 drive from p1)
        ScanPlanetRegion(new RegionId(2, 10, 605, 684), 1, "seed1-F2.L10.r605.c684");

        Console.WriteLine("\n=== WORLDGEN 10KM EXACT QUAD SCAN ===");
        ScanWorldGen();
        return 0;
    }

    public struct RibbonSeg
    {
        public string MapName;
        public int MapKind; // 0 = settlement, 1 = corridor
        public ulong OwnerId;
        public ulong ConnA, ConnB; // settlement IDs for corridor, or global node key for street
        public int EdgeId, SampleIdx;
        public string Class, Span;
        public int Layer;
        public double Ax, Az, Ay, Bx, Bz, By;
        public double Tx, Tz, Nx, Nz, Len, HalfTotal; // HalfTotal = HalfWidth + Shoulder (or HalfWidth for bridge)
        public bool IsEntranceStart, IsEntranceEnd;
        public Vec3 EntranceDirA, EntranceDirB;

        public double HeightAt(double x, double z)
        {
            if (Len < 1e-6) return 0.5 * (Ay + By);
            double t = ((x - Ax) * Tx + (z - Az) * Tz) / Len;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            return Ay + (By - Ay) * t;
        }

        public void GetQuad(out (double x, double z)[] q)
        {
            double wx = Nx * HalfTotal, wz = Nz * HalfTotal;
            q = new (double x, double z)[4]
            {
                (Ax - wx, Az - wz),
                (Bx - wx, Bz - wz),
                (Bx + wx, Bz + wz),
                (Ax + wx, Az + wz)
            };
        }
    }

    static List<(double x, double z)> ClipQuads((double x, double z)[] subj, (double x, double z)[] clip)
    {
        var poly = new List<(double x, double z)>(subj);
        for (int i = 0; i < 4 && poly.Count > 0; i++)
        {
            var a = clip[i];
            var b = clip[(i + 1) % 4];
            double ex = b.x - a.x, ez = b.z - a.z;
            // Inside is to the left of directed edge a->b (CCW in (x,z): ex*(p.z - a.z) - ez*(p.x - a.x) >= -1e-9)
            // Let's check orientation of clip:
            // (Ax - wx, Az - wz) -> (Bx - wx, Bz - wz) has vector L * T.
            // Next is (Bx + wx, Bz + wz), vector is 2 * HalfTotal * N.
            // T x N = Tx * Nz - Tz * Nx = Tx * Tx - Tz * (-Tz) = Tx^2 + Tz^2 = +1 > 0!
            // So clip is CCW in (x, z), meaning inside is ex*(p.z - a.z) - ez*(p.x - a.x) >= 0.
            var input = poly;
            poly = new List<(double x, double z)>();
            var s = input[input.Count - 1];
            double sVal = ex * (s.z - a.z) - ez * (s.x - a.x);
            for (int j = 0; j < input.Count; j++)
            {
                var e = input[j];
                double eVal = ex * (e.z - a.z) - ez * (e.x - a.x);
                if (eVal >= -1e-9)
                {
                    if (sVal < -1e-9)
                    {
                        double t = sVal / (sVal - eVal);
                        poly.Add((s.x + (e.x - s.x) * t, s.z + (e.z - s.z) * t));
                    }
                    poly.Add(e);
                }
                else if (sVal >= -1e-9)
                {
                    double t = sVal / (sVal - eVal);
                    poly.Add((s.x + (e.x - s.x) * t, s.z + (e.z - s.z) * t));
                }
                s = e;
                sVal = eVal;
            }
        }
        return poly;
    }

    static double PolyArea(List<(double x, double z)> p, out double cx, out double cz)
    {
        cx = 0; cz = 0;
        if (p.Count < 3) return 0;
        double a = 0;
        for (int i = 0; i < p.Count; i++)
        {
            var p0 = p[i]; var p1 = p[(i + 1) % p.Count];
            a += p0.x * p1.z - p1.x * p0.z;
            cx += p0.x; cz += p0.z;
        }
        cx /= p.Count; cz /= p.Count;
        return 0.5 * Math.Abs(a);
    }

    static void ScanPlanetSite(string name, Vec3 dir, ulong seed)
    {
        var reg = CubeSphere.RegionOf(dir.Normalized(), SectorId.RegionLevel);
        var sec = SectorId.At(dir.Normalized());
        Console.WriteLine($"\n>>> Site {name}: dir=({dir.X:F6},{dir.Y:F6},{dir.Z:F6}) region={reg} sector={sec}");
        ScanPlanetRegion(reg, seed, name, dir.Normalized());
    }

    static void ScanPlanetRegion(RegionId reg, ulong seed, string label, Vec3? focusDir = null)
    {
        var w = new AnchorWorld(seed) { KeepGraphs = true, KeepRoadGraphs = true, WorldByteCap = 0 };
        w.Prepare(reg);
        var ch = new Chart(focusDir ?? CubeSphere.RegionCentre(reg));

        var settlements = w.SettlementsNear(reg);
        var links = w.LinksNear(reg);
        var segs = new List<RibbonSeg>();
        const double Shoulder = 1.5;

        foreach (var s in settlements)
        {
            var sw = w.World(s);
            if (!sw.Ok || sw.Roads == null) continue;
            var g = sw.Roads;
            var deg = g.Degrees();
            var inc = g.Incident();
            var trim = new double[g.Nodes.Count];
            for (int n = 0; n < g.Nodes.Count; n++)
            {
                if (deg[n] < 3) continue;
                double half = 0;
                foreach (int ei in inc[n]) half = Math.Max(half, g.Edges[ei].WidthM * 0.5);
                trim[n] = half + 2.0;
            }
            // Find entrance nodes (within 1 m of sw.Ents)
            var entNodes = new HashSet<int>();
            foreach (var en in sw.Ents)
            {
                var nd = g.Nodes.OrderBy(n => WG.V2.Dist(n.P, en.Point)).FirstOrDefault();
                if (nd != null && WG.V2.Dist(nd.P, en.Point) < 1.0) entNodes.Add(nd.Id);
            }

            foreach (var e in g.Edges)
            {
                if (e.Pts == null || e.Pts.Length < 2 || e.Span == "tunnel") continue;
                double hw = e.WidthM * 0.5 + (e.Span == "bridge" ? 0.0 : Shoulder);
                var sArr = new double[e.Pts.Length];
                for (int i = 1; i < e.Pts.Length; i++) sArr[i] = sArr[i - 1] + WG.V2.Dist(e.Pts[i], e.Pts[i - 1]);
                double totalLen = sArr[sArr.Length - 1];
                double ta = trim[e.A], tb = trim[e.B];

                for (int k = 0; k + 1 < e.Pts.Length; k++)
                {
                    double midS = 0.5 * (sArr[k] + sArr[k + 1]);
                    if (midS < ta || midS > totalLen - tb) continue;
                    Vec3 da = sw.Chart.ToDir(e.Pts[k].X, e.Pts[k].Z);
                    Vec3 db = sw.Chart.ToDir(e.Pts[k + 1].X, e.Pts[k + 1].Z);
                    ch.ToLocal(da, out double ax, out double az);
                    ch.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-4) continue;
                    double tx = dx / len, tz = dz / len;
                    segs.Add(new RibbonSeg
                    {
                        MapName = $"settlement {s.Id} ({s.Class} {s.Cell})",
                        MapKind = 0,
                        OwnerId = s.Id,
                        ConnA = (s.Id << 16) | (uint)e.A,
                        ConnB = (s.Id << 16) | (uint)e.B,
                        EdgeId = e.Id,
                        SampleIdx = k,
                        Class = e.Class,
                        Span = e.Span,
                        Layer = e.Layer,
                        Ax = ax,
                        Az = az,
                        Ay = e.H[k],
                        Bx = bx,
                        Bz = bz,
                        By = e.H[k + 1],
                        Tx = tx,
                        Tz = tz,
                        Nx = -tz,
                        Nz = tx,
                        Len = len,
                        HalfTotal = hw,
                        IsEntranceStart = k == 0 && entNodes.Contains(e.A),
                        IsEntranceEnd = k == e.Pts.Length - 2 && entNodes.Contains(e.B),
                        EntranceDirA = da,
                        EntranceDirB = db
                    });
                }
            }
        }

        foreach (var l in links)
        {
            var rl = w.Route(l);
            if (rl == null) continue;
            var c = rl.C;
            double hw = rl.HalfWidthM + Shoulder;
            int totalStations = c.X.Length;
            Vec3 endDirA = c.Chart.ToDir(c.X[0], c.Z[0]);
            Vec3 endDirB = c.Chart.ToDir(c.X[totalStations - 1], c.Z[totalStations - 1]);
            for (int segIdx = 0; segIdx < rl.SegmentCount; segIdx++)
            {
                var seg = rl.Seg(segIdx);
                int i0 = c.Joints[segIdx], i1 = c.Joints[segIdx + 1];
                for (int i = i0; i < i1; i++)
                {
                    Vec3 da = c.Chart.ToDir(c.X[i], c.Z[i]);
                    Vec3 db = c.Chart.ToDir(c.X[i + 1], c.Z[i + 1]);
                    ch.ToLocal(da, out double ax, out double az);
                    ch.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-4) continue;
                    double tx = dx / len, tz = dz / len;
                    bool isBr = seg.IsBridgeStation(i - seg.I0);
                    segs.Add(new RibbonSeg
                    {
                        MapName = $"corridor {l.Key:X16} ({l.RoadClass} {l.A.Cell}->{l.B.Cell}) #{segIdx}",
                        MapKind = 1,
                        OwnerId = l.Key,
                        ConnA = l.A.Id,
                        ConnB = l.B.Id,
                        EdgeId = segIdx,
                        SampleIdx = i,
                        Class = l.RoadClass,
                        Span = isBr ? "bridge" : "ground",
                        Layer = isBr ? 1 : 0,
                        Ax = ax,
                        Az = az,
                        Ay = seg.Y[i - seg.I0],
                        Bx = bx,
                        Bz = bz,
                        By = seg.Y[i + 1 - seg.I0],
                        Tx = tx,
                        Tz = tz,
                        Nx = -tz,
                        Nz = tx,
                        Len = len,
                        HalfTotal = rl.HalfWidthM + (isBr ? 0.0 : Shoulder),
                        IsEntranceStart = i < 3,
                        IsEntranceEnd = i >= totalStations - 4,
                        EntranceDirA = endDirA,
                        EntranceDirB = endDirB
                    });
                }
            }
        }

        const double Cell = 40.0;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            double pad = s.HalfTotal + 2.0;
            int x0 = (int)Math.Floor((Math.Min(s.Ax, s.Bx) - pad) / Cell);
            int x1 = (int)Math.Floor((Math.Max(s.Ax, s.Bx) + pad) / Cell);
            int z0 = (int)Math.Floor((Math.Min(s.Az, s.Bz) - pad) / Cell);
            int z1 = (int)Math.Floor((Math.Max(s.Az, s.Bz) + pad) / Cell);
            for (int cz = z0; cz <= z1; cz++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    if (!grid.TryGetValue((cx, cz), out var list)) grid[(cx, cz)] = list = new List<int>();
                    list.Add(i);
                }
        }

        var findings = new Dictionary<(ulong, ulong, int, int), (double area, double maxDy, double minDy, double x, double z, RibbonSeg a, RibbonSeg b, bool clCross)>();

        for (int i = 0; i < segs.Count; i++)
        {
            var a = segs[i];
            int cx0 = (int)Math.Floor((Math.Min(a.Ax, a.Bx) - a.HalfTotal) / Cell);
            int cx1 = (int)Math.Floor((Math.Max(a.Ax, a.Bx) + a.HalfTotal) / Cell);
            int cz0 = (int)Math.Floor((Math.Min(a.Az, a.Bz) - a.HalfTotal) / Cell);
            int cz1 = (int)Math.Floor((Math.Max(a.Az, a.Bz) + a.HalfTotal) / Cell);
            a.GetQuad(out var qa);

            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!grid.TryGetValue((cx, cz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (j <= i) continue;
                        var b = segs[j];
                        if (a.OwnerId == b.OwnerId)
                        {
                            if (a.MapKind == 1) continue; // same corridor
                            if (a.ConnA == b.ConnA || a.ConnA == b.ConnB || a.ConnB == b.ConnA || a.ConnB == b.ConnB) continue; // share a node in same settlement
                        }
                        // If corridor and settlement street meet at the SAME entrance point (within 35 m of the corridor's entrance point):
                        if (a.MapKind != b.MapKind)
                        {
                            var corr = a.MapKind == 1 ? a : b;
                            var st = a.MapKind == 0 ? a : b;
                            if (corr.ConnA == st.OwnerId && SettlementField.Gc(corr.EntranceDirA, st.EntranceDirA) < 35.0) continue;
                            if (corr.ConnB == st.OwnerId && SettlementField.Gc(corr.EntranceDirB, st.EntranceDirA) < 35.0) continue;
                        }

                        b.GetQuad(out var qb);
                        var poly = ClipQuads(qa, qb);
                        double area = PolyArea(poly, out double px, out double pz);
                        if (area < 0.25) continue; // ignore < 0.25 m2 sliver

                        bool clCross = WG.Geo.SegCross(new WG.V2(a.Ax, a.Az), new WG.V2(a.Bx, a.Bz), new WG.V2(b.Ax, b.Az), new WG.V2(b.Bx, b.Bz), out _, out _, true);
                        double maxDy = 0, minDy = double.MaxValue;
                        foreach (var pt in poly)
                        {
                            double dy = Math.Abs(a.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z));
                            if (dy > maxDy) maxDy = dy;
                            if (dy < minDy) minDy = dy;
                        }
                        double cDy = Math.Abs(a.HeightAt(px, pz) - b.HeightAt(px, pz));
                        maxDy = Math.Max(maxDy, cDy);

                        // Legitimate grade-separated bridge with >= 5.0 m clearance
                        if ((a.Span == "bridge" || b.Span == "bridge") && minDy >= 4.95) continue;

                        var key = (Math.Min(a.OwnerId, b.OwnerId), Math.Max(a.OwnerId, b.OwnerId), a.MapKind == 0 ? a.EdgeId : -1, b.MapKind == 0 ? b.EdgeId : -1);
                        if (!findings.TryGetValue(key, out var prev) || maxDy > prev.maxDy || (clCross && !prev.clCross))
                        {
                            findings[key] = (area, maxDy, minDy, px, pz, a, b, clCross || prev.clCross);
                        }
                    }
                }
        }

        Console.WriteLine($"[{label}] True quad overlaps found: {findings.Count}");
        foreach (var kv in findings.OrderBy(x => Math.Sqrt(x.Value.x * x.Value.x + x.Value.z * x.Value.z)))
        {
            var v = kv.Value;
            double dFocus = Math.Sqrt(v.x * v.x + v.z * v.z);
            Vec3 pDir = ch.ToDir(v.x, v.z);
            var secId = SectorId.At(pDir);
            Console.WriteLine($"  QUAD-OVERLAP dist={dFocus:F0}m at ({v.x:F1},{v.z:F1}) sector={secId} (region {secId.Region}) area={v.area:F1}m2 dy=[{v.minDy:F2}..{v.maxDy:F2}m] clCross={v.clCross}:");
            Console.WriteLine($"    A: {v.a.MapName} edge={v.a.EdgeId} sample={v.a.SampleIdx} ({v.a.Class}, y={v.a.HeightAt(v.x, v.z):F2}m)");
            Console.WriteLine($"    B: {v.b.MapName} edge={v.b.EdgeId} sample={v.b.SampleIdx} ({v.b.Class}, y={v.b.HeightAt(v.x, v.z):F2}m)");
        }
    }

    public static int CheckRegionOverlaps(RegionId reg, ulong seed, out int bridgeCount, out double minBridgeClear, out string firstFinding)
    {
        bridgeCount = 0; minBridgeClear = double.PositiveInfinity; firstFinding = "";
        var w = new AnchorWorld(seed) { KeepGraphs = true, KeepRoadGraphs = true, WorldByteCap = 0 };
        w.Prepare(reg);
        var ch = new Chart(CubeSphere.RegionCentre(reg));
        var segs = new List<RibbonSeg>();
        const double Shoulder = 1.5;

        foreach (var s in w.SettlementsNear(reg))
        {
            var sw = w.World(s);
            if (!sw.Ok || sw.Roads == null) continue;
            var g = sw.Roads; var deg = g.Degrees(); var inc = g.Incident(); var trim = new double[g.Nodes.Count];
            for (int n = 0; n < g.Nodes.Count; n++) { if (deg[n] < 3) continue; double half = 0; foreach (int ei in inc[n]) half = Math.Max(half, g.Edges[ei].WidthM * 0.5); trim[n] = half + 2.0; }
            var entNodes = new HashSet<int>();
            foreach (var en in sw.Ents) { var nd = g.Nodes.OrderBy(n => WG.V2.Dist(n.P, en.Point)).FirstOrDefault(); if (nd != null && WG.V2.Dist(nd.P, en.Point) < 1.0) entNodes.Add(nd.Id); }
            foreach (var e in g.Edges)
            {
                if (e.Pts == null || e.Pts.Length < 2 || e.Span == "tunnel") continue;
                double hw = e.WidthM * 0.5 + (e.Span == "bridge" ? 0.0 : Shoulder);
                var sArr = new double[e.Pts.Length]; for (int i = 1; i < e.Pts.Length; i++) sArr[i] = sArr[i - 1] + WG.V2.Dist(e.Pts[i], e.Pts[i - 1]);
                double totalLen = sArr[sArr.Length - 1], ta = trim[e.A], tb = trim[e.B];
                for (int k = 0; k + 1 < e.Pts.Length; k++)
                {
                    double midS = 0.5 * (sArr[k] + sArr[k + 1]); if (midS < ta || midS > totalLen - tb) continue;
                    Vec3 da = sw.Chart.ToDir(e.Pts[k].X, e.Pts[k].Z), db = sw.Chart.ToDir(e.Pts[k + 1].X, e.Pts[k + 1].Z);
                    ch.ToLocal(da, out double ax, out double az); ch.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz); if (len < 1e-4) continue;
                    segs.Add(new RibbonSeg { MapName = $"settlement {s.Id}", MapKind = 0, OwnerId = s.Id, ConnA = (s.Id << 16) | (uint)e.A, ConnB = (s.Id << 16) | (uint)e.B, EdgeId = e.Id, SampleIdx = k, Class = e.Class, Span = e.Span, Layer = e.Layer, Ax = ax, Az = az, Ay = e.H[k], Bx = bx, Bz = bz, By = e.H[k + 1], Tx = dx / len, Tz = dz / len, Nx = -dz / len, Nz = dx / len, Len = len, HalfTotal = hw, EntranceDirA = da, EntranceDirB = db });
                }
            }
        }
        foreach (var l in w.LinksNear(reg))
        {
            var rl = w.Route(l); if (rl == null) continue;
            var c = rl.C; int totalStations = c.X.Length;
            Vec3 endDirA = c.Chart.ToDir(c.X[0], c.Z[0]), endDirB = c.Chart.ToDir(c.X[totalStations - 1], c.Z[totalStations - 1]);
            for (int segIdx = 0; segIdx < rl.SegmentCount; segIdx++)
            {
                var seg = rl.Seg(segIdx);
                if (seg.Bridges != null) bridgeCount += seg.Bridges.Count;
                for (int i = c.Joints[segIdx]; i < c.Joints[segIdx + 1]; i++)
                {
                    Vec3 da = c.Chart.ToDir(c.X[i], c.Z[i]), db = c.Chart.ToDir(c.X[i + 1], c.Z[i + 1]);
                    ch.ToLocal(da, out double ax, out double az); ch.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz); if (len < 1e-4) continue;
                    bool isBr = seg.IsBridgeStation(i - seg.I0);
                    segs.Add(new RibbonSeg { MapName = $"corridor {l.Key:X16} #{segIdx}", MapKind = 1, OwnerId = l.Key, ConnA = l.A.Id, ConnB = l.B.Id, EdgeId = segIdx, SampleIdx = i, Class = l.RoadClass, Span = isBr ? "bridge" : "ground", Layer = isBr ? 1 : 0, Ax = ax, Az = az, Ay = seg.Y[i - seg.I0], Bx = bx, Bz = bz, By = seg.Y[i + 1 - seg.I0], Tx = dx / len, Tz = dz / len, Nx = -dz / len, Nz = dx / len, Len = len, HalfTotal = rl.HalfWidthM + (isBr ? 0.0 : Shoulder), EntranceDirA = endDirA, EntranceDirB = endDirB });
                }
            }
        }

        const double Cell = 40.0;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i]; double pad = s.HalfTotal + 2.0;
            int x0 = (int)Math.Floor((Math.Min(s.Ax, s.Bx) - pad) / Cell), x1 = (int)Math.Floor((Math.Max(s.Ax, s.Bx) + pad) / Cell);
            int z0 = (int)Math.Floor((Math.Min(s.Az, s.Bz) - pad) / Cell), z1 = (int)Math.Floor((Math.Max(s.Az, s.Bz) + pad) / Cell);
            for (int cz = z0; cz <= z1; cz++) for (int cx = x0; cx <= x1; cx++) { if (!grid.TryGetValue((cx, cz), out var list)) grid[(cx, cz)] = list = new List<int>(); list.Add(i); }
        }
        int bad = 0;
        for (int i = 0; i < segs.Count; i++)
        {
            var a = segs[i];
            int cx0 = (int)Math.Floor((Math.Min(a.Ax, a.Bx) - a.HalfTotal) / Cell), cx1 = (int)Math.Floor((Math.Max(a.Ax, a.Bx) + a.HalfTotal) / Cell);
            int cz0 = (int)Math.Floor((Math.Min(a.Az, a.Bz) - a.HalfTotal) / Cell), cz1 = (int)Math.Floor((Math.Max(a.Az, a.Bz) + a.HalfTotal) / Cell);
            a.GetQuad(out var qa);
            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!grid.TryGetValue((cx, cz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (j <= i) continue;
                        var b = segs[j];
                        if (a.OwnerId == b.OwnerId) { if (a.MapKind == 1) continue; if (a.ConnA == b.ConnA || a.ConnA == b.ConnB || a.ConnB == b.ConnA || a.ConnB == b.ConnB) continue; }
                        if (a.MapKind != b.MapKind)
                        {
                            var corr = a.MapKind == 1 ? a : b; var st = a.MapKind == 0 ? a : b;
                            if (corr.ConnA == st.OwnerId && SettlementField.Gc(corr.EntranceDirA, st.EntranceDirA) < 35.0) continue;
                            if (corr.ConnB == st.OwnerId && SettlementField.Gc(corr.EntranceDirB, st.EntranceDirA) < 35.0) continue;
                        }
                        b.GetQuad(out var qb);
                        var poly = ClipQuads(qa, qb);
                        double area = PolyArea(poly, out double px, out double pz);
                        if (area < 0.25) continue;
                        double minDy = double.MaxValue;
                        foreach (var pt in poly) { double dy = Math.Abs(a.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z)); if (dy < minDy) minDy = dy; }
                        if ((a.Span == "bridge" || b.Span == "bridge") && minDy >= 4.95) { minBridgeClear = Math.Min(minBridgeClear, minDy); continue; }
                        bad++;
                        if (firstFinding.Length == 0) firstFinding = $"{a.MapName} vs {b.MapName} dy={minDy:F2}m area={area:F1}m2";
                    }
                }
        }
        return bad;
    }

    static void ScanWorldGen()
    {
        string[] specs = { "tools/worldgen/specs/default-10km.json", "tools/worldgen/specs/terrain-10km.json" };
        var ruleSets = new List<(string name, WG.WorldRules rules)> { ("synthetic", WG.WorldRules.Synthetic()) };
        if (File.Exists("artifacts/worldgen/world-rules.json"))
            ruleSets.Add(("ustinad", WG.WorldRules.FromJson(File.ReadAllText("artifacts/worldgen/world-rules.json"), "ustinad")));
        if (File.Exists("artifacts/worldgen/world-rules-global-tuned.json"))
            ruleSets.Add(("global-tuned", WG.WorldRules.FromJson(File.ReadAllText("artifacts/worldgen/world-rules-global-tuned.json"), "global-tuned")));

        foreach (var (rname, rules) in ruleSets)
        {
            foreach (var spPath in specs)
            {
                if (!File.Exists(spPath)) continue;
                string spName = Path.GetFileNameWithoutExtension(spPath);
                int badSeeds = 0, totalNonShared = 0, totalSharedFork = 0;
                for (int seed = 1; seed <= 20; seed++)
                {
                    var ws = WG.WorldSpec.FromJson(File.ReadAllText(spPath));
                    ws.Seed = seed;
                    var res = WG.Generator.Run(ws, rules);
                    var vf = WG.Validators.FootprintOverlaps(res.Graph, rules);
                    int ns = ScanWorldGenGraphQuads(res.Graph, rules, out int sf, out string detail);
                    if (ns > 0 || vf.Count > 0)
                    {
                        badSeeds++;
                        totalNonShared += ns;
                        totalSharedFork += vf.Count;
                        Console.WriteLine($"  [{rname} / {spName} / seed {seed}] nonSharedQuadOverlaps={ns}, validatorFindings={vf.Count}: {(vf.Count > 0 ? vf[0] : detail)}");
                    }
                }
                Console.WriteLine($"SUMMARY [{rname} / {spName}]: seedsWithIssues={badSeeds}/20, nonSharedQuadOverlaps={totalNonShared}, validatorFindings={totalSharedFork}");
            }
        }
    }

    static int ScanWorldGenGraphQuads(WG.RoadGraph g, WG.WorldRules rules, out int sharedForkSteps, out string firstDetail)
    {
        sharedForkSteps = 0;
        firstDetail = "";
        int nonShared = 0;
        const double Shoulder = 1.5;
        var deg = g.Degrees();
        var inc = g.Incident();

        // Map each edge end to its root junction node (contracting degree-2 chains so two edges on the same chain or meeting at a degree-2 joint near a junction know their junction!)
        var trim = new double[g.Nodes.Count];
        for (int n = 0; n < g.Nodes.Count; n++)
        {
            if (deg[n] < 3) continue;
            double half = 0;
            foreach (int ei in inc[n]) half = Math.Max(half, g.Edges[ei].WidthM * 0.5);
            trim[n] = half + 2.0;
        }

        var segs = new List<RibbonSeg>();
        foreach (var e in g.Edges)
        {
            if (e.Span == "tunnel" || e.Pts.Length < 2) continue;
            double hw = e.WidthM * 0.5 + (e.Span == "bridge" ? 0.0 : Shoulder);
            var sArr = new double[e.Pts.Length];
            for (int i = 1; i < e.Pts.Length; i++) sArr[i] = sArr[i - 1] + WG.V2.Dist(e.Pts[i], e.Pts[i - 1]);
            double totalLen = sArr[sArr.Length - 1];
            double ta = trim[e.A], tb = trim[e.B];

            for (int k = 0; k + 1 < e.Pts.Length; k++)
            {
                double midS = 0.5 * (sArr[k] + sArr[k + 1]);
                if (midS < ta || midS > totalLen - tb) continue;
                double ax = e.Pts[k].X, az = e.Pts[k].Z, bx = e.Pts[k + 1].X, bz = e.Pts[k + 1].Z;
                double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
                if (len < 1e-4) continue;
                double tx = dx / len, tz = dz / len;
                segs.Add(new RibbonSeg
                {
                    EdgeId = e.Id,
                    SampleIdx = k,
                    Class = e.Class,
                    Span = e.Span,
                    Layer = e.Layer,
                    ConnA = (ulong)e.A,
                    ConnB = (ulong)e.B,
                    Ax = ax,
                    Az = az,
                    Ay = e.H[k],
                    Bx = bx,
                    Bz = bz,
                    By = e.H[k + 1],
                    Tx = tx,
                    Tz = tz,
                    Nx = -tz,
                    Nz = tx,
                    Len = len,
                    HalfTotal = hw
                });
            }
        }

        var reported = new HashSet<(int, int)>();
        for (int i = 0; i < segs.Count; i++)
        {
            var a = segs[i];
            a.GetQuad(out var qa);
            for (int j = i + 1; j < segs.Count; j++)
            {
                var b = segs[j];
                if (a.EdgeId == b.EdgeId) continue;
                double reach = a.HalfTotal + b.HalfTotal;
                if (Math.Max(a.Ax, a.Bx) + reach < Math.Min(b.Ax, b.Bx) || Math.Max(b.Ax, b.Bx) + reach < Math.Min(a.Ax, a.Bx)) continue;
                if (Math.Max(a.Az, a.Bz) + reach < Math.Min(b.Az, b.Bz) || Math.Max(b.Az, b.Bz) + reach < Math.Min(a.Az, a.Bz)) continue;

                bool sharesNode = a.ConnA == b.ConnA || a.ConnA == b.ConnB || a.ConnB == b.ConnA || a.ConnB == b.ConnB;
                if (sharesNode)
                {
                    int sharedN = (a.ConnA == b.ConnA || a.ConnA == b.ConnB) ? (int)a.ConnA : (int)a.ConnB;
                    if (deg[sharedN] == 2)
                    {
                        // Ignore the two adjacent end segments meeting at a degree-2 joint
                        bool aAtEnd = (a.ConnA == (ulong)sharedN && a.SampleIdx == 0) || (a.ConnB == (ulong)sharedN && a.SampleIdx == g.Edges[a.EdgeId].Pts.Length - 2);
                        bool bAtEnd = (b.ConnA == (ulong)sharedN && b.SampleIdx == 0) || (b.ConnB == (ulong)sharedN && b.SampleIdx == g.Edges[b.EdgeId].Pts.Length - 2);
                        if (aAtEnd && bAtEnd) continue;
                    }
                }

                b.GetQuad(out var qb);
                var poly = ClipQuads(qa, qb);
                double area = PolyArea(poly, out double px, out double pz);
                if (area < 0.25) continue;

                double maxDy = 0, minDy = double.MaxValue;
                foreach (var pt in poly)
                {
                    double dy = Math.Abs(a.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z));
                    if (dy > maxDy) maxDy = dy;
                    if (dy < minDy) minDy = dy;
                }

                if ((a.Span == "bridge" || b.Span == "bridge") && minDy >= rules.ClearanceM - 0.05) continue;

                var pair = (Math.Min(a.EdgeId, b.EdgeId), Math.Max(a.EdgeId, b.EdgeId));
                if (!sharesNode)
                {
                    if (reported.Add(pair))
                    {
                        nonShared++;
                        if (firstDetail.Length == 0)
                            firstDetail = $"non-shared edges {a.EdgeId}({a.Class},{a.Span}) & {b.EdgeId}({b.Class},{b.Span}) area={area:F1}m2 dy=[{minDy:F2}..{maxDy:F2}m] at ({px:F0},{pz:F0})";
                    }
                }
                else
                {
                    if (maxDy > 0.15 && maxDy < 5.0 && reported.Add(pair))
                    {
                        sharedForkSteps++;
                        if (firstDetail.Length == 0)
                            firstDetail = $"shared-node fork edges {a.EdgeId}({a.Class}) & {b.EdgeId}({b.Class}) area={area:F1}m2 dy=[{minDy:F2}..{maxDy:F2}m] at ({px:F0},{pz:F0})";
                    }
                }
            }
        }
        return nonShared;
    }
}
