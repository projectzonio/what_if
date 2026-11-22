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
    /// <summary>RG-187 second vertex stream of a sector (the ground look): forest 0..1, height above sea [m], lattice cell u, v inside the 256-cell texture period. Roads are not in it any more (rework 1): they are the
    /// WorldGen road meshes of PlanetRoad.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PGround { public float forest, h, u, v; }

    /// <summary>
    /// RG-187 ground look (CC0 textures). Flags (read from the player command line, no runner change): --planet-ground 0|1 (default 1), --planet-grass 0|1 (default 1, off when the
    /// graphics-lab preset name contains "low"), --planet-ground-tex-dir <dir> (default: assets/thirdparty found by walking up from the data path).
    /// </summary>
    public static class PlanetGround
    {
        public static bool Enabled = ArgOn("--planet-ground", true);
        public static bool GrassEnabled = ArgOn("--planet-grass", true) && !PresetIsLow();
        public static string Note = "";

        static string Arg(string name) { var a = Environment.GetCommandLineArgs(); for (int i = 0; i + 1 < a.Length; i++) if (a[i] == name) return a[i + 1]; return null; }
        static bool ArgOn(string name, bool def) { string v = Arg(name); return v == null ? def : v != "0"; }
        static bool PresetIsLow() { string p = Arg("--graphics-lab"); return p != null && Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains("low"); }

        /// <summary>G = the vertex stream (+ skirt); Eff = CPU only, distance of the vertex to the nearest ground road outline (PlanetRoad.Bake, 1e9: none), read by the grass.</summary>
        public sealed class Extra { public readonly PGround[] G = new PGround[SectorMeshData.Count + SectorMesh.SkirtCount]; public readonly float[] Eff = new float[SectorMeshData.Count]; }
        static readonly ConditionalWeakTable<SectorMeshData, Extra> table = new ConditionalWeakTable<SectorMeshData, Extra>();
        public static Extra Of(SectorMeshData d) { Extra x; return table.TryGetValue(d, out x) ? x : null; }
        public static PGround[] AuxOf(SectorMeshData d) { Extra x; return Enabled && table.TryGetValue(d, out x) ? x.G : null; }

        // ------------------------------------------------------------------ worker thread
        /// <summary>Allocates / resets the extra of d and fills the cell uv. forest / height / Eff are set by the caller per vertex.</summary>
        public static Extra Begin(SectorMeshData d)
        {
            var x = table.GetValue(d, _ => new Extra());
            const int V = SectorMeshData.V; int i0 = (d.Id.Col * QuadSector.Sub) & 255, j0 = (d.Id.Row * QuadSector.Sub) & 255;
            for (int j = 0; j < V; j++)
                for (int i = 0; i < V; i++) { int n = j * V + i; x.G[n].u = i0 + i; x.G[n].v = j0 + j; x.Eff[n] = 1e9f; }
            return x;
        }

        /// <summary>Copies the perimeter values into the skirt vertices (the skirt is a copy of the border vertices).</summary>
        public static void FillSkirt(Extra x) { int cnt = SectorMeshData.Count; for (int k = 0; k < SectorMesh.SkirtCount; k++) x.G[cnt + k] = x.G[SectorMesh.Perimeter[k]]; }

        // ------------------------------------------------------------------ main thread: materials
        static Material ground;
        public static Color[] Avg = new Color[4];   // linear mean colour of the albedo (grass, forest, rock, beach)
        static readonly string[] Ids = { "ambientcg-grass001", "polyhaven-forest_ground_05", "ambientcg-rock063", "polyhaven-gravel_floor_04" };
        static readonly string[] Props = { "Grass", "Forest", "Rock", "Beach" };
        public static long TexBytes;   // texture memory added by the loaded sets (GPU, after DXT5 + mips)

        public static string FindDir()
        {
            string a = Arg("--planet-ground-tex-dir"); if (a != null && Directory.Exists(a)) return a;
            string p = Application.dataPath;
            for (int k = 0; k < 10 && !string.IsNullOrEmpty(p); k++) { string c = Path.Combine(p, "assets", "thirdparty"); if (Directory.Exists(c)) return c; p = Path.GetDirectoryName(p); }
            return null;
        }

        public sealed class TexSet { public Texture2D A, B; public Color Avg; public float RoughMean, HeightMin, HeightMax; }
        static readonly Dictionary<string, TexSet> sets = new Dictionary<string, TexSet>();
        static float[] lin;

        static Color32[] ReadPng(string f, out int w, out int h)
        {
            w = h = 0; if (!File.Exists(f)) return null;
            var big = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!ImageConversion.LoadImage(big, File.ReadAllBytes(f), false)) throw new InvalidDataException("PNG not decoded: " + f);
            w = big.width; h = big.height; var px = big.GetPixels32(0); UnityEngine.Object.Destroy(big); return px;
        }

        /// <summary>RG-192 rework 1: CC0 PBR set of assets/thirdparty/&lt;id&gt; (albedo/height/normal/ao/roughness _2k.png) packed into two DXT5 textures at &lt;= maxSize: A = albedo rgb (sRGB) + height a (stretched to 0..1),
        /// B = ao r, normal y g, roughness b, normal x a (linear). Trilinear, aniso 4, repeat, mips. Cached per id (the ground and the road share sets). Missing ao = 1, missing / 16-bit-broken roughness = 0.8.</summary>
        public static TexSet LoadSet(string dir, string id, int maxSize)
        {
            TexSet ts; string key = id + "@" + maxSize; if (sets.TryGetValue(key, out ts)) return ts;
            if (lin == null) { lin = new float[256]; for (int k = 0; k < 256; k++) lin[k] = Mathf.GammaToLinearSpace(k / 255f); }
            string d = Path.Combine(dir, id, "files"); int W, H, w2, h2;
            Color32[] alb = ReadPng(Path.Combine(d, "albedo_2k.png"), out W, out H); if (alb == null) throw new FileNotFoundException(Path.Combine(d, "albedo_2k.png"));
            Color32[] hgt = ReadPng(Path.Combine(d, "height_2k.png"), out w2, out h2); if (hgt != null && (w2 != W || h2 != H)) hgt = null;
            Color32[] nor = ReadPng(Path.Combine(d, "normal_2k.png"), out w2, out h2); if (nor != null && (w2 != W || h2 != H)) nor = null;
            Color32[] aoM = ReadPng(Path.Combine(d, "ao_2k.png"), out w2, out h2); if (aoM != null && (w2 != W || h2 != H)) aoM = null;
            Color32[] rgh = ReadPng(Path.Combine(d, "roughness_2k.png"), out w2, out h2); if (rgh != null && (w2 != W || h2 != H)) rgh = null;
            int f0 = Math.Max(1, Math.Max(W, H) / maxSize), w = W / f0, h = H / f0, nn = f0 * f0;
            var pa = new Color32[w * h]; var pb = new Color32[w * h];
            double sr = 0, sg = 0, sb = 0, rm = 0; int hmin = 255, hmax = 0; var hv = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int r = 0, g = 0, b = 0, hh = 0, nx = 0, ny = 0, ao = 0, ro = 0; float lr = 0, lg = 0, lb = 0;
                    for (int dy = 0; dy < f0; dy++)
                        for (int dx = 0; dx < f0; dx++)
                        {
                            int k = (y * f0 + dy) * W + x * f0 + dx; Color32 c = alb[k]; r += c.r; g += c.g; b += c.b; lr += lin[c.r]; lg += lin[c.g]; lb += lin[c.b];
                            hh += hgt != null ? hgt[k].r : 128; if (nor != null) { nx += nor[k].r; ny += nor[k].g; } else { nx += 128; ny += 128; }
                            ao += aoM != null ? aoM[k].r : 255; ro += rgh != null ? rgh[k].r : 204;
                        }
                    sr += lr / nn; sg += lg / nn; sb += lb / nn; rm += ro / nn; int hq = hh / nn; hv[y * w + x] = hq; if (hq < hmin) hmin = hq; if (hq > hmax) hmax = hq;
                    pa[y * w + x] = new Color32((byte)(r / nn), (byte)(g / nn), (byte)(b / nn), 255);
                    pb[y * w + x] = new Color32((byte)(ao / nn), (byte)(ny / nn), (byte)(ro / nn), (byte)(nx / nn));
                }
            float rmean = (float)(rm / (w * h) / 255.0), span = Math.Max(1, hmax - hmin);
            for (int k = 0; k < pa.Length; k++) pa[k].a = (byte)Mathf.Clamp(Mathf.RoundToInt((hv[k] - hmin) * 255f / span), 0, 255);
            if (rmean < 0.08f) { for (int k = 0; k < pb.Length; k++) pb[k].b = 204; rmean = 0.8f; }   // a 16-bit roughness PNG decoded to ~0: use a matte default
            ts = new TexSet { Avg = new Color((float)(sr / (w * h)), (float)(sg / (w * h)), (float)(sb / (w * h)), 1f), RoughMean = rmean, HeightMin = hmin, HeightMax = hmax };
            ts.A = Pack(pa, w, h, false, id + ".A"); ts.B = Pack(pb, w, h, true, id + ".B");
            sets[key] = ts; return ts;
        }

        static Texture2D Pack(Color32[] px, int w, int h, bool linear, string name)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, linear); t.SetPixels32(px); t.Apply(true); t.Compress(false); TexBytes += t.GetRawTextureData<byte>().Length; t.Apply(false, true);
            t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 4; t.name = name; return t;
        }

        /// <summary>The near-sector material (null when disabled or a texture / the shader is missing: the viewer then keeps the vertex-colour look). Textures are CC0 PBR PNGs from assets/thirdparty (manifest per id), read at start, halved to 1024 and DXT5-packed.</summary>
        public static Material GroundMaterial()
        {
            if (!Enabled) { Shader.SetGlobalFloat("_PlanetMacroOn", 0f); return null; }
            if (ground != null) return ground;
            Shader sh = Resources.Load<Shader>("Planet/PlanetGround");
            string dir = FindDir();
            if (sh == null || dir == null) { Note = "ground look off: " + (sh == null ? "shader PlanetGround missing" : "assets/thirdparty not found"); Enabled = false; Shader.SetGlobalFloat("_PlanetMacroOn", 0f); return null; }
            var m = new Material(sh) { name = "planet ground" };
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); string rm = "";
                for (int k = 0; k < Ids.Length; k++)
                {
                    TexSet t = LoadSet(dir, Ids[k], 1024); Avg[k] = t.Avg;
                    m.SetTexture("_" + Props[k] + "A", t.A); m.SetTexture("_" + Props[k] + "B", t.B); m.SetColor("_Avg" + Props[k], t.Avg);
                    Shader.SetGlobalTexture("_Planet" + Props[k] + "A", t.A); Shader.SetGlobalTexture("_Planet" + Props[k] + "B", t.B);
                    Shader.SetGlobalColor("_PlanetRawAvg" + Props[k], t.Avg);
                    Color forestAvg = Color.Lerp(Avg[0], t.Avg, 0.82f) * 0.68f;
                    forestAvg.a = 1f;
                    Shader.SetGlobalColor("_PlanetAvg" + Props[k], k == 1 ? forestAvg : t.Avg);   // forest: darker canopy floor matching 3D trees beyond 300 m cutoff
                    rm += " " + Props[k] + "=" + t.RoughMean.ToString("0.00");
                }
                Shader.SetGlobalFloat("_PlanetGradeOn", 1f);
                Shader.SetGlobalFloat("_PlanetTexOn", 1f);
                Shader.SetGlobalFloat("_PlanetMacroOn", PresetIsLow() ? 0f : 1f);
                Note = "ground look on: 4 CC0 PBR sets from " + dir + " (1024, DXT5 albedo+height / ao+normal+rough), mean roughness" + rm + ", " + (TexBytes / 1048576.0).ToString("0.0") + " MB, load " + sw.ElapsedMilliseconds + " ms, grass " + (GrassEnabled ? "on" : "off");
            }
            catch (Exception e) { Note = "ground look off: " + e.Message; Enabled = false; Shader.SetGlobalFloat("_PlanetGradeOn", 0f); Shader.SetGlobalFloat("_PlanetTexOn", 0f); Shader.SetGlobalFloat("_PlanetMacroOn", 0f); UnityEngine.Object.Destroy(m); return null; }
            ground = m; return m;
        }
    }
}
