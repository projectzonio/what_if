using System;
using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>What the HUD shows in the current frame. Tests compare it with the sources (Rigidbody, plugin telemetry, plugin info).</summary>
    public sealed class HudShown
    {
        public bool HudVisible, OverlayVisible, Dial;
        /// <summary>Speed in the selected unit, rounded to a whole number; Unit is "km/h" or "mph".</summary>
        public int Speed;
        public string Unit = "km/h";
        /// <summary>"-" without gearbox telemetry, otherwise "R", "N", "1".."12".</summary>
        public string Gear = "-";
        /// <summary>Engine rpm rounded to 10; -1 when the plugin reports no gearbox telemetry.</summary>
        public int Rpm = -1;
        public bool HasGearbox;
        public string PluginId = "", PluginVersion = "";
        public string Profile = "";
        public bool NitroInput;
    }

    /// <summary>
    /// The HUD of the game (RG-033): driver cluster (speed, gear, rpm, nitro input), plugin id/version, camera profile, lap/checkpoint, reset hint, and a
    /// debug overlay (FPS and rolling P95, plugin step time, position, per-wheel slip and surface, adapter rejections).
    ///
    /// Wiring (one component, one call): add this component, then call <see cref="Attach"/>. The settings come from hud.default.json + UserData/hud.json.
    ///
    /// Cost: GL immediate mode after the game camera (RenderPipelineManager.endCameraRendering), one GL.QUADS batch with one material and the
    /// <see cref="HudFont"/> pixel atlas; no IMGUI (every OnGUI callback allocates) and no com.unity.ugui. Every number comes from the preallocated
    /// tables of <see cref="HudText"/>, every string is built once, nothing is formatted in a frame. The counters <see cref="DrawnRects"/> /
    /// <see cref="DrawnLabels"/> say how many primitives the last frame issued.
    ///
    /// Overlay in a retail build: the runtime setting overlayAllowed=false disables it, and the scripting define NIGHTRACER_RETAIL removes its code
    /// (<see cref="OverlayCompiledIn"/> is then false). Both are documented in benchmarks/game-unity/hud/README.md.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class HudController : MonoBehaviour
    {
#if NIGHTRACER_RETAIL
        public const bool OverlayCompiledIn = false;
#else
        public const bool OverlayCompiledIn = true;
#endif
        const int RingSize = 600;
        const float MsToMph = 2.2369363f, MsToKmh = 3.6f;

        public HudSettings Settings { get; private set; }
        public HudSettingsResult SettingsResult { get; private set; }
        public readonly HudShown Shown = new HudShown();
        /// <summary>Optional first-party notice supplied by the current drive mode.</summary>
        public string Notice = "";
        /// <summary>TEST ONLY: positive control for the allocation test, formats one string per frame.</summary>
        public bool AllocControl;
        /// <summary>TEST ONLY: skip filled rectangles / labels, to find which IMGUI primitive allocates.</summary>
        public bool SkipRects, SkipLabels;
        /// <summary>Primitives issued by the last repaint (filled rectangles, labels).</summary>
        public int DrawnRects, DrawnLabels;
        public long Repaints;
        public float FpsAverage, FrameMsAverage, FrameMsP95;

        VehiclePhysicsAdapter _ad;
        HudTelemetryTap _tap;
        InputController _ctl;
        PlaygroundSession _session;
        CameraRig _rig;
        KeyCode _overlayKey = KeyCode.F3;
        string _pluginLine = "", _hint = "";
        string _allocJunk = "";
        const int BinCount = 1001;
        readonly int[] _ringBin = new int[RingSize];
        readonly int[] _bins = new int[BinCount];
        long _sumBins;
        int _ringPos, _ringCount, _sinceSort;
        bool _overlayOn;

        // styles are built once (and again only when the window size changes)
        // text is drawn by HudFont (pixel font atlas, no IMGUI text path: that allocated per label); sizes are glyph heights at 720p
        static readonly HudTextStyle _big = new HudTextStyle(58f, true), _mid = new HudTextStyle(30f, true), _small = new HudTextStyle(11f, false), _tiny = new HudTextStyle(9f, true), _tickStyle = new HudTextStyle(11f, true);
        float _scale = 1f;
        public int DrawnGlyphs;

        static readonly string[] ProfileNames = { "chase", "bumper", "free-look", "cockpit" };
        static readonly string[] GearNames = { "R", "N", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12" };
        static readonly string[] WheelNames = { "W0", "W1", "W2", "W3", "W4", "W5", "W6", "W7" };
        static string[] _kindNames;

        static readonly Color PanelColor = new Color(0f, 0f, 0f, 0.5f);
        static readonly Color Dim = new Color(1f, 1f, 1f, 0.45f);
        static readonly Color Accent = new Color(0.35f, 0.85f, 1f, 1f);
        static readonly Color Red = new Color(1f, 0.25f, 0.2f, 1f);
        static readonly Color Orange = new Color(1f, 0.6f, 0.1f, 1f);
        static readonly Color Green = new Color(0.35f, 0.9f, 0.4f, 1f);

        // ------------------------------------------------------------------ wiring

        /// <summary>Takes the settings (already validated by <see cref="HudSettingsLoader"/>).</summary>
        public void Configure(HudSettings settings)
        {
            Settings = settings;
            KeyCode k;
            _overlayKey = HudSettings.TryKey(settings.overlayKey, out k) ? k : KeyCode.F3;
            _overlayOn = settings.overlayStartsOn && settings.overlayAllowed && OverlayCompiledIn;
            UpdateHint();
            Shown.Dial = settings.Dial;
            Shown.Unit = settings.Mph ? "mph" : "km/h";
        }

        void UpdateHint()
        {
            InputSettings input = _ctl?.Pipeline?.Settings;
            KeyboardBindingsDto keys = input?.keyboard;
            string First(string[] binding) => binding != null && binding.Length > 0 ? binding[0] : "";
            string next = keys == null ? "C/Y" : First(keys.cameraNext) + "/" + input.gamepad.cameraNext;
            string look = keys == null ? "Mouse/J/L/I/K" :
                "Mouse/" + First(keys.lookLeft) + "/" + First(keys.lookRight) + "/" + First(keys.lookUp) + "/" + First(keys.lookDown);
            _hint = "R reset  |  " + next + " camera  |  " + look + " look  |  Tab device  |  " + _overlayKey + " overlay  |  Esc quit";
        }

        /// <summary>The whole wiring. Any argument except the adapter may be null (the matching lines stay out).</summary>
        public void Attach(VehiclePhysicsAdapter adapter, HudTelemetryTap tap, InputController controller, PlaygroundSession session, CameraRig rig)
        {
            HudText.Warm();
            HudFont.Build();
            if (_kindNames == null) _kindNames = Enum.GetNames(typeof(SurfaceKind));
            _ad = adapter; _tap = tap; _ctl = controller; _session = session; _rig = rig;
            UpdateHint();
            if (Settings == null)
            {
                SettingsResult = HudSettingsLoader.LoadDefaultLocations();
                HudSettings s = SettingsResult.Settings.Clone();
                // command-line overrides for manual comparison runs only (never written anywhere): --hud-tach dial|bar, --hud-units kmh|mph
                string t = CmdArg("--hud-tach"), u = CmdArg("--hud-units");
                if (t == "dial" || t == "bar") s.tachometer = t;
                if (u == "kmh" || u == "mph") s.units = u;
                Configure(s);
            }
            PhysicsPluginInfo info = adapter.Plugin.Info;
            Shown.PluginId = info.Name ?? ""; Shown.PluginVersion = info.Version ?? "";
            _pluginLine = "plugin " + Shown.PluginId + " " + Shown.PluginVersion;
        }

        static string CmdArg(string name)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return "";
        }

        /// <summary>Shows or hides the overlay. Refused (returns false, nothing changes) when the setting or the build forbids it.</summary>
        public bool SetOverlay(bool on)
        {
            if (on && (!OverlayCompiledIn || Settings == null || !Settings.overlayAllowed || !Settings.enabled)) return false;
            _overlayOn = on && OverlayCompiledIn;
            return true;
        }

        public bool OverlayOn => _overlayOn && OverlayCompiledIn;

        // ------------------------------------------------------------------ per frame data

        void Update()
        {
            if (Settings == null || _ad == null || _ad.Body == null) return;
            if (OverlayCompiledIn && UnityEngine.Input.GetKeyDown(_overlayKey)) SetOverlay(!_overlayOn);

            float speed = _ad.Body.linearVelocity.magnitude;
            Shown.HudVisible = Settings.enabled;
            Shown.OverlayVisible = Settings.enabled && OverlayOn;
            Shown.Speed = Mathf.RoundToInt(speed * (Settings.Mph ? MsToMph : MsToKmh));
            bool gearbox = _tap != null && _tap.HasGearbox;
            Shown.HasGearbox = gearbox;
            if (gearbox)
            {
                int g = _tap.Telemetry.Gear;
                Shown.Gear = g < -1 ? "?" : (g + 1 < GearNames.Length ? GearNames[g + 1] : "12+");
                Shown.Rpm = HudText.TensValue(Mathf.Max(0f, _tap.Telemetry.EngineRpm));
            }
            else { Shown.Gear = HudText.Dash; Shown.Rpm = -1; }
            Shown.Profile = _rig != null && _rig.Solver != null ? ProfileNames[(int)_rig.Solver.Kind] : "";
            Shown.NitroInput = _ctl != null && _ctl.Pipeline != null && _ctl.Pipeline.Last.Nitro;
#if !NIGHTRACER_RETAIL
            CollectFrameStats();
#endif
        }

#if !NIGHTRACER_RETAIL
        // Rolling window of the last RingSize frames as a histogram of 0.1 ms bins: the P95 is a cumulative scan, nothing is sorted or allocated.
        void CollectFrameStats()
        {
            int bin = Mathf.Clamp(Mathf.RoundToInt(Time.unscaledDeltaTime * 10000f), 0, BinCount - 1);
            if (_ringCount == RingSize) { int old = _ringBin[_ringPos]; _bins[old]--; _sumBins -= old; } else _ringCount++;
            _ringBin[_ringPos] = bin; _bins[bin]++; _sumBins += bin;
            _ringPos = (_ringPos + 1) % RingSize;
            if (++_sinceSort < 20 || _ringCount < 5) return;
            _sinceSort = 0;
            float avgMs = _sumBins / (float)_ringCount * 0.1f;
            FrameMsAverage = avgMs;
            FpsAverage = avgMs > 0f ? 1000f / avgMs : 0f;
            int target = Mathf.Max(1, Mathf.CeilToInt(_ringCount * 0.95f)), acc = 0, b = 0;
            for (; b < BinCount; b++) { acc += _bins[b]; if (acc >= target) break; }
            FrameMsP95 = b * 0.1f;
        }
#endif

        // ------------------------------------------------------------------ drawing helpers

        void Fill(float x, float y, float w, float h, Color c)
        {
            DrawnRects++;
            if (!SkipRects) HudFont.Fill(x, y, w, h, c);
        }

        void Text(float x, float y, float w, float h, string text, HudTextStyle st, Color c)
        {
            DrawnLabels++;
            if (SkipLabels) return;
            float gh = st.Size * _scale;
            HudFont.Draw(text, st.Center ? x + w * 0.5f : x, y + (h - gh) * 0.5f, gh, st.Center, c, ref DrawnGlyphs);
        }

        void Line(float cx, float cy, float angleDeg, float r0, float r1, float th, Color c)
        {
            DrawnRects++;
            if (!SkipRects) HudFont.Bar(cx, cy, angleDeg, r0, r1, th, c);
        }

        // ------------------------------------------------------------------ rendering: GL immediate mode after the camera (no IMGUI: every OnGUI callback allocates)

        Camera _cam;
        Material _mat;
        public bool RenderReady => _mat != null && HudFont.Ready;

        void OnEnable() { UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += OnEndCamera; }
        void OnDisable() { UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= OnEndCamera; }

        void EnsureMaterial()
        {
            if (_mat != null) return;
            Shader sh = Resources.Load<Shader>("HudUnlit");
            if (sh == null) { Debug.LogError("[NightRacer] hud: shader Resources/HudUnlit is missing"); return; }
            _mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            _mat.mainTexture = HudFont.Atlas;
        }

        void OnEndCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera cam)
        {
            if (cam.cameraType != CameraType.Game || Settings == null || _ad == null || !Settings.enabled) return;
            if (_cam == null) _cam = Camera.main;
            if (cam != _cam) return;
            if (_mat == null) { EnsureMaterial(); if (_mat == null) return; }
            DrawnRects = 0; DrawnLabels = 0; DrawnGlyphs = 0;
            float s = Mathf.Max(0.25f, Screen.height / 720f * Settings.scale);
            _scale = s;

            GL.PushMatrix();
            GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f);   // pixels, origin top left, y down
            _mat.SetPass(0);
            GL.Begin(GL.QUADS);
            DrawInfoPanel(s);
            if (Shown.HasGearbox && Settings.Dial) DrawDialCluster(s);
            else DrawBarCluster(s, Shown.HasGearbox);
