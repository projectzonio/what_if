using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.WorldGen;
using PVec3 = WhatIf.Planet.Vec3;

namespace NightRacer.PlanetViewer
{
    /// <summary>RG-187 second vertex stream of a sector: aux0 = (signed distance to the nearest road / street centreline [m], its half width [m], forest 0..1, height above sea [m]),
    /// aux1 = (lattice cell u, v inside the 256-cell texture period, road reliability 0..1, 0).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PGround { public float sd, hw, forest, h, u, v, rel, pad; }

    /// <summary>
    /// RG-187 ground look (CC0 textures + sharp roads). Flags (read from the player command line, no runner change): --planet-ground 0|1 (default 1), --planet-grass 0|1 (default 1, off when the
    /// graphics-lab preset name contains "low"), --planet-ground-tex-dir <dir> (default: assets/thirdparty found by walking up from the data path).
    /// Road mechanism: the sector bake stores per vertex the SIGNED distance to the nearest corridor / street centreline (from the same polylines AnchorSector uses), so the
    /// linear interpolation across the 4.7 m grid is exact for straight segments and the shader's |sd| - halfWidth gives a crisp asphalt edge (an unsigned distance has a V-shaped tip that interpolation fills).
    /// </summary>
    public static class PlanetGround
    {
        public const float Range = 24f;        // |sd| clamp and reliability scale (m)
        const double Cull = 30.0;              // segments farther than this from a vertex are not considered
        public static bool Enabled = ArgOn("--planet-ground", true);
        public static bool GrassEnabled = ArgOn("--planet-grass", true) && !PresetIsLow();
        public static string Note = "";

        static string Arg(string name) { var a = Environment.GetCommandLineArgs(); for (int i = 0; i + 1 < a.Length; i++) if (a[i] == name) return a[i + 1]; return null; }
        static bool ArgOn(string name, bool def) { string v = Arg(name); return v == null ? def : v != "0"; }
        static bool PresetIsLow() { string p = Arg("--graphics-lab"); return p != null && Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains("low"); }

        public sealed class Extra { public readonly PGround[] G = new PGround[SectorMeshData.Count + SectorMesh.SkirtCount]; public readonly byte[] Code = new byte[SectorMeshData.Count]; public readonly float[] Best = new float[SectorMeshData.Count]; }
        static readonly ConditionalWeakTable<SectorMeshData, Extra> table = new ConditionalWeakTable<SectorMeshData, Extra>();
        public static Extra Of(SectorMeshData d) { Extra x; return table.TryGetValue(d, out x) ? x : null; }
        public static PGround[] AuxOf(SectorMeshData d) { Extra x; return Enabled && table.TryGetValue(d, out x) ? x.G : null; }

        // ------------------------------------------------------------------ worker thread
        /// <summary>Allocates / resets the extra of d and fills the cell uv + the "no road" defaults. forest / height are set by the caller per vertex.</summary>
        public static Extra Begin(SectorMeshData d)
        {
            var x = table.GetValue(d, _ => new Extra());
            const int V = SectorMeshData.V; int i0 = (d.Id.Col * QuadSector.Sub) & 255, j0 = (d.Id.Row * QuadSector.Sub) & 255;
            for (int j = 0; j < V; j++)
                for (int i = 0; i < V; i++)
                {
                    int n = j * V + i; x.G[n].sd = Range; x.G[n].hw = 0; x.G[n].u = i0 + i; x.G[n].v = j0 + j; x.G[n].rel = 0; x.Best[n] = float.MaxValue;
                }
            return x;
        }

