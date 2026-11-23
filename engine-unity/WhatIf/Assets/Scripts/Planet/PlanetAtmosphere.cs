using System;
using System.Globalization;
using UnityEngine;
using NightRacer.PlanetViewer;
using NightRacer.StreamingRuntime;

namespace NightRacer.Kn5Test
{
    // RG-192 (ADR-039): the planet look on top of the graphics-lab atmosphere.
    // RG-208: integrated day/night cycle (--kn5-night + runtime Day/Night + Time-of-Day/Season speed + _PlanetNightGlow) and shared Vegetation/Time HUD.
    public sealed partial class Kn5TestRunner
    {
        static readonly Color SpaceCol = new Color(0.02f, 0.03f, 0.08f), BlueCol = new Color(0.55f, 0.72f, 0.92f);
        static readonly Color NightSkyZenith = new Color(0.015f, 0.022f, 0.055f), NightSkyHorizon = new Color(0.03f, 0.045f, 0.095f), NightSkyGround = new Color(0.01f, 0.015f, 0.03f);
        Material planetSky; bool planetHasSky, planetMagenta; double planetAlt;
        Color skyZenith, skyHorizon, skyGround, skySun; float skyCover = 0.75f;

        bool planetNightInit;
        float planetSunElevDeg = 35f, planetSunAzimuthDeg = 140f, planetTimeSpeed = 0f;
        float daySunIntensity = 1f; Color daySunColor = Color.white;
        Color dayAmbSky, dayAmbEq, dayAmbGround, dayFogCol;
        bool planetVegPanelOpen = true;
        bool planetLightsOn;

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
            bool startNight = Array.IndexOf(args, "--kn5-night") >= 0;
            PlanetDayNightInit(startNight);
            rep.notes.Add("RG-192 planet look: sky " + (planetHasSky ? "preset gradient" : "solid colour") + ", ambient " + (tri ? "trilight SH" : "flat") + ", shadows " + (shadowsOn ? sun.shadows.ToString() : "off") + ", night " + startNight + ", " + NightRacer.PlanetViewer.PlanetRoadLook.Note);
            PlanetSkyAdapt(pAlt);
        }

        void PlanetDayNightInit(bool startNight)
        {
            planetNightInit = true;
            if (sun != null)
            {
                daySunIntensity = sun.intensity > 0.01f ? sun.intensity : 1.5f;
                daySunColor = sun.color;
                Vector3 e = sun.transform.eulerAngles;
                planetSunAzimuthDeg = e.y;
                planetSunElevDeg = startNight ? -12f : (e.x > 180f ? e.x - 360f : Mathf.Clamp(e.x, 8f, 80f));
            }
            else
            {
                planetSunElevDeg = startNight ? -12f : 35f;
            }
            dayAmbSky = RenderSettings.ambientSkyColor;
            dayAmbEq = RenderSettings.ambientEquatorColor;
            dayAmbGround = RenderSettings.ambientGroundColor;
            dayFogCol = RenderSettings.fogColor;
            planetTimeSpeed = 0f;
            planetLightsOn = startNight;
            planetVegPanelOpen = (pRun == "drive" || pRun == "manual");
            PlanetApplyDayNight();
        }

        public void TogglePlanetDayNight()
        {
            planetSunElevDeg = planetSunElevDeg < 0f ? 35f : -12f;
            PlanetApplyDayNight();
        }

        void PlanetDayNightTick(float dtReal)
        {
            if (!planetNightInit) return;
            if (planetTimeSpeed > 0f)
            {
                planetSunElevDeg += dtReal * planetTimeSpeed * (360f / 86400f);
                if (planetSunElevDeg > 180f) planetSunElevDeg -= 360f;
                if (PlanetSeasonalVegState.Enabled && PlanetSeasonalVegState.SeasonAuto)
                {
                    PlanetSeasonalVegState.SetYearPhase(PlanetSeasonalVegState.YearPhase + dtReal * planetTimeSpeed / (86400f * 10f));
                }
                PlanetApplyDayNight();
            }
        }

