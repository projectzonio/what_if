using System;
using System.Collections.Generic;
using System.Diagnostics;
using NightRacer.Streaming;
using UnityEngine;
using UnityEngine.Rendering;
using WG = WhatIf.WorldGen;

namespace NightRacer.StreamingRuntime
{
    /// <summary>RG-154 (V2 of worldgen-vegetation-buildings.md): draws the RG-151 scatter instances of the loaded sectors. One batch family per kind x LOD for the whole active ring,
    /// not per sector: every <see cref="RebuildMoveM"/> of camera movement (or a turn of <see cref="RebuildTurnDeg"/>, or a sector added / dropped) the matrices of the instances
    /// inside the (widened) view frustum and their draw distance are concatenated into per-bucket arrays; every frame the buckets are submitted with Graphics.RenderMeshInstanced.
    /// Opaque, shadows off, no colliders, no GameObject per instance. Instances live with their sector (Add on publish, Remove on unload): no whole-map array.</summary>
    public sealed class WorldGenScatter
    {
        // --- switches (Kn5TestRunner.Stream.cs: --worldgen-scatter 1, --worldgen-scatter-mask <offset>) ---
        public static bool Enabled;
        public static double MaskOffset;
        public static bool CastShadows;   // RG-192: planet viewer only (instances cast into the main light shadow map); NightRacer keeps Off
        public static bool UpdatePath;   // --worldgen-scatter-path update: submit from the Update loop (debug); default = beginCameraRendering

        // --- draw distances (m) per quality level (rework 1): tree LOD1 to TreeLod1M, tree LOD2 to TreeLod2M, bush to BushM, house to HouseM. Low = the first round (60/250/50/250); the level name is the
        // graphics-lab preset file name (worldgen-max) or "Low" without --graphics-lab. --worldgen-scatter-dist a,b,c,d overrides the table (measuring). ---
        public static float TreeLod1M = 60f, TreeLod2M = 250f, BushM = 50f, HouseM = 250f;
        public const float SwapBandFrac = 0.12f, FarFadeFrac = 0.10f;   // LOD1->LOD2 dither band = 12 % of TreeLod1M centred on it; every kind fades out over the last 10 % of its far distance
        static readonly Dictionary<string, float[]> DistTable = new Dictionary<string, float[]>
        {
            { "Low", new[] { 60f, 250f, 50f, 250f } },
            { "planet-low", new[] { 60f, 250f, 50f, 250f } },     // RG-186: planet viewer presets (same rows as Low / a bounded max: the near ring of the planet is a few hundred m)
            { "planet-max", new[] { 150f, 600f, 100f, 600f } },
            { "worldgen-max", new[] { 200f, 1200f, 120f, 1200f } },   // candidate (c) of the rework-1 measurement: P95 +0.0 ms vs 60/250, no hitch (docs §12); drawn range is bounded by the loaded sector ring
        };
        public static string DistNote = "";
        /// <summary>Selects the distance row for the quality level (unknown level = Low), then applies an optional "a,b,c,d" override.</summary>
        public static void ConfigureDistances(string quality, string overrideCsv)
        {
            float[] row; string used = quality;
            if (quality == null || !DistTable.TryGetValue(quality, out row)) { row = DistTable["Low"]; used = "Low (no row for '" + quality + "')"; }
            if (!string.IsNullOrEmpty(overrideCsv))
            {
                string[] t = overrideCsv.Split(',');
                if (t.Length != 4) throw new ArgumentException("--worldgen-scatter-dist needs treeLod1,treeFar,bush,house");
                row = new float[4]; for (int i = 0; i < 4; i++) row[i] = float.Parse(t[i], System.Globalization.CultureInfo.InvariantCulture);
                used = "override";
            }
            TreeLod1M = row[0]; TreeLod2M = row[1]; BushM = row[2]; HouseM = row[3]; RockM = Mathf.Max(BushM * 2f, 100f);
            DistNote = "distances (" + used + ") tree LOD1 " + TreeLod1M + " / tree far " + TreeLod2M + " / bush " + BushM + " / house " + HouseM + " m";
        }
        /// <summary>RG-186: rock draw distance (m), viewer-only kind (planet demo); follows BushM x 2 with a floor of 100 m.</summary>
        public static float RockM = 100f;
        static float MaxDist { get { return Mathf.Max(Mathf.Max(Mathf.Max(TreeLod2M, HouseM), BushM), RockM); } }
        public const float RebuildMoveM = 16f, RebuildTurnDeg = 8f, WidenDeg = 14f, CullRadiusM = 7f;
        const int Chunk = 1000;   // instances per RenderMeshInstanced call (Kn5GrassField uses 1000 on this project; Unity splits further if the platform limit is lower)
        const int BTree1 = 0, BTree2 = 1, BBush = 2, BHouse = 3, BRock0 = 4, Buckets = 7;   // RG-186: three rock buckets (kind 10 + variant), only filled by the planet layer

