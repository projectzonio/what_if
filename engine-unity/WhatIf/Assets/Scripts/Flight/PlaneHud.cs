using System.Globalization;
using UnityEngine;

namespace NightRacer.Flight
{
    /// <summary>
    /// Flight HUD (RG-195): speed (km/h), altitude MSL &amp; AGL (m), vertical speed,
    /// throttle %, heading, g load, gear/flaps/brakes/assist state, stall warning.
    /// </summary>
    public sealed class PlaneHud : MonoBehaviour
    {
        public PlaneController Plane;
        public string StreamInfo = "";
        public bool ShowControlsHint = true;

        GUIStyle bgStyle, textStyle, warnStyle, hintStyle;
        Texture2D darkTex, warnTex;

        void EnsureStyles()
        {
            if (textStyle != null) return;
            darkTex = new Texture2D(1, 1); darkTex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.11f, 0.72f)); darkTex.Apply();
            warnTex = new Texture2D(1, 1); warnTex.SetPixel(0, 0, new Color(0.75f, 0.10f, 0.10f, 0.88f)); warnTex.Apply();

            bgStyle = new GUIStyle();
            bgStyle.normal.background = darkTex;

            textStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.UpperLeft
            };
            textStyle.normal.textColor = new Color(0.95f, 0.97f, 1.0f, 1f);

            warnStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 24,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            warnStyle.normal.textColor = Color.white;
            warnStyle.normal.background = warnTex;

            hintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleCenter
            };
            hintStyle.normal.textColor = new Color(0.92f, 0.95f, 1.0f, 0.92f);
            hintStyle.normal.background = darkTex;
        }

        void OnDestroy()
        {
            if (darkTex != null) Destroy(darkTex);
            if (warnTex != null) Destroy(warnTex);
        }

        void OnGUI()
        {
            if (Plane == null) return;
            EnsureStyles();
            var ic = CultureInfo.InvariantCulture;

            float spdKmh = Plane.SpeedMs * 3.6f;
            string line1 = string.Format(ic,
                "SPD {0,4:F0} km/h ({1:F0} m/s)   ALT MSL {2,5:F0} m   AGL {3,5:F0} m   VS {4:+0.0;-0.0;0.0} m/s   HDG {5:000} deg",
                spdKmh, Plane.SpeedMs, Plane.AltMslM, Plane.AltAglM, Plane.VerticalSpeedMs, Plane.HeadingDeg);

            string line2 = string.Format(ic,
                "THR {0,3:F0}%   G {1,4:F2}   GEAR {2}   FLAPS {3}   BRK {4}   ASSIST {5}{6}",
                Plane.AppliedInput.Throttle * 100f,
                Plane.LoadFactorG,
                Plane.AppliedInput.GearDown ? "DOWN" : "UP",
                Plane.AppliedInput.Flaps > 0.5f ? "DOWN" : "UP",
                Plane.AppliedInput.Brakes > 0.1f ? "ON" : "OFF",
                Plane.AssistEnabled ? "ON" : "OFF",
                string.IsNullOrEmpty(StreamInfo) ? "" : "   | " + StreamInfo);

            GUI.Box(new Rect(12, 10, Mathf.Min(Screen.width - 24, 1060), 58), GUIContent.none, bgStyle);
            GUI.Label(new Rect(22, 14, 1040, 26), line1, textStyle);
            GUI.Label(new Rect(22, 38, 1040, 26), line2, textStyle);

            if (Plane.InCrashFreeze)
            {
                GUI.Label(new Rect(Screen.width * 0.5f - 220, Screen.height * 0.30f, 440, 48), "CRASH / WATER — RESETTING", warnStyle);
            }
            else if (Plane.StallWarning)
            {
                GUI.Label(new Rect(Screen.width * 0.5f - 130, 82, 260, 38), "STALL WARNING", warnStyle);
            }

            if (ShowControlsHint)
            {
                string hint = "W/S pitch  A/D roll  Q/E yaw  Shift/Ctrl throttle  G gear  V flaps  B brakes  T assist  R reset  C reset cam  Esc exit";
                float w = Mathf.Min(Screen.width - 24, 980);
                GUI.Label(new Rect((Screen.width - w) * 0.5f, Screen.height - 34, w, 24), hint, hintStyle);
            }
        }
    }
}