#if !NIGHTRACER_RETAIL
            if (OverlayOn) DrawOverlay(s);
#endif
            // RG-034 begin: nitro gauge (one call, same GL pass)
            if (_ctl != null && _ctl.Nitro != null) NitroGauge.Draw(_ctl.Nitro, s, ref DrawnGlyphs);
            // RG-034 end
            if (AllocControl) { _allocJunk = "frame " + Time.frameCount; Text(4f, 4f, 100f, 14f, _allocJunk, _tiny, Dim); }
            GL.End();
            GL.PopMatrix();
            Repaints++;
        }

        // top left: camera, plugin, lap / checkpoint
        void DrawInfoPanel(float s)
        {
            float x = 10f * s, y = 10f * s, w = 340f * s, lh = 18f * s;
            bool lap = _session != null;
            Fill(x, y, w, lh * (lap ? 3.4f : 2.4f), PanelColor);
            Text(x + 6f * s, y + 2f * s, w, lh, _pluginLine, _small, Color.white);
            Text(x + 6f * s, y + 2f * s + lh, 90f * s, lh, "camera", _small, Dim);
            Text(x + 6f * s + 90f * s, y + 2f * s + lh, 120f * s, lh, Shown.Profile, _small, Accent);
            if (lap)
            {
                float yy = y + 2f * s + lh * 2f;
                int total = _session.Spec != null ? _session.Spec.Checkpoints.Count : 0;
                Text(x + 6f * s, yy, 90f * s, lh, "checkpoint", _small, Dim);
                Text(x + 6f * s + 90f * s, yy, 30f * s, lh, HudText.Int(_session.LastCheckpoint + 1), _small, Color.white);
                Text(x + 6f * s + 118f * s, yy, 40f * s, lh, "/", _small, Dim);
                Text(x + 6f * s + 130f * s, yy, 30f * s, lh, HudText.Int(total), _small, Color.white);
                Text(x + 6f * s + 170f * s, yy, 40f * s, lh, "lap", _small, Dim);
                Text(x + 6f * s + 200f * s, yy, 50f * s, lh, HudText.Int(_session.LapNowS), _small, Color.white);
                Text(x + 6f * s + 236f * s, yy, 20f * s, lh, "s", _small, Dim);
                Text(x + 6f * s + 258f * s, yy, 50f * s, lh, "laps", _small, Dim);
                Text(x + 6f * s + 292f * s, yy, 40f * s, lh, HudText.Int(_session.Laps), _small, Color.white);
            }
            // bottom left: keys
            if (!string.IsNullOrEmpty(Notice))
            {
                Fill(10f * s, Screen.height - 52f * s, 700f * s, 20f * s, PanelColor);
                Text(16f * s, Screen.height - 52f * s, 690f * s, 20f * s, Notice, _small, Orange);
            }
            float hw = 700f * s;
            Fill(10f * s, Screen.height - 28f * s, hw, 20f * s, PanelColor);
            Text(16f * s, Screen.height - 28f * s, hw, 20f * s, _hint, _small, Dim);
        }

        // bottom right, no gearbox (or bar style): speed, gear, nitro input, optional rpm bar
        void DrawBarCluster(float s, bool gearbox)
        {
            float w = 380f * s, h = (gearbox ? 128f : 100f) * s;
            float x = Screen.width - 10f * s - w, y = Screen.height - 10f * s - h;
            Fill(x, y, w, h, PanelColor);
            Text(x + 8f * s, y + 6f * s, 210f * s, 62f * s, HudText.Int(Shown.Speed), _big, Color.white);
            Text(x + 8f * s, y + 62f * s, 210f * s, 20f * s, Shown.Unit, _small, Dim);
            // gear box
            float gx = x + 236f * s;
            Fill(gx, y + 10f * s, 66f * s, 66f * s, new Color(1f, 1f, 1f, 0.12f));
            Text(gx, y + 10f * s, 66f * s, 52f * s, Shown.Gear, _big, gearbox ? Color.white : Dim);
            Text(gx, y + 58f * s, 66f * s, 16f * s, "gear", _tiny, Dim);
            // nitro input chip
            Fill(x + 314f * s, y + 14f * s, 58f * s, 24f * s, Shown.NitroInput ? Orange : new Color(1f, 1f, 1f, 0.12f));
            Text(x + 314f * s, y + 14f * s, 58f * s, 24f * s, "NITRO", _tiny, Shown.NitroInput ? Color.black : Dim);
            if (!gearbox)
            {
                Text(x + 8f * s, y + 78f * s, w - 16f * s, 18f * s, "no gearbox telemetry from this plugin", _tiny, Dim);
                return;
            }
            // rpm bar: 32 segments
            const int seg = 32;
            float bx = x + 8f * s, by = y + 86f * s, bw = w - 16f * s, bh = 22f * s;
            float frac = Mathf.Clamp01(Shown.Rpm / Settings.rpmGaugeMax);
            float redFrac = Settings.rpmRedline / Settings.rpmGaugeMax;
            float sw = bw / seg;
            for (int i = 0; i < seg; i++)
            {
                float f0 = (float)i / seg;
                bool lit = f0 < frac;
                Color c = f0 >= redFrac ? Red : (f0 > redFrac * 0.8f ? Orange : Green);
                if (!lit) c = new Color(c.r, c.g, c.b, 0.18f);
                Fill(bx + i * sw, by, sw - 2f * s, bh, c);
            }
            Text(bx, by + bh, 90f * s, 16f * s, HudText.Tens(Shown.Rpm), _small, Color.white);
            Text(bx + 60f * s, by + bh, 40f * s, 16f * s, "rpm", _small, Dim);
        }

        // bottom right: round gauge
        void DrawDialCluster(float s)
        {
            float R = 112f * s;
            float cx = Screen.width - 16f * s - R - 14f * s, cy = Screen.height - 16f * s - R - 14f * s;
            Fill(cx - R - 14f * s, cy - R - 14f * s, 2f * R + 28f * s, 2f * R + 28f * s, PanelColor);
            float max = Settings.rpmGaugeMax;
            float frac = Mathf.Clamp01(Shown.Rpm / max);
            float redFrac = Settings.rpmRedline / max;
            const float start = 135f, sweep = 270f;
            int thousands = Mathf.FloorToInt(max / 1000f);
            // minor ticks every 250 rpm, major every 1000 rpm
            int minors = Mathf.FloorToInt(max / 250f);
            for (int i = 0; i <= minors; i++)
            {
                float f = i * 250f / max;
                bool major = i % 4 == 0;
                Color c = f >= redFrac ? Red : Color.white;
                Line(cx, cy, start + sweep * f, R - (major ? 16f : 9f) * s, R, (major ? 3f : 1.5f) * s, c);
            }
            for (int k = 0; k <= thousands; k++)
            {
                float a = (start + sweep * (k * 1000f / max)) * Mathf.Deg2Rad;
                float rl = R - 30f * s;
                Text(cx + Mathf.Cos(a) * rl - 14f * s, cy + Mathf.Sin(a) * rl - 8f * s, 28f * s, 16f * s, HudText.Int(k), _tickStyle, k * 1000f >= Settings.rpmRedline ? Red : Dim);
            }
            // needle and hub
            Line(cx, cy, start + sweep * frac, -10f * s, R - 6f * s, 4f * s, frac >= redFrac ? Red : Accent);
            Fill(cx - 7f * s, cy - 7f * s, 14f * s, 14f * s, Color.white);
            // speed in the middle, gear below, rpm value, nitro
            Text(cx - 70f * s, cy - 62f * s, 140f * s, 56f * s, HudText.Int(Shown.Speed), _big, Color.white);
            Text(cx - 70f * s, cy - 14f * s, 140f * s, 18f * s, Shown.Unit, _small, Dim);
            Text(cx - 34f * s, cy + 30f * s, 68f * s, 40f * s, Shown.Gear, _mid, Color.white);
            Text(cx - 40f * s, cy + 66f * s, 80f * s, 14f * s, HudText.Tens(Shown.Rpm), _tiny, Dim);
            Fill(cx - 27f * s, cy + 84f * s, 54f * s, 20f * s, Shown.NitroInput ? Orange : new Color(1f, 1f, 1f, 0.12f));
            Text(cx - 27f * s, cy + 84f * s, 54f * s, 20f * s, "NITRO", _tiny, Shown.NitroInput ? Color.black : Dim);
        }

