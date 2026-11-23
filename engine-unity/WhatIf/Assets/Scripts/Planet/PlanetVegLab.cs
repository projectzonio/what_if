using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Unity.Profiling;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-230 vegetation lab: a 1 x 1 km window of the planet (tools/veg-lab/lab.json) whose vegetation is the lab layout instead of the planet scatter.
    /// Rendered by the SAME classes as the planet (PlanetVegetationSeasonal with the planet materials / shaders, PlanetGrassLayer with the RG-225 levels,
    /// the planet sky / fog / post of the run); only the species list and the instance layout differ. Instances are grouped in tile_m tiles that go to
    /// PlanetVegetationSeasonal.AddMatrices like planet sectors, on the integrated terrain mesh (PlanetView.TerrainH), re-placed on every rebase.
    /// Live control: veg.* agent port commands (AgentCommands) call the methods below.
    /// </summary>
    public sealed class PlanetVegLab : MonoBehaviour
    {
        public static PlanetVegLab Active;

        public PlanetView View; public Camera Cam; public ulong Seed; public PlanetTerrainProfile Profile;
        public string LabPath, ThirdpartyDir, Root;
        public VegLabConfig Config;
        public PVec3 Anchor, East, North;
        public PlanetVegetationSeasonal Veg;
        public PlanetVegetationLoader.SpeciesDef[] Species = new PlanetVegetationLoader.SpeciesDef[0];
        public readonly List<string> Notes = new List<string>();
        public string AnchorNote = "";
        public bool GrassOn = true;
        public readonly Dictionary<string, float> ZoneDensity = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        public double LastReloadMs = -1, LastLayoutMs;
        public int ReloadCount;

        sealed class Inst { public float X, Z, Yaw, Scale; public byte Sp; public string Zone; public PVec3 Dir; public double H; public SurfaceSample Surf; public ulong Seed; }
        sealed class Tile
        {
            public int Col, Row; public SectorId Id; public readonly List<Inst> Items = new List<Inst>();
            public bool HaveH, Pushed; public PVec3 Centre;
            public Matrix4x4[] M; public byte[] Sp; public Vector3[] P; public PVec3[] Dirs; public SurfaceSample[] Surfs; public ulong[] Seeds;
        }
        readonly Dictionary<long, Tile> tiles = new Dictionary<long, Tile>();
        int lastRebases = -1; PlanetFrame lastFrame;
        public int InstanceCount, TilesPending;
        public readonly int[] PerSpeciesPlaced = new int[256];

        // last 120 frames: frame / GPU / CPU main ms
        const int Ring = 120;
        readonly double[] ringFrame = new double[Ring], ringGpu = new double[Ring], ringCpu = new double[Ring];
        int ringN, ringI;
        ProfilerRecorder gpuRec, cpuRec;
        readonly FrameTiming[] ftm = new FrameTiming[1];
        public double LastGpuMs = -1, LastCpuMs = -1;

        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ------------------------------------------------------------------------------------------------ setup
        /// <summary>Reads lab.json, picks the anchor (lab.json anchor_dir or a deterministic flat-window search) and returns false + error when unusable.</summary>
        public static bool Prepare(string labPath, ulong seed, PlanetTerrainProfile profile, out VegLabConfig cfg, out PVec3 anchor, out string note, out string error)
        {
            anchor = default(PVec3); note = "";
            cfg = VegLabConfigIO.Load(labPath, out error);
            if (cfg == null) { error = "lab.json " + labPath + ": " + error; return false; }
            if (VegLabConfigIO.ParseDir(cfg.anchor_dir, out anchor)) { note = "anchor from lab.json " + cfg.anchor_dir; return true; }
            PlanetSpawn from;
            if (!PlanetSpawn.Find(cfg.anchor_search_from, out from)) { error = "anchor_search_from unknown spawn " + cfg.anchor_search_from; return false; }
            var sw = Stopwatch.StartNew();
            anchor = SearchAnchor(PlanetColors.Surface(seed, profile), from.Dir.Normalized(), cfg.anchor_search_km * 1000.0, cfg.size_m, out note);
            note += ", search " + sw.Elapsed.TotalMilliseconds.ToString("F0", IC) + " ms";
            return true;
        }

        /// <summary>
        /// Gentle dry window: candidates on a 1 km grid within +-rangeM of the start; each scored on an 11 x 11 sample grid over the lab square:
        /// rejected if any sample is below 8 m (sea / lake / beach) or another cube face; score = height range (m) + 40 x mean forest (open land for the meadow).
        /// </summary>
        static PVec3 SearchAnchor(PlanetSurface surf, PVec3 start, double rangeM, double sizeM, out string note)
        {
            PVec3 e, n; CubeSphere.TangentAxes(SectorId.At(start).Face, start, out e, out n);
            double best = double.MaxValue; PVec3 bestD = start; int tested = 0, ok = 0; double bestRange = 0, bestForest = 0;
            int face0 = SectorId.At(start).Face;
            for (double cy = -rangeM; cy <= rangeM + 1; cy += 1000.0)
                for (double cx = -rangeM; cx <= rangeM + 1; cx += 1000.0)
                {
                    tested++;
                    PVec3 c = (start + (e * cx + n * cy) / CubeSphere.Radius).Normalized();
                    PVec3 ce, cn; CubeSphere.TangentAxes(face0, c, out ce, out cn);
                    double lo = double.MaxValue, hi = double.MinValue, fsum = 0; bool bad = false;
                    for (int j = 0; j <= 10 && !bad; j++)
                        for (int i = 0; i <= 10; i++)
                        {
                            double x = (i / 10.0 - 0.5) * sizeM, z = (j / 10.0 - 0.5) * sizeM;
                            PVec3 d = (c + (ce * x + cn * z) / CubeSphere.Radius).Normalized();
                            if (SectorId.At(d).Face != face0) { bad = true; break; }
                            SurfaceSample s = surf.Sample(d);
                            if (s.HeightM < 8.0 || s.WaterLevelM > -1e5 && s.WaterLevelM < 1e5 && s.WaterLevelM > s.HeightM - 2.0) { bad = true; break; }
                            lo = Math.Min(lo, s.HeightM); hi = Math.Max(hi, s.HeightM); fsum += s.Forest;
                        }
                    if (bad) continue;
                    ok++;
                    double score = (hi - lo) + 40.0 * fsum / 121.0;
                    if (score < best) { best = score; bestD = c; bestRange = hi - lo; bestForest = fsum / 121.0; }
                }
            note = "anchor search from spawn: " + ok + "/" + tested + " dry windows, best height range " + bestRange.ToString("F1", IC) + " m, mean planet forest " + bestForest.ToString("F2", IC)
                + ", dir " + bestD.X.ToString("R", IC) + "," + bestD.Y.ToString("R", IC) + "," + bestD.Z.ToString("R", IC);
            return bestD;
        }

        /// <summary>Lab point (x east, z north, m) -> planet direction.</summary>
        public PVec3 DirAt(double x, double z) { return (Anchor + (East * x + North * z) / CubeSphere.Radius).Normalized(); }

        public void Init(PlanetView view, Camera cam, ulong seed, PlanetTerrainProfile profile, string labPath, VegLabConfig cfg, PVec3 anchor, string thirdpartyDir)
        {
            View = view; Cam = cam; Seed = seed; Profile = profile; LabPath = labPath; Config = cfg; Anchor = anchor.Normalized(); ThirdpartyDir = thirdpartyDir;
            Root = VegLabConfigIO.RepoRoot();
            CubeSphere.TangentAxes(SectorId.At(Anchor).Face, Anchor, out East, out North);
            Active = this;
            gpuRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            cpuRec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            if (View.Grass != null) View.Grass.SetCamera(cam);   // the scatter (which normally hands the grass its camera) is off in the lab
            StartSpecies();
            Layout();
        }

        void StartSpecies()
        {
            Species = VegLabConfigIO.BuildSpecies(Config, ThirdpartyDir, Root, Notes);
            if (Veg != null) Veg.Dispose();
            Veg = new PlanetVegetationSeasonal(Species, PlanetVegetationLoader.BeginLoadSpecies(Species)) { MeasureOverdraw = true };
            Veg.SetCamera(Cam);
            foreach (var t in tiles.Values) t.Pushed = false;
        }

        public int SpeciesIndex(string idOrLabel)
        {
            for (int i = 0; i < Species.Length; i++)
                if (string.Equals(Species[i].Id, idOrLabel, StringComparison.OrdinalIgnoreCase) || string.Equals(Species[i].Label, idOrLabel, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // ------------------------------------------------------------------------------------------------ layout
        static uint Hash(uint a, uint b, uint c)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ a) * 16777619u; h = (h ^ b) * 16777619u; h = (h ^ c) * 16777619u;
                h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
                return h;
            }
        }
        static float U01(uint h) { return (h & 0xFFFFFFu) / 16777215f; }

        /// <summary>(Re)builds the instance list from the zones (deterministic), keeps the heights of tiles whose instances did not move.</summary>
        public void Layout()
        {
            var sw = Stopwatch.StartNew();
            foreach (var t in tiles.Values) if (Veg != null) Veg.Remove(t.Id);
            tiles.Clear(); InstanceCount = 0; Array.Clear(PerSpeciesPlaced, 0, PerSpeciesPlaced.Length);
            float half = Config.size_m * 0.5f;
            foreach (var z in Config.zones)
            {
                if (z == null) continue;
                float dens = 1f; ZoneDensity.TryGetValue(z.name ?? "", out dens); if (!ZoneDensity.ContainsKey(z.name ?? "")) dens = 1f;
                if (z.kind == "arboretum") LayoutArboretum(z, half);
                else if (z.kind == "scatter") LayoutScatter(z, half, dens);
            }
            TilesPending = tiles.Count;
            LastLayoutMs = sw.Elapsed.TotalMilliseconds;
        }

        void Add(float x, float z, byte sp, float scale, float yaw, string zone)
        {
            float half = Config.size_m * 0.5f;
            if (x < -half || x > half || z < -half || z > half) return;
            int col = Mathf.FloorToInt((x + half) / Config.tile_m), row = Mathf.FloorToInt((z + half) / Config.tile_m);
            long key = ((long)col << 32) ^ (uint)row;
            Tile t;
            if (!tiles.TryGetValue(key, out t)) { t = new Tile { Col = col, Row = row, Id = new SectorId(9, row, col) }; tiles[key] = t; }
            uint h = Hash((uint)Mathf.RoundToInt(x * 100f), (uint)Mathf.RoundToInt(z * 100f), sp);
            t.Items.Add(new Inst { X = x, Z = z, Sp = sp, Scale = scale, Yaw = yaw, Zone = zone, Seed = Seed ^ ((ulong)h << 32) ^ (ulong)(uint)t.Items.Count });
            InstanceCount++; PerSpeciesPlaced[sp]++;
        }

        void LayoutScatter(VegLabZone z, float half, float dens)
        {
            if (z.mix == null || z.mix.Length == 0 || z.per_ha <= 0f || dens <= 0f) return;
            var idx = new int[z.mix.Length]; float wsum = 0f;
            for (int i = 0; i < z.mix.Length; i++) { idx[i] = SpeciesIndex(z.mix[i].species); if (idx[i] < 0) { Note("zone " + z.name + ": species " + z.mix[i].species + " not in the lab list"); continue; } wsum += z.mix[i].w; }
            if (wsum <= 0f) return;
            float cell = Mathf.Sqrt(10000f / (z.per_ha * dens));
            int nx = Mathf.CeilToInt((z.x1 - z.x0) / cell), nz = Mathf.CeilToInt((z.z1 - z.z0) / cell);
            for (int j = 0; j < nz; j++)
                for (int i = 0; i < nx; i++)
                {
                    uint h = Hash((uint)i, (uint)j, z.seed * 7919u + 13u);
                    float x = z.x0 + (i + U01(h)) * cell, zz = z.z0 + (j + U01(Hash(h, 1u, 2u))) * cell;
                    if (x > z.x1 || zz > z.z1) continue;
                    if (Mathf.Abs(x) < Config.road_clear_m) continue;
                    float u = U01(Hash(h, 3u, 4u)) * wsum, acc = 0f; int k = -1;
                    for (int m = 0; m < z.mix.Length; m++) { if (idx[m] < 0) continue; acc += z.mix[m].w; if (u <= acc) { k = m; break; } }
                    if (k < 0) continue;
                    float sc = Mathf.Lerp(z.mix[k].s0, z.mix[k].s1, U01(Hash(h, 5u, 6u)));
                    Add(x, zz, (byte)idx[k], sc, U01(Hash(h, 7u, 8u)) * 360f, z.name);
                }
        }

        readonly List<VegLabPose> arbPoses = new List<VegLabPose>();
        public IList<VegLabPose> ArboretumPoses => arbPoses;

        void LayoutArboretum(VegLabZone z, float half)
        {
            arbPoses.Clear();
            int n = Species.Length;
            for (int s = 0; s < n; s++)
            {
                int side = (s % 2 == 0) ? 1 : -1, row = s / 2;
                float zr = z.z0 + row * z.row_m;
                if (zr > z.z1) { Note("arboretum: no room for " + Species[s].Id + " (row " + row + ")"); continue; }
                float r = 1.5f; var sc = SidecarOf(s); if (sc != null) r = Mathf.Max(1f, sc.radius_m);
                float sp = Mathf.Max(z.spacing_m, 2.2f * r);
                int per = Mathf.Max(1, z.per_row);
                for (int k = 0; k < per; k++)
                    Add(side * (z.first_m + k * sp), zr, (byte)s, 1f, (s * 47 + k * 113) % 360, z.name);
                // side view of the row: between this row and the previous one (behind the camera), looking north at the middle instance
                float hgt = sc != null ? sc.height_m : 2f;
                float back = Mathf.Min(z.row_m * 0.85f, Mathf.Max(6f, hgt * 1.1f + 2f));
                arbPoses.Add(new VegLabPose { name = "arb-" + Species[s].Label, zone = z.name, x = side * (z.first_m + sp * (per - 1) * 0.5f), z = zr - back, h = 1.7f, yaw = 0f, pitch = hgt > 6f ? -16f : (hgt > 2f ? -4f : 8f) });
            }
        }

        PlanetVegetationLoader.SpeciesSidecar SidecarOf(int s)
        {
            var g = Veg != null ? Veg.GpuOf(s) : null;
            if (g != null) return g.Sidecar;
            try
            {
                string p = System.IO.Path.Combine(Species[s].Dir ?? "", Species[s].Id + ".json");
                if (System.IO.File.Exists(p)) return JsonUtility.FromJson<PlanetVegetationLoader.SpeciesSidecar>(System.IO.File.ReadAllText(p));
            }
            catch (Exception) { }
            return null;
        }

        void Note(string s) { if (Notes.Count < 200 && !Notes.Contains(s)) Notes.Add(s); }

        // ------------------------------------------------------------------------------------------------ per frame: heights, rebase, push
        void Update()
        {
            if (View == null || Veg == null) return;
            if (lastRebases != View.Rebases || !ReferenceEquals(lastFrame, View.Frame))
            {
                lastRebases = View.Rebases; lastFrame = View.Frame;
                foreach (var t in tiles.Values) t.Pushed = false;
            }
            int resolved = 0, pending = 0, pushes = 0;
            foreach (var t in tiles.Values)
            {
                if (!t.HaveH)
                {
                    if (resolved >= 6) { pending++; continue; }
                    resolved++;
                    if (!ResolveHeights(t)) { pending++; continue; }
                }
                if (!t.Pushed && pushes < 40) { Push(t); pushes++; }
                else if (!t.Pushed) pending++;
            }
            TilesPending = pending;
            SampleTiming();
        }

        bool ResolveHeights(Tile t)
        {
            for (int i = 0; i < t.Items.Count; i++)
            {
                Inst it = t.Items[i];
                if (it.Dir.X == 0 && it.Dir.Y == 0 && it.Dir.Z == 0) it.Dir = DirAt(it.X, it.Z);
                double h;
                if (!View.TerrainH(it.Dir, out h)) return false;
                it.H = h;
            }
            var surf = PlanetColors.Surface(Seed, Profile);
            for (int i = 0; i < t.Items.Count; i++) t.Items[i].Surf = surf.Sample(t.Items[i].Dir);
            float half = Config.size_m * 0.5f;
            t.Centre = DirAt((t.Col + 0.5f) * Config.tile_m - half, (t.Row + 0.5f) * Config.tile_m - half);
            t.HaveH = true;
            return true;
        }

        void Push(Tile t)
        {
            PlanetFrame f = View.Frame;
            int n = t.Items.Count;
            if (t.M == null || t.M.Length != n)
            {
                t.M = new Matrix4x4[n]; t.Sp = new byte[n]; t.P = new Vector3[n]; t.Dirs = new PVec3[n]; t.Surfs = new SurfaceSample[n]; t.Seeds = new ulong[n];
            }
            PVec3 up = t.Centre, nn = (North - up * PVec3.Dot(North, up)).Normalized();
            Quaternion rs = f.RotationOf(up, nn);
            for (int i = 0; i < n; i++)
            {
                Inst it = t.Items[i];
                Vector3 u = f.ToUnity(it.Dir * (CubeSphere.Radius + it.H));
                t.M[i] = Matrix4x4.TRS(u, rs * Quaternion.Euler(0f, it.Yaw, 0f), new Vector3(it.Scale, it.Scale, it.Scale));
                t.Sp[i] = it.Sp; t.P[i] = u; t.Dirs[i] = it.Dir; t.Surfs[i] = it.Surf; t.Seeds[i] = it.Seed;
            }
            Veg.AddMatrices(t.Id, t.M, t.Sp, t.P, t.Dirs, t.Surfs, t.Seeds, n);
            t.Pushed = true;
        }

        void SampleTiming()
        {
            double gpu = -1, cpu = -1;
            if (gpuRec.Valid && gpuRec.LastValue > 0) gpu = gpuRec.LastValue / 1e6;
            if (cpuRec.Valid && cpuRec.LastValue > 0) cpu = cpuRec.LastValue / 1e6;
            if (gpu < 0 && FrameTimingManager.IsFeatureEnabled())
            {
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, ftm) > 0) { gpu = ftm[0].gpuFrameTime; if (cpu < 0) cpu = ftm[0].cpuMainThreadFrameTime; }
            }
            LastGpuMs = gpu; LastCpuMs = cpu;
            ringFrame[ringI] = Time.unscaledDeltaTime * 1000.0; ringGpu[ringI] = gpu; ringCpu[ringI] = cpu;
            ringI = (ringI + 1) % Ring; if (ringN < Ring) ringN++;
        }

        public bool AllPushed => TilesPending == 0 && Veg != null && Veg.LoadDone;

        // ------------------------------------------------------------------------------------------------ controls (agent port veg.*)
        /// <summary>veg.reload: re-reads lab.json and the species directories, rebuilds meshes / textures / layout without a restart. Returns the new species count.</summary>
        public string Reload()
        {
            string err;
            var cfg = VegLabConfigIO.Load(LabPath, out err);
            if (cfg == null) return "lab.json: " + err;
            int layers = Veg != null ? Veg.Layers : PlanetVegetationSeasonal.LayerAll;
            Config = cfg; Notes.Clear();
            foreach (var t in tiles.Values) Veg.Remove(t.Id);
            tiles.Clear();
            StartSpecies();
            Veg.Layers = layers;
            Layout();
            ReloadCount++;
            return null;
        }

        public void SetLayer(string layer, bool on)
        {
            if (layer == "grass") { GrassOn = on; if (View.Grass != null) View.Grass.SetCamera(on ? Cam : null); return; }
            int i = Array.IndexOf(PlanetVegetationSeasonal.LayerNames, layer);
            if (i < 0) return;
            if (on) Veg.Layers |= 1 << i; else Veg.Layers &= ~(1 << i);
        }

        public bool LayerOn(string layer)
        {
            if (layer == "grass") return GrassOn;
            int i = Array.IndexOf(PlanetVegetationSeasonal.LayerNames, layer);
            return i >= 0 && (Veg.Layers & (1 << i)) != 0;
        }

        /// <summary>Bench layer configurations: all | no_leaves | no_grass | no_shadows | impostors_only | nothing.</summary>
        public bool ApplyConfig(string cfg)
        {
            int all = PlanetVegetationSeasonal.LayerAll;
            switch (cfg)
            {
                case "all": Veg.Layers = all; Veg.ForceImpostor = false; SetLayer("grass", true); break;
                case "no_leaves": Veg.Layers = all & ~PlanetVegetationSeasonal.LayerLeaves & ~PlanetVegetationSeasonal.LayerShrub; Veg.ForceImpostor = false; SetLayer("grass", true); break;
                case "no_grass": Veg.Layers = all; Veg.ForceImpostor = false; SetLayer("grass", false); break;
                case "no_shadows": Veg.Layers = all & ~PlanetVegetationSeasonal.LayerShadow; Veg.ForceImpostor = false; SetLayer("grass", true); break;
                case "impostors_only": Veg.Layers = PlanetVegetationSeasonal.LayerImpostor; Veg.ForceImpostor = true; SetLayer("grass", false); break;
                case "nothing": Veg.Layers = 0; Veg.ForceImpostor = false; SetLayer("grass", false); break;
                default: return false;
            }
            Veg.MarkDirty();
            return true;
        }

        public string SetQuality(string level)
        {
            GrassLevel lv; bool ok = false; lv = GrassLevel.Medium;
            for (int i = 0; i < PlanetGrassQuality.Table.Length; i++) if (string.Equals(PlanetGrassQuality.Table[i].Name, level, StringComparison.OrdinalIgnoreCase)) { lv = (GrassLevel)i; ok = true; }
            if (!ok) return "quality must be low|medium|high|ultra";
            PlanetGrassQuality.Set(lv);
            Veg.SetDistSet(lv == GrassLevel.Low);
            return null;
        }

        public string SetDensity(string zone, float d)
        {
            if (d < 0f || d > 2f) return "density must be 0..2";
            bool hit = false;
            foreach (var z in Config.zones) if (z != null && string.Equals(z.name, zone, StringComparison.OrdinalIgnoreCase)) hit = true;
            if (!hit) return "no zone " + zone;
            ZoneDensity[zone] = d;
            Layout();
            return null;
        }

        public string SetDist(string species, float l0, float l1, float far)
        {
            int s = SpeciesIndex(species);
            if (s < 0) return "no species " + species;
            Veg.SetDist(s, l0, l1, far);
            return null;
        }

        public string SetOnly(string species)
        {
            if (species == "*") { Veg.OnlySpecies = -1; Veg.MarkDirty(); return null; }
            int s = SpeciesIndex(species);
            if (s < 0) return "no species " + species;
            Veg.OnlySpecies = s; Veg.MarkDirty();
            return null;
        }

        /// <summary>A named pose (lab.json poses + arb-&lt;species&gt;) as a planet camera position and forward direction.</summary>
        public bool PoseOf(string name, out PVec3 pos, out PVec3 fwd, out VegLabPose pose)
        {
            pos = default(PVec3); fwd = default(PVec3); pose = null;
            foreach (var p in Config.poses) if (p != null && string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase)) pose = p;
            if (pose == null) foreach (var p in arbPoses) if (string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase)) pose = p;
            if (pose == null) return false;
            PVec3 d = DirAt(pose.x, pose.z);
            double h;
            if (!View.TerrainH(d, out h)) h = PlanetColors.Surface(Seed, Profile).Height(d);
            pos = d * (CubeSphere.Radius + h + pose.h);
            double yaw = pose.yaw * Math.PI / 180.0, pitch = pose.pitch * Math.PI / 180.0;
            PVec3 e = (East - d * PVec3.Dot(East, d)).Normalized(), n = (North - d * PVec3.Dot(North, d)).Normalized();
            PVec3 hz = (n * Math.Cos(yaw) + e * Math.Sin(yaw)).Normalized();
            fwd = (hz * Math.Cos(pitch) - d * Math.Sin(pitch)).Normalized();
            return true;
        }

        public IEnumerable<string> PoseNames()
        {
            foreach (var p in Config.poses) if (p != null) yield return p.name;
            foreach (var p in arbPoses) yield return p.name;
        }

        /// <summary>Pose in Unity coordinates of the current frame: "x,y,z,yawDeg,pitchDeg" as the agent port shot takes it.</summary>
        public string PoseUnity(string name)
        {
            PVec3 pos, fwd; VegLabPose p;
            if (!PoseOf(name, out pos, out fwd, out p)) return null;
            PlanetFrame f = View.Frame;
            Vector3 u = f.ToUnity(pos), fu = f.DirToUnity(fwd), upU = f.DirToUnity(pos.Normalized());
            Quaternion q = Quaternion.LookRotation(fu, upU);
            Vector3 eul = q.eulerAngles;
            float pitch = eul.x > 180f ? eul.x - 360f : eul.x;
            return u.x.ToString("F2", IC) + "," + u.y.ToString("F2", IC) + "," + u.z.ToString("F2", IC) + "," + eul.y.ToString("F2", IC) + "," + pitch.ToString("F2", IC);
        }

        // ------------------------------------------------------------------------------------------------ stats
        public static double Pct(List<double> v, double q)
        {
            if (v.Count == 0) return -1;
            v.Sort();
            return v[Math.Max(0, Math.Min(v.Count - 1, (int)Math.Ceiling(q * v.Count) - 1))];
        }

        public void RingStats(out double frameP50, out double frameP95, out double gpuP50, out double gpuP95, out double cpuP50, out double cpuP95, out int n)
        {
            var f = new List<double>(); var g = new List<double>(); var c = new List<double>();
            for (int i = 0; i < ringN; i++) { f.Add(ringFrame[i]); if (ringGpu[i] >= 0) g.Add(ringGpu[i]); if (ringCpu[i] >= 0) c.Add(ringCpu[i]); }
            n = ringN;
            frameP50 = Pct(f, 0.5); frameP95 = Pct(f, 0.95); gpuP50 = Pct(g, 0.5); gpuP95 = Pct(g, 0.95); cpuP50 = Pct(c, 0.5); cpuP95 = Pct(c, 0.95);
        }

        public double ScreenPx => Math.Max(1.0, (double)Cam.pixelWidth * Cam.pixelHeight);

        public string Describe()
        {
            return "RG-230 veg lab " + LabPath + ": " + AnchorNote + "; species " + Species.Length + " (" + (Veg != null ? Veg.StatusNote : "-") + "); " + InstanceCount + " instances in " + tiles.Count + " tiles; layout " + LastLayoutMs.ToString("F0", IC) + " ms"
                + (Notes.Count > 0 ? "; notes: " + string.Join(" | ", Notes.ToArray()) : "");
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
            if (Veg != null) Veg.Dispose();
            if (gpuRec.Valid) gpuRec.Dispose();
            if (cpuRec.Valid) cpuRec.Dispose();
        }
    }
}
