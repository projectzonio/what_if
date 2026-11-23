// RG-221 roadaudit: reproduces, headless, what the planet viewer builds around a settlement entrance (the user's RG-220 screenshots) with the REAL code:
// AnchorSector.Build (terrain + carve) -> PlanetRoad.Bake (bench + the WorldGen road ribbons of every map that reaches the sector). Then it measures
//   A  terrain above the road ribbon: every up-facing road triangle sampled ~1 m, terrain mesh height (the viewer's triangulation, vertex heights after the bench) minus ribbon height;
//   B  the verge: per across-row of the ribbon, the terrain just past the shoulder against the asphalt edge and the steepest outward rise per metre (the "launch ramp");
//   C  the seam: corridor map vs settlement map at the pinned entrance (distance of the nearest rows, height, half width).
// Exit 0 always except --gate (see Gate.cs: 0 green, 1 defects, 3 out of memory). Usage: roadaudit --seed 1 --region 2:1022:1023 [--region ...] [--r 150] [--bake-r 350] [--out artifacts/roadaudit] [--max-entrances N]
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NightRacer.PlanetViewer;
using NightRacer.StreamingRuntime;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.WorldGen;
using UnityEngine;
using GSectorId = NightRacer.Streaming.SectorId;
using PSectorId = WhatIf.Planet.SectorId;
using PVec3 = WhatIf.Planet.Vec3;

static partial class Program
{
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    const double R = CubeSphere.Radius;
    const int V = AdaptedSector.Verts, Cells = V - 1;

    sealed class Baked
    {
        public QuadSector Q; public double[] H = new double[V * V]; public float[] Lx = new float[V * V], Lz = new float[V * V]; public RoadSector Rs; public byte[] Surf = new byte[V * V];
        public double[] Pre = new double[V * V]; public Dictionary<long, List<int>> Bucket = new Dictionary<long, List<int>>(); public const double BS = 8.0;
        public int Benched;
    }
    static AnchorWorld w; static readonly Dictionary<PSectorId, Baked> cache = new Dictionary<PSectorId, Baked>();
    static readonly List<PVec3> edgePts = new List<PVec3>(); static readonly HashSet<(PSectorId, int)> defV = new HashSet<(PSectorId, int)>(); static readonly int[] lastTri = new int[3]; static readonly List<string> worstDump = new List<string>(); static long bakeCount; static double bakeMs; static readonly HashSet<ulong> nodeSeen = new HashSet<ulong>(); class Cls { public long N3, N10, N30; public double Max = double.MinValue; public string Worst = "-"; }
    static readonly Dictionary<string, Cls> byCls = new Dictionary<string, Cls>();

    static Baked Get(PSectorId id)
    {
        if (cache.TryGetValue(id, out var b)) return b;
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        b = new Baked { Q = new QuadSector(id) };
        var o = new AdaptedSector(); AnchorSector.Build(w, b.Q, o);
        var pre = b.Pre; for (int n = 0; n < V * V; n++) pre[n] = o.PlanetBase[n] + o.Contribution[n];
        var eff = new float[V * V]; b.Rs = PlanetRoad.Bake(w, b.Q, o, eff, out _);
        for (int n = 0; n < V * V; n++)
        {
            b.H[n] = o.World[n].Length - R; b.Lx[n] = o.Lx[n]; b.Lz[n] = o.Lz[n]; b.Surf[n] = o.Surface[n];
            if (Math.Abs(o.PlanetBase[n] + o.Contribution[n] - pre[n]) > 1e-4) b.Benched++;
        }
        for (int j = 0; j < Cells; j++)
            for (int i = 0; i < Cells; i++)
            {
                int a = j * V + i; double x0 = Math.Min(Math.Min(b.Lx[a], b.Lx[a + 1]), Math.Min(b.Lx[a + V], b.Lx[a + V + 1])), x1 = Math.Max(Math.Max(b.Lx[a], b.Lx[a + 1]), Math.Max(b.Lx[a + V], b.Lx[a + V + 1]));
                double z0 = Math.Min(Math.Min(b.Lz[a], b.Lz[a + 1]), Math.Min(b.Lz[a + V], b.Lz[a + V + 1])), z1 = Math.Max(Math.Max(b.Lz[a], b.Lz[a + 1]), Math.Max(b.Lz[a + V], b.Lz[a + V + 1]));
                for (int cz = (int)Math.Floor(z0 / Baked.BS); cz <= (int)Math.Floor(z1 / Baked.BS); cz++)
                    for (int cx = (int)Math.Floor(x0 / Baked.BS); cx <= (int)Math.Floor(x1 / Baked.BS); cx++)
                    {
                        long key = ((long)cx << 32) ^ (uint)cz; if (!b.Bucket.TryGetValue(key, out var l)) b.Bucket[key] = l = new List<int>(); l.Add(a);
                    }
            }
        cache[id] = b; bakeCount++; bakeMs += t0.Elapsed.TotalMilliseconds; return b;
    }

