using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.FarLayer;
using WhatIf.Planet.Runtime;
using WhatIf.Planet.Surface;
using WhatIf.Planet.WorldGen;
using NightRacer.StreamingRuntime;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    /// <summary>Per-category cost samples (ms), kept as lists for median / P95 / max.</summary>
    public sealed class CostLog
    {
        public readonly List<double> Ms = new List<double>();
        public void Add(double ms) { Ms.Add(ms); }
        public int Count => Ms.Count;
        public double Pct(double q) { if (Ms.Count == 0) return 0; var a = Ms.ToArray(); Array.Sort(a); int i = (int)Math.Ceiling(q * a.Length) - 1; return a[Math.Max(0, Math.Min(a.Length - 1, i))]; }
        public double Max => Ms.Count == 0 ? 0 : Pct(1.0);
        public string Summary => Count == 0 ? "n=0" : "n=" + Count + " median " + Pct(0.5).ToString("F3") + " / P95 " + Pct(0.95).ToString("F3") + " / max " + Max.ToString("F3") + " ms";
    }

    sealed class PObj
    {
        public GameObject Go; public MeshFilter Mf; public MeshRenderer Mr; public MeshCollider Col; public Mesh Mesh;
        public PVec3 Centre, Ey, Ez;             // placement: the object's local axes (y up, z north) as planet vectors + its centre
        public bool OwnAxes;                     // own mode sector: placed with RotationOf(Ey, Ez); shared mode: rotation of the frame it was emitted in
        public SectorMeshData Data; public ushort Mask; public int Tris;
        public bool ColliderOn; public Task Bake; public bool BakeDone; public int ColliderFrame;
        public PlanetRoad.Objs Road;   // RG-187: road / bridge / tunnel / lake meshes of the sector (children of Go)
    }

    /// <summary>
    /// RG-179: the viewer's planet layer: PlanetStreamer (anchor content, seed 1) -> Unity meshes. Floating origin: double positions on the CPU, float only relative to the current PlanetFrame;
    /// Rebase() moves the frame (objects keep their own axes, only their transforms change). Mesh upload is budgeted per Tick; a collider is baked for the sectors near the focus point.
    /// </summary>
    public sealed class PlanetView : IDisposable
    {
        public readonly ulong Seed; public readonly PlanetTerrainProfile Profile; public PlanetFrame Frame; public readonly PlanetStreamer Streamer;
        public EmitMode Mode = EmitMode.Own; public bool Colliders = true, BakeThread; public double ColliderRadiusM = 200; public double UploadBudgetMs = 1.5; public bool FarOn = true;
        readonly Transform root; readonly Material mat; Material groundMat;   // RG-187: groundMat = near sectors (null: vertex-colour look)
        readonly Dictionary<SectorId, PObj> sectors = new Dictionary<SectorId, PObj>(); readonly Dictionary<long, PObj> far = new Dictionary<long, PObj>();
        readonly Stack<PObj> sectorPool = new Stack<PObj>(), farPool = new Stack<PObj>();
        readonly ConcurrentDictionary<SectorId, SectorMeshData> prepared = new ConcurrentDictionary<SectorId, SectorMeshData>();
        readonly ConcurrentBag<SectorMeshData> dataPool = new ConcurrentBag<SectorMeshData>();
        PObj water; AnchorWorld anchors; public AnchorWorld Anchors => anchors;
        // ---- RG-186 planet scatter (one block): created by EnableScatter, fed from OnBuilt (worker), shown from Integrate, refreshed at Rebase ----
        public PlanetScatterLayer Scatter; [ThreadStatic] static float[] tlsForestV;
        // ---- RG-187 grass (one block): instanced tufts within ~40 m of the camera, off in planet-low (PlanetGround.GrassEnabled)
        public PlanetGrassLayer Grass;
        [ThreadStatic] static float[] tlsEff; [ThreadStatic] static PVec3[] tlsDirs;
        public void EnableGrass() { if (PlanetGround.GrassEnabled && groundMat != null && Grass == null) Grass = new PlanetGrassLayer(); }
        public void EnableScatter(Camera cam)
        {
            string[] args = Environment.GetCommandLineArgs();
            string preset = null;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--graphics-lab") { preset = System.IO.Path.GetFileNameWithoutExtension(args[i + 1]); break; }
            PlanetVegetation.ConfigureDistances(preset);
            PlanetVegetationSeasonal.ConfigureDistances(preset);
            Scatter = new PlanetScatterLayer(Seed); Scatter.SetCamera(cam); if (Grass != null) Grass.SetCamera(cam);
        }
        public readonly CostLog SectorCost = new CostLog(), FarCost = new CostLog(), MeshOnly = new CostLog(), ColliderCost = new CostLog(), UpdateCost = new CostLog(), SyncCost = new CostLog(), RebaseCost = new CostLog(), PlaceCost = new CostLog(), ActiveCost = new CostLog();
        public int WaterRebuilds, Rebases, ReEmitted, Reprepared, FarBuilds, SectorBuilds, SectorRemoved, FarRemoved, PreparedTrimmed;
        public double LastAltitudeM, LastGroundM; public PVec3 CamPlanet; public SectorId CamSector;
        long frames; readonly Stopwatch sw = new Stopwatch();

        public PlanetView(ulong seed, Transform parent, Material terrain) : this(seed, parent, terrain, PlanetColors.ActiveProfile) { }
        public PlanetView(ulong seed, Transform parent, Material terrain, PlanetTerrainProfile profile)
        {
            Seed = seed; Profile = profile; PlanetColors.ActiveSeed = seed; PlanetColors.ActiveProfile = profile;
            root = new GameObject("PlanetView").transform; root.SetParent(parent, false); mat = terrain;
            PlanetSeasonalVegState.InitFromArgs();
            PlanetVegetationLoader.BeginLoad();   // RG-193 / RG-202: always read 7 Poly Haven species on worker thread immediately
            if (PlanetSeasonalVegState.Enabled) PlanetVegetationSeasonalLoader.BeginLoad();
            groundMat = PlanetGround.GroundMaterial();   // RG-187
            EnableGrass(); UnityEngine.Debug.Log("RG-187 " + PlanetGround.Note + "; grass " + (Grass != null));
            anchors = new AnchorWorld(seed, profile); anchors.KeepRoadGraphs = true;   // RG-187: the settlements keep their road graph for the WorldGen road meshes
            Func<PVec3, double> heightFunc = d => PlanetColors.Surface(seed, profile).Height(d);
            Streamer = new PlanetStreamer(id => { anchors.Prepare(id); return new AnchorContent(anchors); }, heightFunc);
            Streamer.OnSectorBuilt = OnBuilt;
            Frame = new PlanetFrame(new PVec3(0, 1, 0));
        }

        public const double WaterCapMaxAltM = 1500.0;

        /// <summary>RG-183 spike log: counters of the streamer events; the runner diffs two snapshots to attribute a slow frame.</summary>
        public int[] EventCounters() { return new int[] { SectorBuilds, FarBuilds, Rebases, ColliderCost.Count, WaterRebuilds, SectorRemoved, FarRemoved, GC.CollectionCount(0) }; }
        public static readonly string[] EventNames = { "sector integrations", "far node builds", "rebases", "collider assigns", "water rebuilds", "sectors removed", "far nodes removed", "GC gen0" };

        /// <summary>RG-183 diagnostics: a point at the middle of a routed corridor (> 3 km) near dir, with the corridor heading. False when none is routed near.</summary>
        public bool CorridorSpot(PVec3 near, out PVec3 dir, out PVec3 heading)
        {
            dir = near; heading = near;
            var region = CubeSphere.RegionOf(near.Normalized(), SectorId.RegionLevel);
            foreach (var l in anchors.LinksNear(region))
            {
                var r = anchors.Route(l); if (r == null || r.C.LengthM < 3000) continue;
                int mid = r.C.X.Length / 2; if (mid + 2 >= r.C.X.Length) continue;
                dir = r.C.Chart.ToDir(r.C.X[mid], r.C.Z[mid]).Normalized(); PVec3 d2 = r.C.Chart.ToDir(r.C.X[mid + 2], r.C.Z[mid + 2]).Normalized();
                PVec3 t = d2 - dir; t = t - dir * PVec3.Dot(t, dir); heading = t.Normalized(); return true;
            }
            return false;
        }

        /// <summary>RG-206 pose: a viewpoint 55 m along the lower road looking directly at a corridor overpass bridge in region (e.g. F2.L10.r605.c684 sector F2.r19381.c21892).</summary>
        public bool OverpassSpot(RegionId region, out PVec3 dir, out PVec3 heading)
        {
            dir = CubeSphere.RegionCentre(region); heading = dir;
            anchors.Prepare(region);
            foreach (var l in anchors.LinksNear(region))
            {
                var r = anchors.Route(l); if (r == null) continue;
                for (int k = 0; k < r.SegmentCount; k++)
                {
                    var seg = r.Seg(k);
                    if (seg.Bridges == null || seg.Bridges.Count == 0) continue;
                    var br = seg.Bridges[0];
                    int mid = seg.I0 + (br[0] + br[1]) / 2;
                    PVec3 bridgeDir = r.C.Chart.ToDir(r.C.X[mid], r.C.Z[mid]).Normalized();
                    if (!SectorId.At(bridgeDir).Region.Equals(region)) continue;
                    if (seg.UnderSegments != null && seg.UnderSegments.Count > 0)
                    {
                        double bx = r.C.X[mid], bz = r.C.Z[mid];
                        double[] bestUs = seg.UnderSegments[0]; double bestD2 = double.MaxValue;
                        for (int u = 0; u < seg.UnderSegments.Count; u++)
                        {
                            var us = seg.UnderSegments[u];
                            double mx = 0.5 * (us[0] + us[2]), mz = 0.5 * (us[1] + us[3]);
                            double d2 = (mx - bx) * (mx - bx) + (mz - bz) * (mz - bz);
                            if (d2 < bestD2) { bestD2 = d2; bestUs = us; }
                        }
                        double ux = bestUs[2] - bestUs[0], uz = bestUs[3] - bestUs[1], ul = Math.Sqrt(ux * ux + uz * uz);
                        if (ul > 1e-4)
                        {
                            ux /= ul; uz /= ul;
                            double mx = 0.5 * (bestUs[0] + bestUs[2]), mz = 0.5 * (bestUs[1] + bestUs[3]);
                            double cx = mx - ux * 45.0, cz = mz - uz * 45.0;
                            dir = r.C.Chart.ToDir(cx, cz).Normalized();
                            PVec3 targetDir = r.C.Chart.ToDir(mx, mz).Normalized();
                            PVec3 t = targetDir - dir; t = t - dir * PVec3.Dot(t, dir); heading = t.Normalized();
                            return true;
                        }
                    }
                    int back = Math.Max(0, mid - 5);
                    dir = r.C.Chart.ToDir(r.C.X[back], r.C.Z[back]).Normalized();
                    PVec3 t2 = bridgeDir - dir; t2 = t2 - dir * PVec3.Dot(t2, dir); heading = t2.Normalized();
                    return true;
                }
            }
            return false;
        }

        /// <summary>RG-187 pose: the shore of the nearest lake within maxR metres of near (ring search); dir = 40 m back from the water on the shore side, heading = towards the water. False when no lake.</summary>
        public bool LakeSpot(PVec3 near, double maxR, out PVec3 dir, out PVec3 heading)
        {
            dir = near; heading = near; var surf = PlanetColors.Surface(Seed); PVec3 n = near.Normalized(), e, nn; CubeSphere.TangentAxes(SectorId.At(n).Face, n, out e, out nn);
            for (double r = 150; r <= maxR; r += 150)
                for (int k = 0, nk = Math.Max(24, (int)(2 * Math.PI * r / 200.0)); k < nk; k++)
                {
                    double a = k * 2 * Math.PI / nk; PVec3 d = (n * CubeSphere.Radius + e * (r * Math.Cos(a)) + nn * (r * Math.Sin(a))).Normalized();
                    if (surf.Kind(d) != WhatIf.Planet.Surface.SurfaceKind.Lake) continue;
                    PVec3 back = (e * (-Math.Cos(a)) + nn * (-Math.Sin(a))).Normalized();   // from the lake hit towards near: the shore side (near is on land)
                    PVec3 s = (d * CubeSphere.Radius + back * 40.0).Normalized(); PVec3 t = d - s; t = t - s * PVec3.Dot(t, s);
                    dir = s; heading = t.Normalized(); return true;
                }
            return false;
        }

        /// <summary>Terrain height (m above sea) of the integrated sector mesh at dir: the grid triangle of the sector's lattice (the same split as SectorMesh.BuildIndices). False when the sector is not integrated.</summary>
        public bool TerrainH(PVec3 dir, out double h)
        {
            h = 0; PObj p; var id = SectorId.At(dir); if (!sectors.TryGetValue(id, out p) || p.Data == null) return false;
            int face; double a, b; CubeSphere.ToFaceAB(dir, out face, out a, out b);
            double I = (a + 1.0) * 1048576.0 - id.Col * 64.0, J = (b + 1.0) * 1048576.0 - id.Row * 64.0; const int V = SectorMeshData.V;
            int i = (int)Math.Max(0, Math.Min(V - 2, Math.Floor(I))), j = (int)Math.Max(0, Math.Min(V - 2, Math.Floor(J))); double fx = Math.Max(0, Math.Min(1, I - i)), fy = Math.Max(0, Math.Min(1, J - j));
            var w = p.Data.World; double R = CubeSphere.Radius; int n0 = j * V + i;
            double ha = w[n0].Length - R, hb = w[n0 + 1].Length - R, hc = w[n0 + V].Length - R, hd = w[n0 + V + 1].Length - R;
            h = fx + fy <= 1.0 ? ha + (hb - ha) * fx + (hc - ha) * fy : hd + (hc - hd) * (1 - fx) + (hb - hd) * (1 - fy); return true;
        }

        /// <summary>
        /// RG-187 / RG-206 road check without a ride, over every WorldGen road map built so far, restricted to the integrated sectors:
        /// (1) both wheel tracks (+-0.8 m) sampled every 1 m at the ribbon height: the largest step between consecutive samples (FAIL >= 0.20 m, as roadfeel);
        /// (2) every 4 m across the asphalt width: terrain (the benched mesh) minus ribbon height, must be <= 0;
        /// (3) cross-map 3D overlap &amp; clearance check across all loaded road maps (0 un-noded ground crossings and 0 multi-level overlaps with 0.05 m &lt; |dy| &lt; 4.95 m);
        /// (4) collider-consistency raycast probe (from above and from below against active road/bridge MeshColliders).
        /// </summary>
        public string RoadCheck(out bool pass, out int samples)
        {
            if (Colliders) UpdateColliders(camLast, Stopwatch.StartNew(), 1e9);
            UnityEngine.Physics.SyncTransforms();
            int rayMask = ~(1 << NightRacer.Game.VehiclePhysicsAdapter.CarLayer);
            var loaded = new HashSet<SectorId>(sectors.Keys);
            var commonCh = new Chart(CamPlanet.Length > 1.0 ? CamPlanet.Normalized() : Frame.U);
            var quads = new List<WorldGenMap.RibbonQuad>();
            var patches = new List<WorldGenMap.StarPatchModel>();
            var maps = PlanetRoad.AllMaps(); var trk = new List<WorldGenMap.RoadSample>(); var acr = new List<WorldGenMap.RoadSample>(); var last = new Dictionary<long, WorldGenMap.RoadSample>();
            int tracks = 0, steps = 0, stepBad = 0, across = 0, over = 0, noTerrain = 0; double maxStep = 0, maxOver = double.MinValue; string worstStep = "-", worstOver = "-"; var bySrc = new System.Text.StringBuilder();
            int colProbes = 0, colMissTop = 0, colMissBottom = 0; string worstCol = "-";
            for (int mi = 0; mi < maps.Length; mi++)
            {
                var m = maps[mi]; int t0 = tracks, a0 = across;
                m.Map.CollectRibbonQuads(mi, m.Name, m.MapKind, m.OwnerId, m.ConnA, m.ConnB, m.EntranceDirA, m.EntranceDirB, m.Ch, commonCh, loaded, quads);
                m.Map.CollectStarPatches(mi, m.Name, m.MapKind, m.OwnerId, m.Ch, commonCh, loaded, patches);
                foreach (var cell in m.Map.ContentCells)
                {
                    trk.Clear(); acr.Clear(); m.Map.RoadSamples(cell, trk, acr);
                    foreach (var s in trk)
                    {
                        PVec3 d = m.Ch.ToDir(s.X, s.Z); long key = ((long)mi << 40) | (uint)s.Run;
                        if (!sectors.ContainsKey(SectorId.At(d))) { last.Remove(key); continue; }
                        tracks++; WorldGenMap.RoadSample q;
                        if (last.TryGetValue(key, out q) && Math.Abs(q.X - s.X) + Math.Abs(q.Z - s.Z) < 3.0)
                        {
                            double st = Math.Abs(s.Y - q.Y); steps++; if (st >= 0.20) stepBad++;
                            if (st > maxStep) { maxStep = st; worstStep = m.Name + " cell " + cell + " (" + s.X.ToString("F1") + ", " + s.Z.ToString("F1") + ")"; }
                        }
                        last[key] = s;
                    }
                    foreach (var s in acr)
                    {
                        PVec3 d = m.Ch.ToDir(s.X, s.Z); SectorId sid = SectorId.At(d); PObj pObj;
                        if (!sectors.TryGetValue(sid, out pObj)) continue;
                        if (!s.Bridge)
                        {
                            double h;
                            if (!TerrainH(d, out h)) { noTerrain++; continue; }
                            across++; double diff = h - s.Y; if (diff > 0) over++;
                            if (diff > maxOver) { maxOver = diff; worstOver = m.Name + " cell " + cell + " (" + s.X.ToString("F1") + ", " + s.Z.ToString("F1") + ") offset " + s.Off.ToString("F1") + " m"; }
                        }
                        if (s.Off >= -0.05f && s.Off <= 0.6f && pObj.ColliderOn && pObj.Road != null && pObj.Road.ColOn)
                        {
                            Vector3 rp = Frame.ToUnity(d * (CubeSphere.Radius + s.Y));
                            if ((rp - camLast).sqrMagnitude > 160f * 160f) continue;
                            Vector3 upU = Frame.DirToUnity(d).normalized;
                            colProbes++;
                            bool hitTop = false, hitBot = false, hitSide = false;
                            foreach (var rh in UnityEngine.Physics.RaycastAll(rp + upU * 2.5f, -upU, 5.0f, rayMask, QueryTriggerInteraction.Ignore))
                                if (rh.collider != null && (rh.collider.name == "road" || rh.collider.name == "bridge") && Mathf.Abs(Vector3.Dot(rh.point - rp, upU)) < 0.35f) { hitTop = true; break; }
                            foreach (var rh in UnityEngine.Physics.RaycastAll(rp - upU * 1.2f, upU, 1.8f, rayMask, QueryTriggerInteraction.Ignore))
                                if (rh.collider != null && (rh.collider.name == "road" || rh.collider.name == "bridge")) { hitBot = true; break; }
                            if (s.Bridge)
                            {
                                Vector3 sideDir = Vector3.Cross(upU, Vector3.forward);
                                if (sideDir.sqrMagnitude < 0.01f) sideDir = Vector3.Cross(upU, Vector3.right);
                                sideDir.Normalize();
                                Vector3 midSide = rp - upU * 0.15f;
                                foreach (var rh in UnityEngine.Physics.RaycastAll(midSide + sideDir * 20f, -sideDir, 22f, rayMask, QueryTriggerInteraction.Ignore))
                                    if (rh.collider != null && rh.collider.name == "bridge") { hitSide = true; break; }
                            }
                            else hitSide = true;
                            if (!hitTop) { colMissTop++; if (worstCol == "-") worstCol = "top miss at " + m.Name + " (" + s.X.ToString("F1") + "," + s.Z.ToString("F1") + ")"; }
                            if (!hitBot) { colMissBottom++; if (worstCol == "-") worstCol = "underside miss at " + m.Name + " (" + s.X.ToString("F1") + "," + s.Z.ToString("F1") + ")"; }
                            if (!hitSide) { colMissBottom++; if (worstCol == "-") worstCol = "bridge side miss at " + m.Name + " (" + s.X.ToString("F1") + "," + s.Z.ToString("F1") + ")"; }
                        }
                    }
                }
                if (tracks > t0 || across > a0) bySrc.Append("\n  " + m.Name + ": track samples " + (tracks - t0) + ", across samples " + (across - a0));
            }
            int overlapBad = CheckRibbonOverlaps(commonCh, quads, out int bridgeCrossings, out double minBridgeClearM, out string worstOverlap);
            int spBad = CheckStarPatches(quads, patches, out string worstSp);
            int entBad = CheckEntranceEndpoints(loaded, anchors, out string worstEnt);
            pass = stepBad == 0 && over == 0 && overlapBad == 0 && spBad == 0 && entBad == 0 && colMissTop == 0 && colMissBottom == 0;
            samples = steps + across + quads.Count + patches.Count + colProbes;
            return "wheel-track samples " + tracks + " (" + steps + " 1 m steps over " + maps.Length + " maps): max step " + maxStep.ToString("F3") + " m at " + worstStep + ", steps >= 0.20 m: " + stepBad
                + "; across-asphalt samples " + across + ": max(terrain - ribbon) " + (across > 0 ? maxOver.ToString("F3") : "n/a") + " m at " + worstOver + ", samples with terrain above the ribbon: " + over + " (no terrain mesh: " + noTerrain + ")"
                + "; RG-206 3D overlaps: " + overlapBad + " across " + quads.Count + " quads (grade-separated bridge crossings: " + bridgeCrossings + ", min clearance " + (bridgeCrossings > 0 ? minBridgeClearM.ToString("F2") + " m" : "n/a") + ", worst overlap: " + worstOverlap + ")"
                + "; RG-217 StarPatch/entrance: spBad=" + spBad + " across " + patches.Count + " patches (" + worstSp + "), entEndBad=" + entBad + " (" + worstEnt + ")"
                + "; RG-206 collider probes: " + colProbes + " (top miss " + colMissTop + ", underside miss " + colMissBottom + ", worst: " + worstCol + ")" + bySrc;
        }

        static int CheckRibbonOverlaps(Chart commonCh, List<WorldGenMap.RibbonQuad> quads, out int bridgeCrossings, out double minBridgeClearM, out string worstOverlap)
        {
            bridgeCrossings = 0; minBridgeClearM = double.PositiveInfinity; worstOverlap = "-";
            int bad = 0;
            const double Cell = 40.0;
            var grid = new Dictionary<long, List<int>>();
            for (int i = 0; i < quads.Count; i++)
            {
                var s = quads[i]; double pad = s.HalfTotal + 1.0;
                int x0 = (int)Math.Floor((Math.Min(s.Ax, s.Bx) - pad) / Cell), x1 = (int)Math.Floor((Math.Max(s.Ax, s.Bx) + pad) / Cell);
                int z0 = (int)Math.Floor((Math.Min(s.Az, s.Bz) - pad) / Cell), z1 = (int)Math.Floor((Math.Max(s.Az, s.Bz) + pad) / Cell);
                for (int cz = z0; cz <= z1; cz++)
                    for (int cx = x0; cx <= x1; cx++)
                    {
                        long key = ((long)cx << 32) | (uint)cz;
                        List<int> l; if (!grid.TryGetValue(key, out l)) grid[key] = l = new List<int>();
                        l.Add(i);
                    }
            }
            for (int i = 0; i < quads.Count; i++)
            {
                var a = quads[i];
                int cx0 = (int)Math.Floor((Math.Min(a.Ax, a.Bx) - a.HalfTotal) / Cell), cx1 = (int)Math.Floor((Math.Max(a.Ax, a.Bx) + a.HalfTotal) / Cell);
                int cz0 = (int)Math.Floor((Math.Min(a.Az, a.Bz) - a.HalfTotal) / Cell), cz1 = (int)Math.Floor((Math.Max(a.Az, a.Bz) + a.HalfTotal) / Cell);
                var qa = a.Quad();
                for (int cz = cz0; cz <= cz1; cz++)
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        List<int> l; if (!grid.TryGetValue(((long)cx << 32) | (uint)cz, out l)) continue;
                        foreach (int j in l)
                        {
                            if (j <= i) continue;
                            var b = quads[j];
                            if (a.MapIdx == b.MapIdx)
                            {
                                if (a.Edge == b.Edge) continue;
                                if (a.NodeA == b.NodeA || a.NodeA == b.NodeB || a.NodeB == b.NodeA || a.NodeB == b.NodeB) continue;
                            }
                            else
                            {
                                if (a.CorridorPrefix.Length > 0 && a.CorridorPrefix == b.CorridorPrefix) continue;
                            }
                            bool isEntranceZone = false;
                            if (a.MapKind != b.MapKind)
                            {
                                var corr = a.MapKind == 1 ? a : b;
                                var st = a.MapKind == 0 ? a : b;
                                PVec3 stDir = commonCh.ToDir(st.Ax, st.Az);
                                if (corr.ConnA == st.OwnerId && SettlementField.Gc(corr.EntranceDirA, stDir) < 35.0) isEntranceZone = true;
                                if (corr.ConnB == st.OwnerId && SettlementField.Gc(corr.EntranceDirB, stDir) < 35.0) isEntranceZone = true;
                            }
                            var poly = NightRacer.WorldGen.Validators.ClipConvexQuads(qa, b.Quad());
                            if (NightRacer.WorldGen.Validators.PolygonArea(poly, out double px, out double pz) < NightRacer.WorldGen.Validators.FootprintMinAreaM2) continue;
                            double minDy = double.MaxValue, maxDy = 0;
                            foreach (var pt in poly)
                            {
                                double dy = Math.Abs(a.HeightAt(pt.X, pt.Z) - b.HeightAt(pt.X, pt.Z));
                                if (dy < minDy) minDy = dy;
                                if (dy > maxDy) maxDy = dy;
                            }
                            if ((a.Bridge || b.Bridge) && minDy >= 4.95)
                            {
                                bridgeCrossings++;
                                if (minDy < minBridgeClearM) minBridgeClearM = minDy;
                                continue;
                            }
                            if (isEntranceZone && maxDy <= 0.05) continue;
                            bad++;
                            if (worstOverlap == "-")
                                worstOverlap = (isEntranceZone ? "[ENTRANCE] " : "") + a.MapName + " edge " + a.Edge + " vs " + b.MapName + " edge " + b.Edge + " dy=[" + minDy.ToString("F2") + ".." + maxDy.ToString("F2") + "m] at (" + px.ToString("F0") + "," + pz.ToString("F0") + ")";
                        }
                    }
            }
            return bad;
        }

        static int CheckStarPatches(List<WorldGenMap.RibbonQuad> quads, List<WorldGenMap.StarPatchModel> patches, out string worstSp)
        {
            worstSp = "-";
            int bad = 0;
            const double StepTolM = 0.05;
            for (int pi = 0; pi < patches.Count; pi++)
            {
                var sp = patches[pi];
                foreach (string cs in sp.CutSteps)
                {
                    bad++;
                    if (worstSp == "-") worstSp = cs;
                }
                for (int qi = 0; qi < quads.Count; qi++)
                {
                    var b = quads[qi];
                    if (Math.Max(b.Ax, b.Bx) + b.HalfTotal < sp.MinX || Math.Min(b.Ax, b.Bx) - b.HalfTotal > sp.MaxX) continue;
                    if (Math.Max(b.Az, b.Bz) + b.HalfTotal < sp.MinZ || Math.Min(b.Az, b.Bz) - b.HalfTotal > sp.MaxZ) continue;
                    bool isInc = sp.MapIdx == b.MapIdx && sp.IncidentEdges.Contains(b.Edge);
                    var qb = b.Quad();
                    for (int ti = 0; ti < sp.Tris.Count; ti++)
                    {
                        var tri = sp.Tris[ti];
                        if (tri.MaxX < Math.Min(b.Ax, b.Bx) - b.HalfTotal || tri.MinX > Math.Max(b.Ax, b.Bx) + b.HalfTotal) continue;
                        if (tri.MaxZ < Math.Min(b.Az, b.Bz) - b.HalfTotal || tri.MinZ > Math.Max(b.Az, b.Bz) + b.HalfTotal) continue;
                        var poly = WorldGenMap.ClipConvexPolys(qb, tri.Poly());
                        if (NightRacer.WorldGen.Validators.PolygonArea(poly, out double px, out double pz) < 0.10) continue;
                        double minDy = double.MaxValue, maxDy = 0, maxPosDy = double.NegativeInfinity;
                        for (int k = 0; k < poly.Count; k++)
                        {
                            double sdy = tri.HeightAt(poly[k].X, poly[k].Z) - b.HeightAt(poly[k].X, poly[k].Z);
                            double dy = Math.Abs(sdy);
                            if (dy < minDy) minDy = dy;
                            if (dy > maxDy) maxDy = dy;
                            if (sdy > maxPosDy) maxPosDy = sdy;
                        }
                        if (b.Bridge && minDy >= 4.95) continue;
                        if (isInc && !tri.IsRoadQuad) { if (maxPosDy <= StepTolM) continue; }
                        else if (maxDy <= StepTolM) continue;
                        bad++;
                        if (worstSp == "-")
                            worstSp = sp.MapName + " StarPatch node " + sp.NodeId + " vs " + b.MapName + " edge " + b.Edge + " dy=[" + minDy.ToString("F3") + ".." + maxDy.ToString("F3") + "m] at (" + px.ToString("F0") + "," + pz.ToString("F0") + ")";
                    }
                }
                for (int pj = pi + 1; pj < patches.Count; pj++)
                {
                    var pb = patches[pj];
                    if (sp.MaxX < pb.MinX || pb.MaxX < sp.MinX || sp.MaxZ < pb.MinZ || pb.MaxZ < sp.MinZ) continue;
                    foreach (var ta in sp.Tris)
                    {
                        var paPoly = ta.Poly();
                        foreach (var tb in pb.Tris)
                        {
                            if (ta.MaxX < tb.MinX || tb.MaxX < ta.MinX || ta.MaxZ < tb.MinZ || tb.MaxZ < ta.MinZ) continue;
                            var poly = WorldGenMap.ClipConvexPolys(paPoly, tb.Poly());
                            if (NightRacer.WorldGen.Validators.PolygonArea(poly, out double px, out double pz) < 0.10) continue;
                            double maxDy = 0;
                            for (int k = 0; k < poly.Count; k++)
                            {
                                double dy = Math.Abs(ta.HeightAt(poly[k].X, poly[k].Z) - tb.HeightAt(poly[k].X, poly[k].Z));
                                if (dy > maxDy) maxDy = dy;
                            }
                            if (maxDy <= StepTolM) continue;
                            bad++;
                            if (worstSp == "-")
                                worstSp = sp.MapName + " StarPatch " + sp.NodeId + " vs " + pb.MapName + " StarPatch " + pb.NodeId + " dy=" + maxDy.ToString("F3") + "m";
                        }
                    }
                }
            }
            return bad;
        }

        static int CheckEntranceEndpoints(HashSet<SectorId> loaded, AnchorWorld w, out string worstEnt)
        {
            worstEnt = "-";
            if (w == null) return 0;
            int bad = 0;
            var regions = new HashSet<RegionId>();
            foreach (var sid in loaded) regions.Add(sid.Region);
            var seenLinks = new HashSet<ulong>();
            foreach (var reg in regions)
                foreach (var link in w.LinksNear(reg))
                {
                    if (!seenLinks.Add(link.Key)) continue;
                    var rl = w.Route(link); if (rl == null || rl.SegmentCount == 0) continue;
                    var c = rl.C;
                    var seg0 = rl.Seg(0);
                    bad += CheckOneEntranceEnd(loaded, w, link, link.A, c.Chart.ToDir(c.X[0], c.Z[0]), seg0.Y[0], ref worstEnt);
                    var segLast = rl.Seg(rl.SegmentCount - 1);
                    bad += CheckOneEntranceEnd(loaded, w, link, link.B, c.Chart.ToDir(c.X[c.X.Length - 1], c.Z[c.Z.Length - 1]), segLast.Y[segLast.Y.Length - 1], ref worstEnt);
                }
            return bad;
        }

        static int CheckOneEntranceEnd(HashSet<SectorId> loaded, AnchorWorld w, Link link, Settlement s, PVec3 endDir, double endY, ref string worstEnt)
        {
            if (!loaded.Contains(SectorId.At(endDir))) return 0;
            var sw = w.World(s); if (!sw.Ok || sw.Roads == null) return 0;
            sw.Chart.ToLocal(endDir, out double sx, out double sz);
            NightRacer.WorldGen.GNode bestNode = null; double bestD = double.MaxValue;
            foreach (var n in sw.Roads.Nodes)
            {
                double d = Math.Sqrt((n.P.X - sx) * (n.P.X - sx) + (n.P.Z - sz) * (n.P.Z - sz));
                if (d < bestD) { bestD = d; bestNode = n; }
            }
            if (bestNode == null || bestD >= 35.0) return 0;
            double dy = Math.Abs(endY - bestNode.Y);
            if (dy <= 0.05) return 0;
            if (worstEnt == "-")
                worstEnt = "corridor " + link.Key + " vs settlement " + s.Id + " node " + bestNode.Id + " dy=" + dy.ToString("F3") + "m (dist=" + bestD.ToString("F1") + "m)";
            return 1;
        }

        public void SetFrame(PVec3 dir) { Frame = new PlanetFrame(dir); }

        /// <summary>Switches the emit mode of everything shown and everything prepared (the seam test runs both modes in one session).</summary>
        public void SetMode(EmitMode m)
        {
            if (m == Mode) return;
            Mode = m;
            foreach (var kv in sectors)
            {
                PObj p = kv.Value;
                if (m == EmitMode.Own) SectorMesh.EmitOwn(p.Data); else SectorMesh.EmitShared(p.Data, Frame);
                SectorMesh.Upload(p.Mesh, p.Data.Verts, p.Data.Verts.Length, SectorMesh.Indices, SectorMesh.BoundsOf(p.Data), Colliders, PlanetGround.AuxOf(p.Data));
                PlaceSector(p); if (p.Col != null && p.ColliderOn) { p.Col.sharedMesh = null; p.ColliderOn = false; p.Bake = null; p.BakeDone = false; }
            }
        }

        public void CreateWater(double thetaMaxRad = 0.063)
        {
            waterTheta = thetaMaxRad;
            water = NewObj("planet water", false);
            water.Mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; water.Mr.receiveShadows = false;
            BuildWater();
        }

        double waterTheta;
        /// <summary>The sea cap is built around the current origin (rebuilt on every Rebase), so open ocean away from the first spawn is drawn too.</summary>
        void BuildWater()
        {
            WaterRebuilds++;
            PVec3 c; Mesh m = FarMeshBuild.WaterCap(Frame, waterTheta, 40, 64, out c);
            if (water.Mesh != null) UnityEngine.Object.Destroy(water.Mesh);
            water.Mesh = m; water.Mf.sharedMesh = m; water.Centre = c; water.Ey = Frame.U; water.Ez = Frame.N; water.OwnAxes = true; water.Go.SetActive(true);
            Place(water);
        }

        // ------------------------------------------------------------------ worker thread: sector data (colours + the emit of the current mode)
        void OnBuilt(SectorId id, AdaptedSector o)
        {
            var sw0 = Stopwatch.StartNew();
            SectorMeshData d; if (!dataPool.TryTake(out d)) d = new SectorMeshData();
            d.Id = id; d.Sec = new QuadSector(id); d.Emitted = false;
            // RG-187 rework 1: the WorldGen road meshes of the sector + the terrain bench under them (changes o in place, so everything below sees the benched heights)
            var eff = tlsEff ?? (tlsEff = new float[SectorMeshData.Count]); RoadSector rs = null;
            double[] lakeLevel = null;
            try { rs = PlanetRoad.Bake(anchors, d.Sec, o, eff, out lakeLevel); }
            catch (Exception e) { UnityEngine.Debug.LogWarning("RG-187 road bake failed for " + id + ": " + e); Array.Clear(eff, 0, eff.Length); for (int n = 0; n < eff.Length; n++) eff[n] = 1e9f; }
            Array.Copy(o.World, d.World, SectorMeshData.Count); Array.Copy(o.Lx, d.Lx, SectorMeshData.Count); Array.Copy(o.Ly, d.Ly, SectorMeshData.Count); Array.Copy(o.Lz, d.Lz, SectorMeshData.Count);
            var surf = PlanetColors.Surface(Seed, Profile); const int G = 8, V = SectorMeshData.V; var fg = new float[(G + 1) * (G + 1)]; var bg = new byte[(G + 1) * (G + 1)];
            var gx = groundMat != null ? PlanetGround.Begin(d) : null;   // RG-187
            if (gx != null) Array.Copy(eff, gx.Eff, SectorMeshData.Count);
            if (gx != null && lakeLevel != null) for (int n = 0; n < lakeLevel.Length; n++) if (!double.IsNaN(lakeLevel[n])) gx.Eff[n] = -10f;   // no grass on a cell with a lake vertex (the tufts stood in the water)
            var sc = Scatter; float[] forestV = sc != null ? (tlsForestV ?? (tlsForestV = new float[SectorMeshData.Count])) : null;   // RG-186
            for (int gj = 0; gj <= G; gj++) for (int gi = 0; gi <= G; gi++) { PVec3 w = o.World[gj * 8 * V + gi * 8]; var smp = surf.Sample(w.Normalized()); fg[gj * (G + 1) + gi] = smp.Forest; bg[gj * (G + 1) + gi] = smp.Biome; }
            for (int j = 0; j < V; j++)
                for (int i = 0; i < V; i++)
                {
                    int n = j * V + i; float fx = i / 8f, fy = j / 8f; int ix = Math.Min(G - 1, (int)fx), iy = Math.Min(G - 1, (int)fy); float tx = fx - ix, ty = fy - iy;
                    float f0 = fg[iy * (G + 1) + ix] * (1 - tx) + fg[iy * (G + 1) + ix + 1] * tx, f1 = fg[(iy + 1) * (G + 1) + ix] * (1 - tx) + fg[(iy + 1) * (G + 1) + ix + 1] * tx, forest = f0 * (1 - ty) + f1 * ty;
                    byte biome = bg[Math.Min(G, (int)Math.Round(fy)) * (G + 1) + Math.Min(G, (int)Math.Round(fx))];
                    double h = o.PlanetBase[n] + o.Contribution[n]; byte code = o.Surface[n];
                    if (forestV != null) forestV[n] = forest;
                    PVec3 wv = o.World[n]; d.Col[n] = PlanetColors.Of(h, forest, (float)Math.Abs(wv.Y / wv.Length), biome);
                    if (gx != null) { gx.G[n].forest = forest; gx.G[n].h = (float)h; }   // RG-187: roads are separate WorldGen meshes (PlanetRoad)
                }
            {   // RG-187: lake water surface at the lake's WaterLevelM (the terrain under it is the bed)
                var dirs = tlsDirs ?? (tlsDirs = new PVec3[SectorMeshData.Count]); for (int n = 0; n < dirs.Length; n++) dirs[n] = o.World[n].Normalized();
                if (rs == null) rs = new RoadSector();
                try { PlanetRoad.BakeLake(lakeLevel, d.Sec, dirs, o, rs); } catch (Exception e) { UnityEngine.Debug.LogWarning("RG-187 lake bake failed for " + id + ": " + e); rs.Part[PlanetRoad.Lake].P.Clear(); rs.Part[PlanetRoad.Lake].N.Clear(); rs.Part[PlanetRoad.Lake].Uv.Clear(); rs.Part[PlanetRoad.Lake].C.Clear(); }
                if (!rs.Any) rs = null; PlanetRoad.Set(d, rs);
            }
            if (sc != null) sc.OnBuilt(id, o, forestV);   // RG-186: before the data is published, so Integrate always finds the list
            PlanetFrame f = Frame;
            if (Mode == EmitMode.Own) SectorMesh.EmitOwn(d); else SectorMesh.EmitShared(d, f);
            d.Bnd = SectorMesh.BoundsOf(d);
            if (gx != null) PlanetGround.FillSkirt(gx);   // RG-187
            d.BuildMs = sw0.Elapsed.TotalMilliseconds;
            if (!prepared.TryAdd(id, d)) { SectorMeshData old; if (prepared.TryGetValue(id, out old) && !InUse(old)) { prepared[id] = d; dataPool.Add(old); } else dataPool.Add(d); }
        }

        bool InUse(SectorMeshData d) { PObj p; return sectors.TryGetValue(d.Id, out p) && p.Data == d; }

        // ------------------------------------------------------------------ main thread
        PObj NewObj(string name, bool collider)
        {
            var go = new GameObject(name); go.transform.SetParent(root, false);
            var p = new PObj { Go = go, Mf = go.AddComponent<MeshFilter>(), Mr = go.AddComponent<MeshRenderer>() };
            p.Mr.sharedMaterial = mat; p.Mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; p.Mr.receiveShadows = false; p.Mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; p.Mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            p.Mesh = new Mesh { name = name }; p.Mesh.MarkDynamic(); p.Mf.sharedMesh = p.Mesh;
            if (collider) { p.Col = go.AddComponent<MeshCollider>(); p.Col.enabled = true; p.Col.sharedMesh = null; }
            return p;
        }

        void Place(PObj p)
        {
            Vector3 pos = Frame.ToUnity(p.Centre);
            p.Go.transform.SetPositionAndRotation(pos, Frame.RotationOf(p.Ey, p.Ez));
        }

        // RG-187: the road meshes are in the sector's own axes; in shared mode the sector object has the frame's axes, so the road children carry the difference
        void PlaceRoad(PObj p) { if (p.Road == null) return; bool sh = Mode == EmitMode.Shared; PlanetRoad.Place(p.Road, sh, sh ? Frame.ToUnity(p.Centre) - p.Data.SharedT : Vector3.zero, sh ? Frame.RotationOf(p.Ey, p.Ez) : Quaternion.identity); }

        /// <summary>Moves the origin to dir (a planet direction, usually under the focus). Returns the old frame; the caller moves its car / camera with Frame.Between(old, Frame).</summary>
        public PlanetFrame Rebase(PVec3 dir)
        {
            sw.Restart();
            PlanetFrame old = Frame; Frame = new PlanetFrame(dir); Rebases++;
            if (Mode == EmitMode.Shared) foreach (var kv in sectors) { ReEmit(kv.Value); }
            foreach (var kv in sectors) if (Mode == EmitMode.Own || true) PlaceSector(kv.Value);
            foreach (var kv in far) Place(kv.Value);
            if (Scatter != null) Scatter.Rebase(Frame);   // RG-186
            if (water != null && water.Go.activeSelf) BuildWater();
            RebaseCost.Add(sw.Elapsed.TotalMilliseconds);
            return old;
        }

        void PlaceSector(PObj p)
        {
            if (Mode == EmitMode.Own) { Place(p); PlaceRoad(p); return; }
            p.Go.transform.SetPositionAndRotation(p.Data.SharedT, Quaternion.identity); PlaceRoad(p);
        }

        void ReEmit(PObj p)
        {
            SectorMesh.EmitShared(p.Data, Frame); ReEmitted++;
            SectorMesh.Upload(p.Mesh, p.Data.Verts, p.Data.Verts.Length, SectorMesh.Indices, SectorMesh.BoundsOf(p.Data), Colliders, PlanetGround.AuxOf(p.Data));
            if (p.Col != null && p.ColliderOn) { p.Col.sharedMesh = null; p.ColliderOn = false; p.Bake = null; p.BakeDone = false; }
        }

        PVec3 CameraDirOf(Vector3 camU, out double altitude)
        {
            PVec3 p = Frame.FromUnity(camU); double len = p.Length; PVec3 d = p / len;
            LastGroundM = PlanetColors.Surface(Seed).Height(d); altitude = Math.Max(0.0, len - CubeSphere.Radius - LastGroundM); LastAltitudeM = altitude; CamPlanet = p;
            return d;
        }

        /// <summary>One frame of the planet layer. camU / focusU in Unity coordinates (focusU = the car, the point whose colliders are wanted).</summary>
        public void Tick(Vector3 camU, Vector3 focusU, double dt, bool unlimited = false)
        {
            frames++; camLast = camU;
            double alt; PVec3 dir = CameraDirOf(camU, out alt);
            // RG-183: the far mesh carries the sea; the near water cap is only needed (and only drawn) close to the ground
            if (water != null) { bool want = alt < WaterCapMaxAltM; if (want != water.Go.activeSelf) { if (want) BuildWater(); else water.Go.SetActive(false); } }
            sw.Restart(); Streamer.Update(dir, alt, dt); UpdateCost.Add(sw.Elapsed.TotalMilliseconds);
            sw.Restart();
            double budget = unlimited ? 1e9 : UploadBudgetMs; var t0 = Stopwatch.StartNew();
            SyncNear(camU, t0, budget);
            if (FarOn) SyncFar(t0, budget);
            if (Colliders) UpdateColliders(focusU, t0, unlimited ? 1e9 : budget * 2);
            SyncCost.Add(sw.Elapsed.TotalMilliseconds);
            if (Grass != null) Grass.Update(camU, sectors, SectorBuilds * 31 + SectorRemoved * 17 + Rebases * 7 + ReEmitted);   // RG-187
            if ((frames & 63) == 0) TrimPrepared();
        }

        readonly List<SectorId> tmpIds = new List<SectorId>(); readonly List<KeyValuePair<double, SectorId>> tmpNew = new List<KeyValuePair<double, SectorId>>(); readonly List<long> tmpKeys = new List<long>();

        void SyncNear(Vector3 camU, Stopwatch t0, double budgetMs)
        {
            var near = Streamer.Near.Sectors;
            tmpIds.Clear(); foreach (var kv in sectors) if (!near.Contains(kv.Key)) tmpIds.Add(kv.Key);
            foreach (var id in tmpIds) { Release(sectors[id], sectorPool); sectors.Remove(id); SectorRemoved++; if (Scatter != null) Scatter.Hide(id); }
            tmpNew.Clear();
            foreach (var id in near) if (!sectors.ContainsKey(id) && prepared.ContainsKey(id)) { Vector3 c = Frame.ToUnity(new QuadSector(id).Centre); tmpNew.Add(new KeyValuePair<double, SectorId>((c - camU).sqrMagnitude, id)); }
            if (tmpNew.Count > 1) tmpNew.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int k = 0; k < tmpNew.Count; k++)
            {
                if (k > 0 && t0.Elapsed.TotalMilliseconds > budgetMs) break;
                Integrate(tmpNew[k].Value);
            }
        }

        void PreparedRelease(SectorId id) { if (Scatter != null) Scatter.Release(id); SectorMeshData d; if (prepared.TryRemove(id, out d)) dataPool.Add(d); }

        void Integrate(SectorId id)
        {
            SectorMeshData d; if (!prepared.TryGetValue(id, out d)) return;
            var s = Stopwatch.StartNew();
            bool reemitted = false;
            if (Mode == EmitMode.Shared && (!d.SharedEmit || d.FrameId != Frame.Id)) { SectorMesh.EmitShared(d, Frame); Reprepared++; reemitted = true; }
            else if (Mode == EmitMode.Own && d.SharedEmit) { SectorMesh.EmitOwn(d); Reprepared++; reemitted = true; }
            PObj p = sectorPool.Count > 0 ? sectorPool.Pop() : NewObj("sector", true);
            if (groundMat != null) p.Mr.sharedMaterial = groundMat;   // RG-187
            p.Data = d; p.Centre = d.Sec.Centre; p.Ey = d.Sec.Up; p.Ez = d.Sec.North; p.OwnAxes = true; p.Tris = SectorMesh.Indices.Length / 3;
            if (reemitted) d.Bnd = SectorMesh.BoundsOf(d);
            var m = Stopwatch.StartNew();
            SectorMesh.Upload(p.Mesh, d.Verts, d.Verts.Length, SectorMesh.Indices, d.Bnd, Colliders, PlanetGround.AuxOf(d));
            MeshOnly.Add(m.Elapsed.TotalMilliseconds);
            PlanetRoad.Show(ref p.Road, p.Go, d, mat);   // RG-187
            m.Restart(); PlaceSector(p); PlaceCost.Add(m.Elapsed.TotalMilliseconds);
            m.Restart(); p.Go.SetActive(true); ActiveCost.Add(m.Elapsed.TotalMilliseconds);
            p.ColliderOn = false; p.Bake = null; p.BakeDone = false;
            sectors[id] = p; SectorBuilds++;
            if (Scatter != null) Scatter.Show(id, d.Sec, Frame);   // RG-186
            SectorCost.Add(s.Elapsed.TotalMilliseconds);
        }

        void Release(PObj p, Stack<PObj> pool)
        {
            if (p.Col != null) { p.Col.sharedMesh = null; p.ColliderOn = false; p.Bake = null; }
            PlanetRoad.Hide(p.Road);
            p.Go.SetActive(false); p.Data = null; pool.Push(p);
        }

        void SyncFar(Stopwatch t0, double budgetMs)
        {
            var sel = Streamer.Selection.Nodes;
            // wanted set by key; remove the rest
            tmpKeys.Clear();
            var want = wantFar; want.Clear();
            for (int i = 0; i < sel.Count; i++) { if (sel[i].Node.Built && !(sel[i].Mask == 0xFFFF)) want[sel[i].Node.Key] = i; }
            foreach (var kv in far) if (!want.ContainsKey(kv.Key)) tmpKeys.Add(kv.Key);
            foreach (long k in tmpKeys) { Release(far[k], farPool); far.Remove(k); FarRemoved++; }
            // new or changed mask: nearest first (selection order is by the library's traversal; sort by distance of the node origin)
            tmpFar.Clear();
            foreach (var kv in want) { PObj ex; var sn = sel[kv.Value]; if (far.TryGetValue(kv.Key, out ex) && ex.Mask == sn.Mask) continue; tmpFar.Add(new KeyValuePair<double, int>((Frame.ToUnity(sn.Node.Origin) - camLast).sqrMagnitude, kv.Value)); }
            if (tmpFar.Count > 1) tmpFar.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int k = 0; k < tmpFar.Count; k++)
            {
                if (k > 0 && t0.Elapsed.TotalMilliseconds > budgetMs) break;
                var sn = sel[tmpFar[k].Value]; var s = Stopwatch.StartNew();
                PObj p; if (!far.TryGetValue(sn.Node.Key, out p)) { p = farPool.Count > 0 ? farPool.Pop() : NewObj("far", false); far[sn.Node.Key] = p; FarBuilds++; }
                Bounds b = FarMeshBuild.Build(sn.Node, sn.Mask, Frame);
                SectorMesh.Upload(p.Mesh, FarMeshBuild.Verts, FarMeshBuild.VertCount, SubIndices(), b, false);
                p.Centre = sn.Node.Origin; p.Ey = Frame.U; p.Ez = Frame.N; p.OwnAxes = true; p.Mask = sn.Mask; p.Tris = FarMeshBuild.IndexCount / 3;
                Place(p); p.Go.SetActive(true);
                FarCost.Add(s.Elapsed.TotalMilliseconds);
            }
        }
        readonly Dictionary<long, int> wantFar = new Dictionary<long, int>(); readonly List<KeyValuePair<double, int>> tmpFar = new List<KeyValuePair<double, int>>();
        Vector3 camLast; ushort[] subIdx = new ushort[0];
        ushort[] SubIndices() { int n = FarMeshBuild.IndexCount; if (subIdx.Length != n) subIdx = new ushort[n]; Array.Copy(FarMeshBuild.Indices, subIdx, n); return subIdx; }
        public void SetCamera(Vector3 camU) { camLast = camU; }

        void UpdateColliders(Vector3 focusU, Stopwatch t0, double budgetMs)
        {
            double rr = ColliderRadiusM + 160.0; int starts = 0;
            foreach (var kv in sectors)
            {
                PObj p = kv.Value; Vector3 d = p.Go.transform.position - focusU; float dist = Mathf.Sqrt(d.x * d.x + d.z * d.z);
                if (dist > rr + 200.0) { if (p.ColliderOn) { p.Col.sharedMesh = null; p.ColliderOn = false; p.Bake = null; p.BakeDone = false; } PlanetRoad.Colliders(p.Road, false); continue; }
                if (dist > rr || p.ColliderOn) continue;
                if (BakeThread)
                {
                    if (p.Bake == null) { int id = p.Mesh.GetInstanceID(); p.Bake = Task.Run(() => { UnityEngine.Physics.BakeMesh(id, false); }); }
                    else if (p.Bake.IsCompleted) { var c = Stopwatch.StartNew(); p.Col.sharedMesh = p.Mesh; p.ColliderOn = true; PlanetRoad.Colliders(p.Road, true); ColliderCost.Add(c.Elapsed.TotalMilliseconds); }
                }
                else if ((budgetMs > 1e6 || starts < 3) && t0.Elapsed.TotalMilliseconds < budgetMs + 50)
                {
                    var c = Stopwatch.StartNew(); p.Col.sharedMesh = p.Mesh; p.ColliderOn = true; PlanetRoad.Colliders(p.Road, true); ColliderCost.Add(c.Elapsed.TotalMilliseconds); starts++;
                }
            }
        }

        /// <summary>All sectors whose centre is within radiusM of focus are integrated and have a collider (when colliders are on).</summary>
        public bool Settled(Vector3 focusU, double radiusM)
        {
            int n = 0;
            foreach (var w in Streamer.Wanted) { if (w.DistM > radiusM) continue; n++; PObj p; if (!sectors.TryGetValue(w.Id, out p)) return false; Vector3 dp = p.Go.transform.position - focusU; float hdist = Mathf.Sqrt(dp.x * dp.x + dp.z * dp.z); if (Colliders && !p.ColliderOn && hdist < ColliderRadiusM + 160) return false; }
            return n > 0;
        }

        void TrimPrepared()
        {
            if (prepared.Count <= 200) return;
            tmpIds.Clear(); foreach (var kv in prepared) if (!sectors.ContainsKey(kv.Key) && !Streamer.Near.Sectors.Contains(kv.Key)) tmpIds.Add(kv.Key);
            foreach (var id in tmpIds) { PreparedRelease(id); PreparedTrimmed++; }
        }

        // ------------------------------------------------------------------ numbers for v3
        public int Draws { get { int n = water != null ? 1 : 0; n += sectors.Count + far.Count; if (Scatter != null) n += Scatter.Draw.DrawCallsLast + (Scatter.VegSeasonal != null ? Scatter.VegSeasonal.DrawCallsLast : Scatter.Veg.DrawCallsLast); if (Grass != null && Grass.Instances > 0) n++; return n; } }
        public long Triangles { get { long t = 0; foreach (var kv in sectors) t += kv.Value.Tris + (kv.Value.Road != null ? kv.Value.Road.Tris : 0); foreach (var kv in far) t += kv.Value.Tris; if (Scatter != null) t += Scatter.Draw.TrianglesLast + (Scatter.VegSeasonal != null ? Scatter.VegSeasonal.TrianglesLast : Scatter.Veg.TrianglesLast); if (Grass != null) t += Grass.Triangles; return t; } }
        public int VegDraws => Scatter != null ? (Scatter.VegSeasonal != null ? Scatter.VegSeasonal.DrawCallsLast : Scatter.Veg.DrawCallsLast) : 0;
        public long VegTriangles => Scatter != null ? (Scatter.VegSeasonal != null ? Scatter.VegSeasonal.TrianglesLast : Scatter.Veg.TrianglesLast) : 0;
        public int SectorObjects => sectors.Count; public int FarObjects => far.Count; public int PreparedCount => prepared.Count;
        public int CollidersOn { get { int n = 0; foreach (var kv in sectors) if (kv.Value.ColliderOn) n++; return n; } }

        public void Dispose() { if (Grass != null) Grass.Dispose(); if (Scatter != null) Scatter.Unhook(); Streamer.Dispose(); }
    }
}
