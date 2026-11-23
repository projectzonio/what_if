using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using NightRacer.Game;
using NightRacer.StreamingRuntime;
using UnityEngine;
using UnityEngine.Rendering;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;
using GSectorId = NightRacer.Streaming.SectorId;
using PSurfaceKind = WhatIf.Planet.Surface.SurfaceKind;
using PVec3 = WhatIf.Planet.Vec3;
using WG = NightRacer.WorldGen;

namespace NightRacer.PlanetViewer
{
    /// <summary>Triangle soup of one road part of a sector in the sector's own axes (x east, y up, z north, origin = the sector centre), three vertices per triangle.</summary>
    public sealed class RoadBuf
    {
        public readonly List<Vector3> P = new List<Vector3>(), N = new List<Vector3>(); public readonly List<Vector2> Uv = new List<Vector2>(); public readonly List<Color32> C = new List<Color32>();
        public int Tris => P.Count / 3;
    }

    /// <summary>The road meshes of one sector (parts: 0 road, 1 tunnel, 2 tunnel lamps, 3 bridge, 4 lake water).</summary>
    public sealed class RoadSector
    {
        public readonly RoadBuf[] Part = { new RoadBuf(), new RoadBuf(), new RoadBuf(), new RoadBuf(), new RoadBuf() };
        public bool Any => Part[0].P.Count + Part[1].P.Count + Part[2].P.Count + Part[3].P.Count + Part[4].P.Count > 0;
        public int Tris { get { int n = 0; foreach (var b in Part) n += b.Tris; return n; } }
    }

    /// <summary>
    /// RG-187 rework 1: roads on the planet are the WorldGen road meshes (WorldGenMap.BuildSector: ribbon, shoulder, junction patches, mitres, bridge decks, tunnel tubes, lamp strips), not a vertex property of the
    /// terrain grid (wiki/concept/road-surface-on-terrain.md). A settlement street graph (SettlementWorld.Roads) and every profiled piece of a routed corridor (a RoadGraph of its stations at the profile height) become
    /// a WorldGenMap in their own chart; the triangles of the 256 m cells that touch a sector are mapped onto the sphere (chart x / z -> direction, y -> radius) and belong to the sector that holds the triangle centre.
    /// The terrain under them is benched by the WorldGen rule (WorldGenMap.BenchPoints = Flatten per point). Lakes get a water surface at their WaterLevelM.
    /// </summary>
    public static class PlanetRoad
    {
        public const int Road = 0, Tunnel = 1, Lamp = 2, Bridge = 3, Lake = 4;
        const int V = AdaptedSector.Verts, Cnt = V * V;
        const double R = CubeSphere.Radius;

        // ---- counters (Interlocked, read by the runner / check)
        public static double ShoreMinM = double.PositiveInfinity, LakeLevelM = double.NaN; public static long ShoreN;
        public static long SectorsBaked, SectorsWithRoad, RoadTris, MapsBuilt, MapFails, BenchChanged, BenchRaised, BenchLowered, LakeSectors, LakeVerts, LakeBad, TunnelTris, BridgeTris;
        public static double BakeMsSum, BakeMsMax, BenchMsSum, MapBuildMsSum;
        public static float ReachMin = float.PositiveInfinity, ReachMax;   // RG-223: bench reach beyond the band, per sector and map (largest triangle edge + ReachSpareM)
        public const float ReachSpareM = 0.3f;
        public static long PlaneLowered, PlaneOver10, PlaneOver30, PlaneOver100; public static double PlaneLoweredSum; public static float PlaneLoweredMax;   // RG-223: piece-plane rule below the projection height by > 2 cm
        static readonly object statLock = new object();
        public static string Summary()
        {
            return "roads: sectors " + SectorsBaked + " (with roads " + SectorsWithRoad + "), road tris " + RoadTris + " (tunnel " + TunnelTris + ", bridge " + BridgeTris + "), maps built " + MapsBuilt + " (failed " + MapFails + ", " + MapBuildMsSum.ToString("F0") + " ms)"
                + "; bench changed " + BenchChanged + " (raised " + BenchRaised + ", lowered " + BenchLowered + "), road bake " + (SectorsBaked > 0 ? (BakeMsSum / SectorsBaked).ToString("F2") : "0") + " ms mean / " + BakeMsMax.ToString("F1") + " ms max, bench " + (SectorsBaked > 0 ? (BenchMsSum / SectorsBaked).ToString("F2") : "0")
                + " ms mean; lake sectors " + LakeSectors + ", lake vertices " + LakeVerts + ", bed above water " + LakeBad + "; first lake level " + LakeLevelM.ToString("F2") + " m, bed lowered " + BedLowered + " (max " + BedLoweredMaxM.ToString("F2") + " m) , shore ring (non-lake vertices of lake cells) min height above the level " + (ShoreN > 0 ? ShoreMinM.ToString("F2") : "n/a") + " m over " + ShoreN + " vertices"
                + "; bench reach beyond the band " + (ReachMax > 0 ? ReachMin.ToString("F2") + "-" + ReachMax.ToString("F2") : "n/a") + " m, piece plane below the projection > 2 cm: " + PlaneLowered + " vertex evaluations (> 10 cm " + PlaneOver10 + ", > 30 cm " + PlaneOver30 + ", > 1 m " + PlaneOver100 + "; mean " + (PlaneLowered > 0 ? (PlaneLoweredSum / PlaneLowered).ToString("F3") : "0") + " m, max " + PlaneLoweredMax.ToString("F2") + " m)";
        }

