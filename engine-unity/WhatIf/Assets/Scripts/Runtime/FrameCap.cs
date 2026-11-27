using System;
using System.Globalization;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-097: `--fps-cap N` for the interactive drive modes (KN5 drive, KN5 stream manual, playground drive), so the game leaves iGPU headroom for a screen recorder.
    /// N is 15..240 (the same range the graphics lab accepts for frameCap); absent or 0 changes nothing. The cap means vSyncCount = 0 + Application.targetFrameRate = N,
    /// applied by ApplyForDrive() at the END of the drive setup, after the mode's own vsync line and after a graphics-lab preset (the cap wins, the override is logged).
    /// Automated modes (bench, series, route, shots) never call this.
    /// </summary>
    public static class FrameCap
    {
        public const int MinFps = 15, MaxFps = 240;

        /// <summary>Active cap in FPS, 0 when uncapped. Read by the HUD debug overlay.</summary>
        public static int Active { get; private set; }

        /// <summary>Parses `--fps-cap` from the command line. Returns null when valid (cap 0 = no argument / 0) or the refusal text.</summary>
        public static string Parse(string[] args, out int cap)
        {
            cap = 0;
            int at = Array.IndexOf(args, "--fps-cap");
            if (at < 0) return null;
            string raw = at + 1 < args.Length ? args[at + 1] : "";
            int v;
            if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out v) || (v != 0 && (v < MinFps || v > MaxFps)))
                return "--fps-cap <N> must be 0 (off) or " + MinFps + ".." + MaxFps + " FPS, got '" + raw + "'";
            cap = v;
            return null;
        }

        /// <summary>Refusal text for the drive modes, null when the run may start. Also refuses the cap together with the lab's own measure / shots / selftest runs (the lab owns vsync and frameCap there).</summary>
        public static string Validate(string[] args)
        {
            int cap;
            string why = Parse(args, out cap);
            if (why != null || cap == 0) return why;
            if (Array.IndexOf(args, "--graphics-lab-measure") >= 0 || Array.IndexOf(args, "--graphics-lab-shots") >= 0 || Array.IndexOf(args, "--graphics-lab-selftest") >= 0)
                return "--fps-cap cannot be combined with --graphics-lab-measure / -shots / -selftest: the graphics lab owns vsync and frameCap in those runs";
            return null;
        }

        /// <summary>Applies the cap (if any), logs the frame-pacing line and attaches the passive frame-time probe. Call once at the end of the drive setup.</summary>
        public static void ApplyForDrive(GameObject host, string mode)
        {
            int cap;
            Parse(Environment.GetCommandLineArgs(), out cap);   // already validated by Validate(); an invalid value counts as no cap
            int vsyncBefore = QualitySettings.vSyncCount, targetBefore = Application.targetFrameRate;
            Active = cap;
            if (cap > 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = cap;
            }
            Resolution res = Screen.currentResolution;
            string line = "[frame-pacing] mode=" + mode + " vSyncCount=" + QualitySettings.vSyncCount + " targetFrameRate=" + Application.targetFrameRate
                + " refresh=" + res.refreshRateRatio.value.ToString("F2", CultureInfo.InvariantCulture) + "Hz fullscreen=" + Screen.fullScreenMode
                + " window=" + Screen.width + "x" + Screen.height + " cap=" + (cap > 0 ? cap.ToString(CultureInfo.InvariantCulture) : "off");
            if (cap > 0 && (vsyncBefore != 0 || targetBefore != -1))
                line += " (cap overrides vSyncCount=" + vsyncBefore + " targetFrameRate=" + targetBefore + ")";
            Debug.Log(line);
            if (host != null && host.GetComponent<FrameProbe>() == null) host.AddComponent<FrameProbe>().Mode = mode;
        }

        /// <summary>Passive: records unscaled frame times and writes one summary line to the player log on quit. Changes nothing in the game.</summary>
        sealed class FrameProbe : MonoBehaviour
        {
            public string Mode = "";
            const int WarmupFrames = 120, Capacity = 1 << 17;
            readonly float[] _ms = new float[Capacity];
            int _n, _seen;
            bool _written;

            void Update()
            {
                if (++_seen <= WarmupFrames || _n >= Capacity) return;   // scene load hitches are not pacing
                _ms[_n++] = Time.unscaledDeltaTime * 1000f;
            }

            void OnApplicationQuit() { Write(); }
            void OnDestroy() { Write(); }

            void Write()
            {
                if (_written || _n < 10) return;
                _written = true;
                double sum = 0;
                for (int i = 0; i < _n; i++) sum += _ms[i];
                float[] sorted = new float[_n];
                Array.Copy(_ms, sorted, _n);
                Array.Sort(sorted);
                double mean = sum / _n;
                float p95 = sorted[Mathf.Min(_n - 1, (int)(_n * 0.95))], max = sorted[_n - 1];
                Debug.Log("[frame-pacing] summary mode=" + Mode + " cap=" + (Active > 0 ? Active.ToString(CultureInfo.InvariantCulture) : "off") + " frames=" + _n
                    + " meanMs=" + mean.ToString("F2", CultureInfo.InvariantCulture) + " p95Ms=" + p95.ToString("F2", CultureInfo.InvariantCulture) + " maxMs=" + max.ToString("F2", CultureInfo.InvariantCulture)
                    + " meanFps=" + (1000.0 / mean).ToString("F2", CultureInfo.InvariantCulture));
            }
        }
    }
}
