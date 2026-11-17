using System;
using UnityEngine;
using UnityEngine.Rendering;
using WhatIf.Planet;
using WhatIf.Planet.WorldGen;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    public enum EmitMode { Own, Shared }

    /// <summary>Static index buffers and the two float emit modes of a 65 x 65 sector (RG-179 scope 4; what-if-planet-tile-curvature.md section 4).</summary>
    public static class SectorMesh
    {
        const int V = SectorMeshData.V, Cells = V - 1, PerimeterCount = Cells * 4;
        public const int SkirtCount = PerimeterCount;
        public const float SkirtM = 12f;
        public const double Grid = 1024.0;   // 2^-10 m
        public static readonly ushort[] Indices = BuildIndices();
        public static readonly int[] Perimeter = BuildPerimeter();

        static int[] BuildPerimeter()
        {
            var p = new int[PerimeterCount]; int n = 0;
            for (int i = 0; i < Cells; i++) p[n++] = i;                        // j = 0, i 0..63
            for (int j = 0; j < Cells; j++) p[n++] = j * V + Cells;            // i = 64, j 0..63
            for (int i = Cells; i > 0; i--) p[n++] = Cells * V + i;            // j = 64, i 64..1
            for (int j = Cells; j > 0; j--) p[n++] = j * V;                    // i = 0, j 64..1
            return p;
        }

        static ushort[] BuildIndices()
        {
            int total = Cells * Cells * 6 + PerimeterCount * 6; var idx = new ushort[total]; int n = 0;
            for (int j = 0; j < Cells; j++)
                for (int i = 0; i < Cells; i++)
                {
                    int a = j * V + i, b = a + 1, c = a + V, d = c + 1;
                    idx[n++] = (ushort)a; idx[n++] = (ushort)c; idx[n++] = (ushort)b; idx[n++] = (ushort)b; idx[n++] = (ushort)c; idx[n++] = (ushort)d;
                }
            int[] per = BuildPerimeter(); int cnt = V * V;
            for (int k = 0; k < PerimeterCount; k++)
            {
                int k2 = (k + 1) % PerimeterCount; int a = per[k], b = per[k2], a2 = cnt + k, b2 = cnt + k2;
                idx[n++] = (ushort)a; idx[n++] = (ushort)a2; idx[n++] = (ushort)b; idx[n++] = (ushort)b; idx[n++] = (ushort)a2; idx[n++] = (ushort)b2;
            }
            return idx;
        }

        /// <summary>Own sector frame: float positions straight from the library (Lx/Ly/Lz relative to the sector centre in the sector's east/up/north). The object matrix carries the rest.</summary>
        public static void EmitOwn(SectorMeshData d)
        {
            var v = d.Verts;
            for (int n = 0; n < SectorMeshData.Count; n++) { v[n].pos = new Vector3(d.Lx[n], d.Ly[n], d.Lz[n]); v[n].col = d.Col[n]; }
            Finish(d);
            d.FrameId = 0; d.Emitted = true; d.SharedEmit = false;
        }

        /// <summary>Shared axes + 2^-10 m grid: the vertex is its offset from the origin in the origin frame's axes, rounded to the grid, minus the (also snapped) translation of the object.</summary>
        public static void EmitShared(SectorMeshData d, PlanetFrame f)
        {
            PVec3 rc = d.Sec.Centre - f.O;
            double mx = Math.Round(PVec3.Dot(rc, f.E) * Grid), my = Math.Round(PVec3.Dot(rc, f.U) * Grid), mz = Math.Round(PVec3.Dot(rc, f.N) * Grid);
            d.SharedT = new Vector3((float)(mx / Grid), (float)(my / Grid), (float)(mz / Grid));
            var v = d.Verts;
            for (int n = 0; n < SectorMeshData.Count; n++)
            {
                PVec3 r = d.World[n] - f.O;
                double x = Math.Round(PVec3.Dot(r, f.E) * Grid) - mx, y = Math.Round(PVec3.Dot(r, f.U) * Grid) - my, z = Math.Round(PVec3.Dot(r, f.N) * Grid) - mz;
                v[n].pos = new Vector3((float)(x / Grid), (float)(y / Grid), (float)(z / Grid)); v[n].col = d.Col[n];
            }
            Finish(d);
            d.FrameId = f.Id; d.Emitted = true; d.SharedEmit = true;
        }

        // normals (central differences, facing up = +y of the emitted axes) and the skirt ring
        static void Finish(SectorMeshData d)
        {
            var v = d.Verts;
            for (int j = 0; j < V; j++)
                for (int i = 0; i < V; i++)
                {
                    int n = j * V + i;
                    Vector3 di = v[j * V + Math.Min(V - 1, i + 1)].pos - v[j * V + Math.Max(0, i - 1)].pos, dj = v[Math.Min(V - 1, j + 1) * V + i].pos - v[Math.Max(0, j - 1) * V + i].pos;
                    Vector3 nr = Vector3.Cross(dj, di); if (nr.y < 0) nr = -nr;
                    float l = nr.magnitude; v[n].nrm = l > 1e-9f ? nr / l : Vector3.up;
                }
            int cnt = V * V;
            for (int n = 0; n < cnt; n++) v[n].col = PlanetColors.SlopeTint(v[n].col, v[n].nrm.y);   // RG-183
            for (int k = 0; k < PerimeterCount; k++) { PVert s = v[Perimeter[k]]; s.pos.y -= SkirtM; v[cnt + k] = s; }
        }

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
        };

        // RG-187: second vertex stream of the ground look (PGround: road distance, forest, height, lattice uv)
        static readonly VertexAttributeDescriptor[] LayoutGround =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4, 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4, 1),
        };

        /// <summary>Uploads the emitted vertices + the shared index buffer into mesh (main thread). readable = true when a collider will use it. aux (RG-187) = the ground stream, same vertex count.</summary>
        public static void Upload(Mesh mesh, PVert[] verts, int count, ushort[] idx, Bounds bounds, bool readable, PGround[] aux = null)
        {
            mesh.Clear();
            mesh.SetVertexBufferParams(count, aux != null ? LayoutGround : Layout);
            mesh.SetVertexBufferData(verts, 0, 0, count, 0, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers);
            if (aux != null) mesh.SetVertexBufferData(aux, 0, 0, count, 1, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers);
            mesh.SetIndexBufferParams(idx.Length, IndexFormat.UInt16);
            mesh.SetIndexBufferData(idx, 0, 0, idx.Length, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, idx.Length, MeshTopology.Triangles) { bounds = bounds, vertexCount = count }, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers);
            mesh.bounds = bounds;
            mesh.UploadMeshData(false);
        }

        /// <summary>Bounds of a sector mesh in its own emit space (generous: 160 m half width, heights from the data).</summary>
        public static Bounds BoundsOf(SectorMeshData d)
        {
            Vector3 lo = new Vector3(1e9f, 1e9f, 1e9f), hi = -lo;
            for (int n = 0; n < SectorMeshData.Count; n += 7) { Vector3 p = d.Verts[n].pos; lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            lo -= new Vector3(20, 10, 20); hi += new Vector3(20, 10, 20);
            Vector3 c = (lo + hi) * 0.5f; return new Bounds(c, hi - lo);
        }
    }
}
