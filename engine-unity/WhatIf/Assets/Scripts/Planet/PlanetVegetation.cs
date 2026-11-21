using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using NightRacer.StreamingRuntime;
using UnityEngine;
using UnityEngine.Rendering;
using WhatIf.Planet;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-193: GPU-instanced real Poly Haven vegetation drawer (trees, saplings, shrubs, ferns) for the planet viewer.
    /// Reads nightracer.mesh.v1 + PNG textures once on a worker thread, builds DXT5 mip-coverage-preserved textures and meshes on the main thread,
    /// frustum-culls and buckets by species x LOD on camera move/turn, and submits Graphics.RenderMeshInstanced in chunks of 1000.
    /// Falls back loudly to WorldGenScatterMeshes if assets/thirdparty derivatives are missing.
    /// </summary>
    public sealed class PlanetVegetation : IDisposable
    {
        public const int Lod0 = 0, Lod1 = 1, Impostor = 2, Lods = 3;
        public const float RebuildMoveM = 4f, RebuildTurnDeg = 8f, WidenDeg = 14f, CullRadiusM = 14f;
        public const float SwapBandFrac = 0.24f, FarFadeFrac = 0.10f;
        const int Chunk = 1000;
        const int SCount = PlanetVegetationLoader.SpeciesCount;

        struct DistSpec { public float Lod0M, Lod1M, FarM; public bool SkipLod1, CastShadows, HasImpostor; }
        static readonly DistSpec[] MaxDists =
        {
            new DistSpec { Lod0M = 36f, Lod1M = 82f,  FarM = 300f, SkipLod1 = false, CastShadows = true,  HasImpostor = true  }, // fir_tree_01
            new DistSpec { Lod0M = 12f, Lod1M = 28f,  FarM = 80f,  SkipLod1 = false, CastShadows = false, HasImpostor = true  }, // fir_sapling
            new DistSpec { Lod0M = 36f, Lod1M = 0f,   FarM = 260f, SkipLod1 = true,  CastShadows = true,  HasImpostor = true  }, // tree_small_02
            new DistSpec { Lod0M = 38f, Lod1M = 0f,   FarM = 300f, SkipLod1 = true,  CastShadows = true,  HasImpostor = true  }, // jacaranda_tree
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
            new Color(0.78f, 0.82f, 0.74f, 1f), // fir_tree_01: deep conifer green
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

        sealed class SectorData { public Matrix4x4[] M; public byte[] Species; public Vector3[] P; public Bounds B; public int N; }
        readonly Dictionary<SectorId, SectorData> data = new Dictionary<SectorId, SectorData>();
        readonly Matrix4x4[][] buckets = new Matrix4x4[SCount * Lods][];
        readonly int[] counts = new int[SCount * Lods];
        readonly Matrix4x4[][] shadowBuckets = new Matrix4x4[SCount][];
        readonly int[] shadowCounts = new int[SCount];
        readonly MaterialPropertyBlock[] mpb = new MaterialPropertyBlock[SCount * Lods];
        readonly Plane[] planes = new Plane[6];

        Task<PlanetVegetationLoader.PackRaw> loadTask;
        PlanetVegetationLoader.SpeciesGpu[] speciesGpu;
        Mesh fbTree1, fbTree2, fbBush;
        Material fbMat, shadowMat;
        bool ready, fallback, fallbackLogged;
        double gpuBuildMs;

        bool dirty = true; Vector3 lastPos; Quaternion lastRot = Quaternion.identity; bool haveLast;
        Camera target; bool hooked;

        public int Rebuilds, DrawCallsLast, DrawCallsMax, InstancesLast, InstancesMax, TrianglesLast, TrianglesMax, LoadedInstances, LoadedInstancesMax;
        public double RebuildMsSum, RebuildMsMax, ReadMs;
        public readonly int[] SpeciesTotals = new int[SCount];
        public string StatusNote = "loading";

        public PlanetVegetation()
        {
            for (int i = 0; i < SCount * Lods; i++)
            {
                buckets[i] = new Matrix4x4[Chunk];
                mpb[i] = new MaterialPropertyBlock();
            }
            loadTask = PlanetVegetationLoader.BeginLoad();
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
                        mpb[b0].SetVector("_Fade", new Vector4(-1f, -0.5f, d.Lod0M - hw, d.Lod0M + hw)); mpb[b0].SetFloat("_Flip", 0f);
                        mpb[b2].SetVector("_Fade", new Vector4(d.Lod0M - hw, d.Lod0M + hw, d.FarM * (1f - FarFadeFrac), d.FarM)); mpb[b2].SetFloat("_Flip", 1f);
                    }
                    else
                    {
                        mpb[b0].SetVector("_Fade", new Vector4(-1f, -0.5f, d.FarM * (1f - FarFadeFrac), d.FarM)); mpb[b0].SetFloat("_Flip", 0f);
                    }
                }
                else
                {
                    float hw0 = SwapBandFrac * d.Lod0M * 0.5f;
                    float hw1 = SwapBandFrac * d.Lod1M * 0.5f;
                    mpb[b0].SetVector("_Fade", new Vector4(-1f, -0.5f, d.Lod0M - hw0, d.Lod0M + hw0)); mpb[b0].SetFloat("_Flip", 0f);
                    if (d.HasImpostor)
                    {
                        mpb[b1].SetVector("_Fade", new Vector4(d.Lod0M - hw0, d.Lod0M + hw0, d.Lod1M - hw1, d.Lod1M + hw1)); mpb[b1].SetFloat("_Flip", 1f);
                        mpb[b2].SetVector("_Fade", new Vector4(d.Lod1M - hw1, d.Lod1M + hw1, d.FarM * (1f - FarFadeFrac), d.FarM)); mpb[b2].SetFloat("_Flip", 0f);
                    }
                    else
                    {
                        mpb[b1].SetVector("_Fade", new Vector4(d.Lod0M - hw0, d.Lod0M + hw0, d.FarM * (1f - FarFadeFrac), d.FarM)); mpb[b1].SetFloat("_Flip", 1f);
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
                EnableFallback("RG-193 vegetation assets missing or invalid (" + raw.Error + "); falling back to procedural meshes.");
                return;
            }
            Material folSrc = Resources.Load<Material>("Planet/PlanetFoliageMat");
            Material barkSrc = Resources.Load<Material>("Planet/PlanetFoliageBarkMat");
            Material impSrc = Resources.Load<Material>("Planet/PlanetFoliageImpostorMat");
            shadowMat = Resources.Load<Material>("Planet/PlanetTreeShadowMat");
            if (folSrc == null || barkSrc == null || impSrc == null)
            {
                EnableFallback("RG-193 vegetation materials missing from Resources/Planet/; falling back to procedural meshes.");
                return;
            }
            var sw = Stopwatch.StartNew();
            try
            {
                speciesGpu = new PlanetVegetationLoader.SpeciesGpu[SCount];
                for (int s = 0; s < SCount; s++)
                {
                    var r = raw.Species[s];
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
                    g.FoliageMat = new Material(folSrc) { name = r.Id + "_fol_mat", enableInstancing = true };
                    g.FoliageMat.SetTexture("_MainTex", g.FoliageTex);
                    g.FoliageMat.SetColor("_Tint", SpeciesTints[s]);
                    if (s == PlanetVegetationLoader.ShrubSorrel || s == PlanetVegetationLoader.Fern02 || s == PlanetVegetationLoader.Shrub03)
                        g.FoliageMat.SetFloat("_WindAmp", 0.03f);

                    if (r.BarkPng != null)
                    {
                        g.BarkTex = PlanetVegetationLoader.LoadOpaqueTexture(r.BarkPng, TextureWrapMode.Repeat, r.Id + "_bark");
                        g.BarkMat = new Material(barkSrc) { name = r.Id + "_bark_mat", enableInstancing = true };
                        g.BarkMat.SetTexture("_MainTex", g.BarkTex);
                    }
                    if (g.HasImpostor)
                    {
                        g.Impostor = r.Impostor.ToUnityMesh(r.Id + "_impostor");
                        g.ImpostorTex = PlanetVegetationLoader.LoadCutoutTexture(r.ImpostorPng, 0.42f, TextureWrapMode.Clamp, r.Id + "_impostor");
                        g.ImpostorMat = new Material(impSrc) { name = r.Id + "_imp_mat", enableInstancing = true };
                        g.ImpostorMat.SetTexture("_MainTex", g.ImpostorTex);
                        g.ImpostorMat.SetColor("_Tint", SpeciesTints[s]);
                    }
                    if (activeDists[s].CastShadows)
                        g.ShadowProxy = PlanetVegetationLoader.BuildCanopyShadowProxy(s, r.Sidecar);
                    speciesGpu[s] = g;
                }
                gpuBuildMs = sw.Elapsed.TotalMilliseconds;
                ready = true;
                StatusNote = "RG-193 real vegetation ready (" + SCount + " species from " + raw.Dir + ", read " + raw.ReadMs.ToString("F0") + " ms, GPU " + gpuBuildMs.ToString("F0") + " ms)";
                UnityEngine.Debug.Log(StatusNote);
            }
            catch (Exception e)
            {
                EnableFallback("RG-193 vegetation GPU upload failed (" + e.Message + "); falling back to procedural meshes.");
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

        public void AddMatrices(SectorId id, Matrix4x4[] m, byte[] species, Vector3[] p, int n)
        {
            Remove(id);
            if (n == 0) return;
            var d = new SectorData { M = m, Species = species, P = p, N = n };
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
            SectorData d;
            if (!data.TryGetValue(id, out d)) return;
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
            Vector3 p = cam.transform.position; Quaternion r = cam.transform.rotation;
            if (dirty || !haveLast || (p - lastPos).sqrMagnitude > RebuildMoveM * RebuildMoveM || Quaternion.Angle(r, lastRot) > RebuildTurnDeg)
            {
                Rebuild(cam, p);
                lastPos = p; lastRot = r; haveLast = true; dirty = false;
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
                    int b = s * Lods + lod;
                    int n = counts[b];
                    if (n == 0) continue;

                    Mesh mesh = lod == Lod0 ? g.Lod0 : (lod == Lod1 ? g.Lod1 : g.Impostor);
                    if (mesh == null) continue;
                    int[] slots = lod == Lod0 ? g.Lod0Slots : (lod == Lod1 ? g.Lod1Slots : null);

                    if (lod == Impostor)
                    {
                        var rp = new RenderParams(g.ImpostorMat) { worldBounds = worldBounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, matProps = mpb[b] };
                        for (int o = 0; o < n; o += Chunk)
                        {
                            int k = Math.Min(Chunk, n - o);
                            Graphics.RenderMeshInstanced(rp, mesh, 0, buckets[b], k, o);
                            calls++;
                        }
                        insts += n;
                        tris += n * 2;
                    }
                    else
                    {
                        for (int sm = 0; sm < mesh.subMeshCount; sm++)
                        {
                            bool isBark = slots != null && slots[sm] == 0 && g.BarkMat != null;
                            Material smat = isBark ? g.BarkMat : g.FoliageMat;
                            var rp = new RenderParams(smat)
                            {
                                worldBounds = worldBounds,
                                shadowCastingMode = ShadowCastingMode.Off,
                                receiveShadows = false,
                                matProps = mpb[b]
                            };
                            for (int o = 0; o < n; o += Chunk)
                            {
                                int k = Math.Min(Chunk, n - o);
                                Graphics.RenderMeshInstanced(rp, mesh, sm, buckets[b], k, o);
                                calls++;
                            }
                            tris += n * (int)(mesh.GetIndexCount(sm) / 3);
                        }
                        insts += n;
                    }
                }
                int sc = shadowCounts[s];
                if (cast && sc > 0 && g.ShadowProxy != null && shadowMat != null)
                {
                    var srp = new RenderParams(shadowMat) { worldBounds = worldBounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                    for (int o = 0; o < sc; o += Chunk)
                    {
                        int k = Math.Min(Chunk, sc - o);
                        Graphics.RenderMeshInstanced(srp, g.ShadowProxy, 0, shadowBuckets[s], k, o);
                        calls++;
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
                    int b = s * Lods + lod;
                    int n = counts[b];
                    if (n == 0) continue;
                    Mesh m = !isTree ? fbBush : (lod == Impostor ? fbTree2 : fbTree1);
                    var rp = new RenderParams(fbMat) { worldBounds = worldBounds, shadowCastingMode = cast ? ShadowCastingMode.On : ShadowCastingMode.Off, receiveShadows = false, matProps = mpb[b] };
                    for (int o = 0; o < n; o += Chunk)
                    {
                        int k = Math.Min(Chunk, n - o);
                        Graphics.RenderMeshInstanced(rp, m, 0, buckets[b], k, o);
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

        void Push(int b, in Matrix4x4 m)
        {
            if (counts[b] == buckets[b].Length) Array.Resize(ref buckets[b], buckets[b].Length * 2);
            buckets[b][counts[b]++] = m;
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
            for (int b = 0; b < SCount * Lods; b++) counts[b] = 0;
            for (int s = 0; s < SCount; s++) shadowCounts[s] = 0;
            float vfov = Mathf.Min(cam.fieldOfView + 2f * WidenDeg, 150f);
            Matrix4x4 proj = Matrix4x4.Perspective(vfov, cam.aspect, 0.3f, maxDist + RebuildMoveM + 30f);
            GeometryUtility.CalculateFrustumPlanes(proj * cam.worldToCameraMatrix, planes);
            float r2 = maxDist + RebuildMoveM;

            foreach (var kv in data)
            {
                SectorData d = kv.Value;
                if (!GeometryUtility.TestPlanesAABB(planes, d.B)) continue;
                Vector3 c = d.B.center, e = d.B.extents;
                float dx = Mathf.Max(0f, Mathf.Abs(p.x - c.x) - e.x), dy = Mathf.Max(0f, Mathf.Abs(p.y - c.y) - e.y), dz = Mathf.Max(0f, Mathf.Abs(p.z - c.z) - e.z);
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
                    if (!InFrustum(q + new Vector3(0, cullH, 0))) continue;

                    if (ds.CastShadows && distSq <= 88f * 88f)
                        PushShadowProxy(sp, in d.M[i]);

                    int b0 = sp * Lods;
                    if (ds.SkipLod1)
                    {
                        if (ds.HasImpostor)
                        {
                            float hw = SwapBandFrac * ds.Lod0M * 0.5f;
                            float l0Max = ds.Lod0M + hw + RebuildMoveM;
                            float impMin = Mathf.Max(0f, ds.Lod0M - hw - RebuildMoveM);
                            if (distSq <= l0Max * l0Max) Push(b0 + Lod0, d.M[i]);
                            if (distSq >= impMin * impMin) Push(b0 + Impostor, d.M[i]);
                        }
                        else
                        {
                            Push(b0 + Lod0, d.M[i]);
                        }
                    }
                    else
                    {
                        float hw0 = SwapBandFrac * ds.Lod0M * 0.5f;
                        float l0Max = ds.Lod0M + hw0 + RebuildMoveM;
                        float l1Min = Mathf.Max(0f, ds.Lod0M - hw0 - RebuildMoveM);
                        if (distSq <= l0Max * l0Max) Push(b0 + Lod0, d.M[i]);
                        if (ds.HasImpostor)
                        {
                            float hw1 = SwapBandFrac * ds.Lod1M * 0.5f;
                            float l1Max = ds.Lod1M + hw1 + RebuildMoveM;
                            float impMin = Mathf.Max(0f, ds.Lod1M - hw1 - RebuildMoveM);
                            if (distSq >= l1Min * l1Min && distSq <= l1Max * l1Max) Push(b0 + Lod1, d.M[i]);
                            if (distSq >= impMin * impMin) Push(b0 + Impostor, d.M[i]);
                        }
                        else
                        {
                            if (distSq >= l1Min * l1Min) Push(b0 + Lod1, d.M[i]);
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
            return "veg (" + (fallback ? "FALLBACK" : "real") + ", " + DistNote + "): loaded max " + LoadedInstancesMax + " (" + sp + "), drawn max " + InstancesMax + " in " + DrawCallsMax + " draw calls (last " + DrawCallsLast + "), " + TrianglesMax + " tris max (last " + TrianglesLast + "); rebuilds " + Rebuilds + " (sum " + RebuildMsSum.ToString("F1") + " ms, max " + RebuildMsMax.ToString("F2") + " ms)";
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
