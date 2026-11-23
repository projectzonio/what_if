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
using NightRacer.PlanetViewer;
using NightRacer.StreamingRuntime;
using UnityEngine;
using PSectorId = WhatIf.Planet.SectorId;
using PVec3 = WhatIf.Planet.Vec3;

static partial class Program
{
    const double GateTol = 0.02;   // terrain may stand at most 2 cm above the ribbon

    sealed class GDef { public double Diff; public string Kind, Region, Sector; public PVec3 Dir; public double Heading; public string Name = ""; public double Lx, Lz; }
    sealed class Hist { public long N, O2, O10, O30; public double Max; public void Add(double d) { N++; if (d > GateTol) O2++; if (d > 0.10) O10++; if (d > 0.30) O30++; if (d > Max) Max = d; } }
    static readonly Dictionary<string, GDef> gdefs = new Dictionary<string, GDef>();
    static void Note(string kind, string cluster, double diff, PVec3 dir, double heading, string region, string sector, double lx, double lz)
    {
        if (diff <= GateTol) return; string key = kind + "|" + cluster;
        if (!gdefs.TryGetValue(key, out var g)) gdefs[key] = new GDef { Diff = diff, Kind = kind, Dir = dir, Heading = heading, Region = region, Sector = sector, Lx = lx, Lz = lz };
        else if (diff > g.Diff) { g.Diff = diff; g.Dir = dir; g.Heading = heading; g.Lx = lx; g.Lz = lz; }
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
        if (Process.GetProcessesByName("NightRacerKn5").Length > 0) Console.WriteLine("NOTE: NightRacerKn5.exe is running; it holds ~3.3 GB. If this run dies with out of memory, close the player or wait for the notebook.");
        var cov = new Cov(); var seenS = new HashSet<ulong>(); var seenL = new HashSet<ulong>(); var uniS = new List<Settlement>(); var uniL = new List<Link>(); var entList = new List<(string name, PVec3 dir)>();
        var measuredSecs = new HashSet<PSectorId>(); var hA = new Hist(); var hV = new Hist(); var hT = new Hist(); var hB = new Hist(); var vDist = new long[2]; var vDistBad = new long[2]; string[] dn = { "0-2 m", "2-" + reach.ToString("F1", CI) + " m" };
        long sectorsMeasured = 0, sectorsNoRoad = 0, roadTris = 0, upTris = 0, tunnelTris = 0, bridgeTris = 0, noTerr = 0, samples = 0, vertsInReach = 0, rowsN = 0, rowsBridge = 0, rowsNoTerr = 0;
        var riseBins = new Dictionary<string, long[]>(); var worstRows = new List<GDef>(); string[] riseNm = { "<=0.67", "0.67-0.8", "0.8-1.2", "1.2-2.0", ">2.0" };
        int seamExpl = 0; int seamN = 0, seamBad = 0, seamNone = 0; var seamDef = new List<string>(); var batchLog = new List<string>();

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

                // ---- A + V: bake and measure every road sector of the region
                var held = new List<(PSectorId id, Baked bk, List<float> sx, List<float> sz, List<float> sh, List<float> sd)>(); var touched = new HashSet<(PSectorId, int)>();
                foreach (var id in secs)
                {
                    var bk = Get(id); if (bk.Rs == null || !bk.Rs.Any) { sectorsNoRoad++; continue; }
                    sectorsMeasured++; measuredSecs.Add(id); tunnelTris += bk.Rs.Part[PlanetRoad.Tunnel].P.Count / 3; bridgeTris += bk.Rs.Part[PlanetRoad.Bridge].P.Count / 3;
                    var rb = bk.Rs.Part[PlanetRoad.Road]; var sx = new List<float>(); var sz = new List<float>(); var sh = new List<float>(); var sd = new List<float>(); var q = bk.Q;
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
                                sx.Add((float)lx); sz.Add((float)lz); sh.Add((float)hr); sd.Add((float)hd); samples++;
                                if (!TerrH(d, out double ht, out _)) { noTerr++; continue; }
                                double diff = ht - hr; hA.Add(diff); { var tid = PSectorId.At(d); foreach (int vi in lastTri) touched.Add((tid, vi)); }
                                if (diff > GateTol) Note("A ribbon", id + "|" + (int)Math.Floor(lx / 25) + ":" + (int)Math.Floor(lz / 25), diff, d, hd, rn, id.ToString(), lx, lz);
                            }
                    }
                    held.Add((id, bk, sx, sz, sh, sd));
                }
                // V: terrain vertices of the measured sectors that (1) belong to a terrain triangle holding a ribbon sample (I4: any triangle that touches the road) or (2) lie within --reach of a ribbon sample
                foreach (var (id, bk, sx, sz, sh, sd) in held)
                {
                    var q = bk.Q; var grid = new Dictionary<long, List<int>>();
                    for (int i = 0; i < sx.Count; i++) { long key = ((long)(int)Math.Floor(sx[i] / 8.0) << 32) ^ (uint)(int)Math.Floor(sz[i] / 8.0); if (!grid.TryGetValue(key, out var gl)) grid[key] = gl = new List<int>(); gl.Add(i); }
                    for (int n = 0; n < V * V; n++)
                    {
                        double vx = bk.Lx[n], vz = bk.Lz[n]; int cx = (int)Math.Floor(vx / 8.0), cz = (int)Math.Floor(vz / 8.0); double best = double.MaxValue; int bi = -1;
                        for (int dz2 = -2; dz2 <= 2; dz2++) for (int dx2 = -2; dx2 <= 2; dx2++)
                            if (grid.TryGetValue(((long)(cx + dx2) << 32) ^ (uint)(cz + dz2), out var gl))
                                foreach (int i in gl) { double dd = (sx[i] - vx) * (sx[i] - vx) + (sz[i] - vz) * (sz[i] - vz); if (dd < best) { best = dd; bi = i; } }
                        if (bi < 0) continue; double dist = Math.Sqrt(best); bool touch = touched.Contains((id, n)); if (dist > reach && !touch) continue;
                        double diff = bk.H[n] - sh[bi]; PVec3 vd = (q.Up * R + q.East * vx + q.North * vz).Normalized();
                        if (touch) { hT.Add(diff); if (diff > GateTol) Note("V touch vertex", id + "|" + (int)Math.Floor(vx / 25) + ":" + (int)Math.Floor(vz / 25), diff, vd, sd[bi], rn, id.ToString(), vx, vz); }
                        if (dist <= reach) { vertsInReach++; hV.Add(diff); int bin = dist < 2 ? 0 : 1; vDist[bin]++; if (diff > GateTol) { vDistBad[bin]++; Note("V reach vertex", id + "|" + (int)Math.Floor(vx / 25) + ":" + (int)Math.Floor(vz / 25), diff, vd, sd[bi], rn, id.ToString(), vx, vz); } }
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
                        double cD = double.MaxValue, cY = 0, sD = double.MaxValue, sY = 0;
                        foreach (var m in maps)
                        {
                            bool corr = m.MapKind == 1 && (SettlementField.Gc(m.EntranceDirA, ed) < 10 || SettlementField.Gc(m.EntranceDirB, ed) < 10), sett = m.MapKind == 0 && m.OwnerId == s.Id; if (!corr && !sett) continue;
                            foreach (var cell in m.Map.ContentCells)
                            {
                                double cxm = (cell.X + 0.5) * WorldGenMap.CellSize, czm = (cell.Z + 0.5) * WorldGenMap.CellSize; if (SettlementField.Gc(m.Ch.ToDir(cxm, czm), ed) > 600) continue;
                                trk.Clear(); acr.Clear(); m.Map.RoadSamples(cell, trk, acr); int i0 = 0;
                                while (i0 < acr.Count)
                                {
                                    int i1 = i0 + 1; while (i1 < acr.Count && acr[i1].Off > acr[i1 - 1].Off) i1++;
                                    var rl2 = acr[i0]; var rr2 = acr[i1 - 1]; i0 = i1; if (rl2.Bridge) continue;
                                    double g = SettlementField.Gc(m.Ch.ToDir(0.5 * (rl2.X + rr2.X), 0.5 * (rl2.Z + rr2.Z)), ed);
                                    if (corr && g < cD) { cD = g; cY = rl2.Y; } if (sett && g < sD) { sD = g; sY = rl2.Y; }
                                }
                            }
                        }
                        if (cD < 1e8 && sD < 1e8) { seamN++; double dy = sY - cY; if (Math.Abs(dy) > GateTol) { seamBad++; if (Math.Abs(dy) <= GateTol + 0.10 * Math.Abs(sD - cD)) seamExpl++; seamDef.Add(nm + " dY " + dy.ToString("F3", CI) + " m (rows " + sD.ToString("F1", CI) + " / " + cD.ToString("F1", CI) + " m; dir " + ed.X.ToString("F9", CI) + " " + ed.Y.ToString("F9", CI) + " " + ed.Z.ToString("F9", CI) + ")"); Note("C seam", nm, Math.Abs(dy), ed, double.NaN, rn, nm, 0, 0); } }
                        else seamNone++;
                    }
                }
                cov.EntsSeam = seamN;
                string line = "batch " + rn + ": sectors " + secs.Count + ", " + bt.Elapsed.TotalSeconds.ToString("F1", CI) + " s, working set " + (Process.GetCurrentProcess().WorkingSet64 >> 20) + " MB, peak " + (Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB; total defects so far A " + hA.O2 + " T " + hT.O2 + " V " + hV.O2 + " B " + hB.O2 + " seam " + seamBad;
                Console.WriteLine(line); batchLog.Add(line);
            }
            catch (OutOfMemoryException)
            {
                Console.WriteLine("ABORT: out of memory in batch " + rn + " (peak working set " + (Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB). The notebook has too little free RAM (a running NightRacerKn5.exe holds ~3.3 GB): close it or wait, then rerun. No verdict.");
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
        sb.AppendLine("  vertex pass: " + vertsInReach + " terrain vertices within " + reach.ToString("F1", CI) + " m of a ribbon sample; by distance " + string.Join(", ", Enumerable.Range(0, 2).Select(i => dn[i] + ": " + vDist[i] + " (bad " + vDistBad[i] + ")")) + "  [vertices of a sector are compared with that sector's own ribbon only]");
        sb.AppendLine("\n== MEASURES (defect = terrain above the road by more than 2 cm; reach = " + reach.ToString("F1", CI) + " m beyond the ribbon edge = the bench reach FlatMarginM today)");
        sb.AppendLine("  A ribbon samples " + hA.N + ": > 2 cm " + hA.O2 + ", > 10 cm " + hA.O10 + ", > 30 cm " + hA.O30 + ", max " + hA.Max.ToString("F2", CI) + " m");
        sb.AppendLine("  T touching-triangle vertices " + hT.N + " (every vertex of a terrain triangle that holds a ribbon sample): > 2 cm " + hT.O2 + ", > 10 cm " + hT.O10 + ", > 30 cm " + hT.O30 + ", max " + hT.Max.ToString("F2", CI) + " m");
        sb.AppendLine("  V vertices within reach " + hV.N + ": > 2 cm " + hV.O2 + ", > 10 cm " + hV.O10 + ", > 30 cm " + hV.O30 + ", max " + hV.Max.ToString("F2", CI) + " m");
        sb.AppendLine("  B verge rows (sides) " + hB.N + ": > 2 cm within the reach " + hB.O2 + ", > 10 cm " + hB.O10 + ", > 30 cm " + hB.O30 + ", max " + hB.Max.ToString("F2", CI) + " m");
        foreach (var kv in riseBins.OrderBy(k2 => k2.Key)) sb.AppendLine("    outward rise over 1 m in 1-6 m beyond the edge, " + kv.Key + " (m/m; carve 1:1.5 = 0.67): " + string.Join(", ", Enumerable.Range(0, 5).Select(i => riseNm[i] + ": " + kv.Value[i])));
        sb.AppendLine("  C seams " + seamN + ": |dY| > 2 cm " + seamBad + " (verdict rule); of those " + seamExpl + " are within 2 cm + 0.10 m/m x the distance between the two compared rows (rows are ~4 m apart, so a 2-5 % grade alone gives that), " + (seamBad - seamExpl) + " are not");
        foreach (var s in seamDef.Take(10)) sb.AppendLine("    " + s);
        sb.AppendLine("\n== TOP 10 places (spawn candidates: dir = unit vector of the planet, heading = approx. road axis in degrees from north, mod 180)");
        int rank = 0; foreach (var g in top) sb.AppendLine("  " + (++rank) + ". " + g.Diff.ToString("F2", CI) + " m  " + g.Kind + "  region " + g.Region + "  sector/where " + g.Sector + "  " + g.Name + "  dir " + g.Dir.X.ToString("F9", CI) + " " + g.Dir.Y.ToString("F9", CI) + " " + g.Dir.Z.ToString("F9", CI) + "  heading " + (double.IsNaN(g.Heading) ? "n/a" : g.Heading.ToString("F0", CI)));
        sb.AppendLine("\nVERDICT: " + (red ? "RED" : "GREEN") + " - defects > 2 cm: " + o2 + " (> 10 cm " + o10 + ", > 30 cm " + o30 + "), max " + mx.ToString("F2", CI) + " m; run " + clock.Elapsed.TotalMinutes.ToString("F1", CI) + " min, peak working set " + peak + " MB; " + PlanetRoad.Summary());
        Console.WriteLine(sb.ToString());

        Directory.CreateDirectory(outDir); string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CI); string path = Path.Combine(outDir, "gate-" + stamp + ".json");
        var json = new Dictionary<string, object>
        {
            ["verdict"] = red ? "RED" : "GREEN", ["exit"] = red ? 1 : 0, ["seed"] = seed, ["reachM"] = reach, ["toleranceM"] = GateTol, ["minutes"] = clock.Elapsed.TotalMinutes, ["peakWorkingSetMB"] = peak,
            ["regions"] = regions.Select(r => "F" + r.Face + ".r" + r.Row + ".c" + r.Col).ToArray(),
            ["defects"] = new Dictionary<string, object> { ["over2cm"] = o2, ["over10cm"] = o10, ["over30cm"] = o30, ["maxM"] = mx, ["A"] = new { hA.N, hA.O2, hA.O10, hA.O30, hA.Max }, ["V"] = new { hV.N, hV.O2, hV.O10, hV.O30, hV.Max }, ["T"] = new { hT.N, hT.O2, hT.O10, hT.O30, hT.Max }, ["B"] = new { hB.N, hB.O2, hB.O10, hB.O30, hB.Max }, ["seamBad"] = seamBad, ["seamBadExplainedByRowSpacing"] = seamExpl },
            ["coverage"] = new Dictionary<string, object>
            {
                ["sectorsMeasured"] = sectorsMeasured, ["sectorsNoRoad"] = sectorsNoRoad, ["settlements"] = cov.Settlements, ["streetKmMeasuredInside"] = sKmM, ["streetKmInside"] = sKm, ["streetKmUniverse"] = cov.StreetKm, ["corridorKmMeasuredInside"] = cKmM, ["corridorKmInside"] = cKm, ["corridorKmUniverse"] = cov.CorrKm, ["nodesMeasuredInside"] = nodesM, 
                ["nodesInside"] = cov.NodesIn, ["nodesUniverse"] = cov.Nodes, ["entrancesInRegions"] = cov.EntsIn, ["entrancesTotal"] = cov.Ents, ["seamCompared"] = seamN, ["seamNoPair"] = seamNone,
                ["bridgeTrisExcluded"] = bridgeTris, ["tunnelTrisExcluded"] = tunnelTris, ["rowsBridgeExcluded"] = rowsBridge, ["samplesNoTerrain"] = noTerr, ["verticesInReach"] = vertsInReach
            },
            ["riseHistogram"] = riseBins.ToDictionary(k2 => k2.Key, k2 => (object)Enumerable.Range(0, 5).ToDictionary(i => riseNm[i], i => k2.Value[i])),
            ["top"] = top.Select(g => new { diffM = g.Diff, kind = g.Kind, region = g.Region, where = g.Sector, name = g.Name, dir = new[] { g.Dir.X, g.Dir.Y, g.Dir.Z }, headingDeg = double.IsNaN(g.Heading) ? (double?)null : g.Heading }).ToArray(),
            ["batches"] = batchLog.ToArray()
        };
        File.WriteAllText(path, JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("json: " + path);
        return red ? 1 : 0;
    }
}
