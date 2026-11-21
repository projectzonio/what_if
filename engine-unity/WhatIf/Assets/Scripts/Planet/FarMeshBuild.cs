using System;
using System.Collections.Generic;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.FarLayer;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    /// <summary>One far-layer node as a Unity mesh (RG-179 scope 1): 17 x 17 grid in the axes of the frame it was built in, relative to the node origin, hole mask as missing quads,
    /// skirt along the node border and along every hole border. No morph (the CDLOD vertex morph of the library is not applied in v0: v5 reports the visible pop and the holes).</summary>
    public static class FarMeshBuild
    {
        const int N = FarNode.Verts, Q = FarNode.Grid;
        static readonly PVert[] vbuf = new PVert[N * N + 4096];
        static readonly ushort[] ibuf = new ushort[Q * Q * 6 + 4096 * 3];
        static readonly PVec3[] pbuf = new PVec3[N * N]; static readonly Vector3[] radial = new Vector3[N * N]; static readonly bool[] seaV = new bool[N * N];
        public static int VertCount, IndexCount;
        public const byte WaterAlpha = 128; static readonly Color32 WaterCol = new Color32(30, 92, 150, WaterAlpha);   // RG-187
        public static PVert[] Verts => vbuf; public static ushort[] Indices => ibuf;

        /// <summary>Skirt depth for a node: 15 % of the quad edge plus 4 m, at most 400 m (the gap between two LOD levels grows with the quad edge).</summary>
        public static float SkirtDepth(FarNode n) { return (float)Math.Min(400.0, 4.0 + 0.15 * (CubeSphere.Radius * Math.PI / 2.0 / (1 << n.Level) / Q)); }

        /// <summary>Builds vbuf / ibuf for node n in frame f (axes). Returns the node origin as the object centre; bounds in local space.</summary>
        public static Bounds Build(FarNode n, ushort mask, PlanetFrame f)
        {
            PVec3 org = n.Origin; float depth = SkirtDepth(n);
            Vector3 lo = new Vector3(1e12f, 1e12f, 1e12f), hi = -lo;
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    int k = j * N + i; PVec3 p = n.Position(i, j); double h = n.H[k];
                    double pl = p.Length; seaV[k] = h < 0 || pl < CubeSphere.Radius;
                    if (seaV[k]) p = p * (CubeSphere.Radius / pl);   // RG-183: the sea is part of the far mesh: vertices below sea level are drawn at sea level
                    pbuf[k] = p; PVec3 r = p - org; double pl2 = seaV[k] ? CubeSphere.Radius : pl;
                    radial[k] = new Vector3((float)PVec3.Dot(p, f.E), (float)PVec3.Dot(p, f.U), (float)PVec3.Dot(p, f.N)) / (float)pl2;
                    Vector3 u = new Vector3((float)PVec3.Dot(r, f.E), (float)PVec3.Dot(r, f.U), (float)PVec3.Dot(r, f.N));
                    vbuf[k].pos = u;
                    float forest = 0f;
                    byte biome = WhatIf.Planet.Surface.Biome.Grassland;
                    if (!seaV[k] && h >= 2.0)
                    {
                        var s = PlanetColors.Surface(PlanetColors.ActiveSeed, PlanetColors.ActiveProfile).Sample(p.Normalized());
                        forest = s.Forest;
                        biome = s.Biome;
                    }
                    Color32 cc = PlanetColors.Of(h, forest, (float)Math.Abs(p.Y / pl2), biome); if (seaV[k]) cc = h < 0 ? PlanetColors.Of(Math.Max(h, -300), 0, 0) : cc; if (h < 0) cc.a = WaterAlpha; vbuf[k].col = cc;   // RG-187: alpha 128 = water (PlanetWater.hlsl)
                    lo = Vector3.Min(lo, u); hi = Vector3.Max(hi, u);
                }
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    int k = j * N + i;
                    Vector3 di = vbuf[j * N + Math.Min(N - 1, i + 1)].pos - vbuf[j * N + Math.Max(0, i - 1)].pos, dj = vbuf[Math.Min(N - 1, j + 1) * N + i].pos - vbuf[Math.Max(0, j - 1) * N + i].pos;
                    Vector3 nr = Vector3.Cross(dj, di); if (Vector3.Dot(nr, radial[k]) < 0) nr = -nr; float l = nr.magnitude; Vector3 nn = l > 1e-9f ? nr / l : radial[k];
                    if (seaV[k]) nn = radial[k];
                    vbuf[k].nrm = nn; vbuf[k].col = PlanetColors.SlopeTint(vbuf[k].col, Vector3.Dot(nn, radial[k]));
                }
            int vc = N * N, ic = 0;
            for (int qy = 0; qy < Q; qy++)
                for (int qx = 0; qx < Q; qx++)
                {
                    if (Masked(mask, qx, qy)) continue;
                    int a = qy * N + qx, b = a + 1, c = a + N, d = c + 1;
                    ibuf[ic++] = (ushort)a; ibuf[ic++] = (ushort)c; ibuf[ic++] = (ushort)d;   // diagonal (a, d) as in the library
                    ibuf[ic++] = (ushort)a; ibuf[ic++] = (ushort)d; ibuf[ic++] = (ushort)b;
                    // skirt where the neighbour quad is outside the node or masked: edge (left, right, bottom, top)
                    if (qx == 0 || Masked(mask, qx - 1, qy)) Skirt(a, c, depth, ref vc, ref ic);
                    if (qx == Q - 1 || Masked(mask, qx + 1, qy)) Skirt(b, d, depth, ref vc, ref ic);
                    if (qy == 0 || Masked(mask, qx, qy - 1)) Skirt(a, b, depth, ref vc, ref ic);
                    if (qy == Q - 1 || Masked(mask, qx, qy + 1)) Skirt(c, d, depth, ref vc, ref ic);
                }
            VertCount = vc; IndexCount = ic;
            lo -= new Vector3(2, depth + 2, 2); hi += new Vector3(2, 2, 2);
            return new Bounds((lo + hi) * 0.5f, hi - lo);
        }

        static bool Masked(ushort mask, int qx, int qy) => qx >= 0 && qy >= 0 && qx < Q && qy < Q && (mask & (1 << ((qy >> 2) * 4 + (qx >> 2)))) != 0;

        static void Skirt(int a, int b, float depth, ref int vc, ref int ic)
        {
            if (vc + 2 > vbuf.Length || ic + 6 > ibuf.Length) return;
            PVert va = vbuf[a], vb = vbuf[b]; va.pos.y -= depth; vb.pos.y -= depth;
            int a2 = vc++, b2 = vc++; vbuf[a2] = va; vbuf[b2] = vb;
            ibuf[ic++] = (ushort)a; ibuf[ic++] = (ushort)a2; ibuf[ic++] = (ushort)b; ibuf[ic++] = (ushort)b; ibuf[ic++] = (ushort)a2; ibuf[ic++] = (ushort)b2;
        }

        /// <summary>Spherical cap of sea (radius R - 0.15 m) around dir0 in frame f: angular radius thetaMax, quadratic ring spacing. Positions relative to dir0 * R.</summary>
        public static Mesh WaterCap(PlanetFrame f, double thetaMax, int rings, int segs, out PVec3 centre)
        {
            PVec3 c = f.U * CubeSphere.Radius; centre = c; int vcount = 1 + rings * segs;
            var verts = new PVert[vcount]; var idx = new List<ushort>();
            verts[0] = new PVert { pos = new Vector3(0, -0.4f, 0), nrm = Vector3.up, col = WaterCol };
            for (int r = 1; r <= rings; r++)
            {
                double t = thetaMax * (double)r / rings * (double)r / rings;
                for (int s = 0; s < segs; s++)
                {
                    double a = 2 * Math.PI * s / segs; PVec3 d = (f.U * Math.Cos(t) + (f.E * Math.Cos(a) + f.N * Math.Sin(a)) * Math.Sin(t)).Normalized();
                    PVec3 p = d * (CubeSphere.Radius - 0.4) - c;
                    verts[1 + (r - 1) * segs + s] = new PVert { pos = new Vector3((float)PVec3.Dot(p, f.E), (float)PVec3.Dot(p, f.U), (float)PVec3.Dot(p, f.N)), nrm = new Vector3((float)PVec3.Dot(d, f.E), (float)PVec3.Dot(d, f.U), (float)PVec3.Dot(d, f.N)), col = WaterCol };
                }
            }
            for (int s = 0; s < segs; s++) { idx.Add(0); idx.Add((ushort)(1 + s)); idx.Add((ushort)(1 + (s + 1) % segs)); }
            for (int r = 1; r < rings; r++)
                for (int s = 0; s < segs; s++)
                {
                    int a = 1 + (r - 1) * segs + s, b = 1 + (r - 1) * segs + (s + 1) % segs, cc = 1 + r * segs + s, d2 = 1 + r * segs + (s + 1) % segs;
                    idx.Add((ushort)a); idx.Add((ushort)cc); idx.Add((ushort)b); idx.Add((ushort)b); idx.Add((ushort)cc); idx.Add((ushort)d2);
                }
            var m = new Mesh { name = "planet water" };
            float ext = (float)(CubeSphere.Radius * thetaMax) + 1000f, sag = (float)(CubeSphere.Radius * (1 - Math.Cos(thetaMax)));
            SectorMesh.Upload(m, verts, vcount, idx.ToArray(), new Bounds(new Vector3(0, -sag * 0.5f, 0), new Vector3(ext * 2, sag + 100f, ext * 2)), false);
            return m;
        }
    }
}
