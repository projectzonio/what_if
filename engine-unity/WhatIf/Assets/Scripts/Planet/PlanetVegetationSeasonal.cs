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
        public static float YearPhase = 0.52f;
        public static float AxialTiltDeg = 23.44f;
        public static int Version = 1;
        static bool initialized;

        public static void InitFromArgs()
        {
            if (initialized) return;
            initialized = true;
            bool hasThirdParty = !string.IsNullOrEmpty(PlanetGround.FindDir());
            bool hasSeasonalDir = !string.IsNullOrEmpty(PlanetVegetationSeasonalLoader.FindSeasonalDir());
            Enabled = hasThirdParty || hasSeasonalDir;

            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                string k = args[i], v = args[i + 1];
                if (k == "--veg-seasonal")
                {
                    Enabled = (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) && (hasThirdParty || hasSeasonalDir);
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
    /// RG-202: GPU-instanced continuous Growth (0..1) + 5-Stage Season (0..5) renderer directly on RG-193 Poly Haven 7 species.
    /// Keeps full RG-193 3D branch skeletons, 2048px foliage textures, LOD/impostor specs, and zero extra tree texture VRAM,
    /// while driving seasonal foliage abscission/bloom/autumn coloration and snow dusting synchronously across near meshes and impostors.
    /// </summary>
    public sealed class PlanetVegetationSeasonal : IDisposable
    {
        public const int Lod0 = PlanetVegetation.Lod0, Lod1 = PlanetVegetation.Lod1, Impostor = PlanetVegetation.Impostor, Lods = PlanetVegetation.Lods;
        const int Chunk = 1000;
        const int SCount = PlanetVegetationLoader.SpeciesCount;
        const float RebuildMoveM = PlanetVegetation.RebuildMoveM;
        const float RebuildTurnDeg = PlanetVegetation.RebuildTurnDeg;
        const float WidenDeg = PlanetVegetation.WidenDeg;
        const float CullRadiusM = PlanetVegetation.CullRadiusM;
        const float SwapBandFrac = PlanetVegetation.SwapBandFrac;
        const float FarFadeFrac = PlanetVegetation.FarFadeFrac;

        struct DistSpec { public float Lod0M, Lod1M, FarM; public bool SkipLod1, CastShadows, HasImpostor; }
        static readonly DistSpec[] MaxDists =
        {
            new DistSpec { Lod0M = 28f, Lod1M = 68f,  FarM = 300f, SkipLod1 = false, CastShadows = true,  HasImpostor = true  }, // fir_tree_01
            new DistSpec { Lod0M = 12f, Lod1M = 28f,  FarM = 80f,  SkipLod1 = false, CastShadows = false, HasImpostor = true  }, // fir_sapling
            new DistSpec { Lod0M = 22f, Lod1M = 0f,   FarM = 260f, SkipLod1 = true,  CastShadows = true,  HasImpostor = true  }, // tree_small_02
            new DistSpec { Lod0M = 28f, Lod1M = 0f,   FarM = 300f, SkipLod1 = true,  CastShadows = true,  HasImpostor = true  }, // jacaranda_tree
            new DistSpec { Lod0M = 20f, Lod1M = 0f,   FarM = 28f,  SkipLod1 = true,  CastShadows = false, HasImpostor = false }, // shrub_03
            new DistSpec { Lod0M = 6f,  Lod1M = 12f,  FarM = 15f,  SkipLod1 = false, CastShadows = false, HasImpostor = false }, // shrub_sorrel_01
            new DistSpec { Lod0M = 12f, Lod1M = 24f,  FarM = 34f,  SkipLod1 = false, CastShadows = false, HasImpostor = false }, // fern_02
        };
        static readonly DistSpec[] LowDists =
        {
            new DistSpec { Lod0M = 24f, Lod1M = 75f, FarM = 260f, SkipLod1 = false, CastShadows = false, HasImpostor = true  }, // fir_tree_01
            new DistSpec { Lod0M = 12f, Lod1M = 28f, FarM = 70f,  SkipLod1 = false, CastShadows = false, HasImpostor = true  }, // fir_sapling
            new DistSpec { Lod0M = 20f, Lod1M = 0f,  FarM = 240f, SkipLod1 = true,  CastShadows = false, HasImpostor = true  }, // tree_small_02
            new DistSpec { Lod0M = 28f, Lod1M = 0f,  FarM = 260f, SkipLod1 = true,  CastShadows = false, HasImpostor = true  }, // jacaranda_tree
            new DistSpec { Lod0M = 16f, Lod1M = 0f,  FarM = 24f,  SkipLod1 = true,  CastShadows = false, HasImpostor = false }, // shrub_03
            new DistSpec { Lod0M = 6f,  Lod1M = 10f, FarM = 14f,  SkipLod1 = false, CastShadows = false, HasImpostor = false }, // shrub_sorrel_01
            new DistSpec { Lod0M = 10f, Lod1M = 22f, FarM = 32f,  SkipLod1 = false, CastShadows = false, HasImpostor = false }, // fern_02
        };
        static readonly Color[] SpeciesTints =
        {
            new Color(0.78f, 0.82f, 0.74f, 1f), // fir_tree_01
            new Color(0.78f, 0.82f, 0.74f, 1f), // fir_sapling
            new Color(0.84f, 0.86f, 0.78f, 1f), // tree_small_02
            new Color(0.84f, 0.84f, 0.80f, 1f), // jacaranda_tree
            new Color(0.85f, 0.88f, 0.80f, 1f), // shrub_03
            new Color(0.85f, 0.88f, 0.80f, 1f), // shrub_sorrel_01
            new Color(0.84f, 0.89f, 0.78f, 1f), // fern_02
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
            DistNote = (low ? "low" : preset) + " (fir " + activeDists[0].Lod0M + "/" + activeDists[0].Lod1M + "/" + activeDists[0].FarM + " m)";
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
            public byte[] Species;
            public Vector3[] P;
            public PVec3[] Dirs;
            public SurfaceSample[] Surfs;
            public ulong[] Seeds;
            public Matrix4x4[] CachedM;
            public Vector4[] CachedVp;
            public int[] CachedVer;
            public Bounds B;
            public int N;
        }

        readonly Dictionary<SectorId, SectorData> data = new Dictionary<SectorId, SectorData>();
        readonly Bucket[] buckets = new Bucket[SCount * Lods];
        readonly Matrix4x4[][] shadowBuckets = new Matrix4x4[SCount][];
        readonly int[] shadowCounts = new int[SCount];
        readonly Vector4[] chunkParams = new Vector4[Chunk];
        readonly Plane[] planes = new Plane[6];
        readonly int vegParamsId = Shader.PropertyToID("_VegParams");

        Task<PlanetVegetationLoader.PackRaw> loadTask;
        PlanetVegetationLoader.SpeciesGpu[] speciesGpu;
        Mesh fbTree1, fbTree2, fbBush;
        Material fbMat, shadowMat;
        bool ready, fallback, fallbackLogged;
        double gpuBuildMs;
        public long SeasonalVramBytes { get; private set; } // delta VRAM over RG-193 trees = 0 bytes (reuses RG-193 Poly Haven textures)
        public long BaseTexBytes { get; private set; }      // total Poly Haven texture bytes

        bool dirty = true;
        int lastStateVer = -1;
        Vector3 lastPos;
        Quaternion lastRot = Quaternion.identity;
        bool haveLast;
        Camera target;
        bool hooked;

        public int Rebuilds, DrawCallsLast, DrawCallsMax, InstancesLast, InstancesMax, TrianglesLast, TrianglesMax, LoadedInstances, LoadedInstancesMax;
        public double RebuildMsSum, RebuildMsMax, ReadMs;
        public readonly int[] SpeciesTotals = new int[SCount];
        public string StatusNote = "loading";

        public PlanetVegetationSeasonal()
        {
            PlanetSeasonalVegState.InitFromArgs();
            for (int i = 0; i < buckets.Length; i++) buckets[i] = new Bucket();
            loadTask = PlanetVegetationSeasonalLoader.BeginTreeLoad();
            ApplyFadeBlocks();
        }

        void ApplyFadeBlocks()
        {
            for (int s = 0; s < SCount; s++)
            {
                DistSpec d = activeDists[s];
                int b0 = s * Lods + Lod0, b1 = s * Lods + Lod1, b2 = s * Lods + Impostor;
                if (d.SkipLod1)
                {
                    if (d.HasImpostor)
                    {
                        float hw = SwapBandFrac * d.Lod0M * 0.5f;
                        buckets[b0].Mpb.SetVector("_Fade", new Vector4(-1f, -0.5f, d.Lod0M - hw, d.Lod0M + hw)); buckets[b0].Mpb.SetFloat("_Flip", 0f);
                        buckets[b2].Mpb.SetVector("_Fade", new Vector4(d.Lod0M - hw, d.Lod0M + hw, d.FarM * (1f - FarFadeFrac), d.FarM)); buckets[b2].Mpb.SetFloat("_Flip", 1f);
                    }
                    else
                    {
                        buckets[b0].Mpb.SetVector("_Fade", new Vector4(-1f, -0.5f, d.FarM * (1f - FarFadeFrac), d.FarM)); buckets[b0].Mpb.SetFloat("_Flip", 0f);
                    }
                }
                else
                {
                    float hw0 = SwapBandFrac * d.Lod0M * 0.5f;
                    float hw1 = SwapBandFrac * d.Lod1M * 0.5f;
                    buckets[b0].Mpb.SetVector("_Fade", new Vector4(-1f, -0.5f, d.Lod0M - hw0, d.Lod0M + hw0)); buckets[b0].Mpb.SetFloat("_Flip", 0f);
                    if (d.HasImpostor)
                    {
                        buckets[b1].Mpb.SetVector("_Fade", new Vector4(d.Lod0M - hw0, d.Lod0M + hw0, d.Lod1M - hw1, d.Lod1M + hw1)); buckets[b1].Mpb.SetFloat("_Flip", 1f);
                        buckets[b2].Mpb.SetVector("_Fade", new Vector4(d.Lod1M - hw1, d.Lod1M + hw1, d.FarM * (1f - FarFadeFrac), d.FarM)); buckets[b2].Mpb.SetFloat("_Flip", 0f);
                    }
                    else
                    {
                        buckets[b1].Mpb.SetVector("_Fade", new Vector4(d.Lod0M - hw0, d.Lod0M + hw0, d.FarM * (1f - FarFadeFrac), d.FarM)); buckets[b1].Mpb.SetFloat("_Flip", 1f);
                    }
                }
            }
        }

        void EnsureReady()
        {
            if (ready) return;
            if (loadTask == null || !loadTask.IsCompleted) return;
            PlanetVegetationLoader.PackRaw raw = loadTask.Result;
            ReadMs = raw.ReadMs;
            if (!raw.Ok)
            {
                EnableFallback("RG-202 Poly Haven vegetation assets missing or invalid (" + raw.Error + "); falling back to procedural meshes.");
                return;
            }
            Material folSrc = Resources.Load<Material>("Planet/PlanetFoliageSeasonalMat");
            Material barkSrc = Resources.Load<Material>("Planet/PlanetFoliageSeasonalBarkMat");
            Material impSrc = Resources.Load<Material>("Planet/PlanetFoliageSeasonalImpostorMat");
            shadowMat = Resources.Load<Material>("Planet/PlanetTreeShadowMat");
            if (folSrc == null || barkSrc == null || impSrc == null)
            {
                EnableFallback("RG-202 seasonal vegetation materials missing from Resources/Planet/; falling back to procedural meshes.");
                return;
            }
            var sw = Stopwatch.StartNew();
            try
            {
                long baseVram = 0;
                speciesGpu = new PlanetVegetationLoader.SpeciesGpu[SCount];
                for (int s = 0; s < SCount; s++)
                {
                    var r = raw.Species[s];
                    bool isEvergreen = s == PlanetVegetationLoader.FirTree || s == PlanetVegetationLoader.FirSapling;
                    BlossomSpec(s, out Color bCol, out float bStr);

                    var g = new PlanetVegetationLoader.SpeciesGpu
                    {
                        Id = r.Id,
                        Sidecar = r.Sidecar,
                        HeightM = r.Sidecar.height_m,
                        SkipLod1 = activeDists[s].SkipLod1,
                        HasImpostor = activeDists[s].HasImpostor && r.Impostor != null && r.ImpostorPng != null,
                    };
                    g.Lod0 = r.Lod0.ToUnityMesh(r.Id + "_lod0");
                    g.Lod0Slots = ExtractSlots(r.Lod0);
                    if (!g.SkipLod1 && r.Lod1 != null)
                    {
                        g.Lod1 = r.Lod1.ToUnityMesh(r.Id + "_lod1");
                        g.Lod1Slots = ExtractSlots(r.Lod1);
                    }

                    g.FoliageTex = PlanetVegetationLoader.LoadCutoutTexture(r.FoliagePng, 0.45f, TextureWrapMode.Clamp, r.Id + "_foliage");
                    baseVram += (long)(g.FoliageTex.width * g.FoliageTex.height * 4L / 3L);
                    g.FoliageMat = new Material(folSrc) { name = r.Id + "_sfol_mat", enableInstancing = true };
                    g.FoliageMat.SetTexture("_MainTex", g.FoliageTex);
                    g.FoliageMat.SetColor("_Tint", SpeciesTints[s]);
                    g.FoliageMat.SetFloat("_Evergreen", isEvergreen ? 1f : 0f);
                    g.FoliageMat.SetColor("_BlossomColor", bCol);
                    g.FoliageMat.SetFloat("_BlossomStrength", bStr);
                    if (s == PlanetVegetationLoader.ShrubSorrel || s == PlanetVegetationLoader.Fern02 || s == PlanetVegetationLoader.Shrub03)
                        g.FoliageMat.SetFloat("_WindAmp", 0.03f);

                    if (r.BarkPng != null)
                    {
                        g.BarkTex = PlanetVegetationLoader.LoadOpaqueTexture(r.BarkPng, TextureWrapMode.Repeat, r.Id + "_bark");
                        baseVram += (long)(g.BarkTex.width * g.BarkTex.height * 2L / 3L);
                        g.BarkMat = new Material(barkSrc) { name = r.Id + "_sbark_mat", enableInstancing = true };
                        g.BarkMat.SetTexture("_MainTex", g.BarkTex);
                    }

                    if (g.HasImpostor)
                    {
                        g.Impostor = r.Impostor.ToUnityMesh(r.Id + "_impostor");
                        g.ImpostorTex = PlanetVegetationLoader.LoadCutoutTexture(r.ImpostorPng, 0.42f, TextureWrapMode.Clamp, r.Id + "_impostor");
                        baseVram += (long)(g.ImpostorTex.width * g.ImpostorTex.height * 4L / 3L);
                        g.ImpostorMat = new Material(impSrc) { name = r.Id + "_simp_mat", enableInstancing = true };
                        g.ImpostorMat.SetTexture("_MainTex", g.ImpostorTex);
                        Color it = SpeciesTints[s];
                        g.ImpostorMat.SetColor("_Tint", new Color(it.r * 0.84f, it.g * 0.84f, it.b * 0.84f, 1f));
                        g.ImpostorMat.SetFloat("_Evergreen", isEvergreen ? 1f : 0f);
                        g.ImpostorMat.SetColor("_BlossomColor", bCol);
                        g.ImpostorMat.SetFloat("_BlossomStrength", bStr);
                    }
                    if (activeDists[s].CastShadows)
                        g.ShadowProxy = PlanetVegetationLoader.BuildCanopyShadowProxy(s, r.Sidecar);
                    speciesGpu[s] = g;
                }
                BaseTexBytes = baseVram;
                SeasonalVramBytes = 0L;
                gpuBuildMs = sw.Elapsed.TotalMilliseconds;
                ready = true;
                StatusNote = "RG-202 seasonal Poly Haven veg ready (" + SCount + " species from " + raw.Dir + ", base tex " + (baseVram / (1024.0 * 1024.0)).ToString("F1") + " MiB, delta 0.0 MiB, read " + raw.ReadMs.ToString("F0") + " ms, GPU " + gpuBuildMs.ToString("F0") + " ms)";
                UnityEngine.Debug.Log(StatusNote);
            }
            catch (Exception e)
            {
                EnableFallback("RG-202 seasonal vegetation GPU upload failed (" + e.Message + "); falling back to procedural meshes.");
            }
        }

        static void BlossomSpec(int sp, out Color color, out float strength)
        {
            switch (sp)
            {
                case PlanetVegetationLoader.Jacaranda:
                    color = new Color(0.74f, 0.50f, 0.92f, 1f); strength = 0.85f; return; // lilac-violet outer crown
                case PlanetVegetationLoader.TreeSmall:
                    color = new Color(0.98f, 0.88f, 0.92f, 1f); strength = 0.65f; return; // soft white-pink blossom flecks
                case PlanetVegetationLoader.Shrub03:
                    color = new Color(0.98f, 0.88f, 0.92f, 1f); strength = 0.70f; return;
                default:
                    color = Color.white; strength = 0f; return;
            }
        }

        static int[] ExtractSlots(PlanetVegetationLoader.NrmData d)
        {
            var slots = new int[d.Submeshes.Length];
            for (int i = 0; i < slots.Length; i++) slots[i] = d.Submeshes[i].Slot;
            return slots;
        }

        void EnableFallback(string msg)
        {
            fallback = true;
            ready = true;
            StatusNote = msg;
            if (!fallbackLogged) { fallbackLogged = true; UnityEngine.Debug.LogError(msg); }
            Material src = Resources.Load<Material>("WorldGenScatterMat");
            if (src != null) fbMat = new Material(src) { name = "planet veg fallback", enableInstancing = true };
            fbTree1 = WorldGenScatterMeshes.TreeLod1();
            fbTree2 = WorldGenScatterMeshes.TreeLod2();
            fbBush = WorldGenScatterMeshes.Bush();
        }

        public void AddMatrices(SectorId id, Matrix4x4[] m, byte[] species, Vector3[] p, PVec3[] dirs, SurfaceSample[] surfs, ulong[] seeds, int n)
        {
            Remove(id);
            if (n == 0) return;
            var d = new SectorData
            {
                M = m, Species = species, P = p, Dirs = dirs, Surfs = surfs, Seeds = seeds, N = n,
                CachedM = new Matrix4x4[n], CachedVp = new Vector4[n], CachedVer = new int[n]
            };
            Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            for (int i = 0; i < n; i++)
            {
                lo = Vector3.Min(lo, p[i]);
                hi = Vector3.Max(hi, p[i]);
                if (species[i] < SCount) SpeciesTotals[species[i]]++;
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
            if (!ready) return;

            Vector3 p = cam.transform.position;
            Quaternion r = cam.transform.rotation;
            bool stateChanged = lastStateVer != PlanetSeasonalVegState.Version;
            if (dirty || stateChanged || !haveLast || (p - lastPos).sqrMagnitude > RebuildMoveM * RebuildMoveM || Quaternion.Angle(r, lastRot) > RebuildTurnDeg)
            {
                Rebuild(cam, p);
                lastPos = p; lastRot = r; haveLast = true; dirty = false;
                lastStateVer = PlanetSeasonalVegState.Version;
            }
            if (fallback) { DrawFallback(p); return; }

            int calls = 0, insts = 0, tris = 0;
            bool castGlobal = WorldGenScatter.CastShadows;
            var worldBounds = new Bounds(p, Vector3.one * (2f * maxDist + 80f));

            for (int s = 0; s < SCount; s++)
            {
                var g = speciesGpu[s];
                bool cast = castGlobal && activeDists[s].CastShadows;
                for (int lod = 0; lod < Lods; lod++)
                {
                    int bIdx = s * Lods + lod;
                    Bucket b = buckets[bIdx];
                    int n = b.Count;
                    if (n == 0) continue;

                    Mesh mesh = lod == Lod0 ? g.Lod0 : (lod == Lod1 ? g.Lod1 : g.Impostor);
                    if (mesh == null) continue;
                    int[] slots = lod == Lod0 ? g.Lod0Slots : (lod == Lod1 ? g.Lod1Slots : null);

                    if (lod == Impostor)
                    {
                        var rp = new RenderParams(g.ImpostorMat) { worldBounds = worldBounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, matProps = b.Mpb };
                        for (int o = 0; o < n; o += Chunk)
                        {
                            int k = Math.Min(Chunk, n - o);
                            Array.Copy(b.Params, o, chunkParams, 0, k);
                            b.Mpb.SetVectorArray(vegParamsId, chunkParams);
                            Graphics.RenderMeshInstanced(rp, mesh, 0, b.Matrices, k, o);
                            calls++;
                        }
                        insts += n;
                        tris += n * 2;
                    }
                    else
                    {
                        bool castLod = cast && lod == Lod0;
                        bool singleChunk = n <= Chunk;
                        if (singleChunk)
                        {
                            Array.Copy(b.Params, 0, chunkParams, 0, n);
                            b.Mpb.SetVectorArray(vegParamsId, chunkParams);
                        }
                        for (int sm = 0; sm < mesh.subMeshCount; sm++)
                        {
                            bool isBark = slots != null && slots[sm] == 0 && g.BarkMat != null;
                            Material smat = isBark ? g.BarkMat : g.FoliageMat;
                            var rp = new RenderParams(smat)
                            {
                                worldBounds = worldBounds,
                                shadowCastingMode = (castLod && isBark) ? ShadowCastingMode.On : ShadowCastingMode.Off,
                                receiveShadows = false,
                                matProps = b.Mpb
                            };
                            for (int o = 0; o < n; o += Chunk)
                            {
                                int k = Math.Min(Chunk, n - o);
                                if (!singleChunk)
                                {
                                    Array.Copy(b.Params, o, chunkParams, 0, k);
                                    b.Mpb.SetVectorArray(vegParamsId, chunkParams);
                                }
                                Graphics.RenderMeshInstanced(rp, mesh, sm, b.Matrices, k, o);
                                calls++;
                            }
                            tris += n * (int)(mesh.GetIndexCount(sm) / 3);
                        }
                        int sc = shadowCounts[s];
                        if (castLod && sc > 0 && g.ShadowProxy != null && shadowMat != null)
                        {
                            var srp = new RenderParams(shadowMat) { worldBounds = worldBounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                            for (int o = 0; o < sc; o += Chunk)
                            {
                                int k = Math.Min(Chunk, sc - o);
                                Graphics.RenderMeshInstanced(srp, g.ShadowProxy, 0, shadowBuckets[s], k, o);
                                calls++;
                            }
                        }
                        insts += n;
                    }
                }
            }

            DrawCallsLast = calls; InstancesLast = insts; TrianglesLast = tris;
            if (calls > DrawCallsMax) DrawCallsMax = calls;
            if (insts > InstancesMax) InstancesMax = insts;
            if (tris > TrianglesMax) TrianglesMax = tris;
        }

        void DrawFallback(Vector3 p)
        {
            if (fbMat == null) return;
            int calls = 0, insts = 0, tris = 0;
            bool cast = WorldGenScatter.CastShadows;
            var worldBounds = new Bounds(p, Vector3.one * (2f * maxDist + 80f));
            for (int s = 0; s < SCount; s++)
            {
                bool isTree = s <= PlanetVegetationLoader.Jacaranda;
                for (int lod = 0; lod < Lods; lod++)
                {
                    int bIdx = s * Lods + lod;
                    int n = buckets[bIdx].Count;
                    if (n == 0) continue;
                    Mesh m = !isTree ? fbBush : (lod == Impostor ? fbTree2 : fbTree1);
                    var rp = new RenderParams(fbMat) { worldBounds = worldBounds, shadowCastingMode = cast && lod == Lod0 ? ShadowCastingMode.On : ShadowCastingMode.Off, receiveShadows = false, matProps = buckets[bIdx].Mpb };
                    for (int o = 0; o < n; o += Chunk)
                    {
                        int k = Math.Min(Chunk, n - o);
                        Graphics.RenderMeshInstanced(rp, m, 0, buckets[bIdx].Matrices, k, o);
                        calls++;
                    }
                    insts += n;
                    tris += n * (int)(m.GetIndexCount(0) / 3);
                }
            }
            DrawCallsLast = calls; InstancesLast = insts; TrianglesLast = tris;
            if (calls > DrawCallsMax) DrawCallsMax = calls;
            if (insts > InstancesMax) InstancesMax = insts;
            if (tris > TrianglesMax) TrianglesMax = tris;
        }

        static Matrix4x4 ScaleInstance(in Matrix4x4 m, float s)
        {
            if (Mathf.Abs(s - 1f) < 1e-4f) return m;
            Matrix4x4 r = m;
            r.m00 *= s; r.m10 *= s; r.m20 *= s;
            r.m01 *= s; r.m11 *= s; r.m21 *= s;
            r.m02 *= s; r.m12 *= s; r.m22 *= s;
            return r;
        }

        static float ManualWinterSnow(float season)
        {
            float w = season - 5f * Mathf.Floor(season * 0.2f);
            if (w < 1.05f) return 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((w - 0.70f) / 0.35f));
            if (w > 4.50f) return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((w - 4.50f) / 0.15f));
            return 0f;
        }

        static PhenologySample SampleEffective(in PVec3 dir, in SurfaceSample surf, double yearPhase, double tilt, ulong seed)
        {
            double absY = Math.Abs(dir.Y);
            double snowH = 2600.0 - 2400.0 * absY * absY;
            PVec3 effDir = dir;
            SurfaceSample effSurf = surf;
            // High-latitude snow-free lowland (e.g. p1 coastal city/meadow) should cycle across all 5 seasons
            // rather than remaining locked in polar ice dormancy (< +5 C). Actual snowy peaks keep true latitude.
            if (absY > 0.65 && surf.HeightM < snowH * 0.70)
            {
                double signY = dir.Y >= 0.0 ? 0.65 : -0.65;
                double xzLen = Math.Sqrt(Math.Max(1e-12, dir.X * dir.X + dir.Z * dir.Z));
                double scaleXZ = Math.Sqrt(1.0 - signY * signY) / xzLen;
                effDir = new PVec3(dir.X * scaleXZ, signY, dir.Z * scaleXZ);
                if (effSurf.Biome == Biome.Ice || effSurf.Biome == Biome.Tundra)
                    effSurf.Biome = Biome.Temperate;
            }
            return PlanetPhenology.Sample(effDir, in effSurf, yearPhase, tilt, seed);
        }

        void PushShadowProxy(int sp, in Matrix4x4 m)
        {
            if (shadowBuckets[sp] == null) shadowBuckets[sp] = new Matrix4x4[Chunk];
            else if (shadowCounts[sp] == shadowBuckets[sp].Length) Array.Resize(ref shadowBuckets[sp], shadowBuckets[sp].Length * 2);
            shadowBuckets[sp][shadowCounts[sp]++] = m;
        }

        void Rebuild(Camera cam, Vector3 p)
        {
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < buckets.Length; i++) buckets[i].Count = 0;
            for (int s = 0; s < SCount; s++) shadowCounts[s] = 0;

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
            int stateVer = PlanetSeasonalVegState.Version;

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
                    byte sp = d.Species[i];
                    if (sp >= SCount) continue;
                    DistSpec ds = activeDists[sp];
                    float farLim = ds.FarM + RebuildMoveM;
                    if (distSq > farLim * farLim) continue;
                    float cullH = sp <= PlanetVegetationLoader.Jacaranda ? 6f : 1f;
                    if (!InFrustum(q + new Vector3(0f, cullH, 0f))) continue;

                    Matrix4x4 instMat;
                    Vector4 vp;
                    if (d.CachedVer[i] == stateVer)
                    {
                        instMat = d.CachedM[i];
                        vp = d.CachedVp[i];
                    }
                    else
                    {
                        PhenologySample ph = default;
                        if (gAuto || sAuto)
                            ph = SampleEffective(in d.Dirs[i], in d.Surfs[i], yearPhase, tilt, d.Seeds[i]);

                        float effGrowth = gAuto ? Mathf.Lerp(0.65f, 1.0f, ph.Growth) : Mathf.Clamp(gOver, 0.05f, 1.0f);
                        float effSeason = sAuto ? ph.Season : sOver;
                        float manualSnow = ManualWinterSnow(effSeason);
                        float effSnow = sAuto ? Mathf.Max(ph.WinterSnowFactor, manualSnow) : manualSnow;
                        float matScale = Mathf.Lerp(0.28f, 1.0f, effGrowth);
                        instMat = ScaleInstance(in d.M[i], matScale);
                        vp = new Vector4(effGrowth, effSeason, effSnow, 1f);
                        d.CachedM[i] = instMat;
                        d.CachedVp[i] = vp;
                        d.CachedVer[i] = stateVer;
                    }

                    int b0 = sp * Lods;
                    if (ds.SkipLod1)
                    {
                        if (ds.HasImpostor)
                        {
                            float hw = SwapBandFrac * ds.Lod0M * 0.5f;
                            float l0Max = ds.Lod0M + hw + RebuildMoveM;
                            float impMin = Mathf.Max(0f, ds.Lod0M - hw - RebuildMoveM);
                            if (distSq <= l0Max * l0Max)
                            {
                                buckets[b0 + Lod0].Push(in instMat, in vp);
                                if (ds.CastShadows && (sp == PlanetVegetationLoader.FirTree || (vp.y >= 0.92f && vp.y <= 4.75f)))
                                    PushShadowProxy(sp, in instMat);
                            }
                            if (distSq >= impMin * impMin) buckets[b0 + Impostor].Push(in instMat, in vp);
                        }
                        else
                        {
                            buckets[b0 + Lod0].Push(in instMat, in vp);
                        }
                    }
                    else
                    {
                        float hw0 = SwapBandFrac * ds.Lod0M * 0.5f;
                        float l0Max = ds.Lod0M + hw0 + RebuildMoveM;
                        float l1Min = Mathf.Max(0f, ds.Lod0M - hw0 - RebuildMoveM);
                        if (distSq <= l0Max * l0Max)
                        {
                            buckets[b0 + Lod0].Push(in instMat, in vp);
                            if (ds.CastShadows && (sp == PlanetVegetationLoader.FirTree || (vp.y >= 0.92f && vp.y <= 4.75f)))
                                PushShadowProxy(sp, in instMat);
                        }
                        if (ds.HasImpostor)
                        {
                            float hw1 = SwapBandFrac * ds.Lod1M * 0.5f;
                            float l1Max = ds.Lod1M + hw1 + RebuildMoveM;
                            float impMin = Mathf.Max(0f, ds.Lod1M - hw1 - RebuildMoveM);
                            if (distSq >= l1Min * l1Min && distSq <= l1Max * l1Max) buckets[b0 + Lod1].Push(in instMat, in vp);
                            if (distSq >= impMin * impMin) buckets[b0 + Impostor].Push(in instMat, in vp);
                        }
                        else
                        {
                            if (distSq >= l1Min * l1Min) buckets[b0 + Lod1].Push(in instMat, in vp);
                        }
                    }
                }
            }

            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            Rebuilds++; RebuildMsSum += ms; if (ms > RebuildMsMax) RebuildMsMax = ms;
        }

        bool InFrustum(Vector3 q)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(q) < -CullRadiusM) return false;
            return true;
        }

        public string Describe()
        {
            string sp = "fir " + SpeciesTotals[0] + ", sapling " + SpeciesTotals[1] + ", small " + SpeciesTotals[2] + ", jacaranda " + SpeciesTotals[3] + ", shrub03 " + SpeciesTotals[4] + ", sorrel " + SpeciesTotals[5] + ", fern " + SpeciesTotals[6];
            return "seasonal veg (" + (fallback ? "FALLBACK" : "PolyHaven") + ", " + DistNote + ", baseTex " + (BaseTexBytes / (1024.0 * 1024.0)).ToString("F1") + " MiB, deltaVRAM " + (SeasonalVramBytes / (1024.0 * 1024.0)).ToString("F1") + " MiB): loaded max " + LoadedInstancesMax + " (" + sp + "), drawn max " + InstancesMax + " in " + DrawCallsMax + " draw calls (last " + DrawCallsLast + "), " + TrianglesMax + " tris max (last " + TrianglesLast + "); rebuilds " + Rebuilds + " (sum " + RebuildMsSum.ToString("F1") + " ms, max " + RebuildMsMax.ToString("F2") + " ms)";
        }

        public void Dispose()
        {
            Unhook();
            if (speciesGpu != null) for (int i = 0; i < speciesGpu.Length; i++) if (speciesGpu[i] != null) speciesGpu[i].Dispose();
            if (fbTree1 != null) UnityEngine.Object.Destroy(fbTree1);
            if (fbTree2 != null) UnityEngine.Object.Destroy(fbTree2);
            if (fbBush != null) UnityEngine.Object.Destroy(fbBush);
            if (fbMat != null) UnityEngine.Object.Destroy(fbMat);
        }
    }
}