#if !NIGHTRACER_RETAIL
        // left, below the info panel: the debug overlay
        void DrawOverlay(float s)
        {
            float x = 10f * s, y = 100f * s, w = 380f * s, lh = 17f * s;
            int wheels = _ad.Contacts != null ? Mathf.Min(_ad.Contacts.Length, WheelNames.Length) : 0;
            Fill(x, y, w, lh * (7.5f + wheels), PanelColor);
            float yy = y + 3f * s, vx = x + 150f * s;
            Text(x + 6f * s, yy, w, lh, "debug overlay", _small, Accent); yy += lh;
            Text(x + 6f * s, yy, 140f * s, lh, "fps", _small, Dim);
            Text(vx, yy, 60f * s, lh, HudText.Int(FpsAverage), _small, Color.white);
            Text(vx + 60f * s, yy, 30f * s, lh, "ms", _small, Dim);
            Text(vx + 95f * s, yy, 50f * s, lh, HudText.Tenths(FrameMsAverage), _small, Color.white);
            if (FrameCap.Active > 0) Text(vx + 150f * s, yy, 80f * s, lh, "(cap " + FrameCap.Active + ")", _small, Accent);   // RG-097
            yy += lh;
            Text(x + 6f * s, yy, 140f * s, lh, "frame P95 ms", _small, Dim);
            Text(vx, yy, 60f * s, lh, HudText.Tenths(FrameMsP95), _small, Color.white); yy += lh;
            if (_tap != null)
            {
                Text(x + 6f * s, yy, 140f * s, lh, "step us avg/max", _small, Dim);
                Text(vx, yy, 60f * s, lh, HudText.Int(_tap.StepMsAverage * 1000f), _small, Color.white);
                Text(vx + 60f * s, yy, 60f * s, lh, HudText.Int(_tap.StepMsMax * 1000f), _small, Color.white); yy += lh;
            }
            Vector3 p = _ad.Body.position;
            Text(x + 6f * s, yy, 140f * s, lh, "pos x y z m", _small, Dim);
            Text(vx, yy, 55f * s, lh, HudText.Int(p.x), _small, Color.white);
            Text(vx + 55f * s, yy, 55f * s, lh, HudText.Int(p.y), _small, Color.white);
            Text(vx + 110f * s, yy, 55f * s, lh, HudText.Int(p.z), _small, Color.white); yy += lh;
            Text(x + 6f * s, yy, 140f * s, lh, "rejected steps", _small, Dim);
            long rej = _ad.Stats.RejectedSteps;
            Text(vx, yy, 60f * s, lh, HudText.Int((int)Math.Min(rej, (long)int.MaxValue)), _small, rej > 0 ? Red : Color.white);
            Text(vx + 60f * s, yy, 80f * s, lh, _ad.Faulted ? "FAULTED" : "ok", _small, _ad.Faulted ? Red : Green); yy += lh;
            Text(x + 6f * s, yy, 140f * s, lh, "wheel", _small, Dim);
            Text(vx, yy, 50f * s, lh, "slip %", _small, Dim);
            Text(vx + 55f * s, yy, 55f * s, lh, "angle", _small, Dim);
            Text(vx + 110f * s, yy, 80f * s, lh, "surface", _small, Dim); yy += lh;
            WheelContact[] c = _ad.Contacts;
            for (int i = 0; i < wheels; i++)
            {
                Text(x + 6f * s, yy, 60f * s, lh, WheelNames[i], _small, Dim);
                if (_tap != null)
                {
                    Text(vx, yy, 50f * s, lh, HudText.Int(_tap.SlipRatio[i] * 100f), _small, Color.white);
                    Text(vx + 55f * s, yy, 50f * s, lh, HudText.Int(_tap.SlipAngleRad[i] * Mathf.Rad2Deg), _small, Color.white);
                }
                Text(vx + 110f * s, yy, 110f * s, lh, c[i].InContact ? SurfaceLabel(c[i].Surface) : "air", _small, c[i].InContact ? Color.white : Orange);
                yy += lh;
            }
        }

        // The playground id of the surface (dry_asphalt, wet_asphalt, gravel, grass), else the SurfaceKind name. Never formats.
        static string SurfaceLabel(SurfaceInfo si)
        {
            PgSurface[] all = PgSurface.All;
            for (int i = 0; i < all.Length; i++)
                if (all[i].Kind == si.Kind && Mathf.Abs(all[i].FrictionScale - si.FrictionScale) < 1e-4f) return all[i].Id;
            int k = (int)si.Kind;
            return _kindNames != null && k >= 0 && k < _kindNames.Length ? _kindNames[k] : "?";
        }
#endif
    }
}
