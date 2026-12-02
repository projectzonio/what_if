using System;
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

        // Cached IMGUI state so OnGUI (called for Layout/Repaint/events) does not allocate per frame (WI-070).
        readonly StringBuilder _sb = new StringBuilder(256);
        readonly GUIContent _hudContent = new GUIContent();
        readonly GUIContent _errContent = new GUIContent();
        readonly GUIContent _hintContent = new GUIContent("WASD chůze, Shift běh, myš; k dveřím výtahu = výběr patra");

        bool _hudDirty = true;
        bool _lastHasFloor;
        int _lastFloorIndex = int.MinValue;
        string _lastBandId;
        double _lastElevation = double.NaN;
        bool _lastWsConnected;
        string _lastClockUtc;
        string _lastStatus;
        float _hudBgHeight = 132f;
        string _lastErrorText;

        public static GUIStyle Small { get { Init(); return _small; } }
        public static GUIStyle Big { get { Init(); return _big; } }
        public static GUIStyle Huge { get { Init(); return _huge; } }

        void Awake()
        {
            // WorkshopHud uses only fixed-Rect GUI calls, so Unity's GUILayout pass is unnecessary.
            useGUILayout = false;
        }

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

        void UpdateHudTextIfNeeded()
        {
            var f = Boot.Floor;
            bool hasFloor = f != null;
            int floorIdx = hasFloor ? f.index : -1;
            string bandId = hasFloor ? (f.bandId ?? "") : "";
            double elev = hasFloor ? f.elevation : 0.0;
            bool ws = Boot.Client != null && Boot.Client.WebSocketConnected;
            string clock = Boot.Client != null ? (Boot.Client.LastClockUtc ?? "") : "";
            string status = Boot.Status ?? "";

            if (!_hudDirty && hasFloor == _lastHasFloor && floorIdx == _lastFloorIndex &&
                string.Equals(bandId, _lastBandId, StringComparison.Ordinal) && elev == _lastElevation &&
                ws == _lastWsConnected && string.Equals(clock, _lastClockUtc, StringComparison.Ordinal) &&
                string.Equals(status, _lastStatus, StringComparison.Ordinal))
                return;

            _hudDirty = false;
            _lastHasFloor = hasFloor;
            _lastFloorIndex = floorIdx;
            _lastBandId = bandId;
            _lastElevation = elev;
            _lastWsConnected = ws;
            _lastClockUtc = clock;
            _lastStatus = status;

            _sb.Clear();
            if (hasFloor)
                _sb.Append("Patro ").Append(floorIdx).Append("   pás: ").Append(bandId.Length == 0 ? "-" : bandId)
                   .Append("   výška: ").Append(elev.ToString("F1")).Append(" m");
            else
                _sb.Append("Načítám patro...");
            _sb.Append("\nServer: ").Append(ws ? "spojeno (WebSocket)" : "HTTP ok, WebSocket odpojen");
            _sb.Append("   čas serveru: ").Append(clock.Length == 0 ? "-" : clock);
            _sb.Append("\nEnter / F1 = konzole (//help)   Esc = zavřít");   // WI-056: the console replaced the right-hand panels
            if (status.Length > 0) _sb.Append('\n').Append(status);

            _hudContent.text = _sb.ToString();
            _hudBgHeight = status.Length == 0 ? 132f : 168f;
        }

        void OnGUI()
        {
            if (Boot == null) return;
            BeginScaled();
            float vw = Screen.width / (Screen.height / VH);
            if (Boot.Phase == WorkshopBootstrap.PhaseKind.Connecting)
            {
                string err = Boot.ErrorText ?? "";
                if (!string.Equals(err, _lastErrorText, StringComparison.Ordinal))
                {
                    _lastErrorText = err;
                    _errContent.text = err;
                }
                GUI.color = new Color(0f, 0f, 0f, 0.92f); GUI.DrawTexture(new Rect(0, 0, vw, VH), Texture2D.whiteTexture); GUI.color = Color.white;
                GUI.Label(new Rect(80, 120, vw - 160, 900), _errContent, _err);
            }
            else
            {
                UpdateHudTextIfNeeded();
                GUI.color = new Color(0f, 0f, 0f, 0.55f); GUI.DrawTexture(new Rect(10, 10, 900, _hudBgHeight), Texture2D.whiteTexture); GUI.color = Color.white;
                GUI.Label(new Rect(20, 14, 880, 172), _hudContent, _small);
                bool consoleOpen = Boot.Console != null && Boot.Console.IsOpen;
                if (Boot.Phase == WorkshopBootstrap.PhaseKind.Ready && Boot.Panel != null && Boot.Panel.Shaft == null && !consoleOpen)
                {
                    string kartHint = Boot.KartHost != null ? Boot.KartHost.HudHint : "";
                    if (!string.IsNullOrEmpty(kartHint))
                    {
                        _hintContent.text = kartHint;
                        GUI.Label(new Rect(vw * 0.5f - 320, VH - 60, 640, 40), _hintContent, _small);
                    }
                    else
                    {
                        _hintContent.text = "WASD chůze, Shift běh, myš; k dveřím výtahu = výběr patra";
                        GUI.Label(new Rect(vw * 0.5f - 300, VH - 60, 600, 40), _hintContent, _small);
                    }
                }
            }
            EndScaled();
        }
    }
}
