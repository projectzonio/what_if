using System;
using System.IO;
using UnityEngine;

namespace NightRacer.Streaming
{
    // RG-148 (T1, RG-145): optional ground texture variant of the WorldGen stream, behind flags. Without them the ground keeps its flat colour (V0).
    //   --worldgen-ground-tex <albedo.png>[,<normal.png>]   1 read (albedo) or 2 reads (albedo + normal map) per ground pixel
    //   --worldgen-ground-tile-m <m>                         metres per texture repeat (default 2, the manifest placeholder; ground UV is world metres / 4)
    // The PNGs are read from disk at start (assets/thirdparty/<id>/files/, git-ignored); nothing is imported, so no build setting changes.
    // The ground material is shared with the far ring, so both carry the texture. Roads, tunnels and bridges stay flat. Shadow casting stays Off (RG-141).
    public static class WorldGenGround
    {
        public static string AlbedoPath, NormalPath;
        public static float TileM = 2f;
        public static int Reads { get { return AlbedoPath == null ? 0 : (NormalPath == null ? 1 : 2); } }
        public static string Note = "";

        public static bool Configure(string spec, float tileM, out string err)
        {
            err = null; AlbedoPath = NormalPath = null; TileM = tileM > 0f ? tileM : 2f;
            if (string.IsNullOrEmpty(spec)) return true;
            string[] p = spec.Split(',');
            if (p.Length > 2 || p[0].Length == 0) { err = "--worldgen-ground-tex <albedo.png>[,<normal.png>]"; return false; }
            AlbedoPath = p[0]; if (p.Length == 2) NormalPath = p[1];
            foreach (string f in p) if (!File.Exists(f)) { err = "--worldgen-ground-tex: file not found: " + f; return false; }
            return true;
        }

        static Texture2D Load(string path, bool linear)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear);
            if (!ImageConversion.LoadImage(t, File.ReadAllBytes(path), false)) throw new InvalidDataException("PNG not decoded: " + path);
            t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Trilinear; t.anisoLevel = 4;
            t.name = Path.GetFileName(path);
            return t;
        }

        // m is a copy of Kn5_Opaque (URP Lit based); the normal variant switches _NORMALMAP on.
        public static void Apply(Material m)
        {
            if (Reads == 0) return;
            Texture2D alb = Load(AlbedoPath, false);
            m.color = Color.white;
            m.SetTexture("_BaseMap", alb);
            float sc = 4f / TileM;   // UV = world metres / 4
            m.SetTextureScale("_BaseMap", new Vector2(sc, sc));
            Note = "ground texture: " + Reads + " read(s), albedo " + alb.name + " " + alb.width + "x" + alb.height + ", tile " + TileM.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m";
            if (NormalPath != null)
            {
                Texture2D nor = Load(NormalPath, true);
                m.EnableKeyword("_NORMALMAP");
                m.SetTexture("_BumpMap", nor);
                m.SetFloat("_BumpScale", 1f);
                Note += ", normal " + nor.name + " " + nor.width + "x" + nor.height;
            }
        }
    }
}
