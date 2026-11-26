// RG-222 roadaudit --gate: the headless terrain-vs-road gate (ADR-041 (3)). Full coverage of the 3 x 3 level-10 region blocks around p1, p2, p2road + the RG-220 screenshot regions:
// every sector that holds street / corridor geometry is baked with the real AnchorSector.Build + PlanetRoad.Bake and measured, region by region (cache dropped between batches).
//   A  every up-facing road triangle, sampled ~1 m: terrain (viewer triangulation) <= ribbon + 2 cm, else a defect;
//   V  every terrain vertex of a measured sector within --reach m of a ribbon sample: vertex height <= nearest ribbon height + 2 cm;
//   B  every across-row of every WorldGen map in the block: terrain at 0.5 m steps from the asphalt edge up to --reach <= row height + 2 cm (defect); beyond the reach only the outward rise histogram;
//   C  the seam at every pinned entrance: |dY| settlement map vs corridor map > 2 cm = defect.
// Exit 0 = no defect, 1 = defects, 2 = usage, 3 = out of memory / environment. Bridges and tunnels are counted, not measured (named in the coverage block).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.WorldGen;
using WhatIf.PlanetViewer;
using NightRacer.StreamingRuntime;
using UnityEngine;
using PSectorId = WhatIf.Planet.SectorId;
using PVec3 = WhatIf.Planet.Vec3;