        sealed class SectorData { public Matrix4x4[] M; public byte[] Kind; public Vector3[] P; public Bounds B; public int N = -1; public int Count => N >= 0 ? N : M.Length; }

        readonly Dictionary<SectorId, SectorData> data = new Dictionary<SectorId, SectorData>();
        readonly Mesh[] mesh = new Mesh[Buckets];
        readonly Material mat;
        readonly MaterialPropertyBlock[] mpb = new MaterialPropertyBlock[Buckets];
        readonly Matrix4x4[][] arr = new Matrix4x4[Buckets][];
        readonly int[] cnt = new int[Buckets];
        readonly int[] tri = new int[Buckets];
        readonly Plane[] planes = new Plane[6];
        bool dirty = true; Vector3 lastPos; Quaternion lastRot = Quaternion.identity; bool haveLast;

        // report counters
        public int Rebuilds, DrawCallsLast, DrawCallsMax, InstancesLast, InstancesMax, TrianglesLast, TrianglesMax, SectorsAdded, InstancesLoaded, InstancesLoadedMax;
        public double RebuildMsSum, RebuildMsMax, AddMsSum, AddMsMax, StepMsSum, StepMsMax; public int StepCount;
        public double PrewarmMs; public int PrewarmSectors;
        public readonly int[] KindCount = new int[4];
        public int RocksAdded;
        public readonly List<string> RebuildLog = new List<string>();

        public readonly WG.ScatterModel Model;

        /// <summary>RG-186: planet layer without a flat-tile model (instances come in through AddMatrices).</summary>
        public WorldGenScatter() : this(null) { }

        public WorldGenScatter(WG.ScatterModel model)
        {
            Model = model;
            // the material ASSET (instancing variants enabled) is what keeps the INSTANCING_ON shader variant in the build: a material made only at runtime lets Unity strip it (build log: variant space 2 -> 1) and nothing is drawn
            Material src = Resources.Load<Material>("WorldGenScatterMat");
            if (src == null) throw new InvalidOperationException("WorldGenScatterMat missing (Resources/WorldGenScatterMat.mat)");
            mat = new Material(src) { name = "worldgen scatter", enableInstancing = true };
            WhatIf.PlanetViewer.WhatIfFogSync.Ensure();
            mesh[BTree1] = WorldGenScatterMeshes.TreeLod1(); mesh[BTree2] = WorldGenScatterMeshes.TreeLod2(); mesh[BBush] = WorldGenScatterMeshes.Bush(); mesh[BHouse] = WorldGenScatterMeshes.House();
            for (int v = 0; v < 3; v++) mesh[BRock0 + v] = WorldGenScatterMeshes.Rock(v);
            for (int i = 0; i < Buckets; i++) { arr[i] = new Matrix4x4[Chunk]; tri[i] = (int)(mesh[i].GetIndexCount(0) / 3); mpb[i] = new MaterialPropertyBlock(); }
            ApplyFade();
        }