        static readonly ConditionalWeakTable<SectorMeshData, RoadSector> table = new ConditionalWeakTable<SectorMeshData, RoadSector>();
        public static RoadSector Of(SectorMeshData d) { RoadSector r; return table.TryGetValue(d, out r) ? r : null; }
        public static void Set(SectorMeshData d, RoadSector r) { table.Remove(d); if (r != null) table.Add(d, r); }

        // ------------------------------------------------------------------ sources: WorldGen maps in their chart
        public struct Source
        {
            public WorldGenMap Map; public Chart Ch; public string Name;
            public int MapKind; public ulong OwnerId, ConnA, ConnB;
            public PVec3 EntranceDirA, EntranceDirB;
        }
        static Source SettlementSource(WorldGenMap m, SettlementWorld sw) => new Source { Map = m, Ch = sw.Chart, Name = "settlement " + sw.S.Id, MapKind = 0, OwnerId = sw.S.Id };
        static Source CorridorSource(WorldGenMap m, Corridor c, int k) => new Source
        {
            Map = m, Ch = c.Chart, Name = "corridor " + c.Link.Key + " #" + k, MapKind = 1, OwnerId = c.Link.Key, ConnA = c.Link.A.Id, ConnB = c.Link.B.Id,
            EntranceDirA = c.Chart.ToDir(c.X[0], c.Z[0]), EntranceDirB = c.Chart.ToDir(c.X[c.X.Length - 1], c.Z[c.X.Length - 1])
        };
        static readonly List<Source> built = new List<Source>();
        /// <summary>Every map built so far (settlements and corridor pieces), for the road check.</summary>
        public static Source[] AllMaps() { lock (mapLock) return built.ToArray(); }

        static readonly object mapLock = new object();

        static WorldGenMap SettlementMap(SettlementWorld sw)
        {
            if (sw.ViewCache is WorldGenMap m) return m;
            if (sw.ViewCache != null) return null;   // a failed build is remembered (sentinel string)
            lock (mapLock)
            {
                if (sw.ViewCache is WorldGenMap m2) return m2;
                if (sw.ViewCache != null) return null;
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                try { m = new WorldGenMap(sw.Spec, sw.Roads, null); sw.ViewCache = m; built.Add(SettlementSource(m, sw)); Interlocked.Increment(ref MapsBuilt); }
                catch (Exception e) { sw.ViewCache = "failed: " + e.Message; Interlocked.Increment(ref MapFails); UnityEngine.Debug.LogWarning("RG-187 road map of settlement failed: " + e); m = null; }
                lock (statLock) MapBuildMsSum += t0.Elapsed.TotalMilliseconds;
                return m;
            }
        }

        const int ChunkStations = 200;   // WorldGenMap.MakeGeo scans from the edge start for every station: keep an edge short (degree-2 joins are mitred, so the cut is invisible)

