using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using WhatIf.Planet;
using WhatIf.Planet.Surface;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-187 / RG-193 / RG-215: GPU-instanced grass tufts within ~82 m of the camera, on natural ground only
    /// (no road / street / verge, no beach, no steep slope, thinner in forest).
    /// RG-215 caches per-sector placement candidates once per sector and submits via Graphics.RenderMeshInstanced
    /// in chunks of 1000, eliminating main-thread CPU BuildMesh vertex-transform spikes while expanding coverage and density.
    /// </summary>
    public sealed class PlanetGrassLayer : IDisposable
    {
        const int Chunk = 1000;
        // RG-225: radius / instance cap come from PlanetGrassQuality (level table), not constants
        public float Radius => PlanetGrassQuality.Current.Radius;
        public int MaxInstances => PlanetGrassQuality.Current.MaxInstances;

        struct GrassCand
        {
            public Vector3 LocalPos;
            public Quaternion LocalRot;
            public float ScaleXZ;
            public float ScaleY;
            public float KeepRand;
            public float MinH;
            public float MaxForest;
            public uint CellSeed;
            public byte Variant;
            public Vector4 Pheno;
        }

        struct CandBlock
        {
            public Vector3 Center;
            public float Radius;
            public int Start;
            public int Count;
        }

        struct SectorCandPack
        {
            public GrassCand[] Cands;
            public CandBlock[] Blocks;
        }

        sealed class SectorCache
        {
            public int FrameId;
            public int StateVer;
            public bool BuiltSeasonal;
            public int Quality;
            public Task<SectorCandPack> BuildTask;
            public GrassCand[] Cands;
            public CandBlock[] Blocks;
        }

        sealed class Bucket
        {
            public Matrix4x4[] Matrices = new Matrix4x4[256];
            public Vector4[] Pheno = new Vector4[256];
            public int Count;
            public readonly MaterialPropertyBlock Mpb = new MaterialPropertyBlock();

            public void Clear() => Count = 0;

            public void Add(in Matrix4x4 m, in Vector4 ph)
            {
                if (Count == Matrices.Length)
                {
                    int next = Matrices.Length * 2;
                    Array.Resize(ref Matrices, next);
                    Array.Resize(ref Pheno, next);
                }
                Matrices[Count] = m;
                Pheno[Count] = ph;
                Count++;
            }
        }

        readonly Mesh fallbackMesh;
        readonly Material mat;
        Material seasonalMat;
        readonly ConditionalWeakTable<SectorMeshData, SectorCache> sectorCaches = new ConditionalWeakTable<SectorMeshData, SectorCache>();
        readonly Vector4[] chunkPheno = new Vector4[Chunk];
        readonly int grassPhenoId = Shader.PropertyToID("_GrassPheno");

        Mesh[] tmplMeshes;
        int tmplCount;
        Bucket[] buckets;
        Texture2D atlasTex, phenoTex;
        Task<PlanetVegetationLoader.PackRaw> loadTask;
        Task<PlanetVegetationSeasonalLoader.SeasonalPackRaw> seasonalTask;
        bool cardsChecked, useCards, useSeasonal;
        int count, logs, lastStateVer = -1, lastQualityVer = -1;
        Vector3 builtAt = new Vector3(1e9f, 0, 0);
        Vector3 lastFwd;
        bool hasLastFwd;
        readonly Plane[] frustumPlanes = new Plane[6];
        int sig = -1;

        public long SeasonalVramBytes { get; private set; }
        public int Instances => count;
        public int Triangles { get; private set; }
        public double BuildMs;
        /// <summary>Tufts submitted within 25 m of the camera by the last Rebuild (placement probe of the grass-shots run).</summary>
        public int NearCount { get; private set; }
        /// <summary>False while a sector candidate build is still running on a worker.</summary>
        public bool Ready { get; private set; }

        public PlanetGrassLayer()
        {
            PlanetSeasonalVegState.InitFromArgs();
            fallbackMesh = BuildTuft();
            Material fbSrc = Resources.Load<Material>("Planet/PlanetGrassMat");
            if (fbSrc != null) mat = new Material(fbSrc) { name = "planet grass" };
            else
            {
                Shader sh = Resources.Load<Shader>("Planet/PlanetGrass");
                mat = new Material(sh) { name = "planet grass", enableInstancing = true };
            }
            SetFallbackTemplates();
            if (PlanetSeasonalVegState.Enabled) seasonalTask = PlanetVegetationSeasonalLoader.BeginLoad();
            else loadTask = PlanetVegetationLoader.BeginLoad();
        }

        void EnsureBuckets(int n)
        {
            if (buckets != null && buckets.Length >= n) return;
            int prev = buckets == null ? 0 : buckets.Length;
            Array.Resize(ref buckets, n);
            for (int i = prev; i < n; i++) buckets[i] = new Bucket();
        }

        void ClearTemplateMeshes()
        {
            if (tmplMeshes == null) return;
            for (int i = 0; i < tmplMeshes.Length; i++)
            {
                if (tmplMeshes[i] != null && tmplMeshes[i] != fallbackMesh)
                    UnityEngine.Object.Destroy(tmplMeshes[i]);
            }
            tmplMeshes = null;
        }

        static Mesh BuildTemplateMesh(Vector3[] pos, Vector2[] uv, Color32[] col, int[] idx, string name)
        {
            var m = new Mesh { name = name };
            m.SetVertices(pos);
            m.SetUVs(0, uv);
            m.SetColors(col);
            m.SetTriangles(idx, 0);
            m.RecalculateBounds();
            m.UploadMeshData(true);
            return m;
        }

        void SetFallbackTemplates()
        {
            ClearTemplateMeshes();
            tmplCount = 1;
            tmplMeshes = new[] { fallbackMesh };
            EnsureBuckets(1);
            mat.SetFloat("_UseTex", 0f);
        }

        void EnsureCards()
        {
            if (cardsChecked) return;
            if (seasonalTask != null)
            {
                if (!seasonalTask.IsCompleted) return;
                cardsChecked = true;
                var sraw = seasonalTask.Result;
                Material sSrc = Resources.Load<Material>("Planet/PlanetGrassSeasonalMat");
                if (sraw.Ok && sSrc != null && sraw.Species != null && sraw.Species.Length > PlanetVegetationSeasonalLoader.MeadowGrass && sraw.Species[PlanetVegetationSeasonalLoader.MeadowGrass] != null)
                {
                    try
                    {
                        var mg = sraw.Species[PlanetVegetationSeasonalLoader.MeadowGrass];
                        atlasTex = PlanetVegetationLoader.LoadCutoutTexture(mg.AlbedoPng, 0.40f, TextureWrapMode.Clamp, "planet_grass_seasonal_alb");
                        phenoTex = PlanetVegetationSeasonalLoader.LoadPhenoTexture(mg.PhenoPng, 0.40f, TextureWrapMode.Clamp, "planet_grass_seasonal_pheno", out long phB);
                        SeasonalVramBytes = (long)(atlasTex.width * atlasTex.height * 4L / 3L) + phB;
                        seasonalMat = new Material(sSrc) { name = "planet grass seasonal" };
                        seasonalMat.SetTexture("_MainTex", atlasTex);
                        seasonalMat.SetTexture("_PhenoMap", phenoTex);

                        int n = mg.Stages.Length;
                        ClearTemplateMeshes();
                        tmplMeshes = new Mesh[n];
                        for (int t = 0; t < n; t++)
                        {
                            var td = mg.Stages[t];
                            tmplMeshes[t] = BuildTemplateMesh(td.Pos, td.Uv, td.Col, td.Indices, "grass_seasonal_" + t);
                        }
                        tmplCount = n;
                        EnsureBuckets(n);
                        useCards = true;
                        useSeasonal = true;
                        sig = -1;
                        return;
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("RG-202 seasonal grass load failed (" + e.Message + "); falling back.");
                    }
                }
                if (loadTask == null) loadTask = PlanetVegetationLoader.BeginLoad();
                cardsChecked = false;
                seasonalTask = null;
                return;
            }

            if (loadTask == null || !loadTask.IsCompleted) return;
            cardsChecked = true;
            var raw = loadTask.Result;
            if (!raw.Ok || raw.Grass == null || raw.Grass.Tufts == null || raw.Grass.Tufts.Length == 0)
            {
                Debug.LogWarning("RG-193 grass cards missing (" + (raw.Error ?? "no grass_medium_02") + "); keeping procedural grass blades.");
                return;
            }
            try
            {
                atlasTex = PlanetVegetationLoader.LoadCutoutTexture(raw.Grass.FoliagePng, 0.42f, TextureWrapMode.Clamp, "planet_grass_atlas");
                int n = raw.Grass.Tufts.Length;
                ClearTemplateMeshes();
                tmplMeshes = new Mesh[n];
                for (int t = 0; t < n; t++)
                {
                    var td = raw.Grass.Tufts[t];
                    tmplMeshes[t] = BuildTemplateMesh(td.Pos, td.Uv, td.Col, td.Indices, "grass_tuft_" + t);
                }
                tmplCount = n;
                EnsureBuckets(n);
                mat.SetTexture("_MainTex", atlasTex);
                mat.SetFloat("_UseTex", 1f);
                useCards = true;
                sig = -1;
            }
            catch (Exception e)
            {
                Debug.LogWarning("RG-193 grass card load failed (" + e.Message + "); keeping procedural grass blades.");
                SetFallbackTemplates();
            }
        }

        // Fallback: 6 thin blades fanned around the tuft centre (single triangles, uv.y = height 0..1)
        static Mesh BuildTuft()
        {
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var col = new List<Color32>(); var idx = new List<int>();
            for (int b = 0; b < 6; b++)
            {
                float a = b * 1.0472f + 0.3f * (b & 1), r = 0.12f + 0.05f * (b % 3), h = 0.40f + 0.16f * ((b * 5) % 4) / 3f, lean = 0.12f + 0.06f * (b % 2), w = 0.045f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)), side = new Vector3(-dir.z, 0, dir.x), bas = dir * r;
                int o = v.Count;
                v.Add(bas - side * w); uv.Add(new Vector2(0, 0)); col.Add(new Color32(255, 255, 255, 0));
                v.Add(bas + side * w); uv.Add(new Vector2(1, 0)); col.Add(new Color32(255, 255, 255, 0));
                v.Add(bas + dir * lean + Vector3.up * h); uv.Add(new Vector2(0.5f, 1)); col.Add(new Color32(255, 255, 255, 255));
                idx.Add(o); idx.Add(o + 1); idx.Add(o + 2);
            }
            var m = new Mesh { name = "grass tuft" }; m.SetVertices(v); m.SetUVs(0, uv); m.SetColors(col); m.SetTriangles(idx, 0); m.RecalculateBounds(); return m;
        }

        static uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352dU; x ^= x >> 15; x *= 0x846ca68bU; x ^= x >> 16; return x; }

        /// <summary>Call once per frame after the sectors were synced. sig changes whenever the sector set / frame changed.</summary>
        internal void Update(Vector3 cam, Dictionary<WhatIf.Planet.SectorId, PObj> sectors, int signature, bool shadowsOff = true)
        {
            EnsureCards();
            if (lastQualityVer != PlanetGrassQuality.Version)
            {
                lastQualityVer = PlanetGrassQuality.Version;
                ApplyQualityMaterial(mat);
                if (seasonalMat != null) ApplyQualityMaterial(seasonalMat);
                sig = -1;
            }
            bool stateChanged = useSeasonal && lastStateVer != PlanetSeasonalVegState.Version;
            if (stateChanged)
            {
                lastStateVer = PlanetSeasonalVegState.Version;
                bool manualOver = !PlanetSeasonalVegState.GrowthAuto || !PlanetSeasonalVegState.SeasonAuto;
                if (seasonalMat != null)
                {
                    float g = PlanetSeasonalVegState.GrowthAuto ? 1f : PlanetSeasonalVegState.GrowthOverride;
                    float s = PlanetSeasonalVegState.SeasonAuto ? 3f : PlanetSeasonalVegState.SeasonOverride;
                    seasonalMat.SetVector("_VegOverride", new Vector4(g, s, 0f, manualOver ? 1f : 0f));
                }
                if (!manualOver) sig = -1;
            }
            if (target == null)
            {
                Camera c = Camera.main;
                if (c == null && Camera.allCamerasCount > 0) c = Camera.allCameras[0];
                if (c != null) SetCamera(c);
            }
            Vector3 camFwd = target != null ? target.transform.forward : Vector3.forward;
            bool turned = target != null && (!hasLastFwd || Vector3.Dot(lastFwd, camFwd) < 0.9848f);
            if (signature != sig || (cam - builtAt).sqrMagnitude > 25f || turned)
            {
                builtAt = cam;
                if (target != null) { lastFwd = camFwd; hasLastFwd = true; }
                sig = signature;
                Rebuild(cam, sectors);
            }
            camPos = cam;
        }

        static void ApplyQualityMaterial(Material m)
        {
            var q = PlanetGrassQuality.Current;
            m.SetFloat("_Fade0", q.Fade0);
            m.SetFloat("_Fade1", q.Fade1);
            if (m.HasProperty("_ColVar")) m.SetFloat("_ColVar", q.ColorVar);
        }

        Vector3 camPos; Camera target; bool hooked;
        public void SetCamera(Camera c) { target = c; if (!hooked) { RenderPipelineManager.beginCameraRendering += OnBegin; hooked = true; } }

        void OnBegin(ScriptableRenderContext ctx, Camera c)
        {
            if (c != target || c == null || count == 0 || tmplMeshes == null || !PlanetGrassQuality.DrawOn) return;
            Material activeMat = (useSeasonal && seasonalMat != null) ? seasonalMat : mat;
            var worldBounds = new Bounds(builtAt, Vector3.one * (2f * Radius + 80f));
            for (int t = 0; t < tmplCount; t++)
            {
                Bucket b = buckets[t];
                int n = b.Count;
                if (n == 0) continue;
                Mesh mesh = tmplMeshes[t];
                if (mesh == null) continue;
                var rp = new RenderParams(activeMat)
                {
                    worldBounds = worldBounds,
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = false,
                    matProps = useSeasonal ? b.Mpb : null
                };
                for (int o = 0; o < n; o += Chunk)
                {
                    int k = Math.Min(Chunk, n - o);
                    if (useSeasonal)
                    {
                        Array.Copy(b.Pheno, o, chunkPheno, 0, k);
                        b.Mpb.SetVectorArray(grassPhenoId, chunkPheno);
                    }
                    Graphics.RenderMeshInstanced(rp, mesh, 0, b.Matrices, k, o);
                }
            }
        }

        readonly List<(float distSq, PObj p, SectorCache cache)> nearSectors = new List<(float, PObj, SectorCache)>(16);

        SectorCache GetOrBuildSectorCache(SectorMeshData d, PlanetGround.Extra ex, out bool pending)
        {
            pending = false;
            var cache = sectorCaches.GetValue(d, _ => new SectorCache());
            if (cache.BuildTask == null && cache.Cands != null && cache.FrameId == d.FrameId && cache.BuiltSeasonal == useSeasonal && cache.Quality == PlanetGrassQuality.Level.GetHashCode())
            {
                if (useSeasonal && cache.StateVer != PlanetSeasonalVegState.Version)
                    UpdateCachePhenology(cache);
                return cache;
            }

            if (cache.BuildTask != null)
            {
                if (!cache.BuildTask.IsCompleted) { pending = true; return cache.Cands != null ? cache : null; }   // keep drawing the previous candidates while the worker builds the new level
                var pack = cache.BuildTask.Result;
                cache.BuildTask = null;
                if (cache.Quality != PlanetGrassQuality.Level.GetHashCode() || cache.BuiltSeasonal != useSeasonal || cache.FrameId != d.FrameId)
                {
                    cache.Cands = null; // level / mode / frame changed while the worker ran: rebuild
                    return GetOrBuildSectorCache(d, ex, out pending);
                }
                cache.Cands = pack.Cands;
                cache.Blocks = pack.Blocks;
                if (useSeasonal && cache.StateVer != PlanetSeasonalVegState.Version)
                    UpdateCachePhenology(cache);
                return cache;
            }

            // Capture immutable-while-emitted references and build on a worker thread (0 ms main-thread spike)
            int frameId = d.FrameId;
            bool seasonal = useSeasonal;
            int stateVer = PlanetSeasonalVegState.Version;
            int tmpls = tmplCount;
            float yearPhase = PlanetSeasonalVegState.YearPhase;
            float axialTilt = PlanetSeasonalVegState.AxialTiltDeg;
            bool growthAuto = PlanetSeasonalVegState.GrowthAuto;
            bool seasonAuto = PlanetSeasonalVegState.SeasonAuto;
            float growthOver = PlanetSeasonalVegState.GrowthOverride;
            float seasonOver = PlanetSeasonalVegState.SeasonOverride;
            var id = d.Id;
            var vt = d.Verts;
            var g = ex.G;
            var eff = ex.Eff;

            if (cache.FrameId != frameId || cache.BuiltSeasonal != seasonal) cache.Cands = null;   // other frame / mode: the old candidates are invalid; a pure level change keeps them until the worker is done
            cache.FrameId = frameId;
            cache.StateVer = stateVer;
            cache.BuiltSeasonal = seasonal;
            cache.Quality = PlanetGrassQuality.Level.GetHashCode();
            var qp = PlanetGrassQuality.Current;
            cache.BuildTask = Task.Run(() => BuildSectorCands(id, vt, g, eff, seasonal, tmpls, yearPhase, axialTilt, growthAuto, seasonAuto, growthOver, seasonOver, qp));
            pending = true;
            return null;
        }

        static SectorCandPack BuildSectorCands(
            SectorId id, PVert[] vt, PGround[] g, float[] eff,
            bool seasonal, int tmpls, float yearPhase, float axialTilt,
            bool growthAuto, bool seasonAuto, float growthOver, float seasonOver, PlanetGrassQuality.Params gq)
        {
            int perCell = gq.PerCell;
            uint faceSeed = (uint)id.Face + 1u;
            const int V = SectorMeshData.V;
            var list = new List<GrassCand>(4096);
            var blocks = new List<CandBlock>(64);

            // Sample phenology per 8x8 cell block (64x fewer PlanetPhenology.Sample calls) + record block sphere for fast Rebuild culling
            for (int bj = 0; bj < V - 1; bj += 8)
                for (int bi = 0; bi < V - 1; bi += 8)
                {
                    int bIdx = bj * V + bi;
                    PhenologySample blockPh = default;
                    if (seasonal)
                    {
                        uint bSeed = Hash((uint)(id.Col * 73856093) ^ (uint)(id.Row * 19349663) ^ (uint)(id.Face * 83492791) ^ (uint)(bIdx * 2654435761u));
                        var surf = new SurfaceSample { HeightM = g[bIdx].h, Forest = g[bIdx].forest, Biome = Biome.Temperate };
                        blockPh = PlanetPhenology.Sample(new Vec3(0, 0.5, 0.866), in surf, yearPhase, axialTilt, bSeed);
                    }

                    int blkStart = list.Count;
                    Vector3 bMin = new Vector3(1e9f, 1e9f, 1e9f);
                    Vector3 bMax = new Vector3(-1e9f, -1e9f, -1e9f);

                    int jEnd = Math.Min(V - 1, bj + 8);
                    int iEnd = Math.Min(V - 1, bi + 8);
                    for (int j = bj; j < jEnd; j++)
                        for (int i = bi; i < iEnd; i++)
                        {
                            int a = j * V + i, b = a + 1, cc = a + V, dd = cc + 1;
                            float minEff = 1e9f, maxForest = 0, minH = 1e9f, minNy = 1;
                            for (int q = 0; q < 4; q++)
                            {
                                int n = q == 0 ? a : (q == 1 ? b : (q == 2 ? cc : dd));
                                minEff = Mathf.Min(minEff, eff[n]);
                                maxForest = Mathf.Max(maxForest, g[n].forest);
                                minH = Mathf.Min(minH, g[n].h);
                                minNy = Mathf.Min(minNy, vt[n].nrm.y);
                            }
                            if (minEff < 2.2f || minH < 2.5f || minNy < 0.8f) continue;

                            float dens = Mathf.Lerp(1f, 0.20f, maxForest);

                            // RG-225: patchy density / height from low-frequency noise on the global cell grid (bare vs lush meadow),
                            // thinner and shorter on slopes and towards the road verge (Eff 2.2 .. 6 m), shorter / sparser in forest
                            float nu = g[a].u, nv = g[a].v;
                            float nD = PlanetGrassQuality.Noise2(nu * 0.045f, nv * 0.045f, faceSeed);
                            float nH = PlanetGrassQuality.Noise2(nu * 0.11f + 17f, nv * 0.11f - 9f, faceSeed + 7u);
                            float verge = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((minEff - 2.2f) / 3.8f));
                            float slope = Mathf.Clamp01((minNy - 0.8f) / 0.2f);
                            dens *= Mathf.Lerp(1f, Mathf.SmoothStep(0.10f, 0.80f, nD), gq.DensityPatch);
                            dens *= Mathf.Lerp(0.35f, 1f, verge) * Mathf.Lerp(0.55f, 1f, slope);
                            float hMul = Mathf.Lerp(1f, 0.45f + 1.10f * nH, gq.HeightPatch);
                            if (gq.TallBand > 0f)
                            {
                                // belts of tall tufts (low-frequency noise > 0.62), like the variable growth of the trees
                                float nT = PlanetGrassQuality.Noise2(nu * 0.028f - 31f, nv * 0.028f + 5f, faceSeed + 13u);
                                hMul *= 1f + gq.TallBand * Mathf.SmoothStep(0.58f, 0.70f, nT);
                            }
                            hMul *= Mathf.Lerp(0.6f, 1f, verge) * Mathf.Lerp(0.75f, 1f, slope) * Mathf.Lerp(1f, 0.80f, maxForest);
                            uint seed = Hash((uint)(id.Col * 73856093) ^ (uint)(id.Row * 19349663) ^ (uint)(id.Face * 83492791) ^ (uint)(a * 2654435761u));

                            for (int k = 0; k < perCell; k++)
                            {
                                seed = Hash(seed + 0x9e3779b9u); float fx = (seed & 0xffff) / 65535f;
                                seed = Hash(seed + 0x9e3779b9u); float fy = (seed & 0xffff) / 65535f;
                                seed = Hash(seed + 0x9e3779b9u); float fr = (seed & 0xffff) / 65535f;
                                if (fr > dens) continue;

                                Vector3 pl = Vector3.Lerp(Vector3.Lerp(vt[a].pos, vt[b].pos, fx), Vector3.Lerp(vt[cc].pos, vt[dd].pos, fx), fy);
                                bMin = Vector3.Min(bMin, pl);
                                bMax = Vector3.Max(bMax, pl);
                                float yaw = ((seed >> 16) & 0xffff) / 65535f * 360f;
                                float keepRand = ((seed >> 8) & 0xff) / 255f;
                                float scaleXZ = Mathf.Lerp(gq.ScaleXZMin, gq.ScaleXZMax, ((seed >> 4) & 0x0f) / 15f);
                                float scaleY = Mathf.Lerp(gq.ScaleYMin, gq.ScaleYMax, (seed & 0x0f) / 15f) * hMul;

                                byte variant;
                                Vector4 ph;
                                if (seasonal)
                                {
                                    float gEff = growthAuto ? Mathf.Clamp(blockPh.Growth * (0.85f + 0.30f * ((seed & 0xff) / 255f)), 0.15f, 1.0f) : growthOver;
                                    float sEff = seasonAuto ? blockPh.Season : seasonOver;
                                    float cPhase = ((seed >> 24) & 0xff) / 255f;
                                    ph = new Vector4(gEff, sEff, blockPh.WinterSnowFactor, cPhase);
                                    variant = (byte)Mathf.Clamp(Mathf.RoundToInt(gEff * (tmpls - 1)), 0, tmpls - 1);
                                }
                                else
                                {
                                    ph = new Vector4(1f, 3f, 0f, 0.5f);
                                    variant = (byte)(((seed >> 8) & 0xff) % tmpls);
                                }

                                list.Add(new GrassCand
                                {
                                    LocalPos = pl,
                                    LocalRot = Quaternion.Euler(0f, yaw, 0f),
                                    ScaleXZ = scaleXZ,
                                    ScaleY = scaleY,
                                    KeepRand = keepRand,
                                    MinH = minH,
                                    MaxForest = maxForest,
                                    CellSeed = seed,
                                    Variant = variant,
                                    Pheno = ph
                                });
                            }
                        }

                    int blkCount = list.Count - blkStart;
                    if (blkCount > 0)
                    {
                        Vector3 center = (bMin + bMax) * 0.5f;
                        float rad = (bMax - bMin).magnitude * 0.5f + 1.0f;
                        blocks.Add(new CandBlock { Center = center, Radius = rad, Start = blkStart, Count = blkCount });
                    }
                }
            return new SectorCandPack { Cands = list.ToArray(), Blocks = blocks.ToArray() };
        }

        void UpdateCachePhenology(SectorCache cache)
        {
            var cands = cache.Cands;
            uint lastCell = 0;
            PhenologySample cellPh = default;
            for (int i = 0; i < cands.Length; i++)
            {
                ref var c = ref cands[i];
                if (i == 0 || c.MinH != cands[i - 1].MinH || c.MaxForest != cands[i - 1].MaxForest)
                {
                    lastCell = c.CellSeed;
                    var surf = new SurfaceSample { HeightM = c.MinH, Forest = c.MaxForest, Biome = Biome.Temperate };
                    cellPh = PlanetPhenology.Sample(new Vec3(0, 0.5, 0.866), in surf, PlanetSeasonalVegState.YearPhase, PlanetSeasonalVegState.AxialTiltDeg, lastCell);
                }
                float gEff = PlanetSeasonalVegState.GrowthAuto ? Mathf.Clamp(cellPh.Growth * (0.85f + 0.30f * ((c.CellSeed & 0xff) / 255f)), 0.15f, 1.0f) : PlanetSeasonalVegState.GrowthOverride;
                float sEff = PlanetSeasonalVegState.SeasonAuto ? cellPh.Season : PlanetSeasonalVegState.SeasonOverride;
                c.Pheno = new Vector4(gEff, sEff, cellPh.WinterSnowFactor, c.Pheno.w);
                c.Variant = (byte)Mathf.Clamp(Mathf.RoundToInt(gEff * (tmplCount - 1)), 0, tmplCount - 1);
            }
            cache.StateVer = PlanetSeasonalVegState.Version;
        }

        void Rebuild(Vector3 cam, Dictionary<WhatIf.Planet.SectorId, PObj> sectors)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            count = 0;
            NearCount = 0;
            Triangles = 0;
            EnsureBuckets(tmplCount);
            for (int t = 0; t < tmplCount; t++) buckets[t].Clear();

            bool anyPending = false;
            nearSectors.Clear();
            foreach (var kv in sectors)
            {
                PObj p = kv.Value;
                SectorMeshData d = p.Data;
                if (d == null || !d.Emitted) continue;
                var ex = PlanetGround.Of(d);
                if (ex == null) continue;

                Vector3 c = p.Go.transform.TransformPoint(p.Mesh.bounds.center);
                float maxSqr = p.Mesh.bounds.extents.magnitude + Radius;
                float secDistSq = (c - cam).sqrMagnitude;
                if (secDistSq > maxSqr * maxSqr) continue;

                SectorCache cache = GetOrBuildSectorCache(d, ex, out bool pending);
                if (pending) anyPending = true;
                if (cache == null || cache.Cands == null) continue;
                nearSectors.Add((secDistSq, p, cache));
            }
            if (nearSectors.Count > 1) nearSectors.Sort((a, b) => a.distSq.CompareTo(b.distSq));

            bool hasFrustum = target != null;
            if (hasFrustum) GeometryUtility.CalculateFrustumPlanes(target, frustumPlanes);

            float radius = Radius;
            int maxInst = MaxInstances;
            float r2 = radius * radius;
            float nearM = PlanetGrassQuality.Current.NearM, farKeep = PlanetGrassQuality.Current.FarKeep;
            const float nearUnculledSq = 144f; // 12 m unculled radius around camera
            for (int s = 0; s < nearSectors.Count; s++)
            {
                PObj p = nearSectors[s].p;
                SectorCache cache = nearSectors[s].cache;
                GrassCand[] cands = cache.Cands;
                CandBlock[] blocks = cache.Blocks;
                Matrix4x4 secMat = p.Go.transform.localToWorldMatrix;
                Quaternion secRot = p.Go.transform.rotation;

                for (int b = 0; b < blocks.Length; b++)
                {
                    ref readonly var blk = ref blocks[b];
                    Vector3 wpBlk = secMat.MultiplyPoint3x4(blk.Center);
                    float maxBlk = radius + blk.Radius;
                    float blkDistSq = (wpBlk - cam).sqrMagnitude;
                    if (blkDistSq > maxBlk * maxBlk) continue;
                    if (hasFrustum && blkDistSq > (12f + blk.Radius) * (12f + blk.Radius))
                    {
                        float padRad = blk.Radius + 2f;
                        bool outside = false;
                        for (int pi = 0; pi < 6; pi++)
                        {
                            if (frustumPlanes[pi].GetDistanceToPoint(wpBlk) < -padRad) { outside = true; break; }
                        }
                        if (outside) continue;
                    }

                    int end = blk.Start + blk.Count;
                    for (int i = blk.Start; i < end; i++)
                    {
                        ref readonly var cand = ref cands[i];
                        Vector3 wp = secMat.MultiplyPoint3x4(cand.LocalPos);
                        float ddx = wp.x - cam.x, ddy = wp.y - cam.y, ddz = wp.z - cam.z;
                        float distSq = ddx * ddx + ddy * ddy + ddz * ddz;
                        if (distSq > r2) continue;
                        if (hasFrustum && distSq > nearUnculledSq)
                        {
                            bool outside = false;
                            for (int pi = 0; pi < 6; pi++)
                            {
                                if (frustumPlanes[pi].GetDistanceToPoint(wp) < -2.0f) { outside = true; break; }
                            }
                            if (outside) continue;
                        }

                        float dist = Mathf.Sqrt(distSq);
                        float tDist = dist / radius;
                        // two density bands: full inside NearM, FarKeep beyond (a short ramp avoids a visible ring)
                        float keep = dist <= nearM ? 1f : Mathf.Lerp(1f, farKeep, Mathf.Clamp01((dist - nearM) / 6f));
                        if (cand.KeepRand > keep) continue;

                        float widen = Mathf.Lerp(1.0f, 1.75f, tDist);
                        Vector3 sc = new Vector3(cand.ScaleXZ * widen, cand.ScaleY, cand.ScaleXZ * widen);
                        Matrix4x4 m = Matrix4x4.TRS(wp, secRot * cand.LocalRot, sc);
                        buckets[cand.Variant].Add(in m, in cand.Pheno);
                        count++;
                        if (distSq < 625f) NearCount++;
                        if (count >= maxInst) goto done;
                    }
                }
            }

        done:
            Ready = !anyPending;
            if (anyPending) sig = -1; // retry next frame when worker cache finishes
            if (tmplMeshes != null)
            {
                int tris = 0;
                for (int t = 0; t < tmplCount; t++)
                {
                    if (buckets[t].Count > 0 && tmplMeshes[t] != null)
                        tris += buckets[t].Count * (int)(tmplMeshes[t].GetIndexCount(0) / 3);
                }
                Triangles = tris;
            }
            BuildMs = sw.Elapsed.TotalMilliseconds;
            if (logs++ < 40) Debug.Log("RG-215 grass instanced (" + (useCards ? "cards" : "fallback") + "): " + count + " tufts, " + BuildMs.ToString("F2") + " ms, sectors " + sectors.Count);
        }

        public void Dispose()
        {
            if (hooked) { RenderPipelineManager.beginCameraRendering -= OnBegin; hooked = false; }
            ClearTemplateMeshes();
            UnityEngine.Object.Destroy(fallbackMesh);
            UnityEngine.Object.Destroy(mat);
            if (seasonalMat != null) UnityEngine.Object.Destroy(seasonalMat);
            if (atlasTex != null) UnityEngine.Object.Destroy(atlasTex);
            if (phenoTex != null) UnityEngine.Object.Destroy(phenoTex);
        }
    }
}
