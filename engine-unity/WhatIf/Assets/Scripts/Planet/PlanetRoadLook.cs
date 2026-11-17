using System;
using System.IO;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    /// <summary>RG-192 rework 1: PBR asphalt + verge material of the planet road ribbon (shader NightRacer/PlanetRoad). Sets (CC0, assets/thirdparty, PlanetGround.LoadSet): ambientcg-asphalt033 (2048: albedo, normal,
    /// ao, roughness) and polyhaven-gravel_floor_04 (1024) for the verge. --planet-road-look 0 keeps the flat Kn5_Opaque colour. Null return = the caller keeps the flat colour.</summary>
    public static class PlanetRoadLook
    {
        public static string Note = "";
        static Material mat; static bool tried;

        public static Material Material()
        {
            if (mat != null || tried) return mat;
            tried = true;
            string[] a = Environment.GetCommandLineArgs(); for (int i = 0; i + 1 < a.Length; i++) if (a[i] == "--planet-road-look" && a[i + 1] == "0") { Note = "road look off (--planet-road-look 0)"; return null; }
            Shader sh = Resources.Load<Shader>("Planet/PlanetRoad"); string dir = PlanetGround.FindDir();
            if (sh == null || dir == null) { Note = "road look off: " + (sh == null ? "shader PlanetRoad missing" : "assets/thirdparty not found"); return null; }
            try
            {
                long before = PlanetGround.TexBytes;
                PlanetGround.TexSet asp = PlanetGround.LoadSet(dir, "ambientcg-asphalt033", 2048), ver = PlanetGround.LoadSet(dir, "polyhaven-gravel_floor_04", 1024);
                mat = new Material(sh) { name = "planet road" };
                mat.SetTexture("_AspA", asp.A); mat.SetTexture("_AspB", asp.B); mat.SetTexture("_VergeA", ver.A); mat.SetTexture("_VergeB", ver.B); mat.SetColor("_AvgAsphalt", asp.Avg);
                Color g = (PlanetGround.Avg[0] + PlanetGround.Avg[1]) * 0.5f; if (g.maxColorComponent < 0.01f) g = new Color(0.12f, 0.1f, 0.06f); mat.SetColor("_AvgGround", g);
                Note = "road look on: asphalt033 (2048, mean " + asp.Avg.grayscale.ToString("0.000") + ", roughness " + asp.RoughMean.ToString("0.00") + ") + gravel_floor_04 verge from " + dir + ", +" + ((PlanetGround.TexBytes - before) / 1048576.0).ToString("0.0") + " MB";
            }
            catch (Exception e) { Note = "road look off: " + e.Message; mat = null; }
            return mat;
        }
    }
}
