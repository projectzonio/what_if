using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NightRacer.StreamingRuntime;
using UnityEngine;
using UnityEngine.Rendering;
using WhatIf.Planet;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-194: GPU-instanced procedural house drawer for the planet viewer.
    /// Builds 12 deterministic house variants (LOD0 + LOD1) once at start, loads the 5 CC0 PBR texture sets via PlanetGround.LoadSet,
    /// frustum-culls and buckets by variant x LOD on camera move/turn, and submits Graphics.RenderMeshInstanced in chunks of 1000.
    /// </summary>
    public sealed class PlanetHouses : IDisposable
    {
        public const int Lod0 = 0, Lod1 = 1, Lods = 2;
        public const int VCount = PlanetHouseMeshes.VariantCount;
        public const float RebuildMoveM = 12f, RebuildTurnDeg = 8f, WidenDeg = 14f, CullRadiusM = 12f;
        public const float SwapBandFrac = 0.08f, FarFadeFrac = 0.10f;
        const int Chunk = 1000;

        static bool PresetIsLow()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--graphics-lab")
                    return Path.GetFileNameWithoutExtension(args[i + 1]).ToLowerInvariant().Contains("low");
            return false;
        }

        readonly float lod0M, farM;
        sealed class SectorData { public Matrix4x4[] M; public byte[] Var; public Vector3[] P; public Bounds B; public int N; }
        readonly Dictionary<SectorId, SectorData> data = new Dictionary<SectorId, SectorData>();
        readonly Matrix4x4[][] buckets = new Matrix4x4[VCount * Lods][];
        readonly int[] counts = new int[VCount * Lods];
        readonly MaterialPropertyBlock[] mpb = new MaterialPropertyBlock[VCount * Lods];
        readonly Plane[] planes = new Plane[6];

        Mesh[] lod0Meshes, lod1Meshes;
        Material[] wallMats, roofMats;
        Material trimMat, glassMat;
        readonly List<Material> ownedMats = new List<Material>();
        bool ready, fallback;

        bool dirty = true;
        Vector3 lastPos;
        Quaternion lastRot = Quaternion.identity;
        bool haveLast;
        Camera target;
        bool hooked;

        public int Rebuilds, DrawCallsLast, DrawCallsMax, InstancesLast, InstancesMax, TrianglesLast, TrianglesMax, LoadedInstances, LoadedInstancesMax;
        public double RebuildMsSum, RebuildMsMax, InitMs;
        public readonly int[] VariantTotals = new int[VCount];
        public string StatusNote = "init";

        public PlanetHouses()
        {
            bool low = PresetIsLow();
            lod0M = low ? 85f : 120f;
            farM = low ? 320f : 600f;
            for (int i = 0; i < VCount * Lods; i++)
            {
                buckets[i] = new Matrix4x4[Chunk];
                mpb[i] = new MaterialPropertyBlock();
            }
            ApplyFadeBlocks();
            InitGpu();
        }

        void ApplyFadeBlocks()
        {
            float hw = SwapBandFrac * lod0M * 0.5f;
            for (int v = 0; v < VCount; v++)
            {
                int b0 = v * Lods + Lod0, b1 = v * Lods + Lod1;
                mpb[b0].SetVector("_Fade", new Vector4(-1f, -0.5f, lod0M - hw, lod0M + hw));
                mpb[b0].SetFloat("_Flip", 0f);
                mpb[b1].SetVector("_Fade", new Vector4(lod0M - hw, lod0M + hw, farM * (1f - FarFadeFrac), farM));
                mpb[b1].SetFloat("_Flip", 1f);
            }
        }

        void InitGpu()
        {
            var sw = Stopwatch.StartNew();
            PlanetHouseMeshes.BuildAll(out lod0Meshes, out lod1Meshes);

            Material wallSrc = Resources.Load<Material>("Planet/PlanetHouseWallMat");
            Material roofSrc = Resources.Load<Material>("Planet/PlanetHouseRoofMat");
            Material trimSrc = Resources.Load<Material>("Planet/PlanetHouseTrimMat");
            Material glassSrc = Resources.Load<Material>("Planet/PlanetHouseGlassMat");
            string texDir = PlanetGround.FindDir();

            if (wallSrc == null || roofSrc == null || trimSrc == null || glassSrc == null || texDir == null)
            {
                fallback = true;
                StatusNote = "fallback (" + (texDir == null ? "no texDir" : "missing PlanetHouse*Mat") + ")";
                InitMs = sw.Elapsed.TotalMilliseconds;
                ready = true;
                return;
            }

            try
            {
                var plaster = PlanetGround.LoadSet(texDir, "polyhaven-plastered_wall_02", 1024);
                var brick = PlanetGround.LoadSet(texDir, "polyhaven-brick_wall_006", 1024);
                var clay = PlanetGround.LoadSet(texDir, "polyhaven-clay_roof_tiles_02", 1024);
                var slate = PlanetGround.LoadSet(texDir, "polyhaven-patterned_slate_tiles", 1024);
                var concrete = PlanetGround.LoadSet(texDir, "polyhaven-concrete_layers_02", 512);

                wallMats = new Material[VCount];
                roofMats = new Material[VCount];
                for (int v = 0; v < VCount; v++)
                {
                    var s = PlanetHouseMeshes.Specs[v];
                    var wSet = s.WallKind == PlanetHouseMeshes.WallMatKind.Brick ? brick : plaster;
                    var wm = new Material(wallSrc) { name = "house_wall_" + v, enableInstancing = true };
                    wm.SetTexture("_TexA", wSet.A);
                    wm.SetTexture("_TexB", wSet.B);
                    wm.SetColor("_Tint", s.WallTint);
                    wm.SetFloat("_UvScale", s.WallKind == PlanetHouseMeshes.WallMatKind.Brick ? 0.55f : 0.35f);
                    wm.SetFloat("_Desaturate", s.WallKind == PlanetHouseMeshes.WallMatKind.Brick ? 0.22f : 0.12f);
                    wm.SetFloat("_NormalStr", s.WallKind == PlanetHouseMeshes.WallMatKind.Brick ? 1.15f : 0.85f);
                    wm.SetFloat("_MirrorU", s.WallKind == PlanetHouseMeshes.WallMatKind.Plaster ? 1f : 0f);
                    wallMats[v] = wm;
                    ownedMats.Add(wm);

                    var rSet = s.RoofKind == PlanetHouseMeshes.RoofMatKind.Slate ? slate : clay;
                    var rm = new Material(roofSrc) { name = "house_roof_" + v, enableInstancing = true };
                    rm.SetTexture("_TexA", rSet.A);
                    rm.SetTexture("_TexB", rSet.B);
                    rm.SetColor("_Tint", s.RoofTint);
                    rm.SetFloat("_UvScale", s.RoofKind == PlanetHouseMeshes.RoofMatKind.Slate ? 0.55f : 0.65f);
                    rm.SetFloat("_Desaturate", s.RoofKind == PlanetHouseMeshes.RoofMatKind.Clay ? 0.25f : 0.10f);
                    roofMats[v] = rm;
                    ownedMats.Add(rm);
                }

                trimMat = new Material(trimSrc) { name = "house_trim", enableInstancing = true };
                trimMat.SetTexture("_TexA", concrete.A);
                trimMat.SetTexture("_TexB", concrete.B);
                ownedMats.Add(trimMat);

                glassMat = new Material(glassSrc) { name = "house_glass", enableInstancing = true };
                ownedMats.Add(glassMat);

                int maxL0 = 0, maxL1 = 0;
                for (int v = 0; v < VCount; v++)
                {
                    int t0 = (int)(lod0Meshes[v].triangles.Length / 3);
                    int t1 = (int)(lod1Meshes[v].triangles.Length / 3);
                    if (t0 > maxL0) maxL0 = t0;
                    if (t1 > maxL1) maxL1 = t1;
                }
                StatusNote = "ready (" + VCount + " variants, LOD0<=" + maxL0 + " tris, LOD1<=" + maxL1 + " tris, " + (int)lod0M + "/" + (int)farM + " m)";
            }
            catch (Exception ex)
            {
                fallback = true;
                StatusNote = "fallback (" + ex.Message + ")";
            }
            InitMs = sw.Elapsed.TotalMilliseconds;
            ready = true;
        }

        public void SetCamera(Camera cam)
        {
            target = cam;
            if (!hooked && cam != null)
            {
                RenderPipelineManager.beginCameraRendering += OnCamera;
                hooked = true;
            }
        }

        public void Unhook()
        {
            if (hooked)
            {
                RenderPipelineManager.beginCameraRendering -= OnCamera;
                hooked = false;
            }
        }

        public void AddMatrices(SectorId id, Matrix4x4[] world, byte[] variant, Vector3[] pos, int count)
        {
            if (count <= 0) { Remove(id); return; }
            SectorData d;
            if (!data.TryGetValue(id, out d))
            {
                d = new SectorData();
                data[id] = d;
            }
            else
            {
                LoadedInstances -= d.N;
                for (int i = 0; i < d.N; i++) if (d.Var[i] < VCount) VariantTotals[d.Var[i]]--;
            }

            if (d.M == null || d.M.Length < count)
            {
                d.M = new Matrix4x4[count];
                d.Var = new byte[count];
                d.P = new Vector3[count];
            }
            Array.Copy(world, d.M, count);
            Array.Copy(variant, d.Var, count);
            Array.Copy(pos, d.P, count);
            d.N = count;

            Vector3 mn = pos[0], mx = pos[0];
            for (int i = 1; i < count; i++)
            {
                Vector3 q = pos[i];
                if (q.x < mn.x) mn.x = q.x; if (q.y < mn.y) mn.y = q.y; if (q.z < mn.z) mn.z = q.z;
                if (q.x > mx.x) mx.x = q.x; if (q.y > mx.y) mx.y = q.y; if (q.z > mx.z) mx.z = q.z;
            }
            d.B = new Bounds((mn + mx) * 0.5f, mx - mn + new Vector3(16f, 20f, 16f));

            LoadedInstances += count;
            if (LoadedInstances > LoadedInstancesMax) LoadedInstancesMax = LoadedInstances;
            for (int i = 0; i < count; i++) if (variant[i] < VCount) VariantTotals[variant[i]]++;
            dirty = true;
        }

        public void Remove(SectorId id)
        {
            SectorData d;
            if (!data.TryGetValue(id, out d)) return;
            LoadedInstances -= d.N;
            for (int i = 0; i < d.N; i++) if (d.Var[i] < VCount) VariantTotals[d.Var[i]]--;
            data.Remove(id);
            dirty = true;
        }

        void OnCamera(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != target || data.Count == 0 || !ready || fallback) return;
            Vector3 p = cam.transform.position;
            Quaternion r = cam.transform.rotation;
            if (dirty || !haveLast || (p - lastPos).sqrMagnitude >= RebuildMoveM * RebuildMoveM || Quaternion.Angle(r, lastRot) >= RebuildTurnDeg)
            {
                Rebuild(cam, p);
                lastPos = p;
                lastRot = r;
                haveLast = true;
                dirty = false;
            }

            int calls = 0, insts = 0, tris = 0;
            bool cast = WorldGenScatter.CastShadows;
            var worldBounds = new Bounds(p, Vector3.one * (2f * farM + 80f));

            for (int v = 0; v < VCount; v++)
            {
                for (int lod = 0; lod < Lods; lod++)
                {
                    int b = v * Lods + lod;
                    int n = counts[b];
                    if (n == 0) continue;
                    Mesh mesh = lod == Lod0 ? lod0Meshes[v] : lod1Meshes[v];
                    if (mesh == null) continue;
                    ShadowCastingMode scm = cast ? ShadowCastingMode.On : ShadowCastingMode.Off;

                    for (int sm = 0; sm < mesh.subMeshCount; sm++)
                    {
                        Material mat = sm == PlanetHouseMeshes.SubWall ? wallMats[v]
                            : (sm == PlanetHouseMeshes.SubRoof ? roofMats[v]
                            : (sm == PlanetHouseMeshes.SubTrim ? trimMat : glassMat));
                        if (mat == null) continue;
                        var rp = new RenderParams(mat)
                        {
                            worldBounds = worldBounds,
                            shadowCastingMode = sm == PlanetHouseMeshes.SubGlass ? ShadowCastingMode.Off : scm,
                            receiveShadows = true,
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
            DrawCallsLast = calls;
            InstancesLast = insts;
            TrianglesLast = tris;
            if (calls > DrawCallsMax) DrawCallsMax = calls;
            if (insts > InstancesMax) InstancesMax = insts;
            if (tris > TrianglesMax) TrianglesMax = tris;
        }

        void Push(int b, in Matrix4x4 m)
        {
            if (counts[b] == buckets[b].Length) Array.Resize(ref buckets[b], buckets[b].Length * 2);
            buckets[b][counts[b]++] = m;
        }

        void Rebuild(Camera cam, Vector3 p)
        {
            long t0 = Stopwatch.GetTimestamp();
            for (int b = 0; b < VCount * Lods; b++) counts[b] = 0;
            float vfov = Mathf.Min(cam.fieldOfView + 2f * WidenDeg, 150f);
            Matrix4x4 proj = Matrix4x4.Perspective(vfov, cam.aspect, 0.3f, farM + RebuildMoveM + 30f);
            GeometryUtility.CalculateFrustumPlanes(proj * cam.worldToCameraMatrix, planes);
            float r2 = farM + RebuildMoveM;
            float hw = SwapBandFrac * lod0M * 0.5f;
            float l0Max = lod0M + hw + RebuildMoveM;
            float l1Min = Mathf.Max(0f, lod0M - hw - RebuildMoveM);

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
                    if (distSq > r2 * r2) continue;
                    if (!InFrustum(q + new Vector3(0f, 3.5f, 0f))) continue;
                    byte vr = d.Var[i];
                    if (vr >= VCount) vr = 0;
                    int b0 = vr * Lods;
                    if (distSq <= l0Max * l0Max) Push(b0 + Lod0, d.M[i]);
                    if (distSq >= l1Min * l1Min) Push(b0 + Lod1, d.M[i]);
                }
            }
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            Rebuilds++;
            RebuildMsSum += ms;
            if (ms > RebuildMsMax) RebuildMsMax = ms;
        }

        bool InFrustum(Vector3 q)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(q) < -CullRadiusM) return false;
            return true;
        }

        public string Describe()
        {
            return "houses (" + StatusNote + "): loaded max " + LoadedInstancesMax + ", drawn max " + InstancesMax + " in " + DrawCallsMax + " draw calls (last " + DrawCallsLast + "), " + TrianglesMax + " tris max (last " + TrianglesLast + "); rebuilds " + Rebuilds + " (sum " + RebuildMsSum.ToString("F1") + " ms, max " + RebuildMsMax.ToString("F2") + " ms); init " + InitMs.ToString("F0") + " ms";
        }

        public void GetNearHouses(Vector3 near, float radiusM, List<Matrix4x4> outMats)
        {
            outMats.Clear();
            float r2 = radiusM * radiusM;
            foreach (var kv in data)
            {
                SectorData d = kv.Value;
                for (int i = 0; i < d.N; i++)
                    if ((d.P[i] - near).sqrMagnitude <= r2)
                        outMats.Add(d.M[i]);
            }
        }

        public void Dispose()
        {
            Unhook();
            if (lod0Meshes != null) for (int i = 0; i < lod0Meshes.Length; i++) if (lod0Meshes[i] != null) UnityEngine.Object.Destroy(lod0Meshes[i]);
            if (lod1Meshes != null) for (int i = 0; i < lod1Meshes.Length; i++) if (lod1Meshes[i] != null) UnityEngine.Object.Destroy(lod1Meshes[i]);
            for (int i = 0; i < ownedMats.Count; i++) if (ownedMats[i] != null) UnityEngine.Object.Destroy(ownedMats[i]);
            ownedMats.Clear();
        }
    }
}
