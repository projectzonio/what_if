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
        public static Texture2D[] Tex = new Texture2D[4]; public static Color[] Avg = new Color[4];
        static readonly string[] Ids = { "polyhaven-leafy_grass", "polyhaven-forest_ground_05", "ambientcg-rock063", "polyhaven-brown_mud_03" };
        static readonly string[] Props = { "_TexGrass", "_TexForest", "_TexRock", "_TexBeach" };
        static readonly string[] AvgProps = { "_AvgGrass", "_AvgForest", "_AvgRock", "_AvgBeach" };

        public static string FindDir()
        {
            string a = Arg("--planet-ground-tex-dir"); if (a != null && Directory.Exists(a)) return a;
            string p = Application.dataPath;
            for (int k = 0; k < 10 && !string.IsNullOrEmpty(p); k++) { string c = Path.Combine(p, "assets", "thirdparty"); if (Directory.Exists(c)) return c; p = Path.GetDirectoryName(p); }
            return null;
        }

        /// <summary>RG-192: CC0 albedo of assets/thirdparty/<id> halved to <= 1024, DXT1, trilinear aniso 4, repeat; avg = mean colour (last mip). Shared with PlanetRoadLook.</summary>
        public static Texture2D LoadAlbedo(string dir, string id, out Color avg)
        {
            string f = Path.Combine(dir, id, "files", "albedo_2k.png");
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
            Color32[] one = t.GetPixels32(t.mipmapCount - 1); avg = new Color(one[0].r / 255f, one[0].g / 255f, one[0].b / 255f);
            t.Compress(false); t.Apply(false, true);
            t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 4; t.name = id;
            return t;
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
                    Color avg; Texture2D t = LoadAlbedo(dir, Ids[k], out avg);
                    Tex[k] = t; Avg[k] = avg; m.SetTexture(Props[k], t); m.SetColor(AvgProps[k], new Color(Mathf.Max(0.05f, avg.r), Mathf.Max(0.05f, avg.g), Mathf.Max(0.05f, avg.b)));
                }
            }
            catch (Exception e) { Note = "ground look off: " + e.Message; Enabled = false; UnityEngine.Object.Destroy(m); return null; }
            Note = "ground look on: 4 CC0 albedo textures from " + dir + " (1024, DXT1), grass " + (GrassEnabled ? "on" : "off");
            ground = m; return m;
        }
    }
}