        /// <summary>The WorldGen map of one profiled piece (stations Joints[k] .. Joints[k+1]) of a routed corridor: a chain of ground edges of its road class at the profile heights, chart = the corridor chart.</summary>
        static WorldGenMap PieceMap(ulong seed, RoutedLink rl, int k)
        {
            var arr = rl.ViewCache as WorldGenMap[];
            if (arr == null) lock (mapLock) { arr = rl.ViewCache as WorldGenMap[]; if (arr == null) { arr = new WorldGenMap[rl.SegmentCount]; rl.ViewCache = arr; } }
            var m = arr[k]; if (m != null) return m;
            lock (mapLock)
            {
                if ((m = arr[k]) != null) return m;
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var c = rl.C; var seg = rl.Seg(k); int i0 = c.Joints[k], i1 = c.Joints[k + 1]; var g = new WG.RoadGraph(); string cls = c.Link.RoadClass;
                    int n = i1 - i0 + 1; var pts = new WG.V2[n]; var h = new double[n];
                    for (int i = 0; i < n; i++) { pts[i] = new WG.V2(c.X[i0 + i], c.Z[i0 + i]); h[i] = seg.Y[i0 + i - seg.I0]; }
                    var cuts = new List<int> { 0, n - 1 };
                    if (seg.Bridges != null)
                        foreach (var br in seg.Bridges)
                        {
                            if (br[0] > 0 && br[0] < n - 1 && !cuts.Contains(br[0])) cuts.Add(br[0]);
                            if (br[1] > 0 && br[1] < n - 1 && !cuts.Contains(br[1])) cuts.Add(br[1]);
                        }
                    for (int i = ChunkStations; i < n - 1; i += ChunkStations)
                    {
                        if (seg.IsBridgeStation(i)) continue;
                        bool nearCut = false;
                        for (int q = 0; q < cuts.Count; q++) if (Math.Abs(cuts[q] - i) < 5) { nearCut = true; break; }
                        if (!nearCut) cuts.Add(i);
                    }
                    cuts.Sort();
                    var nodes = new List<WG.GNode>();
                    for (int q = 0; q < cuts.Count; q++) nodes.Add(g.AddNode(pts[cuts[q]], h[cuts[q]], q == 0 || q == cuts.Count - 1 ? WG.NodeKind.End : WG.NodeKind.Joint));
                    for (int q = 0; q + 1 < cuts.Count; q++)
                    {
                        int a = cuts[q], b = cuts[q + 1], len = b - a + 1; var ep = new WG.V2[len]; var eh = new double[len];
                        Array.Copy(pts, a, ep, 0, len); Array.Copy(h, a, eh, 0, len);
                        bool isBr = seg.IsBridgeStation(a);
                        g.AddEdge(nodes[q].Id, nodes[q + 1].Id, cls, ep, eh, new double[len], isBr ? 1 : 0, isBr ? "bridge" : "ground");
                    }
                    m = new WorldGenMap(new WG.WorldSpec(), g, null);
                    if (seg.Bridges != null && seg.Bridges.Count > 0)
                    {
                        var surf = AnchorWorld.ThreadSurface(seed);
                        m.PierExtraFootM = 4.0f;
                        m.GroundFootY = (px, pz) => (float)WhatIf.Planet.Anchors.Ground.Height(surf, c.Chart.ToDir(px, pz), out _);
                        if (seg.UnderSegments != null && seg.UnderSegments.Count > 0)
                        {
                            var us = seg.UnderSegments;
                            m.ExternalRoadBelow = (px, pz) =>
                            {
                                for (int u = 0; u < us.Count; u++)
                                {
                                    var s = us[u]; double ax = s[0], az = s[1], ex = s[2] - ax, ez = s[3] - az, l2 = ex * ex + ez * ez;
                                    double t = l2 > 1e-9 ? Math.Max(0.0, Math.Min(1.0, ((px - ax) * ex + (pz - az) * ez) / l2)) : 0.0;
                                    double qx = ax + ex * t - px, qz = az + ez * t - pz;
                                    if (qx * qx + qz * qz < s[4] * s[4]) return true;
                                }
                                return false;
                            };
                        }
                    }
                    arr[k] = m; built.Add(CorridorSource(m, c, k)); Interlocked.Increment(ref MapsBuilt);
                }
                catch (Exception e) { Interlocked.Increment(ref MapFails); UnityEngine.Debug.LogWarning("RG-187 road map of a corridor piece failed: " + e); m = null; }
                lock (statLock) MapBuildMsSum += t0.Elapsed.TotalMilliseconds;
                return m;
            }
        }

