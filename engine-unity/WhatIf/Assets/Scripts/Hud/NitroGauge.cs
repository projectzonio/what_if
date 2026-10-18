using System;
using NightRacer.Nitro;
using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-034: the nitro gauge, drawn inside the HUD's GL pass (HudController.OnEndCamera calls <see cref="Draw"/> from one marked block), in the same pixel font and
    /// colours as the HUD. Bottom centre above the hint line: a bar for the meter level with a tick at the start minimum, and a state word. With a plugin that does
    /// not support boost the bar is grey and "nitro unsupported by &lt;plugin&gt;" is shown once for <see cref="NoticeSeconds"/>. No allocation per frame:
    /// every string is a constant or was built when the <see cref="NitroDrive"/> was created.
    /// </summary>
    public static class NitroGauge
    {
        public const float NoticeSeconds = 6f;

        static readonly Color Panel = new Color(0f, 0f, 0f, 0.5f);
        static readonly Color Dim = new Color(1f, 1f, 1f, 0.45f);
        static readonly Color Track = new Color(1f, 1f, 1f, 0.12f);
        static readonly Color Orange = new Color(1f, 0.6f, 0.1f, 1f);
        static readonly Color Ready = new Color(0.35f, 0.85f, 1f, 1f);
        static readonly Color Cool = new Color(1f, 0.25f, 0.2f, 0.85f);

        /// <summary>Which state word the last Draw used (tests read it; no per-frame meaning).</summary>
        public static NitroState LastState;

        /// <param name="s">The HUD's pixel scale (Screen.height / 720 * settings scale).</param>
        /// <param name="glyphs">The HUD's glyph counter.</param>
        public static void Draw(NitroDrive n, float s, ref int glyphs)
        {
            if (n == null) return;
            float w = 260f * s, h = 14f * s, x = (Screen.width - w) * 0.5f, y = Screen.height - 86f * s;
            HudFont.Fill(x - 6f * s, y - 20f * s, w + 12f * s, h + 28f * s, Panel);
            if (!n.Supported)
            {
                HudFont.Fill(x, y, w, h, Track);
                HudFont.Draw("NITRO", x + 28f * s, y - 16f * s, 9f * s, true, Dim, ref glyphs);
                if (n.NoticeUntil <= 0f) { n.NoticeUntil = Time.realtimeSinceStartup + NoticeSeconds; n.NoticeShown = true; }
                if (Time.realtimeSinceStartup < n.NoticeUntil)
                    HudFont.Draw(n.Notice, x + w * 0.5f, y + 1f * s, 11f * s, true, Orange, ref glyphs);
                return;
            }

            NitroMeter m = n.Meter;
            NitroState st = m.State;
            LastState = st;
            HudFont.Fill(x, y, w, h, Track);
            Color c = st == NitroState.Active ? Orange : (st == NitroState.Ready ? Ready : (st == NitroState.Cooldown ? Cool : Dim));
            HudFont.Fill(x, y, w * Mathf.Clamp01(m.Fraction), h, c);
            float tick = x + w * (m.MinLevelToStart / m.Capacity);
            HudFont.Fill(tick - 1f * s, y - 3f * s, 2f * s, h + 6f * s, Color.white);
            HudFont.Draw("NITRO", x + 28f * s, y - 16f * s, 9f * s, true, st == NitroState.Active ? Orange : Dim, ref glyphs);
            string word = st == NitroState.Active ? "BOOST" : (st == NitroState.Ready ? "READY" : (st == NitroState.Cooldown ? "COOLDOWN" : "CHARGING"));
            HudFont.Draw(word, x + w - 40f * s, y - 16f * s, 9f * s, true, c, ref glyphs);
        }
    }

    /// <summary>
    /// RG-034 scripted player smoke (<c>--kn5-hud-smoke --nitro-smoke on|off</c>): after Kn5HudSmoke wrote its throttle/brake script for this step, the nitro key is
    /// "held" through the full-throttle phase (on) or never (off, the control run), and the result goes into the report checks: finite speed, 0 rejected steps,
    /// 0 B per step, boost really requested (supported plugin) or never sent plus the unsupported notice (plugin without Boost).
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public sealed class Kn5NitroSmoke : MonoBehaviour
    {
        VehiclePhysicsAdapter adapter;
        NitroDrive nitro;
        bool hold;
        float startedAt, maxSpeed, speedAt8, lastBoost;
        long nonFinite, boostWithoutAllowance;
        bool sampled8;

        public void Init(VehiclePhysicsAdapter vehicle, NitroDrive drive, bool holdKey)
        {
            adapter = vehicle;
            nitro = drive;
            hold = holdKey;
            startedAt = Time.realtimeSinceStartup;
            adapter.MeasureAllocations = true;
            if (nitro != null) nitro.ForceHeld = hold ? 1 : 0;
        }

        void FixedUpdate()
        {
            if (adapter == null || nitro == null) return;
            float elapsed = Time.realtimeSinceStartup - startedAt;
            DriverInput i = adapter.Input;   // Kn5HudSmoke ran first (execution order -50)
            bool throttlePhase = elapsed >= 1f && elapsed < 8f;
            nitro.ForceHeld = hold && throttlePhase ? 1 : 0;
            nitro.Step(false, Time.fixedDeltaTime, ref i);
            adapter.Input = i;
            lastBoost = i.Boost;
            if (i.Boost > 0f && !nitro.Supported) boostWithoutAllowance++;
            float speed = adapter.Body != null ? adapter.Body.linearVelocity.magnitude : 0f;
            if (float.IsNaN(speed) || float.IsInfinity(speed)) nonFinite++;
            else maxSpeed = Mathf.Max(maxSpeed, speed);
            if (!sampled8 && elapsed >= 8f) { sampled8 = true; speedAt8 = speed; }
        }

        public void RecordChecks(Action<string, bool, string> check)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            AdapterStats st = adapter.Stats;
            string common = "plugin=" + nitro.PluginName + "; mode=" + (hold ? "on" : "off") + "; params=" + nitro.ParamsSource + "; steps=" + nitro.Steps + "; boost steps=" + nitro.BoostSteps
                + "; max speed m/s=" + maxSpeed.ToString("F2", inv) + "; speed at 8 s m/s=" + speedAt8.ToString("F2", inv) + "; meter level=" + nitro.Meter.Level.ToString("F1", inv);
            check("KN5 nitro smoke: finite speed, 0 rejected steps", nonFinite == 0 && st.RejectedSteps == 0 && maxSpeed > 1f, common + "; non-finite=" + nonFinite + "; rejected=" + st.RejectedSteps);
            check("KN5 nitro smoke: 0 B per step in the adapter + plugin", st.FixedSteps > 0 && st.AllocatedBytesInStep == 0, "allocated bytes over " + st.FixedSteps + " steps=" + st.AllocatedBytesInStep);
            if (nitro.Supported)
            {
                bool ok = hold ? nitro.BoostSteps > 0 && nitro.Meter.Level < nitro.Meter.Capacity : nitro.BoostSteps == 0;
                check("KN5 nitro smoke: boost requested while held and the meter drained" + (hold ? "" : " (control run: never)"), ok, common);
            }
            else
            {
                check("KN5 nitro smoke: unsupported plugin gets Boost = 0 and the one-time notice", nitro.BoostSteps == 0 && boostWithoutAllowance == 0 && nitro.Notice == "nitro unsupported by " + nitro.PluginName,
                    common + "; notice='" + nitro.Notice + "'; shown=" + nitro.NoticeShown);
            }
        }
    }
}