static partial class Program
{
    const double GateTol = 0.02;
    static readonly double SeamTestShift = double.TryParse(Environment.GetEnvironmentVariable("ROADAUDIT_SEAM_TEST_SHIFT_M"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sh0) ? sh0 : 0.0;   // terrain may stand at most 2 cm above the ribbon

    sealed class GDef { public double Diff; public string Kind, Region, Sector; public PVec3 Dir; public double Heading; public string Name = ""; public double Lx, Lz, RefDist = double.NaN, RefH = double.NaN; }
    sealed class Hist { public long N, O2, O10, O30; public double Max; public void Add(double d) { N++; if (d > GateTol) O2++; if (d > 0.10) O10++; if (d > 0.30) O30++; if (d > Max) Max = d; } }
    static readonly Dictionary<string, GDef> gdefs = new Dictionary<string, GDef>();
    static void Note(string kind, string cluster, double diff, PVec3 dir, double heading, string region, string sector, double lx, double lz, double refDist = double.NaN, double refH = double.NaN)
    {
        if (diff <= GateTol) return; string key = kind + "|" + cluster;
        if (!gdefs.TryGetValue(key, out var g)) gdefs[key] = new GDef { Diff = diff, Kind = kind, Dir = dir, Heading = heading, Region = region, Sector = sector, Lx = lx, Lz = lz, RefDist = refDist, RefH = refH };
        else if (diff > g.Diff) { g.Diff = diff; g.Dir = dir; g.Heading = heading; g.Lx = lx; g.Lz = lz; g.RefDist = refDist; g.RefH = refH; }
    }
    static double HeadingDeg(double east, double north) { double h = Math.Atan2(east, north) * 180 / Math.PI; h %= 180; if (h < 0) h += 180; return h; }

    static List<RegionId> GateRegions()
    {
        var set = new List<RegionId>(); void Add(RegionId r) { if (!set.Contains(r)) set.Add(r); }
        var centres = new List<RegionId>
        {
            CubeSphere.RegionOf(new PVec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151).Normalized(), PSectorId.RegionLevel),      // p1
            new RegionId(2, 10, 605, 684),                                                                                                       // p1 neighbour region named in the brief
            CubeSphere.RegionOf(new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258).Normalized(), PSectorId.RegionLevel),     // p2
            CubeSphere.RegionOf(new PVec3(0.57838441874164692, 0.57606007688317251, 0.57760388847223043).Normalized(), PSectorId.RegionLevel)   // p2road
        };
        foreach (var c in centres)
        {
            Add(c);
            for (int d = 0; d < 4; d++) { var n = CubeSphere.Neighbour(c, d); Add(n); int p0 = d < 2 ? 2 : 0; Add(CubeSphere.Neighbour(n, p0)); Add(CubeSphere.Neighbour(n, p0 + 1)); }
        }
        Add(new RegionId(2, 10, 1022, 1023)); Add(new RegionId(2, 10, 1021, 1022));   // the RG-220 screenshot regions
        return set;
    }

    sealed class Cov { public readonly List<(PSectorId id, float km, bool corr)> Segs = new List<(PSectorId, float, bool)>(); public readonly List<PSectorId> NodeSecs = new List<PSectorId>(); public double StreetKm, StreetKmIn, CorrKm, CorrKmIn; public int Nodes, NodesIn, Ents, EntsSeam, EntsIn, Settlements, SettlementsBad, Links, LinksUnrouted, Pieces; }

    static int RunGate(ulong seed, List<RegionId> explicitRegions, string outDir, double reach)
    {
        var clock = Stopwatch.StartNew(); var proc = Process.GetCurrentProcess();
        var regions = explicitRegions.Count > 0 ? explicitRegions : GateRegions(); var cover = new HashSet<RegionId>(regions);
        Console.WriteLine("GATE seed " + seed + ", reach " + reach.ToString("F1", CI) + " m, tolerance " + (GateTol * 100).ToString("F0", CI) + " cm, regions " + regions.Count + ": " + string.Join(" ", regions.Select(r => "F" + r.Face + ".r" + r.Row + ".c" + r.Col)));
        foreach (string player in new[] { "NightRacerKn5", "WhatIf" }) if (Process.GetProcessesByName(player).Length > 0) Console.WriteLine("NOTE: " + player + ".exe is running; it holds ~3.3 GB. If this run dies with out of memory, close the player or wait for the notebook.");
        var cov = new Cov(); var seenS = new HashSet<ulong>(); var seenL = new HashSet<ulong>(); var uniS = new List<Settlement>(); var uniL = new List<Link>(); var entList = new List<(string name, PVec3 dir)>();
        var measuredSecs = new HashSet<PSectorId>(); var hA = new Hist(); var hV = new Hist(); var hT = new Hist(); var hB = new Hist(); var vDist = new long[2]; var vDistBad = new long[2]; string[] dn = { "0-2 m", "2-" + reach.ToString("F1", CI) + " m" };
        long extraSecs = 0, touchNoRef = 0, touchNoRefExtra = 0, touchExtra = 0, refForeign = 0, sectorsMeasured = 0, sectorsNoRoad = 0, roadTris = 0, upTris = 0, tunnelTris = 0, bridgeTris = 0, noTerr = 0, samples = 0, vertsInReach = 0, rowsN = 0, rowsBridge = 0, rowsNoTerr = 0;
        var riseBins = new Dictionary<string, long[]>(); var worstRows = new List<GDef>(); string[] riseNm = { "<=0.67", "0.67-0.8", "0.8-1.2", "1.2-2.0", ">2.0" };
        int seamN = 0, seamBad = 0, seamNone = 0, seamUneval = 0; var seamDef = new List<string>(); var seamUnevalList = new List<string>(); var batchLog = new List<string>();

        foreach (var reg in regions)
        {
            var bt = Stopwatch.StartNew(); string rn = "F" + reg.Face + ".r" + reg.Row + ".c" + reg.Col;
            try
            {
                w.Prepare(reg); var sets = w.SettlementsNear(reg); var links = w.LinksNear(reg); var secs = new HashSet<PSectorId>();
                void AddPt(Chart ch, double x, double z)
                {
                    foreach (var o in new[] { (0.0, 0.0), (20.0, 0.0), (-20.0, 0.0), (0.0, 20.0), (0.0, -20.0) }) { var id = PSectorId.At(ch.ToDir(x + o.Item1, z + o.Item2)); if (id.Region.Equals(reg)) secs.Add(id); }
                }
                void WalkPts(Chart ch, IReadOnlyList<(double x, double z)> pts, bool account, bool corridor)
                {
                    double acc = 0, since = 1e9;
                    for (int i = 0; i < pts.Count; i++)
                    {
                        if (i > 0)
                        {
                            double l = Math.Sqrt((pts[i].x - pts[i - 1].x) * (pts[i].x - pts[i - 1].x) + (pts[i].z - pts[i - 1].z) * (pts[i].z - pts[i - 1].z)); acc += l; since += l;
                            if (account)
                            {
                                var mid = CubeSphere.RegionOf(ch.ToDir(0.5 * (pts[i].x + pts[i - 1].x), 0.5 * (pts[i].z + pts[i - 1].z)), PSectorId.RegionLevel); bool inn = cover.Contains(mid);
                                if (inn) cov.Segs.Add((PSectorId.At(ch.ToDir(0.5 * (pts[i].x + pts[i - 1].x), 0.5 * (pts[i].z + pts[i - 1].z))), (float)(l / 1000), corridor));
                                if (corridor) { cov.CorrKm += l / 1000; if (inn) cov.CorrKmIn += l / 1000; } else { cov.StreetKm += l / 1000; if (inn) cov.StreetKmIn += l / 1000; }
                            }
                        }
                        if (since >= 30) { AddPt(ch, pts[i].x, pts[i].z); since = 0; }
                    }
                    if (pts.Count > 0) AddPt(ch, pts[pts.Count - 1].x, pts[pts.Count - 1].z);
                }
                foreach (var s in sets)
                {
                    bool first = seenS.Add(s.Id); var swd = w.World(s);
                    if (first) { cov.Settlements++; uniS.Add(s); }
                    if (!swd.Ok || swd.Roads == null) { if (first) cov.SettlementsBad++; continue; }
                    foreach (var e in swd.Roads.Edges) WalkPts(swd.Chart, e.Pts.Select(p => (p.X, p.Z)).ToList(), first, false);
                    if (first)
                    {
                        var dg = swd.Roads.Degrees();
                        for (int q = 0; q < swd.Roads.Nodes.Count; q++) if (dg[q] >= 3) { cov.Nodes++; var nd = swd.Roads.Nodes[q]; var nddir = swd.Chart.ToDir(nd.P.X, nd.P.Z); if (cover.Contains(CubeSphere.RegionOf(nddir, PSectorId.RegionLevel))) { cov.NodesIn++; cov.NodeSecs.Add(PSectorId.At(nddir)); } }
                        int k = 0; foreach (var en in swd.Ents) { var d = swd.Chart.ToDir(en.Point.X, en.Point.Z); cov.Ents++; if (cover.Contains(CubeSphere.RegionOf(d, PSectorId.RegionLevel))) cov.EntsIn++; entList.Add((s.Class + " " + s.Cell + " ent" + k, d)); k++; }
                    }
                }
                foreach (var l in links)
                {
                    bool first = seenL.Add(l.Key); var rl = w.Route(l); if (first) { cov.Links++; uniL.Add(l); }
                    if (rl == null) { if (first) cov.LinksUnrouted++; continue; }
                    var c = rl.C; if (first) cov.Pieces += rl.SegmentCount;
                    var pts = new List<(double, double)>(c.X.Length); for (int i = 0; i < c.X.Length; i++) pts.Add((c.X[i], c.Z[i]));
                    WalkPts(c.Chart, pts, first, true);
                }

                // ---- A + V: bake and measure every road sector of the region. The ribbon samples of the whole region go into ONE planet-space grid, so a vertex is compared with the nearest ribbon sample of ANY sector (RG-222 rework 1)
                var held = new List<(PSectorId id, Baked bk)>(); var touched = new HashSet<(PSectorId, int)>();
                var rpx = new List<double>(); var rpy = new List<double>(); var rpz = new List<double>(); var rph = new List<float>(); var rpd = new List<float>(); var rps = new List<PSectorId>();
                foreach (var id in secs)
                {
                    var bk = Get(id); if (bk.Rs == null || !bk.Rs.Any) { sectorsNoRoad++; continue; }
                    sectorsMeasured++; measuredSecs.Add(id); tunnelTris += bk.Rs.Part[PlanetRoad.Tunnel].P.Count / 3; bridgeTris += bk.Rs.Part[PlanetRoad.Bridge].P.Count / 3;
                    var rb = bk.Rs.Part[PlanetRoad.Road]; var q = bk.Q;
                    for (int t = 0; t + 2 < rb.P.Count; t += 3)
                    {
                        roadTris++; Vector3 pa = rb.P[t], pb = rb.P[t + 1], pc = rb.P[t + 2]; var nrm = Vector3.Cross(pb - pa, pc - pa); if (nrm.magnitude < 1e-6f || nrm.y / nrm.magnitude < 0.5f) continue;
                        upTris++; double maxE = Math.Max((pb - pa).magnitude, Math.Max((pc - pb).magnitude, (pa - pc).magnitude)); int kk = Math.Max(1, (int)Math.Ceiling(maxE / 1.0));
                        Vector3 le = (pb - pa).magnitude >= (pc - pb).magnitude && (pb - pa).magnitude >= (pa - pc).magnitude ? pb - pa : (pc - pb).magnitude >= (pa - pc).magnitude ? pc - pb : pa - pc; double hd = HeadingDeg(le.x, le.z);
                        for (int i = 0; i <= kk; i++)
                            for (int j = 0; i + j <= kk; j++)
                            {
                                double u = i / (double)kk, v = j / (double)kk, tt = 1 - u - v;
                                double lx = tt * pa.x + u * pb.x + v * pc.x, ly = tt * pa.y + u * pb.y + v * pc.y, lz = tt * pa.z + u * pb.z + v * pc.z;
                                PVec3 wp = q.Centre + q.East * lx + q.Up * ly + q.North * lz; double hr = wp.Length - R; PVec3 d = wp.Normalized();
                                rpx.Add(d.X * R); rpy.Add(d.Y * R); rpz.Add(d.Z * R); rph.Add((float)hr); rpd.Add((float)hd); rps.Add(id); samples++;
                                if (!TerrH(d, out double ht, out _)) { noTerr++; continue; }
                                double diff = ht - hr; hA.Add(diff); { var tid = PSectorId.At(d); foreach (int vi in lastTri) touched.Add((tid, vi)); }
                                if (diff > GateTol) Note("A ribbon", id + "|" + (int)Math.Floor(lx / 25) + ":" + (int)Math.Floor(lz / 25), diff, d, hd, rn, id.ToString(), lx, lz);
                            }
                    }
                    held.Add((id, bk));
                }
                // V/T: every terrain vertex of a sector that is measured or touched (also a sector WITHOUT its own ribbon, hit by the ribbon of a neighbour) that (1) belongs to a terrain triangle holding a ribbon sample (I4) or (2) lies within --reach of a ribbon sample.
                // Reference = nearest ribbon sample of the whole region (all sectors) on a 16 m planet-space grid; a touched vertex with no sample within 16 m is COUNTED (touchNoRef), not skipped.
                const double Cell = 16.0; var grid = new Dictionary<(int, int, int), List<int>>();
                for (int i = 0; i < rpx.Count; i++) { var key = ((int)Math.Floor(rpx[i] / Cell), (int)Math.Floor(rpy[i] / Cell), (int)Math.Floor(rpz[i] / Cell)); if (!grid.TryGetValue(key, out var gl0)) grid[key] = gl0 = new List<int>(); gl0.Add(i); }
                var passIds = new List<PSectorId>(); var heldIds = new HashSet<PSectorId>(); foreach (var h in held) { passIds.Add(h.id); heldIds.Add(h.id); }
                foreach (var tid in touched.Select(t2 => t2.Item1).Distinct().ToList()) if (!heldIds.Contains(tid)) { passIds.Add(tid); extraSecs++; }
                foreach (var id in passIds)
                {
                    var bk = Get(id); var q = bk.Q; bool extra = !heldIds.Contains(id);
                    for (int n = 0; n < V * V; n++)
                    {
                        double vx = bk.Lx[n], vz = bk.Lz[n]; bool touch = touched.Contains((id, n)); PVec3 vd = (q.Up * R + q.East * vx + q.North * vz).Normalized(); double px = vd.X * R, py = vd.Y * R, pz = vd.Z * R;
                        int cx = (int)Math.Floor(px / Cell), cy = (int)Math.Floor(py / Cell), cz = (int)Math.Floor(pz / Cell); double best = double.MaxValue; int bi = -1;
                        for (int dx2 = -1; dx2 <= 1; dx2++) for (int dy2 = -1; dy2 <= 1; dy2++) for (int dz2 = -1; dz2 <= 1; dz2++)
                            if (grid.TryGetValue((cx + dx2, cy + dy2, cz + dz2), out var gl))
                                foreach (int i in gl) { double dd = (rpx[i] - px) * (rpx[i] - px) + (rpy[i] - py) * (rpy[i] - py) + (rpz[i] - pz) * (rpz[i] - pz); if (dd < best) { best = dd; bi = i; } }
                        if (bi < 0 || best > Cell * Cell) { if (touch) { touchNoRef++; if (extra) touchNoRefExtra++; } continue; }
                        double dist = Math.Sqrt(best); if (dist > reach && !touch) continue;
                        double diff = bk.H[n] - rph[bi]; bool foreign = !rps[bi].Equals(id); if (foreign) refForeign++;
                        string where = id.ToString() + (extra ? " (sector without own ribbon)" : "") + (foreign ? " (ref from " + rps[bi] + ")" : "");
                        if (touch) { hT.Add(diff); if (extra) touchExtra++; if (diff > GateTol) Note("V touch vertex", id + "|" + (int)Math.Floor(vx / 25) + ":" + (int)Math.Floor(vz / 25), diff, vd, rpd[bi], rn, where, vx, vz, dist, rph[bi]); }
                        if (dist <= reach) { vertsInReach++; hV.Add(diff); int bin = dist < 2 ? 0 : 1; vDist[bin]++; if (diff > GateTol) { vDistBad[bin]++; Note("V reach vertex", id + "|" + (int)Math.Floor(vx / 25) + ":" + (int)Math.Floor(vz / 25), diff, vd, rpd[bi], rn, where, vx, vz, dist, rph[bi]); } }
                    }
                }

                // ---- B: across-rows of every map cell in this region
                var maps = PlanetRoad.AllMaps(); var trk = new List<WorldGenMap.RoadSample>(); var acr = new List<WorldGenMap.RoadSample>();
                foreach (var m in maps)
                    foreach (var cell in m.Map.ContentCells)
                    {
                        double cxm = (cell.X + 0.5) * WorldGenMap.CellSize, czm = (cell.Z + 0.5) * WorldGenMap.CellSize; if (!CubeSphere.RegionOf(m.Ch.ToDir(cxm, czm), PSectorId.RegionLevel).Equals(reg)) continue;
                        trk.Clear(); acr.Clear(); m.Map.RoadSamples(cell, trk, acr); int i0 = 0;
                        while (i0 < acr.Count)
                        {
                            int i1 = i0 + 1; while (i1 < acr.Count && acr[i1].Off > acr[i1 - 1].Off) i1++;
                            var rowL = acr[i0]; var rowR = acr[i1 - 1]; i0 = i1; if (rowR.Off <= rowL.Off + 1) continue; rowsN++; if (rowL.Bridge) { rowsBridge++; continue; }
                            double half = rowR.Off, cx = 0.5 * (rowL.X + rowR.X), cz = 0.5 * (rowL.Z + rowR.Z); double ux = rowR.X - rowL.X, uz = rowR.Z - rowL.Z, ul = Math.Sqrt(ux * ux + uz * uz); if (ul < 1e-3) continue; ux /= ul; uz /= ul;
                            string cls = m.MapKind == 0 ? "settlement street" : "corridor"; if (!riseBins.TryGetValue(cls, out var rb2)) riseBins[cls] = rb2 = new long[5];
                            for (int side = -1; side <= 1; side += 2)
                            {
                                double rowY = side < 0 ? rowL.Y : rowR.Y; var hh = new double[18]; bool ok = true;
                                for (int qi = 0; qi < hh.Length; qi++) { if (!TerrH(m.Ch.ToDir(cx + side * ux * (half + qi * 0.5), cz + side * uz * (half + qi * 0.5)), out hh[qi], out _)) { ok = false; break; } }
                                if (!ok) { rowsNoTerr++; continue; }
                                double worstIn = double.MinValue; int wq = 0; for (int qi = 0; qi * 0.5 <= reach && qi < hh.Length; qi++) { double dd = hh[qi] - rowY; if (dd > worstIn) { worstIn = dd; wq = qi; } }
                                hB.Add(worstIn);
                                double rise = double.MinValue; for (int qi = 2; qi + 2 < hh.Length && qi <= 10; qi++) rise = Math.Max(rise, hh[qi + 2] - hh[qi]);
                                rb2[rise <= 0.67 ? 0 : rise <= 0.8 ? 1 : rise <= 1.2 ? 2 : rise <= 2.0 ? 3 : 4]++;
                                if (worstIn > GateTol) { var dir = m.Ch.ToDir(cx + side * ux * (half + wq * 0.5), cz + side * uz * (half + wq * 0.5)); Note("B verge row", m.Name + "|" + (int)Math.Floor(cx / 25) + ":" + (int)Math.Floor(cz / 25), worstIn, dir, HeadingDeg(-uz, ux), rn, m.Name + " row (" + cx.ToString("F0", CI) + "," + cz.ToString("F0", CI) + ") side " + side + " at " + (wq * 0.5 + half).ToString("F1", CI) + " m from the axis", cx, cz); }
                            }
                        }
                    }

                // ---- C: seam at each pinned entrance of the settlements near this region (entrance belongs to the region of its direction)
                foreach (var s in sets)
                {
                    var swd = w.World(s); if (!swd.Ok || swd.Roads == null) continue; int k = 0;
                    foreach (var en in swd.Ents)
                    {
                        var ed = swd.Chart.ToDir(en.Point.X, en.Point.Z); string nm = s.Class + " " + s.Cell + " ent" + k++; if (!CubeSphere.RegionOf(ed, PSectorId.RegionLevel).Equals(reg)) continue;
                        // Both maps are compared AT THE SAME POINT: the entrance is projected onto each map's axis (the 1 m trk polyline, side 0 of every edge) and Y is interpolated there.
                        double[] pD = { double.MaxValue, double.MaxValue }, pY = new double[2];
                        foreach (var m in maps)
                        {
                            bool corr = m.MapKind == 1 && (SettlementField.Gc(m.EntranceDirA, ed) < 10 || SettlementField.Gc(m.EntranceDirB, ed) < 10), sett = m.MapKind == 0 && m.OwnerId == s.Id; if (!corr && !sett) continue;
                            int role = sett ? 0 : 1; m.Ch.ToLocal(ed, out double ex, out double ez);
                            foreach (var cell in m.Map.ContentCells)
                            {
                                double cxm = (cell.X + 0.5) * WorldGenMap.CellSize, czm = (cell.Z + 0.5) * WorldGenMap.CellSize; if (SettlementField.Gc(m.Ch.ToDir(cxm, czm), ed) > 600) continue;
                                trk.Clear(); acr.Clear(); m.Map.RoadSamples(cell, trk, acr);
                                var ax = trk.Where(z0 => z0.Off < 0).ToList();
                                for (int i = 1; i < ax.Count; i++)
                                {
                                    var a = ax[i - 1]; var b = ax[i]; if (a.Run != b.Run) continue;
                                    double sx = b.X - a.X, sz = b.Z - a.Z, sl2 = sx * sx + sz * sz; if (sl2 > 25) continue;
                                    double t = sl2 < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((ex - a.X) * sx + (ez - a.Z) * sz) / sl2)); double qx = a.X + sx * t - ex, qz = a.Z + sz * t - ez, pd = Math.Sqrt(qx * qx + qz * qz);
                                    if (pd < pD[role]) { pD[role] = pd; pY[role] = a.Y + (b.Y - a.Y) * t + (role == 1 ? SeamTestShift : 0.0); }
                                }
                            }
                        }
                        if (pD[0] < 1e8 && pD[1] < 1e8 && pD[0] <= 1.0 && pD[1] <= 1.0) { seamN++; double dy = pY[0] - pY[1]; if (Math.Abs(dy) > GateTol) { seamBad++; seamDef.Add(nm + " dY " + dy.ToString("F3", CI) + " m (settlement " + pY[0].ToString("F3", CI) + ", corridor " + pY[1].ToString("F3", CI) + "; projection distance from the entrance " + pD[0].ToString("F2", CI) + " / " + pD[1].ToString("F2", CI) + " m; dir " + ed.X.ToString("F9", CI) + " " + ed.Y.ToString("F9", CI) + " " + ed.Z.ToString("F9", CI) + ")"); Note("C seam", nm, Math.Abs(dy), ed, double.NaN, rn, nm, 0, 0); } }
                        else if (pD[0] < 1e8 && pD[1] < 1e8) { seamUneval++; seamUnevalList.Add(nm + " (projection distance settlement " + pD[0].ToString("F2", CI) + " m, corridor " + pD[1].ToString("F2", CI) + " m > 1 m)"); }
                        else seamNone++;
                    }
                }
                cov.EntsSeam = seamN;
                string line = "batch " + rn + ": sectors " + secs.Count + ", " + bt.Elapsed.TotalSeconds.ToString("F1", CI) + " s, working set " + (Process.GetCurrentProcess().WorkingSet64 >> 20) + " MB, peak " + (Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB; total defects so far A " + hA.O2 + " T " + hT.O2 + " V " + hV.O2 + " B " + hB.O2 + " seam " + seamBad;
                Console.WriteLine(line); batchLog.Add(line);
            }
            catch (OutOfMemoryException)
            {
                Console.WriteLine("ABORT: out of memory in batch " + rn + " (peak working set " + (Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB). The notebook has too little free RAM (a running NightRacerKn5.exe / WhatIf.exe holds ~3.3 GB): close it or wait, then rerun. No verdict.");
                return 3;
            }
            cache.Clear(); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        }

        // ---- names for the worst places
        var top = gdefs.Values.OrderByDescending(g => g.Diff).Take(10).ToList();
        foreach (var g in top)
        {
            if (g.Kind == "C seam") { g.Name = g.Sector; continue; }
            Settlement bs = null; double bd = double.MaxValue; foreach (var s in uniS) { double gc = SettlementField.Gc(g.Dir, s.Dir); if (gc < bd) { bd = gc; bs = s; } }
            string ent = "-"; double ed2 = double.MaxValue; foreach (var e in entList) { double gc = SettlementField.Gc(g.Dir, e.dir); if (gc < ed2) { ed2 = gc; ent = e.name; } }
            string corr = "-"; double cdm = double.MaxValue;
            foreach (var l in uniL) { var rl = w.Route(l); if (rl == null) continue; var c = rl.C; c.Chart.ToLocal(g.Dir, out double lx, out double lz); for (int i = 0; i < c.X.Length; i += 2) { double dd = (c.X[i] - lx) * (c.X[i] - lx) + (c.Z[i] - lz) * (c.Z[i] - lz); if (dd < cdm) { cdm = dd; corr = "corridor " + l.Key; } } }
            cdm = Math.Sqrt(cdm); bool inTown = bs != null && bd <= bs.RadiusM;
            g.Name = (inTown ? "street of " + bs : (cdm < 60 ? corr + " (" + cdm.ToString("F0", CI) + " m)" : "?")) + "; nearest settlement " + bs + " " + bd.ToString("F0", CI) + " m; nearest entrance " + ent + " " + ed2.ToString("F0", CI) + " m";
        }

        clock.Stop(); long peak = Process.GetCurrentProcess().PeakWorkingSet64 >> 20;
        long o2 = hA.O2 + hV.O2 + hT.O2 + hB.O2 + seamBad, o10 = hA.O10 + hV.O10 + hT.O10 + hB.O10, o30 = hA.O30 + hV.O30 + hT.O30 + hB.O30; double mx = Math.Max(Math.Max(hA.Max, hV.Max), Math.Max(hT.Max, hB.Max)); bool red = o2 > 0;
        string P(double a, double b) => b <= 0 ? "n/a" : (100.0 * a / b).ToString("F1", CI) + " %";
        var sb = new StringBuilder();
        sb.AppendLine("\n== COVERAGE (universe = every settlement and routed link near a region of the gate block; measured = the part inside the gate regions)");
        sb.AppendLine("  regions " + regions.Count + "; sectors with road geometry measured " + sectorsMeasured + " (without road ribbon " + sectorsNoRoad + ")");
        double sKm = 0, sKmM = 0, cKm = 0, cKmM = 0; foreach (var sg in cov.Segs) { if (sg.corr) { cKm += sg.km; if (measuredSecs.Contains(sg.id)) cKmM += sg.km; } else { sKm += sg.km; if (measuredSecs.Contains(sg.id)) sKmM += sg.km; } }
        int nodesM = cov.NodeSecs.Count(x => measuredSecs.Contains(x));
        sb.AppendLine("  INSIDE the gate regions: street km measured " + sKmM.ToString("F1", CI) + " of " + sKm.ToString("F1", CI) + " (" + P(sKmM, sKm) + "), corridor km " + cKmM.ToString("F1", CI) + " of " + cKm.ToString("F1", CI) + " (" + P(cKmM, cKm) + "), junction nodes deg>=3 " + nodesM + " of " + cov.NodesIn + " (" + P(nodesM, cov.NodesIn) + "); not measured inside = km whose sector has no road ribbon after the bake");
        sb.AppendLine("  universe: settlements " + cov.Settlements + " (unbuildable " + cov.SettlementsBad + "), street km " + cov.StreetKm.ToString("F1", CI) + " total; routed links " + (cov.Links - cov.LinksUnrouted) + " of " + cov.Links + " (unrouted " + cov.LinksUnrouted + "), pieces " + cov.Pieces + ", corridor km " + cov.CorrKm.ToString("F1", CI) + " total (the parts outside the block are out of scope, named below)");
        sb.AppendLine("  pinned entrances: in gate regions " + cov.EntsIn + " of " + cov.Ents + "; seam compared " + seamN + ", no matching settlement/corridor pair " + seamNone);
        sb.AppendLine("  OUT OF SCOPE, named: street/corridor km outside the gate regions " + (cov.StreetKm - cov.StreetKmIn + cov.CorrKm - cov.CorrKmIn).ToString("F1", CI) + " km (settlements/links straddling the block border; the road of those sectors is measured only where the sector is inside)");
        sb.AppendLine("  EXCLUDED, named: bridges " + bridgeTris + " triangles and tunnels " + tunnelTris + " triangles are counted, not measured (bridge deck vs terrain and tunnel tube have no terrain-above-road meaning); bridge rows " + rowsBridge + " of " + rowsN + " rows");
        sb.AppendLine("  not evaluated: ribbon samples with no terrain mesh " + noTerr + " of " + samples + ", verge rows with no terrain " + rowsNoTerr);
        sb.AppendLine("  vertex pass: " + vertsInReach + " terrain vertices within " + reach.ToString("F1", CI) + " m of a ribbon sample; by distance " + string.Join(", ", Enumerable.Range(0, 2).Select(i => dn[i] + ": " + vDist[i] + " (bad " + vDistBad[i] + ")")) + "  [reference = nearest ribbon sample of the whole region, any sector]");
        sb.AppendLine("  touched vertices (T) " + hT.N + ", of those in " + extraSecs + " sectors without their own ribbon " + touchExtra + "; reference taken from another sector " + refForeign + " vertex checks; touched vertices WITHOUT a reference within 16 m: " + touchNoRef + " (in sectors without own ribbon " + touchNoRefExtra + ")  [expected 0]");
        sb.AppendLine("\n== MEASURES (defect = terrain above the road by more than 2 cm; reach = " + reach.ToString("F1", CI) + " m beyond the ribbon edge = the bench reach FlatMarginM today)");
        sb.AppendLine("  A ribbon samples " + hA.N + ": > 2 cm " + hA.O2 + ", > 10 cm " + hA.O10 + ", > 30 cm " + hA.O30 + ", max " + hA.Max.ToString("F2", CI) + " m");
        sb.AppendLine("  T touching-triangle vertices " + hT.N + " (every vertex of a terrain triangle that holds a ribbon sample): > 2 cm " + hT.O2 + ", > 10 cm " + hT.O10 + ", > 30 cm " + hT.O30 + ", max " + hT.Max.ToString("F2", CI) + " m");
        sb.AppendLine("  V vertices within reach " + hV.N + ": > 2 cm " + hV.O2 + ", > 10 cm " + hV.O10 + ", > 30 cm " + hV.O30 + ", max " + hV.Max.ToString("F2", CI) + " m");
        sb.AppendLine("  B verge rows (sides) " + hB.N + ": > 2 cm within the reach " + hB.O2 + ", > 10 cm " + hB.O10 + ", > 30 cm " + hB.O30 + ", max " + hB.Max.ToString("F2", CI) + " m");
        foreach (var kv in riseBins.OrderBy(k2 => k2.Key)) sb.AppendLine("    outward rise over 1 m in 1-6 m beyond the edge, " + kv.Key + " (m/m; carve 1:1.5 = 0.67): " + string.Join(", ", Enumerable.Range(0, 5).Select(i => riseNm[i] + ": " + kv.Value[i])));
        sb.AppendLine("  C seams " + seamN + " (both maps interpolated at the entrance projected onto their axis): |dY| > 2 cm " + seamBad + " (verdict rule); seam NOT evaluated (projection > 1 m from the entrance on one map) " + seamUneval);
        foreach (var s in seamDef.Take(10)) sb.AppendLine("    " + s);
        foreach (var s in seamUnevalList) sb.AppendLine("    not evaluated: " + s);
        sb.AppendLine("\n== TOP 10 places (spawn candidates: dir = unit vector of the planet, heading = approx. road axis in degrees from north, mod 180)");
        int rank = 0; foreach (var g in top) sb.AppendLine("  " + (++rank) + ". " + g.Diff.ToString("F2", CI) + " m  " + g.Kind + "  region " + g.Region + "  sector/where " + g.Sector + "  " + g.Name + "  dir " + g.Dir.X.ToString("F9", CI) + " " + g.Dir.Y.ToString("F9", CI) + " " + g.Dir.Z.ToString("F9", CI) + "  heading " + (double.IsNaN(g.Heading) ? "n/a" : g.Heading.ToString("F0", CI)) + (double.IsNaN(g.RefDist) ? "" : "  ref sample " + g.RefDist.ToString("F2", CI) + " m away, ref height " + g.RefH.ToString("F2", CI) + " m"));
        sb.AppendLine("\nVERDICT: " + (red ? "RED" : "GREEN") + " - defects > 2 cm: " + o2 + " (> 10 cm " + o10 + ", > 30 cm " + o30 + "), max " + mx.ToString("F2", CI) + " m; run " + clock.Elapsed.TotalMinutes.ToString("F1", CI) + " min, peak working set " + peak + " MB; " + PlanetRoad.Summary());
        Console.WriteLine(sb.ToString());

        Directory.CreateDirectory(outDir); string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CI); string path = Path.Combine(outDir, "gate-" + stamp + ".json");
        var json = new Dictionary<string, object>
        {
            ["verdict"] = red ? "RED" : "GREEN", ["exit"] = red ? 1 : 0, ["seed"] = seed, ["reachM"] = reach, ["toleranceM"] = GateTol, ["minutes"] = clock.Elapsed.TotalMinutes, ["peakWorkingSetMB"] = peak,
            ["regions"] = regions.Select(r => "F" + r.Face + ".r" + r.Row + ".c" + r.Col).ToArray(),
            ["defects"] = new Dictionary<string, object> { ["over2cm"] = o2, ["over10cm"] = o10, ["over30cm"] = o30, ["maxM"] = mx, ["A"] = new { hA.N, hA.O2, hA.O10, hA.O30, hA.Max }, ["V"] = new { hV.N, hV.O2, hV.O10, hV.O30, hV.Max }, ["T"] = new { hT.N, hT.O2, hT.O10, hT.O30, hT.Max }, ["B"] = new { hB.N, hB.O2, hB.O10, hB.O30, hB.Max }, ["seamBad"] = seamBad, ["seamNotEvaluated"] = seamUneval },
            ["coverage"] = new Dictionary<string, object>
            {
                ["sectorsMeasured"] = sectorsMeasured, ["sectorsNoRoad"] = sectorsNoRoad, ["settlements"] = cov.Settlements, ["streetKmMeasuredInside"] = sKmM, ["streetKmInside"] = sKm, ["streetKmUniverse"] = cov.StreetKm, ["corridorKmMeasuredInside"] = cKmM, ["corridorKmInside"] = cKm, ["corridorKmUniverse"] = cov.CorrKm, ["nodesMeasuredInside"] = nodesM, 
                ["nodesInside"] = cov.NodesIn, ["nodesUniverse"] = cov.Nodes, ["entrancesInRegions"] = cov.EntsIn, ["entrancesTotal"] = cov.Ents, ["seamCompared"] = seamN, ["seamNoPair"] = seamNone, ["seamNotEvaluated"] = seamUneval, ["touchedVertsNoReference"] = touchNoRef, ["touchedVertsInSectorsWithoutRibbon"] = touchExtra, ["sectorsWithoutRibbonMeasuredForTouch"] = extraSecs, ["refFromOtherSector"] = refForeign,
                ["bridgeTrisExcluded"] = bridgeTris, ["tunnelTrisExcluded"] = tunnelTris, ["rowsBridgeExcluded"] = rowsBridge, ["samplesNoTerrain"] = noTerr, ["verticesInReach"] = vertsInReach
            },
            ["riseHistogram"] = riseBins.ToDictionary(k2 => k2.Key, k2 => (object)Enumerable.Range(0, 5).ToDictionary(i => riseNm[i], i => k2.Value[i])),
            ["top"] = top.Select(g => new { diffM = g.Diff, kind = g.Kind, region = g.Region, where = g.Sector, name = g.Name, refDistM = double.IsNaN(g.RefDist) ? (double?)null : g.RefDist, refHeightM = double.IsNaN(g.RefH) ? (double?)null : g.RefH, dir = new[] { g.Dir.X, g.Dir.Y, g.Dir.Z }, headingDeg = double.IsNaN(g.Heading) ? (double?)null : g.Heading }).ToArray(),
            ["batches"] = batchLog.ToArray()
        };
        File.WriteAllText(path, JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("json: " + path);
        return red ? 1 : 0;
    }
}
