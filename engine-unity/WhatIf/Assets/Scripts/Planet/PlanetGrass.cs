using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-187: instanced grass tufts within ~40 m of the camera, on natural ground only (no road / street / verge, no beach, no steep slope, thinner in forest). Rebuilt when the camera moved
    /// 10 m, the frame was rebased or the sector set changed: positions come from the emitted sector vertices (bilinear in the cell) through the sector object matrix, so it works in both emit modes.
    /// </summary>
    public sealed class PlanetGrassLayer : IDisposable
    {
        public const float Radius = 42f; public const int MaxInstances = 6000; const int PerCell = 16;
        readonly Mesh mesh; readonly Material mat; readonly Matrix4x4[] all = new Matrix4x4[MaxInstances]; Mesh frameMesh; Vector3[] tv; Vector4[] tuv; int[] tidx; Vector3[] tmplV; Vector2[] tmplUv; int[] tmplI;
        int count, logs; Vector3 builtAt = new Vector3(1e9f, 0, 0); int sig = -1;
        public int Instances => count; public double BuildMs;

        public PlanetGrassLayer()
        {
            mesh = BuildTuft();
            Shader sh = Resources.Load<Shader>("Planet/PlanetGrass");
            mat = new Material(sh) { name = "planet grass" };   // not GPU-instanced: the instancing variants of a Resources shader are stripped when no build material uses them; the tufts are merged into one mesh per rebuild instead
            frameMesh = new Mesh { name = "planet grass merged" }; frameMesh.indexFormat = IndexFormat.UInt32; frameMesh.MarkDynamic();
            tmplV = mesh.vertices; tmplUv = mesh.uv; tmplI = mesh.triangles;
        }

        // 6 thin blades fanned around the tuft centre (single triangles, uv.y = height 0..1)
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
            if (signature != sig || (cam - builtAt).sqrMagnitude > 100f) { builtAt = cam; Rebuild(cam, sectors); BuildMesh(); sig = signature; }
            camPos = cam; if (target == null) { Camera c = Camera.main; if (c == null && Camera.allCamerasCount > 0) c = Camera.allCameras[0]; if (c != null) SetCamera(c); }
        }

        // submitted from beginCameraRendering for the viewer camera (the shot tool renders with an extra Camera.Render() at the end of a frame, like PlanetScatterLayer / WorldGenScatter)
        Vector3 camPos; Camera target; bool hooked;
        public void SetCamera(Camera c) { target = c; if (!hooked) { RenderPipelineManager.beginCameraRendering += OnBegin; hooked = true; } }
        void OnBegin(ScriptableRenderContext ctx, Camera c)
        {
            if (c != target || c == null || count == 0) return;
            var rp = new RenderParams(mat) { worldBounds = new Bounds(builtAt, Vector3.one * (2f * Radius + 60f)), shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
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
                if ((c - cam).magnitude > p.Mesh.bounds.extents.magnitude + Radius) continue;
                var vt = d.Verts; var g = ex.G;
                for (int j = 0; j < V - 1; j++)
                    for (int i = 0; i < V - 1; i++)
                    {
                        int a = j * V + i, b = a + 1, cc = a + V, dd = cc + 1;
                        Vector3 pc = m.MultiplyPoint3x4((vt[a].pos + vt[dd].pos) * 0.5f); float dx = pc.x - cam.x, dz = pc.z - cam.z;
                        if (dx * dx + dz * dz > r2 + 30f * Radius) continue;
                        // eligibility of the cell: natural ground on all four corners
                        float minEff = 1e9f, maxForest = 0, minH = 1e9f, minNy = 1; var eff = ex.Eff;   // eff: distance to the nearest WorldGen road outline (PlanetRoad.Bake)
                        for (int q = 0; q < 4; q++)
                        {
                            int n = q == 0 ? a : (q == 1 ? b : (q == 2 ? cc : dd));
                            minEff = Mathf.Min(minEff, eff[n]);
                            maxForest = Mathf.Max(maxForest, g[n].forest); minH = Mathf.Min(minH, g[n].h); minNy = Mathf.Min(minNy, vt[n].nrm.y);
                        }
                        if (minEff < 2.2f || minH < 2.5f || minNy < 0.8f) continue;
                        float dens = 1f - 0.7f * maxForest;
                        uint seed = Hash((uint)(d.Id.Col * 73856093) ^ (uint)(d.Id.Row * 19349663) ^ (uint)(d.Id.Face * 83492791) ^ (uint)(a * 2654435761u));
                        for (int k = 0; k < PerCell; k++)
                        {
                            seed = Hash(seed + 0x9e3779b9u); float fx = (seed & 0xffff) / 65535f; seed = Hash(seed + 0x9e3779b9u); float fy = (seed & 0xffff) / 65535f; seed = Hash(seed + 0x9e3779b9u); float fr = (seed & 0xffff) / 65535f;
                            if (fr > dens) continue;
                            Vector3 pl = Vector3.Lerp(Vector3.Lerp(vt[a].pos, vt[b].pos, fx), Vector3.Lerp(vt[cc].pos, vt[dd].pos, fx), fy);
                            Vector3 wp = m.MultiplyPoint3x4(pl); float ddx = wp.x - cam.x, ddz = wp.z - cam.z;
                            if (ddx * ddx + ddz * ddz > r2) continue;
                            if (count >= MaxInstances) { BuildMs = sw.Elapsed.TotalMilliseconds; return; }
                            float yaw = ((seed >> 16) & 0xffff) / 65535f * 360f; Quaternion rot = p.Go.transform.rotation * Quaternion.Euler(0, yaw, 0);
                            all[count++] = Matrix4x4.TRS(wp, rot, Vector3.one);
                        }
                    }
            }
            BuildMs = sw.Elapsed.TotalMilliseconds;
            if (logs++ < 40) Debug.Log("RG-187 grass: " + count + " tufts, " + BuildMs.ToString("F2") + " ms, sectors " + sectors.Count);
        }

        // merges the tufts into one world-space mesh: position, uv0 = (height 0..1, origin xyz) for the shader's per-tuft variation and fade
        void BuildMesh()
        {
            int tvn = tmplV.Length, n = count * tvn, ni = count * tmplI.Length;
            if (tv == null || tv.Length < n) { tv = new Vector3[n + 4096]; tuv = new Vector4[n + 4096]; tidx = new int[ni + 8192]; }
            for (int k = 0; k < count; k++)
            {
                Matrix4x4 m = all[k]; Vector3 org = m.GetColumn(3); int vo = k * tvn;
                for (int v = 0; v < tvn; v++) { tv[vo + v] = m.MultiplyPoint3x4(tmplV[v]); tuv[vo + v] = new Vector4(tmplUv[v].y, org.x, org.y, org.z); }
                int io = k * tmplI.Length; for (int i = 0; i < tmplI.Length; i++) tidx[io + i] = vo + tmplI[i];
            }
            frameMesh.Clear();
            if (count == 0) return;
            frameMesh.SetVertices(tv, 0, n); frameMesh.SetUVs(0, tuv, 0, n); frameMesh.SetIndices(tidx, 0, ni, MeshTopology.Triangles, 0, false);
            frameMesh.bounds = new Bounds(builtAt, Vector3.one * (2f * Radius + 60f));
        }

        public void Dispose() { if (hooked) { RenderPipelineManager.beginCameraRendering -= OnBegin; hooked = false; } UnityEngine.Object.Destroy(mesh); UnityEngine.Object.Destroy(frameMesh); UnityEngine.Object.Destroy(mat); }
    }
}