    /// <summary>Terrain height (m above R) at direction d from the viewer's mesh: cell triangles (a,c,b) and (b,c,d), a = (i,j), b = (i+1,j), c = (i,j+1), diagonal b-c (SectorMesh.BuildIndices).</summary>
    static bool TerrH(PVec3 d, out double h, out Baked bk)
    {
        d = d.Normalized(); var id = PSectorId.At(d); bk = Get(id); var q = bk.Q;
        PVec3 p = d * (R / PVec3.Dot(d, q.Up)) - q.Centre; double x = PVec3.Dot(p, q.East), z = PVec3.Dot(p, q.North);
        h = 0; if (!bk.Bucket.TryGetValue(((long)(int)Math.Floor(x / Baked.BS) << 32) ^ (uint)(int)Math.Floor(z / Baked.BS), out var l)) return false;
        foreach (int a in l)
        {
            int b = a + 1, c = a + V, dd = a + V + 1;
            if (Tri(bk, a, c, b, x, z, out h) || Tri(bk, b, c, dd, x, z, out h)) return true;
        }
        return false;
    }
    static bool Tri(Baked k, int i0, int i1, int i2, double x, double z, out double h)
    {
        h = 0; double ax = k.Lx[i0], az = k.Lz[i0], bx = k.Lx[i1], bz = k.Lz[i1], cx = k.Lx[i2], cz = k.Lz[i2];
        double det = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz); if (Math.Abs(det) < 1e-12) return false;
        double u = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / det, v = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / det, t = 1 - u - v; const double e = -1e-6;
        if (u < e || v < e || t < e) return false;
        h = u * k.H[i0] + v * k.H[i1] + t * k.H[i2]; lastTri[0] = i0; lastTri[1] = i1; lastTri[2] = i2; return true;
    }

    struct Ent { public string Name; public ulong Sid; public PVec3 Dir; public string Cls; public double Y; public Chart Ch; public double X, Z; }

    static readonly Dictionary<int, double> entMaxA = new Dictionary<int, double>(); static readonly Dictionary<int, long> entOver3 = new Dictionary<int, long>(), entN = new Dictionary<int, long>();
    class Band { public string Name; public double Lo, Hi; public long N, Over0, Over3, Over10, Over30; public double Max = double.MinValue; public string Worst = "-"; }
    class Stat { public string Name; public long Rows, EdgeUp15, EdgeUp30, EdgeDn50, Steep08, Steep12, Steep20; public double MaxEdge = double.MinValue, MaxRise = double.MinValue; public string WorstEdge = "-", WorstRise = "-"; public List<double> Edge = new List<double>(), Rise = new List<double>(); }

    static int Main(string[] args)
    {
        ulong seed = 1; double rMax = 150, bakeR = 350; string outDir = "artifacts/roadaudit"; int maxEnt = 12; var regions = new List<RegionId>(); bool verge = true, coverage = false, gate = false; double reach = 5.7;
        for (int i = 0; i < args.Length; i++)
            switch (args[i])
            {
                case "--seed": seed = ulong.Parse(args[++i], CI); break;
                case "--region": { var p = args[++i].Split(':'); regions.Add(new RegionId(int.Parse(p[0], CI), 10, int.Parse(p[1], CI), int.Parse(p[2], CI))); break; }
                case "--r": rMax = double.Parse(args[++i], CI); break;
                case "--bake-r": bakeR = double.Parse(args[++i], CI); break;
                case "--out": outDir = args[++i]; break;
                case "--max-entrances": maxEnt = int.Parse(args[++i], CI); break;
                case "--no-verge": verge = false; break;
                case "--coverage": coverage = true; break;
                case "--gate": gate = true; break;
                case "--reach": reach = double.Parse(args[++i], CI); break;
                default: Console.Error.WriteLine("unknown " + args[i]); return 2;
            }
        if (regions.Count == 0 && !gate) { regions.Add(new RegionId(2, 10, 1022, 1023)); regions.Add(new RegionId(2, 10, 1021, 1022)); }
        Directory.CreateDirectory(outDir);
        w = new AnchorWorld(seed) { KeepRoadGraphs = true };
        if (coverage) return Coverage(seed);
        if (gate) return RunGate(seed, regions, outDir, reach);
        var ents = new List<Ent>(); var seen = new HashSet<ulong>();
        foreach (var reg in regions)
        {
            w.Prepare(reg);
            foreach (var s in w.SettlementsNear(reg))
            {
                if (!seen.Add(s.Id)) continue;
                var sw = w.World(s); if (!sw.Ok || sw.Roads == null) continue;
                int k = 0;
                foreach (var en in sw.Ents)
                {
                    var d = sw.Chart.ToDir(en.Point.X, en.Point.Z);
                    PVec3 rd = d; bool near = false; foreach (var r2 in regions) { var cr = CubeSphere.RegionCentre(r2); if (SettlementField.Gc(cr, rd) < 9000) near = true; }
                    if (near) ents.Add(new Ent { Name = s.Class + " " + s.Cell + " ent" + k, Sid = s.Id, Dir = d, Cls = en.Class, Y = en.Y, Ch = sw.Chart, X = en.Point.X, Z = en.Point.Z });
                    k++;
                }
            }
        }
        var nodeDirs = new List<PVec3>(); var nodeDeg = new List<int>();
        foreach (var reg in regions) foreach (var s0 in w.SettlementsNear(reg)) { var sw0 = w.World(s0); if (!sw0.Ok || sw0.Roads == null || nodeSeen.Contains(s0.Id)) continue; nodeSeen.Add(s0.Id); var dg = sw0.Roads.Degrees(); for (int q = 0; q < sw0.Roads.Nodes.Count; q++) { var nd = sw0.Roads.Nodes[q]; nodeDirs.Add(sw0.Chart.ToDir(nd.P.X, nd.P.Z)); nodeDeg.Add(dg[q]); } }
        string NodeClass(PVec3 d, out double dn, out int deg) { dn = double.MaxValue; deg = 0; for (int q = 0; q < nodeDirs.Count; q++) { double g = SettlementField.Gc(d, nodeDirs[q]); if (g < dn) { dn = g; deg = nodeDeg[q]; } } return dn > 14 ? "plain street / corridor (no settlement node within 14 m)" : (deg >= 3 ? "junction node deg>=3 within 14 m" : "node deg " + deg + " within 14 m (end / joint)"); }
        Console.WriteLine("regions " + string.Join(", ", regions) + "; settlements " + seen.Count + "; entrances in reach " + ents.Count);
        if (ents.Count > maxEnt) { ents = ents.OrderBy(e => regions.Min(r2 => SettlementField.Gc(CubeSphere.RegionCentre(r2), e.Dir))).Take(maxEnt).ToList(); Console.WriteLine("  using the " + maxEnt + " nearest to the region centres"); }

        // bake every sector within bakeR of an entrance (a 90 m grid of probes -> distinct sector ids)
        foreach (var e in ents)
            for (double dx = -bakeR; dx <= bakeR; dx += 90) for (double dz = -bakeR; dz <= bakeR; dz += 90)
                if (dx * dx + dz * dz <= bakeR * bakeR) Get(PSectorId.At(e.Ch.ToDir(e.X + dx, e.Z + dz)));
        Console.WriteLine("baked sectors " + cache.Count + " in " + bakeMs.ToString("F0", CI) + " ms; benched vertices " + cache.Values.Sum(b => b.Benched));
        { double e0 = double.MaxValue, e1 = 0, dg1 = 0, es = 0, bcMax = 0, bcSum = 0; long en = 0, bcN = 0; foreach (var bk in cache.Values) for (int j = 0; j < Cells; j += 4) for (int i = 0; i < Cells; i += 4) { int a = j * V + i; double ex = bk.Lx[a + 1] - bk.Lx[a], ez = bk.Lz[a + 1] - bk.Lz[a], fx = bk.Lx[a + V] - bk.Lx[a], fz = bk.Lz[a + V] - bk.Lz[a], gx = bk.Lx[a + V + 1] - bk.Lx[a], gz = bk.Lz[a + V + 1] - bk.Lz[a]; double l1 = Math.Sqrt(ex * ex + ez * ez), l2 = Math.Sqrt(fx * fx + fz * fz), dd = Math.Sqrt(gx * gx + gz * gz); e0 = Math.Min(e0, Math.Min(l1, l2)); e1 = Math.Max(e1, Math.Max(l1, l2)); dg1 = Math.Max(dg1, dd); es += l1 + l2; en += 2; double bx = bk.Lx[a + V] - bk.Lx[a + 1], bz = bk.Lz[a + V] - bk.Lz[a + 1]; double bc = Math.Sqrt(bx * bx + bz * bz); bcMax = Math.Max(bcMax, bc); bcSum += bc; bcN++; }
          Console.WriteLine("terrain mesh spacing in the baked sectors: edge min " + e0.ToString("F2", CI) + " / mean " + (es / en).ToString("F2", CI) + " / max " + e1.ToString("F2", CI) + " m, a-d diagonal max " + dg1.ToString("F2", CI) + " m, the drawn b-c diagonal mean " + (bcSum / bcN).ToString("F2", CI) + " / max " + bcMax.ToString("F2", CI) + " m; WorldGen tile 4.00 m (diagonal 5.66 m); Flatten reach beyond the shoulder edge (FlatMarginM) = 5.7 m"); }
        var maps = PlanetRoad.AllMaps();
        Console.WriteLine("maps built " + maps.Length + " (settlement " + maps.Count(m => m.MapKind == 0) + ", corridor pieces " + maps.Count(m => m.MapKind == 1) + ")");

        double NearestEnt(PVec3 d, out int ei) { double best = double.MaxValue; ei = -1; for (int i = 0; i < ents.Count; i++) { double g = SettlementField.Gc(d, ents[i].Dir); if (g < best) { best = g; ei = i; } } return best; }

        // ---------------- A: terrain above the ribbon (pass 1 = what the viewer builds; pass 2 = counterfactual: every unbenched vertex of a triangle that holds a ribbon point under terrain is lowered to the ribbon height - 3 cm, i.e. what a bench reach >= the cell diagonal would do)
        var lowerMap = new Dictionary<(PSectorId, int), double>();
        for (int pass = 1; pass <= 2; pass++)
        {
        if (pass == 2) { foreach (var kv in lowerMap) { var bk2 = cache[kv.Key.Item1]; if (kv.Value < bk2.H[kv.Key.Item2]) bk2.H[kv.Key.Item2] = kv.Value; } entMaxA.Clear(); entOver3.Clear(); entN.Clear(); byCls.Clear(); worstDump.Clear(); Console.WriteLine("\n== A (pass 2, counterfactual: " + lowerMap.Count + " unbenched vertices lowered to the ribbon - 3 cm)"); }

        var bands1 = new[] { new Band { Name = "0-15 m", Lo = 0, Hi = 15 }, new Band { Name = "15-40 m", Lo = 15, Hi = 40 }, new Band { Name = "40-80 m", Lo = 40, Hi = 80 }, new Band { Name = "80-" + rMax.ToString("F0", CI) + " m", Lo = 80, Hi = rMax } };
        var all = cache.Values.ToList(); long triN = 0, noTerr = 0; var bands = pass == 1 ? bands1 : new[] { new Band { Name = "0-15 m", Lo = 0, Hi = 15 }, new Band { Name = "15-40 m", Lo = 15, Hi = 40 }, new Band { Name = "40-80 m", Lo = 40, Hi = 80 }, new Band { Name = "80-" + rMax.ToString("F0", CI) + " m", Lo = 80, Hi = rMax } };
        foreach (var bk in all)
        {
            if (bk.Rs == null) continue; var rb = bk.Rs.Part[PlanetRoad.Road];
            for (int t = 0; t + 2 < rb.P.Count; t += 3)
            {
                Vector3 pa = rb.P[t], pb = rb.P[t + 1], pc = rb.P[t + 2]; var nrm = Vector3.Cross(pb - pa, pc - pa); if (nrm.magnitude < 1e-6f || nrm.y / nrm.magnitude < 0.5f) continue;
                PVec3 c = bk.Q.Centre + bk.Q.East * ((pa.x + pb.x + pc.x) / 3.0) + bk.Q.Up * ((pa.y + pb.y + pc.y) / 3.0) + bk.Q.North * ((pa.z + pb.z + pc.z) / 3.0);
                if (NearestEnt(c.Normalized(), out _) > rMax + 20) continue;
                triN++;
                double maxE = Math.Max((pb - pa).magnitude, Math.Max((pc - pb).magnitude, (pa - pc).magnitude)); int kk = Math.Max(1, (int)Math.Ceiling(maxE / 1.0));
                for (int i = 0; i <= kk; i++) for (int j = 0; i + j <= kk; j++)
                    {
                        double u = i / (double)kk, v = j / (double)kk, tt = 1 - u - v;
                        double lx = tt * pa.x + u * pb.x + v * pc.x, ly = tt * pa.y + u * pb.y + v * pc.y, lz = tt * pa.z + u * pb.z + v * pc.z;
                        PVec3 wp = bk.Q.Centre + bk.Q.East * lx + bk.Q.Up * ly + bk.Q.North * lz; double hr = wp.Length - R; PVec3 d = wp.Normalized();
                        double g = NearestEnt(d, out int ei); if (g > rMax) continue;
                        if (!TerrH(d, out double ht, out _)) { noTerr++; continue; }
                        double diff = ht - hr; if (pass == 1 && diff > 0) { var tb1 = Get(PSectorId.At(d)); foreach (int vi in lastTri) if (Math.Abs(tb1.H[vi] - tb1.Pre[vi]) < 1e-4 && tb1.H[vi] > hr - 0.03) { var key = (PSectorId.At(d), vi); if (!lowerMap.TryGetValue(key, out var lv) || hr - 0.03 < lv) lowerMap[key] = hr - 0.03; } }
                        var band = bands.First(bd => g < bd.Hi || bd == bands[bands.Length - 1]);
                        band.N++; entN[ei] = (entN.TryGetValue(ei, out var en0) ? en0 : 0) + 1; if (diff > 0.03) entOver3[ei] = (entOver3.TryGetValue(ei, out var eo0) ? eo0 : 0) + 1; if (!entMaxA.TryGetValue(ei, out var em0) || diff > em0) entMaxA[ei] = diff; if (diff > 0.10) { var tb0 = Get(PSectorId.At(d)); foreach (int vi in lastTri) if (Math.Abs(tb0.H[vi] - tb0.Pre[vi]) < 1e-4 && tb0.H[vi] > hr) defV.Add((PSectorId.At(d), vi)); }
                        if (diff > 0.30) { var tb = Get(PSectorId.At(d)); worstDump.Add(diff.ToString("F3", CI) + "|" + ents[ei].Name + " " + g.ToString("F1", CI) + " m from pin; ribbon h " + hr.ToString("F2", CI) + ", terrain h " + ht.ToString("F2", CI) + "; tri verts (pre->post, surf): " + string.Join(" ", lastTri.Select(vi => (tb.Pre[vi] - 0).ToString("F2", CI) + "->" + tb.H[vi].ToString("F2", CI) + "(c" + tb.Surf[vi] + ")"))); }
                        if (diff > 0.03) { string cn = NodeClass(d, out double dn, out int dgn); if (!byCls.TryGetValue(cn, out var cc)) byCls[cn] = cc = new Cls(); cc.N3++; if (diff > 0.10) cc.N10++; if (diff > 0.30) cc.N30++; if (diff > cc.Max) { cc.Max = diff; cc.Worst = ents[ei].Name + " " + g.ToString("F0", CI) + " m from the pin, node " + dn.ToString("F0", CI) + " m (deg " + dgn + "), " + diff.ToString("F2", CI) + " m"; } }
                        if (diff > 0) band.Over0++; if (diff > 0.03) band.Over3++; if (diff > 0.10) band.Over10++; if (diff > 0.30) band.Over30++;
                        if (diff > band.Max) { band.Max = diff; band.Worst = ents[ei].Name + " at " + g.ToString("F0", CI) + " m, terrain above ribbon " + diff.ToString("F2", CI) + " m"; }
                    }
            }
        }
        Console.WriteLine("\n== A: terrain above the road ribbon (samples ~1 m on up-facing road triangles; triangles " + triN + ", no terrain " + noTerr + ")");
        foreach (var bd in bands) Console.WriteLine("  " + bd.Name.PadRight(10) + " samples " + bd.N + ", terrain above ribbon: >0 " + bd.Over0 + " (" + Pct(bd.Over0, bd.N) + "), >3 cm " + bd.Over3 + ", >10 cm " + bd.Over10 + ", >30 cm " + bd.Over30 + ", max " + (bd.N > 0 ? bd.Max.ToString("F2", CI) : "n/a") + " m; worst: " + bd.Worst);

        Console.WriteLine("  samples with terrain > 3 cm above the ribbon, by what is near (settlement graph nodes only; corridor pieces count as plain):");
        foreach (var kv in byCls) Console.WriteLine("    " + kv.Key + ": >3 cm " + kv.Value.N3 + ", >10 cm " + kv.Value.N10 + ", >30 cm " + kv.Value.N30 + ", max " + kv.Value.Max.ToString("F2", CI) + " m; worst " + kv.Value.Worst);
        Console.WriteLine("  worst samples (diff m|where; tri verts as pre-bench terrain h -> post-bench h (surface code 0 ground 1 corridor 2 street 3 shoulder); ribbon h is above R):");
        foreach (var l in worstDump.OrderByDescending(x => double.Parse(x.Split('|')[0], CI)).Take(12)) Console.WriteLine("    " + l.Split('|')[0] + " m, " + l.Split('|')[1]);
        var scanSet = ScanSettlements(); Console.WriteLine("  entrances whose settlement is in a Rg206Scan site: " + ents.Count(e => scanSet.Contains(e.Sid)) + " of " + ents.Count);
        Console.WriteLine("  per entrance (worst first): max terrain-above-ribbon m / samples >3 cm / samples / in scan sites");
        foreach (var kv in entMaxA.OrderByDescending(k => k.Value).Take(15)) Console.WriteLine("    " + ents[kv.Key].Name + " (" + ents[kv.Key].Cls + ", dir " + ents[kv.Key].Dir.X.ToString("F9", CI) + " " + ents[kv.Key].Dir.Y.ToString("F9", CI) + " " + ents[kv.Key].Dir.Z.ToString("F9", CI) + "): " + kv.Value.ToString("F2", CI) + " / " + (entOver3.TryGetValue(kv.Key, out var o3) ? o3 : 0) + " / " + entN[kv.Key] + " / " + (scanSet.Contains(ents[kv.Key].Sid) ? "scan: yes" : "scan: NO"));
        }

        // ---------------- B: verge rows
        var stat = new Dictionary<string, Stat>(); var csv = new StringBuilder("map,kind,cell,x,z,side,half,rowY,edgeStep,maxRise1m,entIdx,distEnt\n");
        if (verge)
            foreach (var m in maps)
            {
                var trk = new List<WorldGenMap.RoadSample>(); var acr = new List<WorldGenMap.RoadSample>();
                foreach (var cell in m.Map.ContentCells)
                {
                    double cxm = (cell.X + 0.5) * WorldGenMap.CellSize, czm = (cell.Z + 0.5) * WorldGenMap.CellSize; double gc = NearestEnt(m.Ch.ToDir(cxm, czm), out _); if (gc > bakeR + 300) continue;
                    trk.Clear(); acr.Clear(); m.Map.RoadSamples(cell, trk, acr);
                    int i0 = 0;
                    while (i0 < acr.Count)
                    {
                        int i1 = i0 + 1; while (i1 < acr.Count && acr[i1].Off > acr[i1 - 1].Off) i1++;
                        var rowL = acr[i0]; var rowR = acr[i1 - 1]; bool br = rowL.Bridge; i0 = i1; if (br || rowR.Off <= rowL.Off + 1) continue;
                        double half = rowR.Off, cx = 0.5 * (rowL.X + rowR.X), cz = 0.5 * (rowL.Z + rowR.Z); double ux = rowR.X - rowL.X, uz = rowR.Z - rowL.Z, ul = Math.Sqrt(ux * ux + uz * uz); if (ul < 1e-3) continue; ux /= ul; uz /= ul;
                        PVec3 cd = m.Ch.ToDir(cx, cz); double dEnt = NearestEnt(cd, out int ei); if (dEnt > rMax) continue;
                        for (int sd = -1; sd <= 1; sd += 2) edgePts.Add(m.Ch.ToDir(cx + sd * ux * (half + 1.5), cz + sd * uz * (half + 1.5)));
                        for (int side = -1; side <= 1; side += 2)
                        {
                            double[] hh = new double[18]; bool ok = true; // 0.5 m steps from the asphalt edge outward (index 0 = edge) up to 8.5 m
                            for (int q = 0; q < hh.Length; q++)
                            {
                                double u = half + q * 0.5; if (!TerrH(m.Ch.ToDir(cx + side * ux * u, cz + side * uz * u), out hh[q], out _)) { ok = false; break; }
                            }
                            if (!ok) continue;
                            double edge = hh[(int)((1.5 + 0.25) / 0.5)] - rowL.Y;   // terrain just past the 1.5 m shoulder against the asphalt-edge height (sample index 3 = 1.5 m, index 4 = 2.0 m)
                            edge = hh[4] - rowL.Y;
                            double rise = double.MinValue; for (int q = 2; q + 2 < hh.Length && q <= 10; q++) rise = Math.Max(rise, hh[q + 2] - hh[q]);   // outward rise over 1 m, from 1 m past the edge to 6 m
                            string key = (m.MapKind == 0 ? "settlement street" : "corridor") + (dEnt < 40 ? " (<40 m of entrance)" : " (40-" + rMax.ToString("F0", CI) + " m)");
                            if (!stat.TryGetValue(key, out var st)) stat[key] = st = new Stat { Name = key };
                            st.Rows++; st.Edge.Add(edge); st.Rise.Add(rise);
                            if (edge > 0.15) st.EdgeUp15++; if (edge > 0.30) st.EdgeUp30++; if (edge < -0.5) st.EdgeDn50++; if (rise > 0.8) st.Steep08++; if (rise > 1.2) st.Steep12++; if (rise > 2.0) st.Steep20++;
                            if (edge > st.MaxEdge) { st.MaxEdge = edge; st.WorstEdge = m.Name + " (" + cx.ToString("F0", CI) + "," + cz.ToString("F0", CI) + ") " + ents[ei].Name + " " + dEnt.ToString("F0", CI) + " m: " + edge.ToString("F2", CI) + " m"; }
                            if (rise > st.MaxRise) { st.MaxRise = rise; st.WorstRise = m.Name + " (" + cx.ToString("F0", CI) + "," + cz.ToString("F0", CI) + ") " + ents[ei].Name + " " + dEnt.ToString("F0", CI) + " m: " + rise.ToString("F2", CI) + " m/m"; }
                            if (rise > 0.8 || edge > 0.15) csv.AppendLine(m.Name + "," + m.MapKind + "," + cell.X + ":" + cell.Z + "," + cx.ToString("F1", CI) + "," + cz.ToString("F1", CI) + "," + side + "," + half.ToString("F1", CI) + "," + rowL.Y.ToString("F2", CI) + "," + edge.ToString("F3", CI) + "," + rise.ToString("F3", CI) + "," + ei + "," + dEnt.ToString("F0", CI));
                        }
                    }
                }
            }
        Console.WriteLine("\n== B: verge past the shoulder (terrain 2 m outside the asphalt edge minus asphalt-edge height = edgeStep; steepest outward rise over 1 m in 1-6 m = rise; carve rule slope 1:1.5 = 0.67 m/m)");
        foreach (var st in stat.Values.OrderBy(s => s.Name))
        {
            st.Edge.Sort(); st.Rise.Sort(); double Q(List<double> l, double p) => l.Count == 0 ? double.NaN : l[Math.Min(l.Count - 1, (int)(p * l.Count))];
            Console.WriteLine("  " + st.Name + ": rows " + st.Rows + "; edgeStep P50 " + Q(st.Edge, .5).ToString("F2", CI) + " P95 " + Q(st.Edge, .95).ToString("F2", CI) + " max " + st.MaxEdge.ToString("F2", CI) + " (>15 cm " + st.EdgeUp15 + " = " + Pct(st.EdgeUp15, st.Rows) + ", >30 cm " + st.EdgeUp30 + ", < -50 cm " + st.EdgeDn50 + "); rise P50 " + Q(st.Rise, .5).ToString("F2", CI) + " P95 " + Q(st.Rise, .95).ToString("F2", CI) + " max " + st.MaxRise.ToString("F2", CI)
                + " (>0.8 m/m " + st.Steep08 + " = " + Pct(st.Steep08, st.Rows) + ", >1.2 " + st.Steep12 + ", >2.0 " + st.Steep20 + ")\n    worst edge: " + st.WorstEdge + "\n    worst rise: " + st.WorstRise);
        }
        { var hist = new long[5]; string[] nm = { "< 5.7 m", "5.7-6.7 m", "6.7-7.8 m", "7.8-10 m", ">= 10 m" }; double mx = 0;
          foreach (var (sid, vi) in defV) { var bk = cache[sid]; PVec3 vd = (bk.Q.Up * R + bk.Q.East * bk.Lx[vi] + bk.Q.North * bk.Lz[vi]).Normalized(); double best = double.MaxValue; foreach (var ep in edgePts) { double g = SettlementField.Gc(vd, ep); if (g < best) best = g; } mx = Math.Max(mx, best); hist[best < 5.7 ? 0 : best < 6.7 ? 1 : best < 7.8 ? 2 : best < 10 ? 3 : 4]++; }
          Console.WriteLine("\n== A2: the unbenched terrain vertices (still at carve / natural height) that sit in a triangle with a ribbon point 10 cm under terrain: " + defV.Count + " vertices; distance to the nearest outer shoulder edge (rows 4 m apart, so +-2 m): " + string.Join(", ", Enumerable.Range(0, 5).Select(q => nm[q] + ": " + hist[q]))); }
        File.WriteAllText(Path.Combine(outDir, "verge-rows.csv"), csv.ToString());

        // ---------------- C: seam at the pinned entrance
        Console.WriteLine("\n== C: the seam at each pinned entrance: nearest ribbon row of the settlement map vs the corridor map (a row is 4 m apart: |dY| carries up to ~4 m x grade)");
        int seamBad = 0, seamN = 0, halfBad = 0; double seamMax = 0;
        for (int ei = 0; ei < ents.Count; ei++)
        {
            var e = ents[ei]; string line = "  " + e.Name + " class " + e.Cls + " pinned Y " + e.Y.ToString("F2", CI);
            foreach (var m in maps)
            {
                bool corr = m.MapKind == 1 && (SettlementField.Gc(m.EntranceDirA, e.Dir) < 10 || SettlementField.Gc(m.EntranceDirB, e.Dir) < 10); bool sett = m.MapKind == 0 && m.OwnerId == e.Sid;
                if (!corr && !sett) continue;
                double best = double.MaxValue, by = 0, bh = 0; var trk = new List<WorldGenMap.RoadSample>(); var acr = new List<WorldGenMap.RoadSample>();
                foreach (var cell in m.Map.ContentCells)
                {
                    double cxm = (cell.X + 0.5) * WorldGenMap.CellSize, czm = (cell.Z + 0.5) * WorldGenMap.CellSize; if (SettlementField.Gc(m.Ch.ToDir(cxm, czm), e.Dir) > 600) continue;
                    trk.Clear(); acr.Clear(); m.Map.RoadSamples(cell, trk, acr);
                    int i0 = 0;
                    while (i0 < acr.Count)
                    {
                        int i1 = i0 + 1; while (i1 < acr.Count && acr[i1].Off > acr[i1 - 1].Off) i1++;
                        var rl = acr[i0]; var rr = acr[i1 - 1]; i0 = i1; if (rl.Bridge) continue;
                        double g = SettlementField.Gc(m.Ch.ToDir(0.5 * (rl.X + rr.X), 0.5 * (rl.Z + rr.Z)), e.Dir);
                        if (g < best) { best = g; by = rl.Y; bh = rr.Off; }
                    }
                }
                line += "\n    " + (corr ? "corridor piece" : "settlement") + " '" + m.Name + "': nearest centre row " + (best < 1e8 ? best.ToString("F1", CI) + " m from the pin, Y " + by.ToString("F2", CI) + ", half " + bh.ToString("F1", CI) : "none");
                if (best < 1e8) { if (corr) { if (!corrD.TryGetValue(ei, out var pd) || best < pd) { corrY[ei] = by; corrD[ei] = best; halfC[ei] = bh; } } else { settY[ei] = by; settD[ei] = best; halfS[ei] = bh; } }
            }
            if (corrY.ContainsKey(ei) && settY.ContainsKey(ei)) { seamN++; double dy = settY[ei] - corrY[ei]; line += "\n    => dY settlement - corridor " + dy.ToString("F2", CI) + " m (rows " + settD[ei].ToString("F1", CI) + " / " + corrD[ei].ToString("F1", CI) + " m from the pin)"; if (Math.Abs(dy) > 0.25) seamBad++; }
            else line += "\n    => no matching pair (settlement row or corridor piece missing in reach)";
            Console.WriteLine(line);
        }
        Console.WriteLine("  seams compared " + seamN + ", |dY| > 0.25 m: " + seamBad + ", max |dY| " + seamMax.ToString("F2", CI) + " m; half-width differs by >= 0.4 m: " + halfBad);
        Console.WriteLine("\nbake: sectors " + bakeCount + ", " + bakeMs.ToString("F0", CI) + " ms; " + PlanetRoad.Summary());
        return 0;
    }
    static readonly Dictionary<int, double> halfC = new Dictionary<int, double>(), halfS = new Dictionary<int, double>();
    static readonly Dictionary<int, double> corrY = new Dictionary<int, double>(), corrD = new Dictionary<int, double>(), settY = new Dictionary<int, double>(), settD = new Dictionary<int, double>();

    /// <summary>Network totals of the 3 x 3 level-10 region block around each spawn, and which of it the checks reach (scan: the sites of Rg206Scan).</summary>
    static HashSet<ulong> ScanSettlements()
    {
        var sites = new List<RegionId>(); foreach (var d in new[] { new PVec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151), new PVec3(0.13979881853000312, 0.956146391408813, 0.25737204303016364), new PVec3(0.57838441874164692, 0.57606007688317251, 0.57760388847223043), new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258) }) sites.Add(CubeSphere.RegionOf(d.Normalized(), PSectorId.RegionLevel)); sites.Add(new RegionId(2, 10, 605, 684));
        var set = new HashSet<ulong>(); foreach (var r in sites) { w.Prepare(r); foreach (var st in w.SettlementsNear(r)) set.Add(st.Id); } return set;
    }
    static int Coverage(ulong seed)
    {
        var sp = new (string n, PVec3 d)[] { ("p1", new PVec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151)), ("p2", new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258)), ("p2road", new PVec3(0.57838441874164692, 0.57606007688317251, 0.57760388847223043)) };
        var scanSites = new List<RegionId>();
        foreach (var d in new[] { sp[0].d, new PVec3(0.13979881853000312, 0.956146391408813, 0.25737204303016364), sp[2].d, sp[1].d }) scanSites.Add(CubeSphere.RegionOf(d.Normalized(), PSectorId.RegionLevel));
        scanSites.Add(new RegionId(2, 10, 605, 684));
        var scanSet = new HashSet<ulong>(); var scanLinks = new HashSet<ulong>();
        foreach (var r in scanSites) { w.Prepare(r); foreach (var s in w.SettlementsNear(r)) scanSet.Add(s.Id); foreach (var l in w.LinksNear(r)) scanLinks.Add(l.Key); }
        Console.WriteLine("scan sites (regions): " + string.Join(", ", scanSites) + " -> settlements " + scanSet.Count + ", candidate links " + scanLinks.Count);
        foreach (var (n, d) in sp)
        {
            var reg = CubeSphere.RegionOf(d.Normalized(), PSectorId.RegionLevel); var sets = new Dictionary<ulong, Settlement>(); var links = new Dictionary<ulong, Link>();
            for (int dr = -1; dr <= 1; dr++) for (int dc = -1; dc <= 1; dc++)
            {
                var r = new RegionId(reg.Face, reg.Level, reg.Row + dr, reg.Col + dc); if (r.Row < 0 || r.Col < 0 || r.Row >= (1 << 10) || r.Col >= (1 << 10)) continue;
                foreach (var st in w.SettlementsNear(r)) sets[st.Id] = st; foreach (var l in w.LinksNear(r)) links[l.Key] = l;
            }
            double streetKm = 0, streetKmScan = 0, corrKm = 0, corrKmScan = 0; int ents = 0, entsScan = 0, junc = 0, juncScan = 0, pieces = 0, piecesScan = 0, routed = 0, routedScan = 0;
            foreach (var st in sets.Values)
            {
                var sw = w.World(st); if (!sw.Ok || sw.Roads == null) continue; bool sc = scanSet.Contains(st.Id);
                streetKm += sw.StreetKm; ents += sw.Ents.Count; var dg = sw.Roads.Degrees(); int j = 0; for (int q = 0; q < dg.Length; q++) if (dg[q] >= 3) j++; junc += j;
                if (sc) { streetKmScan += sw.StreetKm; entsScan += sw.Ents.Count; juncScan += j; }
            }
            foreach (var l in links.Values)
            {
                var rl = w.Route(l); if (rl == null) continue; bool sc = scanLinks.Contains(l.Key); routed++; pieces += rl.SegmentCount; corrKm += rl.C.LengthM / 1000;
                if (sc) { routedScan++; piecesScan += rl.SegmentCount; corrKmScan += rl.C.LengthM / 1000; }
            }
            Console.WriteLine("block around " + n + " " + reg + " (3 x 3 regions): settlements " + sets.Count + " (" + sets.Values.Count(x => scanSet.Contains(x.Id)) + " in scan sites), street km " + streetKm.ToString("F1", CI) + " (" + streetKmScan.ToString("F1", CI) + " scanned), settlement junction nodes deg>=3 " + junc + " (" + juncScan + "), pinned entrances " + ents + " (" + entsScan + "), routed corridors " + routed + " (" + routedScan + "), corridor km " + corrKm.ToString("F1", CI) + " (" + corrKmScan.ToString("F1", CI) + "), corridor pieces " + pieces + " (" + piecesScan + ")");
        }
        return 0;
    }
    static string Pct(long a, long n) => n == 0 ? "n/a" : (100.0 * a / n).ToString("F1", CI) + " %";
}
