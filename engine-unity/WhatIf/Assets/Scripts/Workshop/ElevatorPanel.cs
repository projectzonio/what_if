using UnityEngine;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Floor selector at an elevator door (WI-015). Appears within <see cref="TeleportElevator.DefaultDoorReachMeters"/> (2 m, the server's own rule) of the door of an
    /// elevator shaft. Keys: digits type a floor number, Up/Down = +-1, PageUp/PageDown = +-10, Home = 0, End = top, Enter = go. The ride goes through the server
    /// (POST /v0/elevator/request); the panel only shows <c>reason</c> when the server says no.
    /// </summary>
    public sealed class ElevatorPanel : MonoBehaviour
    {
        public WorkshopBootstrap Boot;
        public ShaftDef Shaft;          // nearest elevator door in reach, null = panel hidden
        public int Target;
        bool _typing;

        public static float DoorReach { get { return (float)TeleportElevator.DefaultDoorReachMeters; } }

        void Update()
        {
            Shaft = Boot.Phase == WorkshopBootstrap.PhaseKind.Ready ? Nearest() : null;
            if (Shaft == null) { _typing = false; return; }
            int max = Boot.FloorCount - 1;
            if (!_typing && Target > max) Target = max;
            if (Input.GetKeyDown(KeyCode.UpArrow)) Set(Target + 1, max);
            if (Input.GetKeyDown(KeyCode.DownArrow)) Set(Target - 1, max);
            if (Input.GetKeyDown(KeyCode.PageUp)) Set(Target + 10, max);
            if (Input.GetKeyDown(KeyCode.PageDown)) Set(Target - 10, max);
            if (Input.GetKeyDown(KeyCode.Home)) Set(0, max);
            if (Input.GetKeyDown(KeyCode.End)) Set(max, max);
            foreach (char ch in Input.inputString)
            {
                if (ch >= '0' && ch <= '9')
                {
                    int next = (_typing ? Target * 10 : 0) + (ch - '0');
                    Target = next > max ? ch - '0' : next; _typing = true;
                }
                else if (ch == '\b') { Target /= 10; _typing = true; }
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { _typing = false; Go(Target); }
        }

        void Set(int v, int max) { Target = Mathf.Clamp(v, 0, max); _typing = false; }

        /// <summary>Sends the ride request for the nearest shaft (also used by the automatic demo).</summary>
        public void Go(int floor)
        {
            if (Shaft != null) Boot.RequestElevator(Shaft, floor);
        }

        ShaftDef Nearest()
        {
            var h = Boot.Header; if (h == null || h.core == null) return null;
            Vector3 p = Boot.Walker.Feet;
            ShaftDef best = null; float bd = DoorReach;
            foreach (var s in h.core.shafts)
            {
                if (s.kind != ShaftKinds.Elevator) continue;
                float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2((float)s.doorX, (float)s.doorZ));
                if (d <= bd) { bd = d; best = s; }
            }
            return best;
        }

        void OnGUI()
        {
            if (Shaft == null) return;
            WorkshopHud.BeginScaled();
            var area = new Rect(WorkshopHud.VW * 0.5f - 400f, WorkshopHud.VH - 230f, 800f, 190f);
            GUI.Box(area, GUIContent.none);
            GUILayout.BeginArea(area);
            GUILayout.Space(8f);
            GUILayout.Label("Výtah " + Shaft.id + "   (patro teď: " + Boot.CurrentIndex + ")", WorkshopHud.Big);
            GUILayout.Label("Cílové patro:  " + Target + (_typing ? "_" : "") + "   (0.." + (Boot.FloorCount - 1) + ")", WorkshopHud.Huge);
            GUILayout.Label("číslice = zadat, šipky nahoru/dolů = ±1, PgUp/PgDn = ±10, Home/End, Enter = jet", WorkshopHud.Small);
            GUILayout.EndArea();
            WorkshopHud.EndScaled();
        }
    }
}