        /// <summary>The maps that can touch a sector: settlements whose reach (radius + blend) covers it and the profiled pieces of the routed corridors near it (the same selection as AnchorSector).</summary>
        public static void Sources(AnchorWorld w, QuadSector sec, PVec3[] dirs, List<Source> res)
        {
            res.Clear();
            PVec3 cen = (dirs[0] + dirs[Cnt - 1]).Normalized(); double rad = 0;
            foreach (int c in new[] { 0, V - 1, (V - 1) * V, Cnt - 1 }) rad = Math.Max(rad, SettlementField.Gc(cen, dirs[c]));
            rad += 20; var region = sec.Id.Region;
            foreach (var s in w.SettlementsNear(region))
            {
                double reach = s.RadiusM + AnchorParams.BlendM; if (SettlementField.Gc(cen, s.Dir) > rad + reach) continue;
                var sw = w.World(s); if (!sw.Ok || sw.Roads == null) continue;
                var map = SettlementMap(sw); if (map != null) res.Add(SettlementSource(map, sw));
            }
            foreach (var link in w.LinksNear(region))
            {
                var rl = w.Route(link); if (rl == null) continue;
                var cor = rl.C; cor.Chart.ToLocal(cen, out double cx, out double cz);
                double lim = rad + rl.HalfWidthM + 80.0;
                if (cx < rl.MinX - lim || cx > rl.MaxX + lim || cz < rl.MinZ - lim || cz > rl.MaxZ + lim) continue;
                for (int k = 0; k < rl.SegmentCount; k++)
                {
                    bool hit = false;
                    for (int i = cor.Joints[k]; i <= cor.Joints[k + 1] && !hit; i++) { double dx = cor.X[i] - cx, dz = cor.Z[i] - cz; hit = dx * dx + dz * dz <= lim * lim; }
                    if (!hit) continue;
                    var map = PieceMap(w.Seed, rl, k); if (map != null) res.Add(CorridorSource(map, cor, k));
                }
            }
        }

        // ------------------------------------------------------------------ worker thread: bench the terrain, build the road triangles
        [ThreadStatic] static double[] tx, tz; [ThreadStatic] static float[] bBench, bCap, bEff, mBench, mCap; [ThreadStatic] static List<Source> srcs;