        /// <summary>Fills sd / hw / rel for the vertices of o from the street graphs of the settlements and the routed corridors that reach the sector.</summary>
        public static void RoadDistance(AnchorWorld w, QuadSector sec, AdaptedSector o, Extra x)
        {
            const int V = AdaptedSector.Verts, Cnt = V * V;
            var dirs = new PVec3[Cnt]; for (int n = 0; n < Cnt; n++) dirs[n] = o.World[n].Normalized();
            PVec3 cen = (dirs[0] + dirs[Cnt - 1]).Normalized(); double rad = 0;
            foreach (int c in new[] { 0, V - 1, (V - 1) * V, Cnt - 1 }) rad = Math.Max(rad, SettlementField.Gc(cen, dirs[c]));
            rad += 20;
            var region = sec.Id.Region;
            var xs = new double[Cnt]; var zs = new double[Cnt];
            // ---- settlement streets
            foreach (var s in w.SettlementsNear(region))
            {
                double reach = s.RadiusM + AnchorParams.BlendM;
                if (SettlementField.Gc(cen, s.Dir) > rad + reach) continue;
                var sw = w.World(s); if (!sw.Ok || sw.Streets == null) continue;
                var d = sw.Streets.D; int st = sw.Streets.Count; if (st == 0) continue;
                double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue; int m = 0;
                var idx = new int[Cnt];
                for (int n = 0; n < Cnt; n++)
                {
                    sw.Chart.ToLocal(dirs[n], out double px, out double pz);
                    if (Math.Sqrt(px * px + pz * pz) >= reach) continue;
                    xs[n] = px; zs[n] = pz; idx[m++] = n; x0 = Math.Min(x0, px); x1 = Math.Max(x1, px); z0 = Math.Min(z0, pz); z1 = Math.Max(z1, pz);
                }
                if (m == 0) continue;
                const double Cell = 32.0; int gw = (int)((x1 - x0) / Cell) + 1, gh = (int)((z1 - z0) / Cell) + 1; var cells = new List<int>[gw * gh];
                for (int sIdx = 0; sIdx < st; sIdx++)
                {
                    int o2 = sIdx * StreetSet.Stride; double pad = d[o2 + 6] + Cull;
                    double bx0 = Math.Min(d[o2], d[o2 + 2]) - pad, bx1 = Math.Max(d[o2], d[o2 + 2]) + pad, bz0 = Math.Min(d[o2 + 1], d[o2 + 3]) - pad, bz1 = Math.Max(d[o2 + 1], d[o2 + 3]) + pad;
                    if (bx1 < x0 || bx0 > x1 || bz1 < z0 || bz0 > z1) continue;
                    int cx0 = Math.Max(0, (int)Math.Floor((bx0 - x0) / Cell)), cx1 = Math.Min(gw - 1, (int)Math.Floor((bx1 - x0) / Cell)), cz0 = Math.Max(0, (int)Math.Floor((bz0 - z0) / Cell)), cz1 = Math.Min(gh - 1, (int)Math.Floor((bz1 - z0) / Cell));
                    for (int cz = cz0; cz <= cz1; cz++) for (int cx = cx0; cx <= cx1; cx++) { var l = cells[cz * gw + cx] ?? (cells[cz * gw + cx] = new List<int>()); l.Add(sIdx); }
                }
                for (int k = 0; k < m; k++)
                {
                    int n = idx[k]; double px = xs[n], pz = zs[n];
                    var cl = cells[Math.Min(gh - 1, (int)((pz - z0) / Cell)) * gw + Math.Min(gw - 1, (int)((px - x0) / Cell))]; if (cl == null) continue;
                    for (int q = 0; q < cl.Count; q++)
                    {
                        int o2 = cl[q] * StreetSet.Stride; double ax = d[o2], az = d[o2 + 1], ex = d[o2 + 2] - ax, ez = d[o2 + 3] - az;
                        if (ex < 0 || (ex == 0 && ez < 0)) { ax = d[o2 + 2]; az = d[o2 + 3]; ex = -ex; ez = -ez; }   // canonical direction: the sign convention does not depend on the drawing order
                        Consider(x, n, px, pz, ax, az, ex, ez, d[o2 + 6]);
                    }
                }
            }
            // ---- routed corridors
            const double Reach = 30.0;
            foreach (var link in w.LinksNear(region))
            {
                var rl = w.Route(link); if (rl == null) continue;
                var cor = rl.C; cor.Chart.ToLocal(cen, out double cx, out double cz);
                double lim = rad + rl.HalfWidthM + Reach + 10;
                if (cx < rl.MinX - lim || cx > rl.MaxX + lim || cz < rl.MinZ - lim || cz > rl.MaxZ + lim) continue;
                int lo = -1, hi = -1;
                for (int k = 0; k < cor.X.Length; k++) { double dx = cor.X[k] - cx, dz = cor.Z[k] - cz; if (dx * dx + dz * dz <= lim * lim) { if (lo < 0) lo = k; hi = k; } }
                if (lo < 0) continue;
                int i0 = Math.Max(0, lo - 1), i1 = Math.Min(cor.X.Length - 1, hi + 1);
                for (int n = 0; n < Cnt; n++)
                {
                    cor.Chart.ToLocal(dirs[n], out double px, out double pz);
                    for (int k = i0; k < i1; k++)
                    {
                        double ax = cor.X[k], az = cor.Z[k], ex = cor.X[k + 1] - ax, ez = cor.Z[k + 1] - az;
                        if (px < Math.Min(ax, ax + ex) - Cull || px > Math.Max(ax, ax + ex) + Cull || pz < Math.Min(az, az + ez) - Cull || pz > Math.Max(az, az + ez) + Cull) continue;
                        Consider(x, n, px, pz, ax, az, ex, ez, rl.HalfWidthM);
                    }
                }
            }
            for (int n = 0; n < Cnt; n++) { float a = Math.Abs(x.G[n].sd); x.G[n].rel = a >= Range ? 0f : 1f - a / Range; }
        }