        // _Fade = (fade-in start, fade-in end, fade-out start, fade-out end) in m from the camera (XZ); _Flip inverts the dither noise so LOD1 and LOD2 of the swap band are exactly complementary
        void ApplyFade()
        {
            float hw = SwapBandFrac * TreeLod1M * 0.5f;
            mpb[BTree1].SetVector("_Fade", new Vector4(-1f, -0.5f, TreeLod1M - hw, TreeLod1M + hw)); mpb[BTree1].SetFloat("_Flip", 0f);
            mpb[BTree2].SetVector("_Fade", new Vector4(TreeLod1M - hw, TreeLod1M + hw, TreeLod2M * (1f - FarFadeFrac), TreeLod2M)); mpb[BTree2].SetFloat("_Flip", 1f);
            mpb[BBush].SetVector("_Fade", new Vector4(-1f, -0.5f, BushM * (1f - FarFadeFrac), BushM)); mpb[BBush].SetFloat("_Flip", 0f);
            mpb[BHouse].SetVector("_Fade", new Vector4(-1f, -0.5f, HouseM * (1f - FarFadeFrac), HouseM)); mpb[BHouse].SetFloat("_Flip", 0f);
            for (int v = 0; v < 3; v++) { mpb[BRock0 + v].SetVector("_Fade", new Vector4(-1f, -0.5f, RockM * (1f - FarFadeFrac), RockM)); mpb[BRock0 + v].SetFloat("_Flip", 0f); }
        }

        /// <summary>Calls the placement of every village sector and a few more once, before the ride: the first call builds the village lot lists and JITs the placement (RG-151: 4-11 ms cold
        /// against 0.3-0.4 ms warm; SectorStreamer.BudgetMs is 3). ScatterModel's lot cache is a plain Dictionary: this runs on the main thread like every sector step.</summary>
        public void Prewarm(List<WG.SettlementInfo> settlements)
        {
            long t0 = Stopwatch.GetTimestamp();
            var done = new HashSet<long>();
            Action<int, int> warm = (sx, sz) => { if (done.Add(((long)sx << 32) ^ (uint)sz)) { Model.Sector(sx, sz); PrewarmSectors++; } };
            for (int i = 0; i < settlements.Count; i++)
            {
                WG.SettlementInfo s = settlements[i];
                if (s.IsCity) continue;
                int cx = WG.ScatterModel.SectorOf(s.C.X), cz = WG.ScatterModel.SectorOf(s.C.Z);
                for (int dz = -1; dz <= 1; dz++) for (int dx = -1; dx <= 1; dx++) warm(cx + dx, cz + dz);
            }
            PrewarmMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        }

        /// <summary>Pure data of one sector (called from the job's own pump step).</summary>
        public List<WG.Instance> Place(SectorId id)
        {
            long t0 = Stopwatch.GetTimestamp();
            List<WG.Instance> l = Model.Sector(id.X, id.Z);
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            StepMsSum += ms; StepCount++; if (ms > StepMsMax) StepMsMax = ms;
            return l;
        }

        public void Add(SectorId id, List<WG.Instance> inst)
        {
            if (inst == null || inst.Count == 0) return;
            long t0 = Stopwatch.GetTimestamp();
            int n = inst.Count;
            var d = new SectorData { M = new Matrix4x4[n], Kind = new byte[n], P = new Vector3[n] };
            Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            for (int i = 0; i < n; i++)
            {
                WG.Instance it = inst[i];
                var p = new Vector3(it.X, it.Y, it.Z);
                // Instance.Yaw = heading of the width axis, atan2(z, x); a Unity yaw about +Y maps local X to (cos, 0, -sin): the angle is negated
                d.M[i] = Matrix4x4.TRS(p, Quaternion.Euler(0f, -it.Yaw * Mathf.Rad2Deg, 0f), new Vector3(it.Scale, it.Scale, it.Scale));
                d.Kind[i] = it.Kind; d.P[i] = p;
                lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                if (it.Kind < 4) KindCount[it.Kind]++;
            }
            hi.y += 14f; lo.y -= 1f; lo -= new Vector3(8, 0, 8); hi += new Vector3(8, 0, 8);
            d.B = new Bounds((lo + hi) * 0.5f, hi - lo);
            data[id] = d; dirty = true; SectorsAdded++; InstancesLoaded += n; if (InstancesLoaded > InstancesLoadedMax) InstancesLoadedMax = InstancesLoaded;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            AddMsSum += ms; if (ms > AddMsMax) AddMsMax = ms;
        }

