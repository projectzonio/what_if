using System.Globalization;

namespace NightRacer.Game
{
    /// <summary>
    /// Allocation-free number text for the HUD (RG-033). IMGUI needs a string, and building one per frame allocates, so every number the HUD can show is
    /// turned into a string ONCE at start-up and looked up afterwards. Out-of-range values show the clamp marker (">N" / "<N"); NaN shows "-".
    /// Memory: about 6000 short strings (about 250 KB), built when the HUD is created, never in a frame.
    /// </summary>
    public static class HudText
    {
        public const int IntMin = -2048, IntMax = 2047;      // positions in m, slip percent, degrees, ms x 1, fps, speeds
        public const int TensMax = 2500;                      // 0..25000 in steps of 10 (rpm)
        public const int TenthsMax = 999;                     // 0.0..99.9 (ms)

        static string[] _ints, _tens, _tenths;
        static string _over = ">2047", _under = "<-2048", _tensOver = ">25000", _tenthsOver = ">99.9";
        public const string Dash = "-";

        static void Build()
        {
            if (_ints != null) return;
            var inv = CultureInfo.InvariantCulture;
            var ints = new string[IntMax - IntMin + 1];
            for (int i = 0; i < ints.Length; i++) ints[i] = (i + IntMin).ToString(inv);
            var tens = new string[TensMax + 1];
            for (int i = 0; i <= TensMax; i++) tens[i] = (i * 10).ToString(inv);
            var tenths = new string[TenthsMax + 1];
            for (int i = 0; i <= TenthsMax; i++) tenths[i] = (i / 10).ToString(inv) + "." + (i % 10).ToString(inv);
            _tens = tens; _tenths = tenths; _ints = ints;
        }

        /// <summary>Builds the tables now (call at HUD creation) so no frame pays for it.</summary>
        public static void Warm() { Build(); }

        public static string Int(int v)
        {
            Build();
            if (v > IntMax) return _over;
            if (v < IntMin) return _under;
            return _ints[v - IntMin];
        }

        /// <summary>Rounds to the nearest whole number.</summary>
        public static string Int(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return Dash;
            return Int(UnityEngine.Mathf.RoundToInt(v));
        }

        /// <summary>Rounds to the nearest 10 (rpm).</summary>
        public static string Tens(float v)
        {
            Build();
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return Dash;
            int k = UnityEngine.Mathf.RoundToInt(v / 10f);
            return k > TensMax ? _tensOver : _tens[k];
        }

        /// <summary>One decimal, 0.0..99.9 (milliseconds).</summary>
        public static string Tenths(float v)
        {
            Build();
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) return Dash;
            int k = UnityEngine.Mathf.RoundToInt(v * 10f);
            return k > TenthsMax ? _tenthsOver : _tenths[k];
        }

        /// <summary>The value the HUD shows for a rounded-to-10 rpm, as a number (for tests: what Tens() displays).</summary>
        public static int TensValue(float v) { return UnityEngine.Mathf.RoundToInt(v / 10f) * 10; }
    }
}
