using System;
using System.Collections.Generic;
using System.Globalization;
using NightRacer.GraphicsLab;
using UnityEngine;
using UnityEngine.Rendering;

namespace WhatIf.PlanetViewer
{
    /// <summary>GraphicsLab world backend for WhatIf planet/flight scenes (atmosphere, sky, fog, sun; no KN5 dependencies).</summary>
    public sealed class PlanetLabWorld : ILabWorld
    {
        public static readonly Color Zenith = new Color(0.20f, 0.42f, 0.80f);
        public static readonly Color Horizon = new Color(0.70f, 0.80f, 0.92f);
        public static readonly Color Ground = new Color(0.30f, 0.31f, 0.33f);

        Material skyMat;
        bool applied, hadOriginalSun;
        Light appliedSun;
        Camera appliedCam;

        Material oSkybox;
        AmbientMode oAmbientMode;
        Color oAmbient, oSky, oEquator, oGround;
        bool oFog;
        FogMode oFogMode;
        Color oFogColor;
        float oFogStart, oFogEnd, oFogDensity;
        CameraClearFlags oClear;
        Quaternion oRot;
        Color oSunColor;

        public bool HasRoute { get { return false; } }
        public float RouteLengthM { get { return 0f; } }
        public bool RouteClosed { get { return false; } }
        public float WalkSpeedMs { get { return 25f; } }
        public void SampleRoute(float s, out Vector3 pos, out Vector3 dir) { pos = Vector3.zero; dir = Vector3.forward; }

        public void CaptureOriginal(Transform trackRoot, Transform car) { }

        public string Apply(GraphicsLabConfig cfg, Light sun, Camera cam)
        {
            if (cfg.reflections != null && cfg.reflections != "off")
                return "graphics lab: reflections '" + cfg.reflections + "' are not available in planet viewer";
            if (!cfg.HasAtmosphere) return null;
            if (cam == null) return "graphics lab: the scene has no camera";
            if (sun == null && (cfg.sunPitch.HasValue || cfg.sunHeading.HasValue || cfg.sunColor != null))
                return "graphics lab: the scene has no sun light";

            appliedSun = sun;
            appliedCam = cam;
            if (!applied)
            {
                oSkybox = RenderSettings.skybox;
                oAmbientMode = RenderSettings.ambientMode;
                oAmbient = RenderSettings.ambientLight;
                oSky = RenderSettings.ambientSkyColor;
                oEquator = RenderSettings.ambientEquatorColor;
                oGround = RenderSettings.ambientGroundColor;
                oFog = RenderSettings.fog;
                oFogMode = RenderSettings.fogMode;
                oFogColor = RenderSettings.fogColor;
                oFogStart = RenderSettings.fogStartDistance;
                oFogEnd = RenderSettings.fogEndDistance;
                oFogDensity = RenderSettings.fogDensity;
                oClear = cam.clearFlags;
                if (sun != null)
                {
                    hadOriginalSun = true;
                    oRot = sun.transform.rotation;
                    oSunColor = sun.color;
                }
                applied = true;
            }

            if (sun != null && (cfg.sunPitch.HasValue || cfg.sunHeading.HasValue))
            {
                Vector3 e = sun.transform.rotation.eulerAngles;
                float pitch = cfg.sunPitch.HasValue ? (float)cfg.sunPitch.Value : Wrap180(e.x);
                float heading = cfg.sunHeading.HasValue ? (float)cfg.sunHeading.Value : e.y;
                sun.transform.rotation = Quaternion.Euler(pitch, heading, 0f);
            }
            if (sun != null && cfg.sunColor != null)
            {
                Color col;
                if (!TryColor(cfg.sunColor, out col)) return "graphics lab: sunColor must be RRGGBB hex, got '" + cfg.sunColor + "'";
                sun.color = col;
            }

            Color horizon = cam.backgroundColor;
            if (cfg.sky == "gradient")
            {
                Shader sh = Resources.Load<Shader>("Planet/WhatIfSky");
                if (sh == null) return "graphics lab: sky shader 'WhatIf/Sky' is not in Resources/Planet";
                if (skyMat != null) UnityEngine.Object.Destroy(skyMat);
                skyMat = new Material(sh) { name = "WhatIf sky", hideFlags = HideFlags.DontSave };
                Vector3 toSun = sun != null ? -sun.transform.forward : Vector3.up;
                Color sunCol = sun != null ? sun.color : Color.white;
                skyMat.SetColor("_Zenith", Zenith);
                skyMat.SetColor("_Horizon", Horizon);
                skyMat.SetColor("_Ground", Ground);
                skyMat.SetVector("_SunDir", new Vector4(toSun.x, toSun.y, toSun.z, 0f));
                skyMat.SetColor("_SunColor", sunCol);
                RenderSettings.skybox = skyMat;
                cam.clearFlags = CameraClearFlags.Skybox;
                horizon = Horizon;
                skyMat.SetFloat("_CloudMode", cfg.clouds == "static" ? 1f : cfg.clouds == "drift" ? 2f : 0f);
            }
            else if (cfg.sky == "off")
            {
                RenderSettings.skybox = oSkybox;
                cam.clearFlags = oClear;
            }

            if (cfg.ambient == "sky")
            {
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = Zenith * 0.9f;
                RenderSettings.ambientEquatorColor = Color.Lerp(Horizon, Ground, 0.35f);
                RenderSettings.ambientGroundColor = Ground * 0.8f;
            }
            else if (cfg.ambient == "flat")
            {
                RenderSettings.ambientMode = oAmbientMode;
                RenderSettings.ambientLight = oAmbient;
            }

            if (cfg.fog == "off")
            {
                RenderSettings.fog = oFog;
            }
            else if (cfg.fog == "linear" || cfg.fog == "exp2")
            {
                float dist = (float)(cfg.fogDistance ?? 400.0);
                RenderSettings.fog = true;
                RenderSettings.fogColor = horizon;
                if (cfg.fog == "linear")
                {
                    RenderSettings.fogMode = FogMode.Linear;
                    RenderSettings.fogStartDistance = dist * 0.1f;
                    RenderSettings.fogEndDistance = dist;
                }
                else
                {
                    RenderSettings.fogMode = FogMode.ExponentialSquared;
                    RenderSettings.fogDensity = 1.5f / dist;
                }
            }
            return null;
        }

