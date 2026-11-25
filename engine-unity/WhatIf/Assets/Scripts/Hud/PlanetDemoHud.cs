using System;
using System.Globalization;
using UnityEngine;

namespace WhatIf.PlanetViewer
{
    public sealed class PlanetDemoHud : MonoBehaviour
    {
        public string Stage { get; set; } = "Orbit";
        public string Message { get; set; } = "";
        public Func<double> Altitude { get; set; }
        public bool Descending { get; set; }
        bool visible = true;
        GUIStyle header, body;

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.H)) visible = !visible;
        }

        void OnGUI()
        {
            if (!visible) return;
            if (header == null)
            {
                header = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
                body = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            }
            float width = Mathf.Min(540, Screen.width - 32);
            GUI.Box(new Rect(16, 92, width, Descending ? 150 : 172), GUIContent.none);
            double altitude = Altitude?.Invoke() ?? 0;
            string height = altitude >= 1000
                ? (altitude / 1000).ToString("N1", CultureInfo.InvariantCulture) + " km"
                : altitude.ToString("N0", CultureInfo.InvariantCulture) + " m";
            GUI.Label(new Rect(28, 98, width - 24, 28), Stage, header);
            GUI.Label(new Rect(28, 126, width - 24, 22), "Altitude " + height + " above sea level  ·  Seed 1", body);
            GUI.Label(new Rect(28, 153, width - 24, 43),
                "36 hand-made tiles. Terrain, roads and settlements across the rest of the planet are generated.", body);
            string controls = Descending ? "H Captions   Esc Exit"
                : "1 City   2 Coast   3 Forest   4 Border road\nO Orbit   F Walk / enter car   H Captions   Esc Exit\nC / Y Camera   Mouse / Z/X/I/K / right stick Look";
            GUI.Label(new Rect(28, 199, width - 24, 62), string.IsNullOrEmpty(Message) ? controls : Message, body);
        }
    }
}