        /// <summary>Runs on the sector bake before the vertices are copied: the terrain vertices inside the reach of a ground road get the WorldGen bench height (road - 3 cm), a bridge deck caps the terrain below it. Changes o in place
        /// (Contribution, World, Lx / Ly / Lz) so the mesh, the scatter and the streamer's own copy agree. eff[n] = distance to the nearest ground road outline (1e9: none in reach). Returns the road meshes of the sector (null: none).</summary>
        public static RoadSector Bake(AnchorWorld w, QuadSector sec, AdaptedSector o, float[] eff, out double[] lakeLevel)
        {
            var sw0 = System.Diagnostics.Stopwatch.StartNew();
            if (tx == null) { tx = new double[Cnt]; tz = new double[Cnt]; bBench = new float[Cnt]; bCap = new float[Cnt]; bEff = new float[Cnt]; mBench = new float[Cnt]; mCap = new float[Cnt]; srcs = new List<Source>(); }
            var dirs = new PVec3[Cnt]; for (int n = 0; n < Cnt; n++) dirs[n] = o.World[n].Normalized();
            lakeLevel = LakeFix(PlanetColors.Surface(w.Seed), sec, dirs, o);   // lakes first: a road across a bank is benched afterwards and wins
            Sources(w, sec, dirs, srcs);
            for (int n = 0; n < Cnt; n++) { eff[n] = 1e9f; mBench[n] = float.NaN; mCap[n] = float.PositiveInfinity; }
            foreach (var s in srcs)
            {
                for (int n = 0; n < Cnt; n++) s.Ch.ToLocal(dirs[n], out tx[n], out tz[n]);
                // RG-223 (ADR-041 V1, invariant I2): the bench reach beyond the band = the largest triangle edge of this sector's lattice in this map's chart + 0.3 m
                // (planet cells 4.5-4.7 m, drawn diagonal 6.7-7.8 m; the WorldGen tile keeps FlatMarginM 5.7 > its 5.66 m diagonal)
                float reach = WorldGenMap.MaxCellEdge(tx, tz, V) + ReachSpareM;
                var bst = new WorldGenMap.BenchStats();
                s.Map.BenchPoints(tx, tz, Cnt, bBench, bCap, bEff, reach, V, ref bst);
                lock (statLock) { if (reach < ReachMin) ReachMin = reach; if (reach > ReachMax) ReachMax = reach; PlaneLowered += bst.PlaneLowered; PlaneOver10 += bst.Over10; PlaneOver30 += bst.Over30; PlaneOver100 += bst.Over100; PlaneLoweredSum += bst.PlaneLoweredSum; if (bst.PlaneLoweredMax > PlaneLoweredMax) PlaneLoweredMax = bst.PlaneLoweredMax; }
                for (int n = 0; n < Cnt; n++)
                {
                    if (!float.IsNaN(bBench[n]) && (float.IsNaN(mBench[n]) || bBench[n] < mBench[n])) mBench[n] = bBench[n];   // the lowest road wins across the maps too
                    if (bCap[n] < mCap[n]) mCap[n] = bCap[n];
                    if (bEff[n] < eff[n]) eff[n] = bEff[n];
                }
            }
            int up = 0, down = 0;
            for (int n = 0; n < Cnt; n++)
            {
                double h = o.PlanetBase[n] + o.Contribution[n], nh = h;
                if (!float.IsNaN(mBench[n])) nh = mBench[n];
                if (mCap[n] < nh) nh = mCap[n];
                if (Math.Abs(nh - h) < 1e-4) continue;
                if (nh > h) up++; else down++;
                o.Contribution[n] = nh - o.PlanetBase[n];
                PVec3 p = dirs[n] * (R + nh), rel = p - sec.Centre; o.World[n] = p;
                o.Lx[n] = (float)PVec3.Dot(rel, sec.East); o.Ly[n] = (float)PVec3.Dot(rel, sec.Up); o.Lz[n] = (float)PVec3.Dot(rel, sec.North);
            }
            double benchMs = sw0.Elapsed.TotalMilliseconds;
            RoadSector rs = null;
            if (srcs.Count > 0)
            {
                rs = new RoadSector();
                foreach (var s in srcs) Collect(s, sec, dirs, rs);
                if (!rs.Any) rs = null;
            }
            double ms = sw0.Elapsed.TotalMilliseconds;
            lock (statLock)
            {
                SectorsBaked++; BakeMsSum += ms; BenchMsSum += benchMs; if (ms > BakeMsMax) BakeMsMax = ms; BenchChanged += up + down; BenchRaised += up; BenchLowered += down;
                if (rs != null) { SectorsWithRoad++; RoadTris += rs.Part[Road].Tris; TunnelTris += rs.Part[Tunnel].Tris; BridgeTris += rs.Part[Bridge].Tris; }
            }
            return rs;
        }