        public void ReadState(GraphicsLabState s, Light sun, Camera cam)
        {
            s.reflections = "unavailable";
            s.clouds = skyMat != null
                ? (skyMat.GetFloat("_CloudMode") > 1.5f ? "drift" : skyMat.GetFloat("_CloudMode") > 0.5f ? "static" : "off")
                : "off";
            s.sky = cam != null && cam.clearFlags == CameraClearFlags.Skybox && RenderSettings.skybox != null
                ? (RenderSettings.skybox.shader.name == "WhatIf/Sky" ? "gradient" : "other")
                : "off";
            if (sun != null)
            {
                Vector3 e = sun.transform.rotation.eulerAngles;
                s.sunPitch = Wrap180(e.x);
                s.sunHeading = e.y;
                s.sunColor = Hex(sun.color);
            }
            else
            {
                s.sunPitch = 0;
                s.sunHeading = 0;
                s.sunColor = "";
            }
            s.ambient = RenderSettings.ambientMode == AmbientMode.Trilight ? "sky" : "flat";
            if (!RenderSettings.fog) { s.fog = "off"; s.fogDistance = 0; }
            else if (RenderSettings.fogMode == FogMode.Linear) { s.fog = "linear"; s.fogDistance = RenderSettings.fogEndDistance; }
            else if (RenderSettings.fogMode == FogMode.ExponentialSquared) { s.fog = "exp2"; s.fogDistance = 1.5 / Math.Max(1e-6, RenderSettings.fogDensity); }
            else { s.fog = RenderSettings.fogMode.ToString(); s.fogDistance = 0; }
        }

        public void Restore(List<string> diff)
        {
            if (!applied) return;
            applied = false;
            RenderSettings.skybox = oSkybox;
            RenderSettings.ambientMode = oAmbientMode;
            RenderSettings.ambientLight = oAmbient;
            RenderSettings.ambientSkyColor = oSky;
            RenderSettings.ambientEquatorColor = oEquator;
            RenderSettings.ambientGroundColor = oGround;
            RenderSettings.fog = oFog;
            RenderSettings.fogMode = oFogMode;
            RenderSettings.fogColor = oFogColor;
            RenderSettings.fogStartDistance = oFogStart;
            RenderSettings.fogEndDistance = oFogEnd;
            RenderSettings.fogDensity = oFogDensity;
            if (appliedCam != null) appliedCam.clearFlags = oClear;
            if (hadOriginalSun && appliedSun != null)
            {
                appliedSun.transform.rotation = oRot;
                appliedSun.color = oSunColor;
            }
            if (skyMat != null)
            {
                UnityEngine.Object.Destroy(skyMat);
                skyMat = null;
            }
        }

        public void StartCounters(Transform trackRoot, int capacity) { }
        public void SampleCounters() { }
        public void SampleCounterRenderers(float atS) { }
        public LabRenderCountersReport FinishCounters() { return null; }

        static float Wrap180(float a) { a %= 360f; if (a > 180f) a -= 360f; if (a < -180f) a += 360f; return a; }
        static string Hex(Color c) { Color32 b = c; return b.r.ToString("X2", CultureInfo.InvariantCulture) + b.g.ToString("X2", CultureInfo.InvariantCulture) + b.b.ToString("X2", CultureInfo.InvariantCulture); }
        static bool TryColor(string hex, out Color c)
        {
            c = Color.white;
            int v;
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return false;
            c = new Color32((byte)(v >> 16), (byte)(v >> 8), (byte)v, 255);
            return true;
        }
    }
}
