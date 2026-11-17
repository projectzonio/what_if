using System;
using UnityEngine;
using NightRacer.StreamingRuntime;

namespace NightRacer.Kn5Test
{
    // RG-192 (ADR-039): the planet look on top of the graphics-lab atmosphere.
    //   sky       the lab preset's gradient sky (Kn5Atmosphere / NightRacer/Sky) stays; it fades to space (dark, no sun disc, no clouds) between 3 and 15 km and is replaced by the solid space colour above;
    //             presets without a sky keep the solid colour (blue near the ground, dark in space). Magenta mode (seam counts) is always a solid colour.
    //   ambient   planet shaders read the RenderSettings trilight (SH) when the preset set `ambient: sky`, the old flat colour otherwise (global _PlanetAmbient)
    //   fog       the lab fog (Kn5FogSync -> _Kn5FogMode, Kn5MixFog in the planet shaders; URP FOG_ variants are stripped from the player) below 3 km
    //   shadows   planet shaders receive the main light shadow map (global keyword _PLANET_RECV for the scatter shader), scatter casts (WorldGenScatter.CastShadows), the car keeps its own
    public sealed partial class Kn5TestRunner
    {
        static readonly Color SpaceCol = new Color(0.02f, 0.03f, 0.08f), BlueCol = new Color(0.55f, 0.72f, 0.92f);
        Material planetSky; bool planetHasSky, planetMagenta; double planetAlt;
        Color skyZenith, skyHorizon, skyGround, skySun; float skyCover = 0.75f;

        void PlanetLookInit()
        {
            planetSky = RenderSettings.skybox; planetHasSky = planetSky != null && cam.clearFlags == CameraClearFlags.Skybox;
            if (planetHasSky)
            {
                skyZenith = planetSky.GetColor("_Zenith"); skyHorizon = planetSky.GetColor("_Horizon"); skyGround = planetSky.GetColor("_Ground"); skySun = planetSky.GetColor("_SunColor");
                skyCover = planetSky.HasProperty("_CloudCover") ? planetSky.GetFloat("_CloudCover") : 0.75f;
            }
            NightRacer.Kn5Test.Kn5FogSync.Ensure();
            bool tri = RenderSettings.ambientMode == UnityEngine.Rendering.AmbientMode.Trilight;
            Shader.SetGlobalFloat("_PlanetAmbient", tri ? 1f : 0f);
            Shader.EnableKeyword("_PLANET_RECV");
            bool shadowsOn = sun != null && sun.shadows != LightShadows.None && sun.enabled;
            WorldGenScatter.CastShadows = shadowsOn;
            NightRacer.PlanetViewer.PlanetRoadLook.Material();   // load the textures now, not at the first road sector
            rep.notes.Add("RG-192 planet look: sky " + (planetHasSky ? "preset gradient" : "solid colour") + ", ambient " + (tri ? "trilight SH" : "flat") + ", shadows " + (shadowsOn ? sun.shadows.ToString() : "off") + ", " + NightRacer.PlanetViewer.PlanetRoadLook.Note);
            PlanetSkyAdapt(pAlt);
        }

        static float Smooth(double a, double b, double x) { double t = Math.Max(0.0, Math.Min(1.0, (x - a) / (b - a))); return (float)(t * t * (3 - 2 * t)); }

        /// <summary>Sky / clear colour for the camera altitude (m above the ground).</summary>
        void PlanetSkyAdapt(double altM)
        {
            planetAlt = altM; if (planetMagenta) return;
            float t = Smooth(3000.0, 15000.0, altM);
            if (planetHasSky)
            {
                planetSky.SetColor("_Zenith", Color.Lerp(skyZenith, SpaceCol, t)); planetSky.SetColor("_Horizon", Color.Lerp(skyHorizon, SpaceCol, t)); planetSky.SetColor("_Ground", Color.Lerp(skyGround, SpaceCol, t));
                planetSky.SetColor("_SunColor", Color.Lerp(skySun, Color.black, t)); if (planetSky.HasProperty("_CloudCover")) planetSky.SetFloat("_CloudCover", skyCover * (1f - t));
                RenderSettings.skybox = planetSky;
                if (t >= 0.999f) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = SpaceCol; } else cam.clearFlags = CameraClearFlags.Skybox;
            }
            else { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.Lerp(BlueCol, SpaceCol, t); }
        }
    }
}