        // nearest segment by (distance - half width); stores the signed distance (left of the segment direction = +)
        static void Consider(Extra x, int n, double px, double pz, double ax, double az, double ex, double ez, double hw)
        {
            double l2 = ex * ex + ez * ez, rx = px - ax, rz = pz - az;
            double t = l2 > 0 ? (rx * ex + rz * ez) / l2 : 0; t = t < 0 ? 0 : (t > 1 ? 1 : t);
            double qx = ax + ex * t - px, qz = az + ez * t - pz, d2 = qx * qx + qz * qz;
            if (d2 > Cull * Cull) return;
            double dist = Math.Sqrt(d2); float eff = (float)(dist - hw);
            if (eff >= x.Best[n]) return;
            x.Best[n] = eff; double cross = ex * rz - ez * rx;
            float sd = (float)Math.Min(dist, Range); x.G[n].sd = cross >= 0 ? sd : -sd; x.G[n].hw = (float)hw;
        }

        /// <summary>Copies the perimeter values into the skirt vertices (the skirt is a copy of the border vertices).</summary>
        public static void FillSkirt(Extra x) { int cnt = SectorMeshData.Count; for (int k = 0; k < SectorMesh.SkirtCount; k++) x.G[cnt + k] = x.G[SectorMesh.Perimeter[k]]; }

        // ------------------------------------------------------------------ main thread: materials
        static Material ground;
        public static Texture2D[] Tex = new Texture2D[6]; public static Color[] Avg = new Color[6];
        static readonly string[] Ids = { "polyhaven-leafy_grass", "polyhaven-forest_ground_05", "ambientcg-rock063", "polyhaven-brown_mud_03", "ambientcg-asphalt031", "polyhaven-grass_path_3" };
        static readonly string[] Props = { "_TexGrass", "_TexForest", "_TexRock", "_TexBeach", "_TexAsphalt", "_TexShoulder" };
        static readonly string[] AvgProps = { "_AvgGrass", "_AvgForest", "_AvgRock", "_AvgBeach", "_AvgAsphalt", "_AvgShoulder" };

        static string FindDir()
        {
            string a = Arg("--planet-ground-tex-dir"); if (a != null && Directory.Exists(a)) return a;
            string p = Application.dataPath;
            for (int k = 0; k < 10 && !string.IsNullOrEmpty(p); k++) { string c = Path.Combine(p, "assets", "thirdparty"); if (Directory.Exists(c)) return c; p = Path.GetDirectoryName(p); }
            return null;
        }

        /// <summary>The near-sector material (null when disabled or a texture / the shader is missing: the viewer then keeps the vertex-colour look). Textures are CC0 PNGs from assets/thirdparty (manifest per id), read at start, halved to 1024 and DXT-compressed.</summary>
        public static Material GroundMaterial()
        {
            if (!Enabled) return null;
            if (ground != null) return ground;
            Shader sh = Resources.Load<Shader>("Planet/PlanetGround");
            string dir = FindDir();
            if (sh == null || dir == null) { Note = "ground look off: " + (sh == null ? "shader PlanetGround missing" : "assets/thirdparty not found"); Enabled = false; return null; }
            var m = new Material(sh) { name = "planet ground" };
            try
            {
                for (int k = 0; k < Ids.Length; k++)
                {
                    string f = Path.Combine(dir, Ids[k], "files", "albedo_2k.png");
                    var big = new Texture2D(2, 2, TextureFormat.RGBA32, true, false);
                    if (!ImageConversion.LoadImage(big, File.ReadAllBytes(f), false)) throw new InvalidDataException("PNG not decoded: " + f);
                    int f0 = Math.Max(1, big.width / 1024), w = big.width / f0, h = big.height / f0; Color32[] src = big.GetPixels32(0), dst = new Color32[w * h];
                    for (int y = 0; y < h; y++)
                        for (int xx = 0; xx < w; xx++)
                        {
                            int r = 0, g = 0, b = 0;
                            for (int dy = 0; dy < f0; dy++) for (int dx = 0; dx < f0; dx++) { Color32 c = src[(y * f0 + dy) * big.width + xx * f0 + dx]; r += c.r; g += c.g; b += c.b; }
                            int nn = f0 * f0; dst[y * w + xx] = new Color32((byte)(r / nn), (byte)(g / nn), (byte)(b / nn), 255);
                        }
                    var t = new Texture2D(w, h, TextureFormat.RGBA32, true, false);
                    t.SetPixels32(dst); UnityEngine.Object.Destroy(big);
                    t.Apply(true);
                    Color32[] one = t.GetPixels32(t.mipmapCount - 1); Color avg = new Color(one[0].r / 255f, one[0].g / 255f, one[0].b / 255f);
                    t.Compress(false); t.Apply(false, true);
                    t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 4; t.name = Ids[k];
                    Tex[k] = t; Avg[k] = avg; m.SetTexture(Props[k], t); m.SetColor(AvgProps[k], new Color(Mathf.Max(0.05f, avg.r), Mathf.Max(0.05f, avg.g), Mathf.Max(0.05f, avg.b)));
                }
            }
            catch (Exception e) { Note = "ground look off: " + e.Message; Enabled = false; UnityEngine.Object.Destroy(m); return null; }
            Note = "ground look on: 6 CC0 albedo textures from " + dir + " (1024, DXT1), grass " + (GrassEnabled ? "on" : "off");
            ground = m; return m;
        }
    }
}