        void PlanetApplyDayNight()
        {
            // Effective elevation mapped to [-90..90]
            float effElev = planetSunElevDeg > 90f ? 180f - planetSunElevDeg : (planetSunElevDeg < -90f ? -180f - planetSunElevDeg : planetSunElevDeg);
            float nightT = Smooth(-8.0, 4.0, -effElev);
            float duskT = Smooth(-2.0, 14.0, effElev);

            if (sun != null)
            {
                if (nightT > 0.65f)
                {
                    sun.transform.rotation = Quaternion.Euler(38f, planetSunAzimuthDeg + 180f, 0f);
                    sun.color = Color.Lerp(new Color(0.55f, 0.68f, 0.92f), new Color(0.45f, 0.58f, 0.85f), nightT);
                    sun.intensity = Mathf.Lerp(0.18f, 0.10f, nightT);
                }
                else
                {
                    sun.transform.rotation = Quaternion.Euler(Mathf.Max(4f, effElev), planetSunAzimuthDeg, 0f);
                    Color sunsetCol = new Color(1.0f, 0.52f, 0.26f);
                    Color dayCol = Color.Lerp(sunsetCol, daySunColor, duskT);
                    sun.color = Color.Lerp(dayCol, new Color(0.45f, 0.58f, 0.85f), nightT);
                    sun.intensity = Mathf.Lerp(Mathf.Lerp(0.35f, daySunIntensity, duskT), 0.10f, nightT);
                }
            }

            RenderSettings.ambientSkyColor = Color.Lerp(dayAmbSky, new Color(0.03f, 0.04f, 0.07f), nightT);
            RenderSettings.ambientEquatorColor = Color.Lerp(dayAmbEq, new Color(0.025f, 0.035f, 0.06f), nightT);
            RenderSettings.ambientGroundColor = Color.Lerp(dayAmbGround, new Color(0.015f, 0.02f, 0.03f), nightT);
            RenderSettings.fogColor = Color.Lerp(dayFogCol, new Color(0.02f, 0.03f, 0.06f), nightT);
            Shader.SetGlobalFloat("_PlanetNightGlow", nightT);
            PlanetSkyAdapt(planetAlt);
        }

        static float Smooth(double a, double b, double x) { double t = Math.Max(0.0, Math.Min(1.0, (x - a) / (b - a))); return (float)(t * t * (3 - 2 * t)); }