        static void Collect(Source s, QuadSector sec, PVec3[] dirs, RoadSector rs)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
            for (int k = 0; k <= V - 1; k += 8)   // the perimeter every 8th vertex + the middle row / column: a gnomonic chart keeps the sector edges straight, so this box holds the sector
                for (int q = 0; q < 4; q++)
                {
                    int i = q == 0 ? k : (q == 1 ? V - 1 : (q == 2 ? V - 1 - k : 0)), j = q == 0 ? 0 : (q == 1 ? k : (q == 2 ? V - 1 : V - 1 - k));
                    s.Ch.ToLocal(dirs[j * V + i], out double x, out double z); x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); z0 = Math.Min(z0, z); z1 = Math.Max(z1, z);
                }
            const double Margin = 64.0; float cs = WorldGenMap.CellSize;
            int cx0 = (int)Math.Floor((x0 - Margin) / cs), cx1 = (int)Math.Floor((x1 + Margin) / cs), cz0 = (int)Math.Floor((z0 - Margin) / cs), cz1 = (int)Math.Floor((z1 + Margin) / cs);
            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    var id = new GSectorId(cx, cz); if (!s.Map.HasContent(id)) continue;
                    var c = s.Map.BuildSector(id);
                    Take(c.RoadPos, c.RoadNor, c.RoadUv, c.RoadIdx, rs.Part[Road], s.Ch, sec);
                    Take(c.Tun, rs.Part[Tunnel], s.Ch, sec); Take(c.Lamp, rs.Part[Lamp], s.Ch, sec); Take(c.Brg, rs.Part[Bridge], s.Ch, sec);
                }
        }

        static void Take(WorldGenMap.Buf b, RoadBuf dst, Chart ch, QuadSector sec) { if (b.Idx.Count > 0) Take(b.Pos, b.Nor, b.Uv, b.Idx, dst, ch, sec); }

        static void Take(List<Vector3> pos, List<Vector3> nor, List<Vector2> uv, List<int> idx, RoadBuf dst, Chart ch, QuadSector sec)
        {
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                Vector3 a = pos[idx[t]], b = pos[idx[t + 1]], c = pos[idx[t + 2]];
                if (!SectorId.At(ch.ToDir((a.x + b.x + c.x) / 3.0, (a.z + b.z + c.z) / 3.0)).Equals(sec.Id)) continue;   // every triangle belongs to exactly one sector
                for (int q = 0; q < 3; q++)
                {
                    int i = idx[t + q]; Vector3 p = pos[i], n = nor[i];
                    PVec3 d = ch.ToDir(p.x, p.z), rel = d * (R + p.y) - sec.Centre;
                    PVec3 np = ch.E * (double)n.x + ch.N * (double)n.z + d * (double)n.y;
                    dst.P.Add(new Vector3((float)PVec3.Dot(rel, sec.East), (float)PVec3.Dot(rel, sec.Up), (float)PVec3.Dot(rel, sec.North)));
                    dst.N.Add(new Vector3((float)PVec3.Dot(np, sec.East), (float)PVec3.Dot(np, sec.Up), (float)PVec3.Dot(np, sec.North)).normalized);
                    dst.Uv.Add(uv[i]);
                }
            }
        }

        // ------------------------------------------------------------------ worker thread: the lakes
        static readonly Color32 WaterCol = new Color32(30, 92, 150, FarMeshBuild.WaterAlpha);
        public const double BedBelowM = 0.5;
        public static long BedLowered; public static double BedLoweredMaxM;

        static void SetH(QuadSector sec, AdaptedSector o, PVec3[] dirs, int n, double nh)
        {
            o.Contribution[n] = nh - o.PlanetBase[n];
            PVec3 p = dirs[n] * (R + nh), rel = p - sec.Centre; o.World[n] = p;
            o.Lx[n] = (float)PVec3.Dot(rel, sec.East); o.Ly[n] = (float)PVec3.Dot(rel, sec.Up); o.Lz[n] = (float)PVec3.Dot(rel, sec.North);
        }

        /// <summary>
        /// Lake levels of the sector (NaN = not a lake vertex; null = no lake vertex at all) and the correction of the bed to the surface contract (RG-168: bed below WaterLevelM). AnchorSector adds the global ground detail
        /// on top of the surface height, which lifts the bed over the level (measured: 12 % of the lake vertices): a lake vertex is held to level - BedBelowM, before the bench (a road across the bank wins). A pure function of the
        /// vertex, so neighbouring sectors agree. The same detail also sinks bank vertices under the level (down to -4.9 m, reported): not corrected here, a rule on the neighbours of a lake vertex would differ across a sector seam.
        /// Changes o in place like the bench.
        /// </summary>
        static double[] LakeFix(PlanetSurface surf, QuadSector sec, PVec3[] dirs, AdaptedSector o)
        {
            bool coarse = false;
            for (int j = 0; j < V && !coarse; j += 4) for (int i = 0; i < V; i += 4) if (surf.Kind(dirs[j * V + i]) == PSurfaceKind.Lake) { coarse = true; break; }
            if (!coarse) return null;
            var level = new double[Cnt]; int lv = 0;
            for (int n = 0; n < Cnt; n++)
            {
                level[n] = double.NaN; if (surf.Kind(dirs[n]) != PSurfaceKind.Lake) continue;
                SurfaceSample s; surf.Sample(dirs[n], out s); level[n] = s.WaterLevelM; lv++;
            }
            if (lv == 0) return null;
            long lowered = 0; double lowMax = 0;
            for (int n = 0; n < Cnt; n++)
            {
                if (double.IsNaN(level[n])) continue;
                double h = o.PlanetBase[n] + o.Contribution[n], want = level[n] - BedBelowM;
                if (h > want) { SetH(sec, o, dirs, n, want); lowered++; lowMax = Math.Max(lowMax, h - want); }
            }
            lock (statLock) { BedLowered += lowered; BedLoweredMaxM = Math.Max(BedLoweredMaxM, lowMax); }
            return level;
        }

        /// <summary>A water surface at the lake's WaterLevelM over every cell that has a lake vertex (cells beside the lake lie under the bank, which is at or above the level: the depth test hides them). Called after the
        /// bake with the final heights; the terrain under the water is the lake bed. Counts the lake vertices whose bed is not below the level (must be 0) and the lowest bank vertex.</summary>
        public static void BakeLake(double[] level, QuadSector sec, PVec3[] dirs, AdaptedSector o, RoadSector rs)
        {
            if (level == null) return;
            int lv = 0, bad = 0;
            for (int n = 0; n < Cnt; n++) if (!double.IsNaN(level[n])) { lv++; if (level[n] - (o.PlanetBase[n] + o.Contribution[n]) < 0) bad++; }
            var b = rs.Part[Lake];
            for (int j = 0; j < V - 1; j++)
                for (int i = 0; i < V - 1; i++)
                {
                    int a = j * V + i, bb = a + 1, c = a + V, d = c + 1; double lvl = double.NaN;
                    foreach (int q in new[] { a, bb, c, d }) if (!double.IsNaN(level[q]) && (double.IsNaN(lvl) || level[q] > lvl)) lvl = level[q];
                    if (double.IsNaN(lvl)) continue;
                    // same winding as the terrain grid (SectorMesh.BuildIndices): a, c, b and b, c, d
                    Water(b, sec, dirs[a], lvl); Water(b, sec, dirs[c], lvl); Water(b, sec, dirs[bb], lvl);
                    Water(b, sec, dirs[bb], lvl); Water(b, sec, dirs[c], lvl); Water(b, sec, dirs[d], lvl);
                }
            double shoreMin = double.PositiveInfinity, lvl0 = double.NaN; long shoreN = 0;
            for (int n = 0; n < Cnt; n++) if (!double.IsNaN(level[n])) { lvl0 = level[n]; break; }
            for (int j = 0; j < V - 1; j++)
                for (int i = 0; i < V - 1; i++)
                {
                    int a = j * V + i; int[] q = { a, a + 1, a + V, a + V + 1 }; double lv0 = double.NaN; foreach (int x in q) if (!double.IsNaN(level[x])) lv0 = level[x];
                    if (double.IsNaN(lv0)) continue;
                    foreach (int x in q) if (double.IsNaN(level[x])) { shoreMin = Math.Min(shoreMin, o.PlanetBase[x] + o.Contribution[x] - lv0); shoreN++; }
                }
            lock (statLock) { LakeSectors++; LakeVerts += lv; LakeBad += bad; if (double.IsNaN(LakeLevelM)) LakeLevelM = lvl0; if (shoreN > 0) { ShoreMinM = Math.Min(ShoreMinM, shoreMin); ShoreN += shoreN; } }
        }

        static void Water(RoadBuf b, QuadSector sec, PVec3 dir, double level)
        {
            PVec3 rel = dir * (R + level) - sec.Centre;
            b.P.Add(new Vector3((float)PVec3.Dot(rel, sec.East), (float)PVec3.Dot(rel, sec.Up), (float)PVec3.Dot(rel, sec.North)));
            b.N.Add(new Vector3((float)PVec3.Dot(dir, sec.East), (float)PVec3.Dot(dir, sec.Up), (float)PVec3.Dot(dir, sec.North)));
            b.Uv.Add(Vector2.zero); b.C.Add(WaterCol);
        }

        // ------------------------------------------------------------------ main thread: Unity objects of a sector
        public sealed class Objs
        {
            public readonly GameObject[] Go = new GameObject[5]; public readonly Mesh[] M = new Mesh[5]; public readonly MeshCollider[] Col = new MeshCollider[5]; public bool ColOn; public int Tris;
        }

        static Material roadMat, tunnelMat, bridgeMat, lampMat;
        static Material Make(Color col)
        {
            var t = Resources.Load<Material>("Kn5/Kn5_Opaque"); var m = new Material(t) { name = "worldgen road" }; m.color = col; return m;
        }
        static void Materials()
        {
            if (roadMat != null) return;
            roadMat = PlanetRoadLook.Material() ?? Make(new Color(0.18f, 0.18f, 0.19f)); tunnelMat = Make(new Color(0.42f, 0.42f, 0.43f)); bridgeMat = Make(new Color(0.55f, 0.55f, 0.53f));   // the colours of WorldGenSectorSource
            lampMat = Make(new Color(0.9f, 0.85f, 0.7f)); lampMat.EnableKeyword("_EMISSION"); lampMat.SetColor("_EmissionColor", new Color(2.2f, 1.9f, 1.4f)); lampMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }

        static readonly string[] Names = { "road", "tunnel", "tunnel lamps", "bridge", "lake" };

        /// <summary>Shows the road meshes of d under the sector object (reusing the children of a pooled sector). waterMat = the PlanetTerrain material (vertex alpha 128 = water).</summary>
        public static void Show(ref Objs ob, GameObject sector, SectorMeshData d, Material waterMat)
        {
            RoadSector rs = Of(d);
            if (rs == null) { Hide(ob); return; }
            Materials();
            if (ob == null) ob = new Objs();
            ob.Tris = 0;
            for (int k = 0; k < 5; k++)
            {
                RoadBuf b = rs.Part[k];
                if (b.P.Count == 0) { if (ob.Go[k] != null) ob.Go[k].SetActive(false); continue; }
                if (ob.Go[k] == null)
                {
                    var go = new GameObject(Names[k]); go.transform.SetParent(sector.transform, false); ob.Go[k] = go;
                    ob.M[k] = new Mesh { name = Names[k] }; go.AddComponent<MeshFilter>().sharedMesh = ob.M[k];
                    var mr = go.AddComponent<MeshRenderer>(); mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = k != Lake; mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    mr.sharedMaterial = k == Road ? roadMat : (k == Tunnel ? tunnelMat : (k == Lamp ? lampMat : (k == Bridge ? bridgeMat : waterMat)));
                    if (k == Road || k == Tunnel || k == Bridge)
                    {
                        ob.Col[k] = go.AddComponent<MeshCollider>(); var tag = go.AddComponent<SurfaceTag>();
                        if (k == Road) { tag.kind = NightRacer.Physics.SurfaceKind.Asphalt; tag.frictionScale = 1f; tag.rollingResistance = 0.015f; }
                        else { tag.kind = NightRacer.Physics.SurfaceKind.Concrete; tag.frictionScale = 0.8f; tag.rollingResistance = 0.02f; }
                    }
                }
                var m = ob.M[k]; m.Clear();
                m.indexFormat = b.P.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                m.SetVertices(b.P); m.SetNormals(b.N); m.SetUVs(0, b.Uv); if (k == Lake) m.SetColors(b.C);
                var idx = new int[b.P.Count]; for (int i = 0; i < idx.Length; i++) idx[i] = i; m.SetIndices(idx, MeshTopology.Triangles, 0);
                m.RecalculateBounds(); ob.Go[k].SetActive(true); ob.Tris += b.Tris;
                if (ob.Col[k] != null) ob.Col[k].sharedMesh = null;
            }
            ob.ColOn = false;
        }

        public static void Hide(Objs ob)
        {
            if (ob == null) return;
            for (int k = 0; k < 5; k++) { if (ob.Col[k] != null) ob.Col[k].sharedMesh = null; if (ob.Go[k] != null) ob.Go[k].SetActive(false); }
            ob.ColOn = false; ob.Tris = 0;
        }

        /// <summary>Assigns / clears the road colliders (the cooking happens here: the road parts of a sector are a few hundred triangles).</summary>
        public static void Colliders(Objs ob, bool on)
        {
            if (ob == null || ob.ColOn == on) return;
            for (int k = 0; k < 5; k++)
                if (ob.Col[k] != null && ob.Go[k] != null && ob.Go[k].activeSelf) ob.Col[k].sharedMesh = on ? ob.M[k] : null;
            ob.ColOn = on;
        }

        /// <summary>Child transform of the road objects for the emit mode: own mode = the sector object itself; shared mode = the sector object sits at the snapped translation with the frame's axes, the road keeps the sector's own axes.</summary>
        public static void Place(Objs ob, bool shared, Vector3 localPos, Quaternion localRot)
        {
            if (ob == null) return;
            for (int k = 0; k < 5; k++) if (ob.Go[k] != null) { var t = ob.Go[k].transform; if (shared) t.SetLocalPositionAndRotation(localPos, localRot); else t.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity); }
        }
    }
}