        /// <summary>RG-186: a sector whose world matrices were made by the caller (the planet layer re-makes them at every rebase). kind: 0 tree, 1 bush, 2 house, 3 street tree, 10..12 rock variant. Replaces an earlier entry of the sector.</summary>
        public void AddMatrices(SectorId id, Matrix4x4[] m, byte[] kind, Vector3[] p, int n)
        {
            Remove(id);
            if (n == 0) return;
            long t0 = Stopwatch.GetTimestamp();
            var d = new SectorData { M = m, Kind = kind, P = p };
            Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            for (int i = 0; i < n; i++) { lo = Vector3.Min(lo, p[i]); hi = Vector3.Max(hi, p[i]); if (kind[i] < 4) KindCount[kind[i]]++; else RocksAdded++; }
            hi.y += 14f; lo.y -= 1f; lo -= new Vector3(8, 0, 8); hi += new Vector3(8, 0, 8);
            d.B = new Bounds((lo + hi) * 0.5f, hi - lo); d.N = n;
            data[id] = d; dirty = true; SectorsAdded++; InstancesLoaded += n; if (InstancesLoaded > InstancesLoadedMax) InstancesLoadedMax = InstancesLoaded;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            AddMsSum += ms; if (ms > AddMsMax) AddMsMax = ms;
        }

        public void Remove(SectorId id)
        {
            SectorData d;
            if (!data.TryGetValue(id, out d)) return;
            data.Remove(id); dirty = true; InstancesLoaded -= d.Count;
        }

        // Submitted from RenderPipelineManager.beginCameraRendering for the target camera, not from the Update loop: the agent port renders its pose shots with an extra Camera.Render()
        // at the end of a frame, which would miss anything submitted earlier in the frame.
        Camera target; bool hooked;
        public void SetCamera(Camera cam)
        {
            target = cam;
            if (UpdatePath) { Draw(cam); return; }
            if (!hooked) { RenderPipelineManager.beginCameraRendering += OnBeginCamera; hooked = true; }
        }
        public void Unhook() { if (hooked) { RenderPipelineManager.beginCameraRendering -= OnBeginCamera; hooked = false; } }
        void OnBeginCamera(ScriptableRenderContext ctx, Camera cam) { if (cam == target && cam != null) Draw(cam); }

        void Draw(Camera cam)
        {
            if (cam == null) return;
            Vector3 p = cam.transform.position; Quaternion r = cam.transform.rotation;
            if (dirty || !haveLast || (p - lastPos).sqrMagnitude > RebuildMoveM * RebuildMoveM || Quaternion.Angle(r, lastRot) > RebuildTurnDeg) { Rebuild(cam, p); lastPos = p; lastRot = r; haveLast = true; dirty = false; }
            int calls = 0, insts = 0, tris = 0;
            var rp = new RenderParams(mat) { worldBounds = new Bounds(p, Vector3.one * (2f * MaxDist + 60f)), shadowCastingMode = CastShadows ? ShadowCastingMode.On : ShadowCastingMode.Off, receiveShadows = false };
            for (int b = 0; b < Buckets; b++)
            {
                int n = cnt[b]; if (n == 0) continue;
                rp.matProps = mpb[b];
                for (int o = 0; o < n; o += Chunk)
                {
                    int k = Math.Min(Chunk, n - o);
                    Graphics.RenderMeshInstanced(rp, mesh[b], 0, arr[b], k, o);
                    calls++;
                }
                insts += n; tris += n * tri[b];
            }
            DrawCallsLast = calls; InstancesLast = insts; TrianglesLast = tris;
            if (calls > DrawCallsMax) DrawCallsMax = calls; if (insts > InstancesMax) InstancesMax = insts; if (tris > TrianglesMax) TrianglesMax = tris;
        }

        void Push(int b, in Matrix4x4 m)
        {
            if (cnt[b] == arr[b].Length) Array.Resize(ref arr[b], arr[b].Length * 2);
            arr[b][cnt[b]++] = m;
        }