        /// <summary>Sky / clear colour for the camera altitude (m above the ground).</summary>
        void PlanetSkyAdapt(double altM)
        {
            planetAlt = altM; if (planetMagenta) return;
            float effElev = planetSunElevDeg > 90f ? 180f - planetSunElevDeg : (planetSunElevDeg < -90f ? -180f - planetSunElevDeg : planetSunElevDeg);
            float nightT = planetNightInit ? Smooth(-8.0, 4.0, -effElev) : 0f;
            float t = Smooth(3000.0, 15000.0, altM);
            if (planetHasSky)
            {
                Color z = Color.Lerp(skyZenith, NightSkyZenith, nightT);
                Color h = Color.Lerp(skyHorizon, NightSkyHorizon, nightT);
                Color g = Color.Lerp(skyGround, NightSkyGround, nightT);
                Color sc = Color.Lerp(skySun, Color.black, nightT);
                planetSky.SetColor("_Zenith", Color.Lerp(z, SpaceCol, t));
                planetSky.SetColor("_Horizon", Color.Lerp(h, SpaceCol, t));
                planetSky.SetColor("_Ground", Color.Lerp(g, SpaceCol, t));
                planetSky.SetColor("_SunColor", Color.Lerp(sc, Color.black, t));
                if (planetSky.HasProperty("_CloudCover")) planetSky.SetFloat("_CloudCover", skyCover * (1f - t) * (1f - 0.6f * nightT));
                RenderSettings.skybox = planetSky;
                if (t >= 0.999f) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = SpaceCol; } else cam.clearFlags = CameraClearFlags.Skybox;
            }
            else
            {
                Color baseCol = Color.Lerp(BlueCol, NightSkyHorizon, nightT);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.Lerp(baseCol, SpaceCol, t);
            }
        }

        // RG-208: shared Time-of-Day / Day-Night / Lights / Seasonal Vegetation HUD across Car, Plane, and Spaceplane
        internal sealed class PlanetEnvHud : MonoBehaviour
        {
            public Kn5TestRunner Runner;
            public NightRacer.Flight.PlanetGlobeMap GlobeMap;
            public bool IsFlightMode;
            public bool VegOpen;
            public Func<bool> GetLightsOn;
            public Action<bool> SetLightsOn;

            void Update()
            {
                if (GlobeMap != null && GlobeMap.IsGlobeOpen) return;
                bool toggleVeg = IsFlightMode
                    ? ((Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) && Input.GetKeyDown(KeyCode.V)) || Input.GetKeyDown(KeyCode.U)
                    : Input.GetKeyDown(KeyCode.V);
                if (toggleVeg) VegOpen = !VegOpen;
            }

            void OnGUI()
            {
                if (Runner == null) return;
                if (GlobeMap != null && GlobeMap.IsGlobeOpen) return;

                float w = 296f;
                float x = Screen.width - w - 14f;
                float y = (GlobeMap != null && GlobeMap.Mode == NightRacer.Flight.PlanetGlobeMap.MapMode.Radar) ? 282f : 14f;

                // Compact Time & Night bar
                string hdr = IsFlightMode && GlobeMap != null
                    ? (GlobeMap.CursorUnlocked ? "Time & Lighting [Tab: Lock]" : "Time & Lighting [Tab: Cursor]")
                    : "Time & Lighting";
                GUI.Box(new Rect(x, y, w, 64f), hdr);
                bool isNight = Runner.planetSunElevDeg < 0f;
                if (GUI.Button(new Rect(x + 8f, y + 22f, 76f, 20f), isNight ? "Night" : "Day"))
                    Runner.TogglePlanetDayNight();

                float[] speeds = { 0f, 1f, 60f, 600f };
                string[] labels = { "0x", "1x", "60x", "600x" };
                for (int i = 0; i < speeds.Length; i++)
                {
                    bool active = Mathf.Abs(Runner.planetTimeSpeed - speeds[i]) < 0.5f;
                    string lbl = active ? "[" + labels[i] + "]" : labels[i];
                    if (GUI.Button(new Rect(x + 88f + i * 38f, y + 22f, 36f, 20f), lbl))
                        Runner.planetTimeSpeed = speeds[i];
                }

                if (PlanetSeasonalVegState.Enabled)
                {
                    if (GUI.Button(new Rect(x + 242f, y + 22f, 46f, 20f), VegOpen ? "Veg-" : "Veg+"))
                        VegOpen = !VegOpen;
                }

                bool lOn = GetLightsOn != null && GetLightsOn();
                if (GUI.Button(new Rect(x + 8f, y + 43f, 92f, 18f), lOn ? "Lights: ON (L)" : "Lights: OFF (L)"))
                {
                    if (SetLightsOn != null) SetLightsOn(!lOn);
                }
                GUI.Label(new Rect(x + 106f, y + 43f, w - 114f, 18f),
                    string.Format(CultureInfo.InvariantCulture, "Sun {0:F0} deg  Day {1:F0}", Runner.planetSunElevDeg, PlanetSeasonalVegState.YearPhase * 365f));

                if (!VegOpen || !PlanetSeasonalVegState.Enabled) return;

                float vy = y + 68f;
                GUI.Box(new Rect(x, vy, w, 122f), IsFlightMode ? "Vegetation (Shift+V / U)" : "Vegetation (V)");
                bool autoMode = PlanetSeasonalVegState.SeasonAuto;
                bool nextAuto = GUI.Toggle(new Rect(x + 10f, vy + 22f, 160f, 20f), autoMode, " Planetary Auto");
                if (nextAuto != autoMode) PlanetSeasonalVegState.SetAuto(true, nextAuto);
                if (nextAuto)
                {
                    float day = PlanetSeasonalVegState.YearPhase * 365f;
                    GUI.Label(new Rect(x + 10f, vy + 44f, w - 20f, 20f), "Year Day: " + day.ToString("F0", CultureInfo.InvariantCulture) + " / 365");
                    float nd = GUI.HorizontalSlider(new Rect(x + 10f, vy + 66f, w - 20f, 18f), day, 0f, 365f);
                    if (Mathf.Abs(nd - day) > 0.25f) PlanetSeasonalVegState.SetYearPhase(nd / 365f);
                }
                else
                {
                    float s = PlanetSeasonalVegState.SeasonOverride;
                    GUI.Label(new Rect(x + 10f, vy + 44f, w - 20f, 20f), "Season: " + s.ToString("F2", CultureInfo.InvariantCulture) + " (" + PlanetSeasonalVegState.SeasonStageName(s) + ")");
                    float ns = GUI.HorizontalSlider(new Rect(x + 10f, vy + 66f, w - 20f, 18f), s, 0.0f, 4.99f);
                    if (Mathf.Abs(ns - s) > 0.005f) PlanetSeasonalVegState.SetSeasonManual(ns);
                }

                // RG-225: grass quality switch (low / medium / high / ultra), below the season slider
                GUI.Label(new Rect(x + 10f, vy + 92f, 44f, 20f), "Grass");
                string[] gNames = { "Low", "Med", "High", "Ultra" };
                GrassLevel gl = PlanetGrassQuality.Level;
                int gSel = GUI.Toolbar(new Rect(x + 54f, vy + 92f, w - 64f, 22f), (int)gl, gNames);
                if (gSel != (int)gl) PlanetGrassQuality.Set((GrassLevel)gSel);
            }
        }
    }
}
