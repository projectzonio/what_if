using System;
using System.Collections.Generic;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.Streaming;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace NightRacer.StreamingRuntime
{
    // RG-044: sector source (b) - the original procedural long map (NightRacer.Streaming.LongMap). Per sector: a ground mesh + MeshCollider (grass), a road ribbon
    // + MeshCollider (asphalt), and the buildings / trees as GPU-instanced matrices (Graphics.RenderMeshInstanced, no GameObject per instance, no collider).
    // Visual LOD (planner level): 0 everything, 1 buildings + half of the trees, 2 only the big buildings. Colliders are always full resolution.
    public sealed class LongMapSource : ISectorSource
    {
        public readonly LongMap Long;
        public SourceCounters Counters { get; private set; }
        public SectorMap Map { get { return Long.Map; } }

        readonly Transform parent;
        readonly Dictionary<SectorId, Loaded> loaded = new Dictionary<SectorId, Loaded>();
        readonly Dictionary<Collider, SectorId> colliderSector = new Dictionary<Collider, SectorId>();
        readonly HashSet<Collider> roadColliders = new HashSet<Collider>();
        readonly Material groundMat, roadMat, buildingMat, treeMat;
        readonly Mesh buildingMesh, treeMesh;
        float[] scratch = new float[8 * 5000];
        readonly Plane[] planes = new Plane[6];
        readonly Matrix4x4[] batchB = new Matrix4x4[1000], batchT = new Matrix4x4[1000];
        public bool Instancing = true;
        public bool DestroyImmediately { get; set; }
        void Kill(UnityEngine.Object o) { if (DestroyImmediately) UnityEngine.Object.DestroyImmediate(o); else UnityEngine.Object.Destroy(o); }

        const int KindBig = 0, KindSmall = 1, KindTreeA = 2, KindTreeB = 3;

        sealed class Loaded
        {
            public GameObject root;
            public Mesh ground, road;
            public MeshCollider groundCol, roadCol;
            public Matrix4x4[][] byKind = new Matrix4x4[4][];
            public Bounds bounds;
            public int lod;
        }

        public LongMapSource(LongMap map, Transform parent)
        {
            Long = map; this.parent = parent; Counters = new SourceCounters();
            groundMat = Make(new Color(0.30f, 0.40f, 0.22f), false);
            roadMat = Make(new Color(0.18f, 0.18f, 0.19f), false);
            buildingMat = Make(new Color(0.75f, 0.68f, 0.58f), true);
            treeMat = Make(new Color(0.12f, 0.30f, 0.12f), true);
            buildingMesh = BuildingMesh(); treeMesh = TreeMesh();
        }

        static Material Make(Color c, bool instanced)
        {
            Material t = Resources.Load<Material>("Kn5/Kn5_Opaque");
            var m = new Material(t) { name = "longmap" };
            m.color = c;
            m.enableInstancing = instanced;
            return m;
        }

        // ------------------------------------------------------------------------------------------------------------------------------ job
        public ISectorJob Begin(SectorId id) { return new Job(this, id); }

        sealed class Job : ISectorJob
        {
            readonly LongMapSource s; readonly SectorId id;
            int stage; SectorContent c; Loaded l;
            public Job(LongMapSource s, SectorId id) { this.s = s; this.id = id; }

            public bool Step()
            {
                switch (stage++)
                {
                    case 0:   // pure data (no Unity API): generation could move to a worker thread, measured first
                    {
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        c = s.Long.BuildSector(id);
                        s.Counters.contentGenerationMs += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                        l = new Loaded { root = new GameObject("Sector " + id) };
                        l.root.transform.SetParent(s.parent, false);
                        return false;
                    }
                    case 1:   // ground mesh (visual)
                    {
                        l.ground = s.MakeMesh("ground " + id, c.GroundPos, c.GroundNormal, c.GroundUv, c.GroundIdx);
                        l.bounds = l.ground.bounds;
                        var go = new GameObject("Ground"); go.transform.SetParent(l.root.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = l.ground;
                        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = s.groundMat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true;
                        l.groundCol = go.AddComponent<MeshCollider>();   // created disabled-by-null mesh: cooked in the next unit
                        var tag = go.AddComponent<SurfaceTag>(); tag.kind = SurfaceKind.Grass; tag.frictionScale = 0.6f; tag.rollingResistance = 0.08f;
                        s.Counters.trianglesBuilt += c.GroundIdx.Length / 3;
                        return false;
                    }
                    case 2:   // ground collider: the cook of the mesh is the expensive unit
                        l.groundCol.sharedMesh = l.ground;
                        s.Counters.collidersBuilt++; s.Counters.collisionTrianglesBuilt += c.GroundIdx.Length / 3;
                        s.colliderSector[l.groundCol] = id;
                        return false;
                    case 3:   // road ribbon
                    {
                        if (c.RoadIdx.Length == 0) return false;
                        l.road = s.MakeMesh("road " + id, c.RoadPos, null, c.RoadUv, c.RoadIdx);
                        var go = new GameObject("Road"); go.transform.SetParent(l.root.transform, false);
                        go.AddComponent<MeshFilter>().sharedMesh = l.road;
                        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = s.roadMat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = true;
                        l.roadCol = go.AddComponent<MeshCollider>();
                        var tag = go.AddComponent<SurfaceTag>(); tag.kind = SurfaceKind.Asphalt; tag.frictionScale = 1f; tag.rollingResistance = 0.015f;
                        s.Counters.trianglesBuilt += c.RoadIdx.Length / 3;
                        return false;
                    }
                    case 4:   // road collider
                        if (l.roadCol != null)
                        {
                            l.roadCol.sharedMesh = l.road;
                            s.Counters.collidersBuilt++; s.Counters.collisionTrianglesBuilt += c.RoadIdx.Length / 3;
                            s.colliderSector[l.roadCol] = id; s.roadColliders.Add(l.roadCol);
                        }
                        return false;
                    default:  // instances, then publish the sector
                    {
                        int nBig = 0, nSmall = 0, nTree = 0;
                        foreach (LongMapInstance i in c.Instances) { if (i.Kind == LongMapInstance.BigBuilding) nBig++; else if (i.Kind == LongMapInstance.SmallBuilding) nSmall++; else nTree++; }
                        l.byKind[KindBig] = new Matrix4x4[nBig]; l.byKind[KindSmall] = new Matrix4x4[nSmall];
                        l.byKind[KindTreeA] = new Matrix4x4[(nTree + 1) / 2]; l.byKind[KindTreeB] = new Matrix4x4[nTree / 2];   // trees alternate: group A survives LOD 1, B only LOD 0
                        int ib = 0, isml = 0, it = 0;
                        foreach (LongMapInstance i in c.Instances)
                        {
                            Matrix4x4 m = Matrix4x4.TRS(new Vector3(i.X, i.Y, i.Z), Quaternion.AngleAxis(i.Yaw * Mathf.Rad2Deg, Vector3.up), new Vector3(i.Scale, i.Scale, i.Scale));
                            if (i.Kind == LongMapInstance.BigBuilding) l.byKind[KindBig][ib++] = m;
                            else if (i.Kind == LongMapInstance.SmallBuilding) l.byKind[KindSmall][isml++] = m;
                            else { if ((it & 1) == 0) l.byKind[KindTreeA][it >> 1] = m; else l.byKind[KindTreeB][it >> 1] = m; it++; }
                        }
                        s.Counters.instancesBuilt += c.Instances.Length;
                        s.Counters.sectorsBuilt++;
                        s.loaded[id] = l;
                        c = null;
                        return true;
                    }
                }
            }
        }

        // interleaved position / normal / uv straight into the vertex buffer: no Vector3[] garbage per sector
        Mesh MakeMesh(string name, float[] pos, float[] nor, float[] uv, ushort[] idx)
        {
            int n = pos.Length / 3;
            if (scratch.Length < n * 8) scratch = new float[n * 8];
            float minY = float.MaxValue, maxY = float.MinValue, minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                int o = i * 8;
                float x = pos[3 * i], y = pos[3 * i + 1], z = pos[3 * i + 2];
                scratch[o] = x; scratch[o + 1] = y; scratch[o + 2] = z;
                if (nor != null) { scratch[o + 3] = nor[3 * i]; scratch[o + 4] = nor[3 * i + 1]; scratch[o + 5] = nor[3 * i + 2]; } else { scratch[o + 3] = 0f; scratch[o + 4] = 1f; scratch[o + 5] = 0f; }
                scratch[o + 6] = uv[2 * i]; scratch[o + 7] = uv[2 * i + 1];
                if (y < minY) minY = y; if (y > maxY) maxY = y; if (x < minX) minX = x; if (x > maxX) maxX = x; if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            var m = new Mesh { name = name };
            var flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontNotifyMeshUsers;
            m.SetVertexBufferParams(n, new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3), new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2));
            m.SetVertexBufferData(scratch, 0, 0, n * 8, 0, flags);
            m.SetIndexBufferParams(idx.Length, IndexFormat.UInt16);
            m.SetIndexBufferData(idx, 0, 0, idx.Length, flags);
            m.subMeshCount = 1;
            m.SetSubMesh(0, new SubMeshDescriptor(0, idx.Length, MeshTopology.Triangles), flags);
            m.bounds = new Bounds(new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f), new Vector3(maxX - minX, maxY - minY, maxZ - minZ));
            Counters.meshesBuilt++;
            Counters.meshRuntimeBytesBuilt += Profiler.GetRuntimeMemorySizeLong(m);
            return m;
        }

        // ------------------------------------------------------------------------------------------------------------------------------ unload / lod / query
        public void Unload(SectorId id)
        {
            Loaded l;
            if (!loaded.TryGetValue(id, out l)) return;
            loaded.Remove(id);
            if (l.groundCol != null) colliderSector.Remove(l.groundCol);
            if (l.roadCol != null) { colliderSector.Remove(l.roadCol); roadColliders.Remove(l.roadCol); }
            Kill(l.root);
            if (l.ground != null) Kill(l.ground);
            if (l.road != null) Kill(l.road);
            Counters.sectorsDestroyed++;
        }

        public void SetLod(SectorId id, int lod)
        {
            Loaded l;
            if (loaded.TryGetValue(id, out l)) l.lod = lod;
        }

        public bool TryGetSector(Collider c, out SectorId id) { return colliderSector.TryGetValue(c, out id); }
        public bool IsRoad(Collider c) { return c != null && roadColliders.Contains(c); }
        public int LoadedSectors { get { return loaded.Count; } }
        public int RoadColliderCount { get { return roadColliders.Count; } }
        public int InstancesDrawnLastFrame { get; private set; }

        // ------------------------------------------------------------------------------------------------------------------------------ instanced decoration
        public void Draw(Camera cam)
        {
            if (!Instancing || cam == null) return;
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            var bounds = new Bounds(cam.transform.position, Vector3.one * 6000f);
            var rpB = new RenderParams(buildingMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            var rpT = new RenderParams(treeMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            int nb = 0, nt = 0, drawn = 0;
            foreach (KeyValuePair<SectorId, Loaded> kv in loaded)
            {
                Loaded l = kv.Value;
                if (!GeometryUtility.TestPlanesAABB(planes, l.bounds)) continue;
                nb = Append(rpB, buildingMesh, batchB, l.byKind[KindBig], nb, ref drawn);
                if (l.lod <= 1) nb = Append(rpB, buildingMesh, batchB, l.byKind[KindSmall], nb, ref drawn);
                if (l.lod <= 1) nt = Append(rpT, treeMesh, batchT, l.byKind[KindTreeA], nt, ref drawn);
                if (l.lod == 0) nt = Append(rpT, treeMesh, batchT, l.byKind[KindTreeB], nt, ref drawn);
            }
            if (nb > 0) { Graphics.RenderMeshInstanced(rpB, buildingMesh, 0, batchB, nb); drawn += nb; }
            if (nt > 0) { Graphics.RenderMeshInstanced(rpT, treeMesh, 0, batchT, nt); drawn += nt; }
            InstancesDrawnLastFrame = drawn;
        }

        // fills the group's batch array; a full batch is drawn and restarted
        static int Append(RenderParams rp, Mesh mesh, Matrix4x4[] buf, Matrix4x4[] src, int n, ref int drawn)
        {
            for (int i = 0; i < src.Length; i++)
            {
                if (n == buf.Length) { Graphics.RenderMeshInstanced(rp, mesh, 0, buf, n); drawn += n; n = 0; }
                buf[n++] = src[i];
            }
            return n;
        }

        // ------------------------------------------------------------------------------------------------------------------------------ prototypes
        static void Tri(List<Vector3> v, List<int> ix, Vector3 a, Vector3 b, Vector3 c, Vector3 hint)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), hint) < 0f) { Vector3 t = b; b = c; c = t; }   // Unity: front face = cross(b - a, c - a) towards the viewer
            int o = v.Count;
            v.Add(a); v.Add(b); v.Add(c); ix.Add(o); ix.Add(o + 1); ix.Add(o + 2);
        }

        static void Quad(List<Vector3> v, List<int> ix, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 centre)
        {
            Vector3 hint = (a + b + c + d) * 0.25f - centre;
            Tri(v, ix, a, b, c, hint); Tri(v, ix, a, c, d, hint);
        }

        static Mesh Finish(string name, List<Vector3> v, List<int> ix)
        {
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetTriangles(ix, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        // 10 x 8 m footprint, walls 5 m, ridge 7.5 m
        static Mesh BuildingMesh()
        {
            var v = new List<Vector3>(); var ix = new List<int>();
            var b0 = new Vector3(-5, 0, -4); var b1 = new Vector3(5, 0, -4); var b2 = new Vector3(5, 0, 4); var b3 = new Vector3(-5, 0, 4);
            var t0 = new Vector3(-5, 5, -4); var t1 = new Vector3(5, 5, -4); var t2 = new Vector3(5, 5, 4); var t3 = new Vector3(-5, 5, 4);
            var r0 = new Vector3(-5, 7.5f, 0); var r1 = new Vector3(5, 7.5f, 0);
            var c = new Vector3(0, 3, 0);
            Quad(v, ix, b0, b1, t1, t0, c); Quad(v, ix, b1, b2, t2, t1, c); Quad(v, ix, b2, b3, t3, t2, c); Quad(v, ix, b3, b0, t0, t3, c);
            Quad(v, ix, t0, t1, r1, r0, c); Quad(v, ix, t3, t2, r1, r0, c);
            Tri(v, ix, t1, t2, r1, new Vector3(1, 0, 0)); Tri(v, ix, t3, t0, r0, new Vector3(-1, 0, 0));
            return Finish("longmap-building", v, ix);
        }

        // trunk 0.6 x 0.6 x 2.2 m, cone crown radius 2.3 m from 1.8 m to 8 m
        static Mesh TreeMesh()
        {
            var v = new List<Vector3>(); var ix = new List<int>();
            const float w = 0.3f, h = 2.2f;
            var c = new Vector3(0, 1.1f, 0);
            var a0 = new Vector3(-w, 0, -w); var a1 = new Vector3(w, 0, -w); var a2 = new Vector3(w, 0, w); var a3 = new Vector3(-w, 0, w);
            var u0 = new Vector3(-w, h, -w); var u1 = new Vector3(w, h, -w); var u2 = new Vector3(w, h, w); var u3 = new Vector3(-w, h, w);
            Quad(v, ix, a0, a1, u1, u0, c); Quad(v, ix, a1, a2, u2, u1, c); Quad(v, ix, a2, a3, u3, u2, c); Quad(v, ix, a3, a0, u0, u3, c);
            const int seg = 8; const float r = 2.3f, y0 = 1.8f, y1 = 8f;
            var apex = new Vector3(0, y1, 0);
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg, b = (i + 1) * Mathf.PI * 2f / seg;
                var p = new Vector3(Mathf.Cos(a) * r, y0, Mathf.Sin(a) * r); var q = new Vector3(Mathf.Cos(b) * r, y0, Mathf.Sin(b) * r);
                var mid = (p + q + apex) / 3f;
                Tri(v, ix, p, q, apex, new Vector3(mid.x, 0.4f, mid.z));
            }
            return Finish("longmap-tree", v, ix);
        }
    }
}
