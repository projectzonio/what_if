using System.Text;
using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>IMGUI HUD of the Workshop (WI-015): floor, band, height, connection, server clock, and the full-screen error when the server is not reachable.</summary>
    public sealed class WorkshopHud : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public const float VW = 1920f, VH = 1080f;   // virtual layout size, scaled to the real screen
        static GUIStyle _small, _big, _huge, _err;
        static Matrix4x4 _saved;

        public static GUIStyle Small { get { Init(); return _small; } }
        public static GUIStyle Big { get { Init(); return _big; } }
        public static GUIStyle Huge { get { Init(); return _huge; } }

        static void Init()
        {
            if (_small != null) return;
            _small = new GUIStyle(GUI.skin.label) { fontSize = 20 }; _small.normal.textColor = Color.white;
            _big = new GUIStyle(GUI.skin.label) { fontSize = 28, fontStyle = FontStyle.Bold }; _big.normal.textColor = Color.white;
            _huge = new GUIStyle(GUI.skin.label) { fontSize = 38, fontStyle = FontStyle.Bold }; _huge.normal.textColor = new Color(1f, 0.8f, 0.3f);
            _err = new GUIStyle(GUI.skin.label) { fontSize = 26, wordWrap = true }; _err.normal.textColor = Color.white;
        }

        public static void BeginScaled()
        {
            Init(); _saved = GUI.matrix;
            float s = Screen.height / VH;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1f));
        }

        public static void EndScaled() { GUI.matrix = _saved; }

        void OnGUI()
        {
            if (Boot == null) return;
            BeginScaled();
            float vw = Screen.width / (Screen.height / VH);
            if (Boot.Phase == WorkshopBootstrap.PhaseKind.Connecting)
            {
                GUI.color = new Color(0f, 0f, 0f, 0.92f); GUI.DrawTexture(new Rect(0, 0, vw, VH), Texture2D.whiteTexture); GUI.color = Color.white;
                GUI.Label(new Rect(80, 120, vw - 160, 900), Boot.ErrorText, _err);
            }
            else
            {
                var sb = new StringBuilder();
                var f = Boot.Floor;
                if (f != null)
                    sb.Append("Patro ").Append(f.index).Append("   pás: ").Append(string.IsNullOrEmpty(f.bandId) ? "-" : f.bandId)
                      .Append("   výška: ").Append(f.elevation.ToString("F1")).Append(" m");
                else sb.Append("Načítám patro...");
                sb.Append("\nServer: ").Append(Boot.Client.WebSocketConnected ? "spojeno (WebSocket)" : "HTTP ok, WebSocket odpojen");
                sb.Append("   čas serveru: ").Append(string.IsNullOrEmpty(Boot.Client.LastClockUtc) ? "-" : Boot.Client.LastClockUtc);
                sb.Append("\nEnter / F1 = konzole (//help)   Esc = zavřít");   // WI-056: the console replaced the right-hand panels
                if (!string.IsNullOrEmpty(Boot.Status)) sb.Append("\n").Append(Boot.Status);
                GUI.color = new Color(0f, 0f, 0f, 0.55f); GUI.DrawTexture(new Rect(10, 10, 900, string.IsNullOrEmpty(Boot.Status) ? 132 : 168), Texture2D.whiteTexture); GUI.color = Color.white;
                GUI.Label(new Rect(20, 14, 880, 172), sb.ToString(), _small);
                if (Boot.Phase == WorkshopBootstrap.PhaseKind.Ready && Boot.Panel != null && Boot.Panel.Shaft == null)
                    GUI.Label(new Rect(vw * 0.5f - 300, VH - 60, 600, 40), "WASD chůze, Shift běh, myš; k dveřím výtahu = výběr patra", _small);
            }
            EndScaled();
        }
    }
}