        void Rebuild(Camera cam, Vector3 p)
        {
            long t0 = Stopwatch.GetTimestamp();
            for (int b = 0; b < Buckets; b++) cnt[b] = 0;
            // frustum widened by WidenDeg so a turn of up to RebuildTurnDeg (and a move of RebuildMoveM) keeps everything visible in the arrays
            float vfov = Mathf.Min(cam.fieldOfView + 2f * WidenDeg, 150f);
            Matrix4x4 proj = Matrix4x4.Perspective(vfov, cam.aspect, 0.3f, MaxDist + RebuildMoveM + 20f);
            GeometryUtility.CalculateFrustumPlanes(proj * cam.worldToCameraMatrix, planes);
            float r2 = MaxDist + RebuildMoveM;
            // the camera moves up to RebuildMoveM between rebuilds: every bucket is filled with that much margin, the shader's per-pixel fade (exact distance) decides what shows
            float t1Max = TreeLod1M * (1f + SwapBandFrac * 0.5f) + RebuildMoveM, t2Min = TreeLod1M * (1f - SwapBandFrac * 0.5f) - RebuildMoveM;
            float t2Max = TreeLod2M + RebuildMoveM, bushMax = BushM + RebuildMoveM, houseMax = HouseM + RebuildMoveM, rockMax = RockM + RebuildMoveM;
            foreach (KeyValuePair<SectorId, SectorData> kv in data)
            {
                SectorData d = kv.Value;
                if (!GeometryUtility.TestPlanesAABB(planes, d.B)) continue;
                Vector3 c = d.B.center, e = d.B.extents;
                float dx = Mathf.Max(0f, Mathf.Abs(p.x - c.x) - e.x), dz = Mathf.Max(0f, Mathf.Abs(p.z - c.z) - e.z);
                if (dx * dx + dz * dz > r2 * r2) continue;
                for (int i = 0, cntI = d.Count; i < cntI; i++)
                {
                    Vector3 q = d.P[i]; Vector3 v = q - p; float d2 = v.x * v.x + v.z * v.z;
                    byte k = d.Kind[i];
                    bool tree = k == WG.ScatterKind.Tree || k == WG.ScatterKind.StreetTree;
                    bool rock = k >= 10;
                    float lim = rock ? rockMax : k == WG.ScatterKind.Bush ? bushMax : tree ? t2Max : houseMax;
                    if (d2 > lim * lim) continue;
                    if (!InFrustum(q + new Vector3(0, 3f, 0))) continue;
                    if (rock) Push(Math.Min(Buckets - 1, BRock0 + k - 10), d.M[i]);
                    else if (tree)
                    {
                        if (d2 <= t1Max * t1Max) Push(BTree1, d.M[i]);
                        if (d2 >= t2Min * t2Min) Push(BTree2, d.M[i]);   // both inside the swap band, complementary dither in the shader
                    }
                    else if (k == WG.ScatterKind.Bush) Push(BBush, d.M[i]);
                    else Push(BHouse, d.M[i]);
                }
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            if (RebuildLog.Count < 40) RebuildLog.Add("f" + Time.frameCount + " cam " + p.x.ToString("F0") + "," + p.y.ToString("F0") + "," + p.z.ToString("F0") + " sectors " + data.Count + " tree1/tree2/bush/house " + cnt[0] + "/" + cnt[1] + "/" + cnt[2] + "/" + cnt[3]);
            Rebuilds++; RebuildMsSum += ms; if (ms > RebuildMsMax) RebuildMsMax = ms;
        }

        bool InFrustum(Vector3 q)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(q) < -CullRadiusM) return false;
            return true;
        }

        public string Describe()
        {
            return "scatter: instances loaded max " + InstancesLoadedMax + " (tree " + KindCount[0] + ", bush " + KindCount[1] + ", house " + KindCount[2] + ", street tree " + KindCount[3] + " added over the run), drawn max " + InstancesMax + " in " + DrawCallsMax
                + " draw calls (max), " + TrianglesMax + " triangles (max); rebuilds " + Rebuilds + " (sum " + RebuildMsSum.ToString("F1") + " ms, max " + RebuildMsMax.ToString("F2") + " ms); sector placement pump steps n=" + StepCount + " sum " + StepMsSum.ToString("F1")
                + " max " + StepMsMax.ToString("F2") + " ms; add (matrices) sum " + AddMsSum.ToString("F1") + " max " + AddMsMax.ToString("F2") + " ms; prewarm " + PrewarmSectors + " sectors " + PrewarmMs.ToString("F0") + " ms; mask offset " + MaskOffset.ToString("F2") + "; " + DistNote;
        }
    }
}
