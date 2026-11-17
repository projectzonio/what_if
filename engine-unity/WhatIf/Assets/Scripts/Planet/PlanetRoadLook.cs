using System;
using System.IO;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    /// <summary>RG-192: asphalt + verge material of the planet road ribbon (shader NightRacer/PlanetRoad). Textures: ambientcg-asphalt031 and polyhaven-grass_path_3 (CC0 albedo,
    /// assets/thirdparty, same loader as PlanetGround). --planet-road-look 0 keeps the flat Kn5_Opaque colour. Null return = the caller keeps the flat colour.</summary>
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
                Color avg, avgV;
                Texture2D asp = PlanetGround.LoadAlbedo(dir, "ambientcg-asphalt031", out avg), ver = PlanetGround.LoadAlbedo(dir, "polyhaven-grass_path_3", out avgV);
                mat = new Material(sh) { name = "planet road" };
                mat.SetTexture("_TexAsphalt", asp); mat.SetTexture("_TexVerge", ver); mat.SetColor("_AvgAsphalt", new Color(Mathf.Max(0.05f, avg.r), Mathf.Max(0.05f, avg.g), Mathf.Max(0.05f, avg.b)));
                Note = "road look on: asphalt031 + grass_path_3 from " + dir;
            }
            catch (Exception e) { Note = "road look off: " + e.Message; mat = null; }
            return mat;
        }
    }
}
