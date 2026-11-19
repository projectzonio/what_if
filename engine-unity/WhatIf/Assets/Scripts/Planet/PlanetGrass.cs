using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using WhatIf.Planet;
using WhatIf.Planet.Surface;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-187 / RG-193: merged-mesh grass tufts within ~40 m of the camera, on natural ground only (no road / street / verge, no beach, no steep slope, thinner in forest).
    /// RG-193 replaces the procedural blades with the 5 RG-191 grass_medium_02 card tuft variants + 4x2 atlas (falls back to procedural blades if missing). No shadow casting.
    /// </summary>
    public sealed class PlanetGrassLayer : IDisposable
    {
        public const float Radius = 42f; public const int MaxInstances = 8000; const int PerCell = 20;
        readonly Mesh fallbackMesh; readonly Material mat; Material seasonalMat; readonly Matrix4x4[] all = new Matrix4x4[MaxInstances]; readonly byte[] variants = new byte[MaxInstances];
        readonly Vector4[] tuftPheno = new Vector4[MaxInstances];
        Mesh frameMesh;
        Vector3[] tv; Vector2[] tuv0; Vector4[] tuv1, tuv2; int[] tidx;
        Vector3[][] tmplV; Vector2[][] tmplUv; float[][] tmplW; int[][] tmplI; int tmplCount;
        Texture2D atlasTex, phenoTex;
        Task<PlanetVegetationLoader.PackRaw> loadTask;
        Task<PlanetVegetationSeasonalLoader.SeasonalPackRaw> seasonalTask;
        bool cardsChecked, useCards, useSeasonal;
        int count, logs, lastStateVer = -1; Vector3 builtAt = new Vector3(1e9f, 0, 0); int sig = -1;
        public long SeasonalVramBytes { get; private set; }
        public int Instances => count;
        public int Triangles { get; private set; }
        public double BuildMs;

        public PlanetGrassLayer()
        {
            PlanetSeasonalVegState.InitFromArgs();
            fallbackMesh = BuildTuft();
            Shader sh = Resources.Load<Shader>("Planet/PlanetGrass");
            mat = new Material(sh) { name = "planet grass" };
            frameMesh = new Mesh { name = "planet grass merged" }; frameMesh.indexFormat = IndexFormat.UInt32; frameMesh.MarkDynamic();
            SetFallbackTemplates();
            if (PlanetSeasonalVegState.Enabled) seasonalTask = PlanetVegetationSeasonalLoader.BeginLoad();
            else loadTask = PlanetVegetationLoader.BeginLoad();
        }

        void SetFallbackTemplates()
        {
            tmplCount = 1;
            tmplV = new[] { fallbackMesh.vertices };
            Vector2[] uvs = fallbackMesh.uv;
            var w = new float[uvs.Length];
            for (int i = 0; i < uvs.Length; i++) w[i] = uvs[i].y;
            tmplUv = new[] { uvs };
            tmplW = new[] { w };
            tmplI = new[] { fallbackMesh.triangles };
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
                        tmplV = new Vector3[n][]; tmplUv = new Vector2[n][]; tmplW = new float[n][]; tmplI = new int[n][];
                        for (int t = 0; t < n; t++)
                        {
                            var td = mg.Stages[t];
                            tmplV[t] = td.Pos; tmplUv[t] = td.Uv; tmplI[t] = td.Indices;
                            var w = new float[td.Col.Length];
                            for (int i = 0; i < w.Length; i++) w[i] = td.Col[i].a / 255f;
                            tmplW[t] = w;
                        }
                        tmplCount = n;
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
                tmplV = new Vector3[n][]; tmplUv = new Vector2[n][]; tmplW = new float[n][]; tmplI = new int[n][];
                for (int t = 0; t < n; t++)
                {
                    var td = raw.Grass.Tufts[t];
                    tmplV[t] = td.Pos; tmplUv[t] = td.Uv; tmplI[t] = td.Indices;
                    var w = new float[td.Col.Length];
                    for (int i = 0; i < w.Length; i++) w[i] = td.Col[i].a / 255f;
                    tmplW[t] = w;
                }
                tmplCount = n;
                mat.SetTexture("_MainTex", atlasTex);
                mat.SetFloat("_UseTex", 1f);
                useCards = true;
                sig = -1;   // force rebuild with real grass cards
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
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var idx = new List<int>();
            for (int b = 0; b < 6; b++)
            {
                float a = b * 1.0472f + 0.3f * (b & 1), r = 0.10f + 0.04f * (b % 3), h = 0.38f + 0.14f * ((b * 5) % 4) / 3f, lean = 0.10f + 0.05f * (b % 2), w = 0.035f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)), side = new Vector3(-dir.z, 0, dir.x), bas = dir * r;
                int o = v.Count;
                v.Add(bas - side * w); uv.Add(new Vector2(0, 0)); v.Add(bas + side * w); uv.Add(new Vector2(1, 0));
                v.Add(bas + dir * lean + Vector3.up * h); uv.Add(new Vector2(0.5f, 1));
                idx.Add(o); idx.Add(o + 1); idx.Add(o + 2);
            }
            var m = new Mesh { name = "grass tuft" }; m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(idx, 0); return m;
        }

        static uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352dU; x ^= x >> 15; x *= 0x846ca68bU; x ^= x >> 16; return x; }

        /// <summary>Call once per frame after the sectors were synced. sig changes whenever the sector set / frame changed.</summary>
        internal void Update(Vector3 cam, Dictionary<WhatIf.Planet.SectorId, PObj> sectors, int signature, bool shadowsOff = true)
        {
            EnsureCards();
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
            if (signature != sig || (cam - builtAt).sqrMagnitude > 100f) { builtAt = cam; int prevCount = count; Rebuild(cam, sectors); if (count > 0 || prevCount > 0) BuildMesh(); sig = signature; }
            camPos = cam; if (target == null) { Camera c = Camera.main; if (c == null && Camera.allCamerasCount > 0) c = Camera.allCameras[0]; if (c != null) SetCamera(c); }
        }

        Vector3 camPos; Camera target; bool hooked;
        public void SetCamera(Camera c) { target = c; if (!hooked) { RenderPipelineManager.beginCameraRendering += OnBegin; hooked = true; } }
        void OnBegin(ScriptableRenderContext ctx, Camera c)
        {
            if (c != target || c == null || count == 0) return;
            Material activeMat = (useSeasonal && seasonalMat != null) ? seasonalMat : mat;
            var rp = new RenderParams(activeMat) { worldBounds = new Bounds(builtAt, Vector3.one * (2f * Radius + 60f)), shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            Graphics.RenderMesh(rp, frameMesh, 0, Matrix4x4.identity);
        }

        void Rebuild(Vector3 cam, Dictionary<WhatIf.Planet.SectorId, PObj> sectors)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); count = 0; const int V = SectorMeshData.V; float r2 = Radius * Radius;
            foreach (var kv in sectors)
            {
                PObj p = kv.Value; SectorMeshData d = p.Data; if (d == null || !d.Emitted) continue;
                var ex = PlanetGround.Of(d); if (ex == null) continue;
                Matrix4x4 m = p.Go.transform.localToWorldMatrix; Vector3 c = p.Go.transform.TransformPoint(p.Mesh.bounds.center);
                float maxSqr = p.Mesh.bounds.extents.magnitude + Radius;
                if ((c - cam).sqrMagnitude > maxSqr * maxSqr) continue;
                var vt = d.Verts; var g = ex.G;
                float cellMax = Radius + 48f;
                float cellMaxSq = cellMax * cellMax;
                for (int j = 0; j < V - 1; j++)
                    for (int i = 0; i < V - 1; i++)
                    {
                        int a = j * V + i, b = a + 1, cc = a + V, dd = cc + 1;
                        Vector3 pc = m.MultiplyPoint3x4((vt[a].pos + vt[dd].pos) * 0.5f); float dx = pc.x - cam.x, dy = pc.y - cam.y, dz = pc.z - cam.z;
                        if (dx * dx + dy * dy + dz * dz > cellMaxSq) continue;
                        float minEff = 1e9f, maxForest = 0, minH = 1e9f, minNy = 1; var eff = ex.Eff;
                        for (int q = 0; q < 4; q++)
                        {
                            int n = q == 0 ? a : (q == 1 ? b : (q == 2 ? cc : dd));
                            minEff = Mathf.Min(minEff, eff[n]);
                            maxForest = Mathf.Max(maxForest, g[n].forest); minH = Mathf.Min(minH, g[n].h); minNy = Mathf.Min(minNy, vt[n].nrm.y);
                        }
                        if (minEff < 2.2f || minH < 2.5f || minNy < 0.8f) continue;
                        float dens = 1f - 0.45f * maxForest;
                        uint seed = Hash((uint)(d.Id.Col * 73856093) ^ (uint)(d.Id.Row * 19349663) ^ (uint)(d.Id.Face * 83492791) ^ (uint)(a * 2654435761u));
                        PhenologySample cellPh = default;
                        if (useSeasonal)
                        {
                            var surf = new SurfaceSample { HeightM = minH, Forest = maxForest, Biome = Biome.Temperate };
                            cellPh = PlanetPhenology.Sample(new Vec3(0, 0.5, 0.866), in surf, PlanetSeasonalVegState.YearPhase, PlanetSeasonalVegState.AxialTiltDeg, seed);
                        }
                        for (int k = 0; k < PerCell; k++)
                        {
                            seed = Hash(seed + 0x9e3779b9u); float fx = (seed & 0xffff) / 65535f; seed = Hash(seed + 0x9e3779b9u); float fy = (seed & 0xffff) / 65535f; seed = Hash(seed + 0x9e3779b9u); float fr = (seed & 0xffff) / 65535f;
                            if (fr > dens) continue;
                            Vector3 pl = Vector3.Lerp(Vector3.Lerp(vt[a].pos, vt[b].pos, fx), Vector3.Lerp(vt[cc].pos, vt[dd].pos, fx), fy);
                            Vector3 wp = m.MultiplyPoint3x4(pl); float ddx = wp.x - cam.x, ddy = wp.y - cam.y, ddz = wp.z - cam.z;
                            float distSq = ddx * ddx + ddy * ddy + ddz * ddz;
                            if (distSq > r2) continue;
                            if (count >= MaxInstances) { BuildMs = sw.Elapsed.TotalMilliseconds; return; }
                            float yaw = ((seed >> 16) & 0xffff) / 65535f * 360f; Quaternion rot = p.Go.transform.rotation * Quaternion.Euler(0, yaw, 0);
                            if (useSeasonal)
                            {
                                float gEff = PlanetSeasonalVegState.GrowthAuto ? Mathf.Clamp(cellPh.Growth * (0.85f + 0.30f * ((seed & 0xff) / 255f)), 0.15f, 1.0f) : PlanetSeasonalVegState.GrowthOverride;
                                float sEff = PlanetSeasonalVegState.SeasonAuto ? cellPh.Season : PlanetSeasonalVegState.SeasonOverride;
                                float cPhase = ((seed >> 24) & 0xff) / 255f;
                                tuftPheno[count] = new Vector4(gEff, sEff, cellPh.WinterSnowFactor, cPhase);
                                // Mid/far tufts use full growth variant so meadow flowers stay visible across the entire 42 m radius
                                variants[count] = (byte)Mathf.Clamp(Mathf.RoundToInt(gEff * (tmplCount - 1)), 0, tmplCount - 1);
                            }
                            else
                            {
                                variants[count] = (byte)(((seed >> 8) & 0xff) % tmplCount);
                            }
                            all[count++] = Matrix4x4.TRS(wp, rot, Vector3.one);
                        }
                    }
            }
            BuildMs = sw.Elapsed.TotalMilliseconds;
            if (logs++ < 40) Debug.Log("RG-193 grass (" + (useCards ? "cards" : "fallback") + "): " + count + " tufts, " + BuildMs.ToString("F2") + " ms, sectors " + sectors.Count);
        }

        void BuildMesh()
        {
            int n = 0, ni = 0;
            for (int k = 0; k < count; k++) { int t = variants[k]; n += tmplV[t].Length; ni += tmplI[t].Length; }
            if (tv == null || tv.Length < n) { tv = new Vector3[n + 4096]; tuv0 = new Vector2[n + 4096]; tuv1 = new Vector4[n + 4096]; tuv2 = new Vector4[n + 4096]; }
            if (tidx == null || tidx.Length < ni) { tidx = new int[ni + 8192]; }
            int vo = 0, io = 0;
            for (int k = 0; k < count; k++)
            {
                int t = variants[k];
                Vector3[] sv = tmplV[t]; Vector2[] suv = tmplUv[t]; float[] sw = tmplW[t]; int[] si = tmplI[t];
                Matrix4x4 m = all[k]; Vector3 org = m.GetColumn(3);
                Vector4 ph = useSeasonal ? tuftPheno[k] : new Vector4(1f, 3f, 0f, 0.5f);
                for (int v = 0; v < sv.Length; v++)
                {
                    tv[vo + v] = m.MultiplyPoint3x4(sv[v]);
                    tuv0[vo + v] = suv[v];
                    tuv1[vo + v] = new Vector4(sw[v], org.x, org.y, org.z);
                    tuv2[vo + v] = ph;
                }
                for (int i = 0; i < si.Length; i++) tidx[io + i] = vo + si[i];
                vo += sv.Length; io += si.Length;
            }
            frameMesh.Clear();
            Triangles = ni / 3;
            if (count == 0) return;
            frameMesh.SetVertices(tv, 0, n);
            frameMesh.SetUVs(0, tuv0, 0, n);
            frameMesh.SetUVs(1, tuv1, 0, n);
            if (useSeasonal) frameMesh.SetUVs(2, tuv2, 0, n);
            frameMesh.SetIndices(tidx, 0, ni, MeshTopology.Triangles, 0, false);
            frameMesh.bounds = new Bounds(builtAt, Vector3.one * (2f * Radius + 60f));
        }

        public void Dispose()
        {
            if (hooked) { RenderPipelineManager.beginCameraRendering -= OnBegin; hooked = false; }
            UnityEngine.Object.Destroy(fallbackMesh);
            UnityEngine.Object.Destroy(frameMesh);
            UnityEngine.Object.Destroy(mat);
            if (seasonalMat != null) UnityEngine.Object.Destroy(seasonalMat);
            if (atlasTex != null) UnityEngine.Object.Destroy(atlasTex);
            if (phenoTex != null) UnityEngine.Object.Destroy(phenoTex);
        }
    }
}
