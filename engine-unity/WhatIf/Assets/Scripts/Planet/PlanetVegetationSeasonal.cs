using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using NightRacer.StreamingRuntime;
using UnityEngine;
using UnityEngine.Rendering;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-202: shared runtime configuration and interactive preview state for seasonal vegetation.
    /// Supports Planetary Auto mode (PlanetPhenology) and Interactive Preview mode (CLI flags + HUD sliders).
    /// </summary>
    public static class PlanetSeasonalVegState
    {
        public static bool Enabled;
        public static bool GrowthAuto = true;
        public static bool SeasonAuto = true;
        public static float GrowthOverride = 1.0f;
        public static float SeasonOverride = 2.35f;
        public static float YearPhase = 0.35f;
        public static float AxialTiltDeg = 23.44f;
        public static int Version = 1;
        static bool initialized;

        public static void InitFromArgs()
        {
            if (initialized) return;
            initialized = true;
            bool hasDir = !string.IsNullOrEmpty(PlanetVegetationSeasonalLoader.FindSeasonalDir());
            Enabled = hasDir;

            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                string k = args[i], v = args[i + 1];
                if (k == "--veg-seasonal")
                {
                    Enabled = (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) && hasDir;
                }
                else if (k == "--veg-growth")
                {
                    if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase)) { GrowthAuto = true; }
                    else if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float g))
                    {
                        GrowthAuto = false;
                        GrowthOverride = Mathf.Clamp01(g);
                    }
                }
                else if (k == "--veg-season")
                {
                    if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase)) { SeasonAuto = true; }
                    else if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float s))
                    {
                        SeasonAuto = false;
                        SeasonOverride = WrapSeason(s);
                    }
                }
                else if (k == "--veg-year-day")
                {
                    if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float d))
                        YearPhase = Wrap01(d / 365.0f);
                }
                else if (k == "--veg-year-phase")
                {
                    if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float p))
                        YearPhase = Wrap01(p);
                }
            }
            Version++;
        }

        public static void SetGrowthManual(float g) { GrowthAuto = false; GrowthOverride = Mathf.Clamp01(g); Version++; }
        public static void SetSeasonManual(float s) { SeasonAuto = false; SeasonOverride = WrapSeason(s); Version++; }
        public static void SetAuto(bool growthAuto, bool seasonAuto) { GrowthAuto = growthAuto; SeasonAuto = seasonAuto; Version++; }
        public static void SetYearPhase(float p) { YearPhase = Wrap01(p); Version++; }

        public static string SeasonStageName(float s)
        {
            float w = WrapSeason(s);
            if (w < 0.85f || w >= 4.85f) return "Bare";
            if (w < 1.85f) return "Buds";
            if (w < 2.85f) return "Blossoms";
            if (w < 3.95f) return "Fruits";
            return "Autumn";
        }

        static float Wrap01(float v) { float r = v - Mathf.Floor(v); return r < 0f ? r + 1f : r; }
        static float WrapSeason(float s) { float r = s - 5f * Mathf.Floor(s * 0.2f); return (r < 0f || r >= 5f) ? 0f : r; }
    }

    /// <summary>
    /// RG-202: GPU-instanced continuous Growth (0..1) + 5-Stage Season (0..5) vegetation renderer.
    /// Wraps RG-200 multi-stage NRM1 meshes, _pheno atlases, and RG-201 PlanetPhenology.Sample with zero per-frame GC allocations.
    /// </summary>
    public sealed class PlanetVegetationSeasonal : IDisposable
    {
        public const int TreeSpeciesCount = 4; // PineConifer, OakDeciduous, CherryBlossom, BerryShrub
        public const int MaxStages = 4;
        public const int BucketsPerSpecies = MaxStages * 2 + 2; // 4 stages x 2 dither flips + Lod1 + Impostor
        public const float GrowthCrossFadeBand = 0.12f;
        const int Chunk = 1000;
        const float RebuildMoveM = PlanetVegetation.RebuildMoveM;
        const float RebuildTurnDeg = PlanetVegetation.RebuildTurnDeg;
        const float WidenDeg = PlanetVegetation.WidenDeg;
        const float CullRadiusM = PlanetVegetation.CullRadiusM;
        const float SwapBandFrac = PlanetVegetation.SwapBandFrac;
        const float FarFadeFrac = PlanetVegetation.FarFadeFrac;

        struct DistSpec { public float Lod0M, Lod1M, FarM; public bool CastShadows, HasImpostor; }
        static readonly DistSpec[] MaxDists =
        {
            new DistSpec { Lod0M = 36f, Lod1M = 90f,  FarM = 600f, CastShadows = true,  HasImpostor = true }, // pine_conifer
            new DistSpec { Lod0M = 28f, Lod1M = 85f,  FarM = 550f, CastShadows = true,  HasImpostor = true }, // oak_deciduous
            new DistSpec { Lod0M = 32f, Lod1M = 85f,  FarM = 550f, CastShadows = true,  HasImpostor = true }, // cherry_blossom
            new DistSpec { Lod0M = 24f, Lod1M = 0f,   FarM = 55f,  CastShadows = false, HasImpostor = true }, // berry_shrub
        };
        static readonly DistSpec[] LowDists =
        {
            new DistSpec { Lod0M = 24f, Lod1M = 75f, FarM = 260f, CastShadows = false, HasImpostor = true }, // pine_conifer
            new DistSpec { Lod0M = 24f, Lod1M = 75f, FarM = 250f, CastShadows = false, HasImpostor = true }, // oak_deciduous
            new DistSpec { Lod0M = 24f, Lod1M = 75f, FarM = 250f, CastShadows = false, HasImpostor = true }, // cherry_blossom
            new DistSpec { Lod0M = 16f, Lod1M = 0f,  FarM = 36f,  CastShadows = false, HasImpostor = true }, // berry_shrub
        };
        static readonly Color[] SpeciesTints =
        {
            new Color(0.84f, 0.88f, 0.82f, 1f), // pine_conifer
            new Color(0.90f, 0.92f, 0.86f, 1f), // oak_deciduous
            new Color(0.94f, 0.92f, 0.90f, 1f), // cherry_blossom
            new Color(0.90f, 0.92f, 0.86f, 1f), // berry_shrub
        };

        static DistSpec[] activeDists = LowDists;
        static float maxDist = 260f;
        public static string DistNote = "low";

        public static void ConfigureDistances(string preset)
        {
            bool low = string.IsNullOrEmpty(preset) || preset.ToLowerInvariant().Contains("low");
            activeDists = low ? LowDists : MaxDists;
            float mx = 0f;
            for (int i = 0; i < activeDists.Length; i++) if (activeDists[i].FarM > mx) mx = activeDists[i].FarM;
            maxDist = mx;
            DistNote = (low ? "low" : preset) + " (pine " + activeDists[0].Lod0M + "/" + activeDists[0].Lod1M + "/" + activeDists[0].FarM + " m)";
        }

        sealed class Bucket
        {
            public Matrix4x4[] Matrices = new Matrix4x4[Chunk];
            public Vector4[] Params = new Vector4[Chunk];
            public int Count;
            public readonly MaterialPropertyBlock Mpb = new MaterialPropertyBlock();
            public void Push(in Matrix4x4 m, in Vector4 vp)
            {
                if (Count == Matrices.Length)
                {
                    int nl = Matrices.Length * 2;
                    Array.Resize(ref Matrices, nl);
                    Array.Resize(ref Params, nl);
                }
                Matrices[Count] = m;
                Params[Count] = vp;
                Count++;
            }
        }

        sealed class SectorData
        {
            public Matrix4x4[] M;
            public byte[] Rg193Species;
            public Vector3[] P;
            public PVec3[] Dirs;
            public SurfaceSample[] Surfs;
            public ulong[] Seeds;
            public Bounds B;
            public int N;
        }

        readonly Dictionary<SectorId, SectorData> data = new Dictionary<SectorId, SectorData>();
        readonly Bucket[] buckets = new Bucket[TreeSpeciesCount * BucketsPerSpecies];
        readonly Vector4[] chunkParams = new Vector4[Chunk];
        readonly Plane[] planes = new Plane[6];
        readonly int vegParamsId = Shader.PropertyToID("_VegParams");

        Task<PlanetVegetationSeasonalLoader.SeasonalPackRaw> loadTask;
        PlanetVegetationSeasonalLoader.SeasonalSpeciesGpu[] speciesGpu;
        bool ready, failed;
        double gpuBuildMs;
        public long SeasonalVramBytes { get; private set; }

        bool dirty = true;
        int lastStateVer = -1;
        Vector3 lastPos;
        Quaternion lastRot = Quaternion.identity;
        bool haveLast;
        Camera target;
        bool hooked;

        public int Rebuilds, DrawCallsLast, DrawCallsMax, InstancesLast, InstancesMax, TrianglesLast, TrianglesMax, LoadedInstances, LoadedInstancesMax;
        public double RebuildMsSum, RebuildMsMax, ReadMs;
        public readonly int[] SpeciesTotals = new int[TreeSpeciesCount];
        public string StatusNote = "loading";

        public PlanetVegetationSeasonal()
        {
            PlanetSeasonalVegState.InitFromArgs();
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new Bucket();
            loadTask = PlanetVegetationSeasonalLoader.BeginLoad();
            ApplyFadeBlocks();
        }

        void ApplyFadeBlocks()
        {
            for (int s = 0; s < TreeSpeciesCount; s++)
            {
                DistSpec d = activeDists[s];
                int bBase = s * BucketsPerSpecies;
                bool hasLod1 = d.Lod1M > 0f;
                float hw0 = SwapBandFrac * d.Lod0M * 0.5f;
                Vector4 nearFade = hasLod1
                    ? new Vector4(-1f, -0.5f, d.Lod0M - hw0, d.Lod0M + hw0)
                    : new Vector4(-1f, -0.5f, d.Lod0M - hw0, d.Lod0M + hw0);

                for (int st = 0; st < MaxStages; st++)
                {
                    buckets[bBase + st * 2].Mpb.SetVector("_Fade", nearFade);
                    buckets[bBase + st * 2].Mpb.SetFloat("_Flip", 0f);
                    buckets[bBase + st * 2 + 1].Mpb.SetVector("_Fade", nearFade);
                    buckets[bBase + st * 2 + 1].Mpb.SetFloat("_Flip", 1f);
                }

                int bLod1 = bBase + MaxStages * 2;
                int bImp = bBase + MaxStages * 2 + 1;
                if (hasLod1)
                {
                    float hw1 = SwapBandFrac * d.Lod1M * 0.5f;
                    buckets[bLod1].Mpb.SetVector("_Fade", new Vector4(d.Lod0M - hw0, d.Lod0M + hw0, d.Lod1M - hw1, d.Lod1M + hw1));
                    buckets[bLod1].Mpb.SetFloat("_Flip", 1f);
                    buckets[bImp].Mpb.SetVector("_Fade", new Vector4(d.Lod1M - hw1, d.Lod1M + hw1, d.FarM * (1f - FarFadeFrac), d.FarM));
                    buckets[bImp].Mpb.SetFloat("_Flip", 0f);
                }
                else
                {
                    buckets[bImp].Mpb.SetVector("_Fade", new Vector4(d.Lod0M - hw0, d.Lod0M + hw0, d.FarM * (1f - FarFadeFrac), d.FarM));
                    buckets[bImp].Mpb.SetFloat("_Flip", 1f);
                }
            }
        }

        void EnsureReady()
        {
            if (ready) return;
            if (loadTask == null || !loadTask.IsCompleted) return;
            var raw = loadTask.Result;
            ReadMs = raw.ReadMs;
            if (!raw.Ok)
            {
                failed = true; ready = true;
                StatusNote = "RG-202 seasonal assets missing (" + raw.Error + ")";
                UnityEngine.Debug.LogWarning(StatusNote);
                return;
            }

            Material folSrc = Resources.Load<Material>("Planet/PlanetFoliageSeasonalMat");
            Material barkSrc = Resources.Load<Material>("Planet/PlanetFoliageSeasonalBarkMat");
            Material impSrc = Resources.Load<Material>("Planet/PlanetFoliageSeasonalImpostorMat");
            if (folSrc == null || barkSrc == null || impSrc == null)
            {
                failed = true; ready = true;
                StatusNote = "RG-202 seasonal materials missing from Resources/Planet/";
                UnityEngine.Debug.LogError(StatusNote);
                return;
            }

            var sw = Stopwatch.StartNew();
            try
            {
                long vram = 0;
                speciesGpu = new PlanetVegetationSeasonalLoader.SeasonalSpeciesGpu[TreeSpeciesCount];
                for (int s = 0; s < TreeSpeciesCount; s++)
                {
                    var r = raw.Species[s];
                    bool isEvergreen = s == PlanetVegetationSeasonalLoader.PineConifer;
                    var g = new PlanetVegetationSeasonalLoader.SeasonalSpeciesGpu
                    {
                        Id = r.Id,
                        Sidecar = r.Sidecar,
                        IsEvergreen = isEvergreen,
                        StageCount = r.Stages.Length,
                        StageGrowths = r.StageGrowths,
                        StageMeshes = new Mesh[r.Stages.Length],
                        StageSlots = new int[r.Stages.Length][],
                        StageFoliageMats0 = new Material[r.Stages.Length],
                        StageFoliageMats1 = new Material[r.Stages.Length],
                        StageBarkMats0 = new Material[r.Stages.Length],
                        StageBarkMats1 = new Material[r.Stages.Length],
                        HasImpostor = r.Impostor != null && r.ImpAlbedoPng != null && r.ImpPhenoPng != null,
                    };

                    g.AlbedoTex = PlanetVegetationLoader.LoadCutoutTexture(r.AlbedoPng, 0.45f, TextureWrapMode.Clamp, r.Id + "_fol_alb");
                    vram += (long)(g.AlbedoTex.width * g.AlbedoTex.height * 4L / 3L);
                    g.NormalTex = PlanetVegetationSeasonalLoader.LoadLinearTexture(r.NormalPng, TextureWrapMode.Clamp, r.Id + "_fol_nrm", out long nrmB);
                    vram += nrmB;
                    g.PhenoTex = PlanetVegetationSeasonalLoader.LoadPhenoTexture(r.PhenoPng, 0.45f, TextureWrapMode.Clamp, r.Id + "_fol_pheno", out long phB);
                    vram += phB;

                    if (r.BarkPng != null)
                    {
                        g.BarkTex = PlanetVegetationLoader.LoadOpaqueTexture(r.BarkPng, TextureWrapMode.Repeat, r.Id + "_bark");
                        vram += (long)(g.BarkTex.width * g.BarkTex.height * 4L / 3L);
                    }

                    for (int st = 0; st < r.Stages.Length; st++)
                    {
                        g.StageMeshes[st] = r.Stages[st].ToUnityMesh(r.Id + "_g" + st);
                        g.StageSlots[st] = ExtractSlots(r.Stages[st]);

                        for (int flip = 0; flip < 2; flip++)
                        {
                            var fm = new Material(folSrc) { name = r.Id + "_g" + st + "_fol_" + flip, enableInstancing = true };
                            fm.SetTexture("_MainTex", g.AlbedoTex);
                            fm.SetTexture("_BumpMap", g.NormalTex);
                            fm.SetTexture("_PhenoMap", g.PhenoTex);
                            fm.SetColor("_Tint", SpeciesTints[s]);
                            fm.SetFloat("_Evergreen", isEvergreen ? 1f : 0f);
                            fm.SetFloat("_StageGrowth", r.StageGrowths[st]);
                            fm.SetFloat("_Flip", flip);
                            if (s == PlanetVegetationSeasonalLoader.BerryShrub) fm.SetFloat("_WindAmp", 0.03f);
                            if (flip == 0) g.StageFoliageMats0[st] = fm; else g.StageFoliageMats1[st] = fm;

                            if (g.BarkTex != null)
                            {
                                var bm = new Material(barkSrc) { name = r.Id + "_g" + st + "_bark_" + flip, enableInstancing = true };
                                bm.SetTexture("_MainTex", g.BarkTex);
                                bm.SetFloat("_StageGrowth", r.StageGrowths[st]);
                                bm.SetFloat("_Flip", flip);
                                if (flip == 0) g.StageBarkMats0[st] = bm; else g.StageBarkMats1[st] = bm;
                            }
                        }
                    }

                    if (r.Lod1 != null)
                    {
                        g.Lod1 = r.Lod1.ToUnityMesh(r.Id + "_g3_lod1");
                        g.Lod1Slots = ExtractSlots(r.Lod1);
                        g.Lod1FoliageMat = new Material(folSrc) { name = r.Id + "_lod1_fol", enableInstancing = true };
                        g.Lod1FoliageMat.SetTexture("_MainTex", g.AlbedoTex);
                        g.Lod1FoliageMat.SetTexture("_BumpMap", g.NormalTex);
                        g.Lod1FoliageMat.SetTexture("_PhenoMap", g.PhenoTex);
                        g.Lod1FoliageMat.SetColor("_Tint", SpeciesTints[s]);
                        g.Lod1FoliageMat.SetFloat("_Evergreen", isEvergreen ? 1f : 0f);
                        g.Lod1FoliageMat.SetFloat("_StageGrowth", 1.0f);
                        if (g.BarkTex != null)
                        {
                            g.Lod1BarkMat = new Material(barkSrc) { name = r.Id + "_lod1_bark", enableInstancing = true };
                            g.Lod1BarkMat.SetTexture("_MainTex", g.BarkTex);
                            g.Lod1BarkMat.SetFloat("_StageGrowth", 1.0f);
                        }
                    }

                    if (g.HasImpostor)
                    {
                        g.Impostor = r.Impostor.ToUnityMesh(r.Id + "_impostor");
                        g.ImpAlbedoTex = PlanetVegetationLoader.LoadCutoutTexture(r.ImpAlbedoPng, 0.42f, TextureWrapMode.Clamp, r.Id + "_imp_alb");
                        vram += (long)(g.ImpAlbedoTex.width * g.ImpAlbedoTex.height * 4L / 3L);
                        g.ImpPhenoTex = PlanetVegetationSeasonalLoader.LoadPhenoTexture(r.ImpPhenoPng, 0.42f, TextureWrapMode.Clamp, r.Id + "_imp_pheno", out long ipB);
                        vram += ipB;
                        g.ImpostorMat = new Material(impSrc) { name = r.Id + "_imp_mat", enableInstancing = true };
                        g.ImpostorMat.SetTexture("_MainTex", g.ImpAlbedoTex);
                        g.ImpostorMat.SetTexture("_PhenoMap", g.ImpPhenoTex);
                        g.ImpostorMat.SetFloat("_Evergreen", isEvergreen ? 1f : 0f);
                        Color it = SpeciesTints[s];
                        g.ImpostorMat.SetColor("_Tint", new Color(it.r * 0.88f, it.g * 0.88f, it.b * 0.88f, 1f));
                    }

                    g.TexBytes = vram;
                    speciesGpu[s] = g;
                }
                SeasonalVramBytes = vram;
                gpuBuildMs = sw.Elapsed.TotalMilliseconds;
                ready = true;
                StatusNote = "RG-202 seasonal veg ready (4 tree/shrub species, VRAM " + (vram / (1024.0 * 1024.0)).ToString("F1") + " MiB, read " + raw.ReadMs.ToString("F0") + " ms, GPU " + gpuBuildMs.ToString("F0") + " ms)";
                UnityEngine.Debug.Log(StatusNote);
            }
            catch (Exception e)
            {
                failed = true; ready = true;
                StatusNote = "RG-202 seasonal GPU upload failed (" + e.Message + ")";
                UnityEngine.Debug.LogError(StatusNote);
            }
        }

        static int[] ExtractSlots(PlanetVegetationLoader.NrmData d)
        {
            var slots = new int[d.Submeshes.Length];
            for (int i = 0; i < slots.Length; i++) slots[i] = d.Submeshes[i].Slot;
            return slots;
        }

        static void MapSpecies(byte rg193Sp, out byte seasonalSp, out float growthScale)
        {
            switch (rg193Sp)
            {
                case PlanetVegetationLoader.FirTree:     seasonalSp = PlanetVegetationSeasonalLoader.PineConifer;   growthScale = 1.0f;  return;
                case PlanetVegetationLoader.FirSapling:  seasonalSp = PlanetVegetationSeasonalLoader.PineConifer;   growthScale = 0.42f; return;
                case PlanetVegetationLoader.TreeSmall:   seasonalSp = PlanetVegetationSeasonalLoader.OakDeciduous;  growthScale = 1.0f;  return;
                case PlanetVegetationLoader.Jacaranda:   seasonalSp = PlanetVegetationSeasonalLoader.CherryBlossom; growthScale = 1.0f;  return;
                default:                                 seasonalSp = PlanetVegetationSeasonalLoader.BerryShrub;    growthScale = 1.0f;  return;
            }
        }

        public void AddMatrices(SectorId id, Matrix4x4[] m, byte[] rg193Species, Vector3[] p, PVec3[] dirs, SurfaceSample[] surfs, ulong[] seeds, int n)
        {
            Remove(id);
            if (n == 0) return;
            var d = new SectorData { M = m, Rg193Species = rg193Species, P = p, Dirs = dirs, Surfs = surfs, Seeds = seeds, N = n };
            Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            for (int i = 0; i < n; i++)
            {
                lo = Vector3.Min(lo, p[i]);
                hi = Vector3.Max(hi, p[i]);
                MapSpecies(rg193Species[i], out byte sp, out _);
                SpeciesTotals[sp]++;
            }
            hi.y += 22f; lo.y -= 1f; lo -= new Vector3(12f, 0, 12f); hi += new Vector3(12f, 0, 12f);
            d.B = new Bounds((lo + hi) * 0.5f, hi - lo);
            data[id] = d;
            dirty = true;
            LoadedInstances += n;
            if (LoadedInstances > LoadedInstancesMax) LoadedInstancesMax = LoadedInstances;
        }

        public void Remove(SectorId id)
        {
            if (!data.TryGetValue(id, out SectorData d)) return;
            data.Remove(id);
            dirty = true;
            LoadedInstances -= d.N;
        }

        public void SetCamera(Camera cam)
        {
            target = cam;
            if (!hooked) { RenderPipelineManager.beginCameraRendering += OnBeginCamera; hooked = true; }
        }

        public void Unhook()
        {
            if (hooked) { RenderPipelineManager.beginCameraRendering -= OnBeginCamera; hooked = false; }
        }

        void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam == target && cam != null) Draw(cam);
        }

        void Draw(Camera cam)
        {
            EnsureReady();
            if (!ready || failed) return;

            Vector3 p = cam.transform.position;
            Quaternion r = cam.transform.rotation;
            bool stateChanged = lastStateVer != PlanetSeasonalVegState.Version;
            if (dirty || stateChanged || !haveLast || (p - lastPos).sqrMagnitude > RebuildMoveM * RebuildMoveM || Quaternion.Angle(r, lastRot) > RebuildTurnDeg)
            {
                Rebuild(cam, p);
                lastPos = p; lastRot = r; haveLast = true; dirty = false;
                lastStateVer = PlanetSeasonalVegState.Version;
            }

            int calls = 0, insts = 0, tris = 0;
            bool castGlobal = WorldGenScatter.CastShadows;
            var worldBounds = new Bounds(p, Vector3.one * (2f * maxDist + 80f));

            for (int s = 0; s < TreeSpeciesCount; s++)
            {
                var g = speciesGpu[s];
                bool cast = castGlobal && activeDists[s].CastShadows;
                int bBase = s * BucketsPerSpecies;

                // Near stages g0..g3 (with flip 0 / 1)
                for (int st = 0; st < g.StageCount; st++)
                {
                    Mesh mesh = g.StageMeshes[st];
                    int[] slots = g.StageSlots[st];
                    for (int flip = 0; flip < 2; flip++)
                    {
                        Bucket b = buckets[bBase + st * 2 + flip];
                        int n = b.Count;
                        if (n == 0) continue;

                        for (int sm = 0; sm < mesh.subMeshCount; sm++)
                        {
                            bool isBark = slots != null && slots[sm] == 0 && g.BarkTex != null;
                            Material mat = isBark
                                ? (flip == 0 ? g.StageBarkMats0[st] : g.StageBarkMats1[st])
                                : (flip == 0 ? g.StageFoliageMats0[st] : g.StageFoliageMats1[st]);
                            if (mat == null) continue;

                            var rp = new RenderParams(mat)
                            {
                                worldBounds = worldBounds,
                                shadowCastingMode = cast ? ShadowCastingMode.On : ShadowCastingMode.Off,
                                receiveShadows = false,
                                matProps = b.Mpb
                            };
                            for (int o = 0; o < n; o += Chunk)
                            {
                                int k = Math.Min(Chunk, n - o);
                                Array.Copy(b.Params, o, chunkParams, 0, k);
                                b.Mpb.SetVectorArray(vegParamsId, chunkParams);
                                Graphics.RenderMeshInstanced(rp, mesh, sm, b.Matrices, k, o);
                                calls++;
                            }
                            tris += n * (int)(mesh.GetIndexCount(sm) / 3);
                        }
                        insts += n;
                    }
                }

                // LOD1 (g3_lod1)
                if (g.Lod1 != null)
                {
                    Bucket bLod1 = buckets[bBase + MaxStages * 2];
                    int n = bLod1.Count;
                    if (n > 0)
                    {
                        for (int sm = 0; sm < g.Lod1.subMeshCount; sm++)
                        {
                            bool isBark = g.Lod1Slots != null && g.Lod1Slots[sm] == 0 && g.Lod1BarkMat != null;
                            Material mat = isBark ? g.Lod1BarkMat : g.Lod1FoliageMat;
                            if (mat == null) continue;
                            var rp = new RenderParams(mat) { worldBounds = worldBounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, matProps = bLod1.Mpb };
                            for (int o = 0; o < n; o += Chunk)
                            {
                                int k = Math.Min(Chunk, n - o);
                                Array.Copy(bLod1.Params, o, chunkParams, 0, k);
                                bLod1.Mpb.SetVectorArray(vegParamsId, chunkParams);
                                Graphics.RenderMeshInstanced(rp, g.Lod1, sm, bLod1.Matrices, k, o);
                                calls++;
                            }
                            tris += n * (int)(g.Lod1.GetIndexCount(sm) / 3);
                        }
                        insts += n;
                    }
                }

                // Impostor
                if (g.HasImpostor && g.Impostor != null)
                {
                    Bucket bImp = buckets[bBase + MaxStages * 2 + 1];
                    int n = bImp.Count;
                    if (n > 0)
                    {
                        var rp = new RenderParams(g.ImpostorMat) { worldBounds = worldBounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, matProps = bImp.Mpb };
                        for (int o = 0; o < n; o += Chunk)
                        {
                            int k = Math.Min(Chunk, n - o);
                            Array.Copy(bImp.Params, o, chunkParams, 0, k);
                            bImp.Mpb.SetVectorArray(vegParamsId, chunkParams);
                            Graphics.RenderMeshInstanced(rp, g.Impostor, 0, bImp.Matrices, k, o);
                            calls++;
                        }
                        insts += n;
                        tris += n * 2;
                    }
                }
            }

            DrawCallsLast = calls; InstancesLast = insts; TrianglesLast = tris;
            if (calls > DrawCallsMax) DrawCallsMax = calls;
            if (insts > InstancesMax) InstancesMax = insts;
            if (tris > TrianglesMax) TrianglesMax = tris;
        }

        void Rebuild(Camera cam, Vector3 p)
        {
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < buckets.Length; i++) buckets[i].Count = 0;

            float vfov = Mathf.Min(cam.fieldOfView + 2f * WidenDeg, 150f);
            Matrix4x4 proj = Matrix4x4.Perspective(vfov, cam.aspect, 0.3f, maxDist + RebuildMoveM + 30f);
            GeometryUtility.CalculateFrustumPlanes(proj * cam.worldToCameraMatrix, planes);
            float r2 = maxDist + RebuildMoveM;

            bool gAuto = PlanetSeasonalVegState.GrowthAuto;
            bool sAuto = PlanetSeasonalVegState.SeasonAuto;
            float gOver = PlanetSeasonalVegState.GrowthOverride;
            float sOver = PlanetSeasonalVegState.SeasonOverride;
            double yearPhase = PlanetSeasonalVegState.YearPhase;
            double tilt = PlanetSeasonalVegState.AxialTiltDeg;

            foreach (var kv in data)
            {
                SectorData d = kv.Value;
                if (!GeometryUtility.TestPlanesAABB(planes, d.B)) continue;
                Vector3 c = d.B.center, e = d.B.extents;
                float dx = Mathf.Max(0f, Mathf.Abs(p.x - c.x) - e.x);
                float dy = Mathf.Max(0f, Mathf.Abs(p.y - c.y) - e.y);
                float dz = Mathf.Max(0f, Mathf.Abs(p.z - c.z) - e.z);
                if (dx * dx + dy * dy + dz * dz > r2 * r2) continue;

                for (int i = 0, cntI = d.N; i < cntI; i++)
                {
                    Vector3 q = d.P[i];
                    Vector3 v = q - p;
                    float distSq = v.x * v.x + v.y * v.y + v.z * v.z;
                    MapSpecies(d.Rg193Species[i], out byte sp, out float gScale);
                    DistSpec ds = activeDists[sp];
                    float farLim = (gScale < 0.8f ? 110f : ds.FarM) + RebuildMoveM;
                    if (distSq > farLim * farLim) continue;
                    float cullH = sp == PlanetVegetationSeasonalLoader.BerryShrub ? 1.5f : 6f;
                    if (!InFrustum(q + new Vector3(0f, cullH, 0f))) continue;

                    PhenologySample ph = default;
                    if (gAuto || sAuto)
                        ph = PlanetPhenology.Sample(d.Dirs[i], in d.Surfs[i], yearPhase, tilt, d.Seeds[i]);

                    float effGrowth = gAuto ? Mathf.Clamp(ph.Growth * gScale, 0.12f, 1.0f) : Mathf.Clamp(gOver * gScale, 0.05f, 1.0f);
                    float effSeason = sAuto ? ph.Season : sOver;
                    float effSnow = sAuto ? ph.WinterSnowFactor : 0f;

                    var gGpu = speciesGpu[sp];
                    int bBase = sp * BucketsPerSpecies;
                    float lod0Lim = gScale < 0.8f ? Mathf.Min(ds.Lod0M, 16f) : ds.Lod0M;
                    float lod1Lim = gScale < 0.8f ? Mathf.Min(ds.Lod1M, 40f) : ds.Lod1M;
                    bool hasLod1 = lod1Lim > 0f && gGpu.Lod1 != null;
                    float hw0 = SwapBandFrac * lod0Lim * 0.5f;
                    float l0Max = lod0Lim + hw0 + RebuildMoveM;

                    if (distSq <= l0Max * l0Max)
                    {
                        PushGrowthStage(bBase, gGpu.StageGrowths, gGpu.StageCount, in d.M[i], effGrowth, effSeason, effSnow);
                    }

                    if (hasLod1)
                    {
                        float l1Min = Mathf.Max(0f, lod0Lim - hw0 - RebuildMoveM);
                        float hw1 = SwapBandFrac * lod1Lim * 0.5f;
                        float l1Max = lod1Lim + hw1 + RebuildMoveM;
                        float impMin = Mathf.Max(0f, lod1Lim - hw1 - RebuildMoveM);
                        if (distSq >= l1Min * l1Min && distSq <= l1Max * l1Max)
                            buckets[bBase + MaxStages * 2].Push(in d.M[i], new Vector4(effGrowth, effSeason, effSnow, 1f));
                        if (distSq >= impMin * impMin && gGpu.HasImpostor)
                            buckets[bBase + MaxStages * 2 + 1].Push(in d.M[i], new Vector4(effGrowth, effSeason, effSnow, 1f));
                    }
                    else if (gGpu.HasImpostor)
                    {
                        float impMin = Mathf.Max(0f, lod0Lim - hw0 - RebuildMoveM);
                        if (distSq >= impMin * impMin)
                            buckets[bBase + MaxStages * 2 + 1].Push(in d.M[i], new Vector4(effGrowth, effSeason, effSnow, 1f));
                    }
                }
            }

            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            Rebuilds++; RebuildMsSum += ms; if (ms > RebuildMsMax) RebuildMsMax = ms;
        }

        void PushGrowthStage(int bBase, float[] stageGrowths, int stageCount, in Matrix4x4 mat, float growth, float season, float snow)
        {
            const float halfBand = GrowthCrossFadeBand * 0.5f;
            for (int k = 0; k < stageCount - 1; k++)
            {
                float bnd = 0.5f * (stageGrowths[k] + stageGrowths[k + 1]);
                if (Mathf.Abs(growth - bnd) < halfBand)
                {
                    float u = Mathf.Clamp01((growth - (bnd - halfBand)) / GrowthCrossFadeBand);
                    float t = u * u * (3f - 2f * u);
                    buckets[bBase + k * 2].Push(in mat, new Vector4(growth, season, snow, 1f - t));
                    buckets[bBase + (k + 1) * 2 + 1].Push(in mat, new Vector4(growth, season, snow, t));
                    return;
                }
                if (growth < bnd)
                {
                    buckets[bBase + k * 2].Push(in mat, new Vector4(growth, season, snow, 1f));
                    return;
                }
            }
            int last = stageCount - 1;
            buckets[bBase + last * 2].Push(in mat, new Vector4(growth, season, snow, 1f));
        }

        bool InFrustum(Vector3 q)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(q) < -CullRadiusM) return false;
            return true;
        }

        public string Describe()
        {
            string sp = "pine " + SpeciesTotals[0] + ", oak " + SpeciesTotals[1] + ", cherry " + SpeciesTotals[2] + ", shrub " + SpeciesTotals[3];
            return "seasonal veg (" + (failed ? "FAILED" : "active") + ", " + DistNote + ", VRAM " + (SeasonalVramBytes / (1024.0 * 1024.0)).ToString("F1") + " MiB): loaded max " + LoadedInstancesMax + " (" + sp + "), drawn max " + InstancesMax + " in " + DrawCallsMax + " draw calls (last " + DrawCallsLast + "), " + TrianglesMax + " tris max (last " + TrianglesLast + "); rebuilds " + Rebuilds + " (sum " + RebuildMsSum.ToString("F1") + " ms, max " + RebuildMsMax.ToString("F2") + " ms)";
        }

        public void Dispose()
        {
            Unhook();
            if (speciesGpu != null) for (int i = 0; i < speciesGpu.Length; i++) if (speciesGpu[i] != null) speciesGpu[i].Dispose();
        }
    }
}
