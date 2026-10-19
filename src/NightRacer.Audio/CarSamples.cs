using System;
using System.Collections.Generic;
using System.Globalization;

namespace NightRacer.Audio
{
    /// <summary>One mono clip, already looped seamlessly (see <see cref="CarSamples.MakeLoop"/>) when it is a loop layer.</summary>
    public sealed class PcmClip
    {
        public string Name = "";
        public float[] Data = new float[0];
        public int SampleRate = 44100;
        /// <summary>For engine samples: the rpm the recording was made at (from the name); 0 otherwise.</summary>
        public float Rpm;
    }

    /// <summary>Engine recordings of one throttle state (on/off) and one perspective (exterior/interior), sorted by rpm.</summary>
    public sealed class EngineLayer
    {
        public PcmClip[] Clips = new PcmClip[0];
        public float[] Rpm = new float[0];
        public bool Empty => Clips.Length == 0;
    }

    /// <summary>
    /// RG-035: everything the sample mixer plays, cut out of an FSB5 bank by name. Naming rule of the NSX banks: <c>&lt;engine&gt;_&lt;eng|int&gt;_&lt;on|off&gt;_&lt;rpm&gt;</c>
    /// (eng = exterior, int = interior), plus <c>Common_vehicle_*</c> / <c>common_exhaust_pop_*</c> one-shots. Loaded once on the game thread (allocates); the audio
    /// thread only reads it.
    /// </summary>
    public sealed class CarSamples
    {
        public string EngineId = "";
        public EngineLayer OnExt = new EngineLayer(), OffExt = new EngineLayer(), OnInt = new EngineLayer(), OffInt = new EngineLayer();
        public PcmClip Skid, RevLimit, GearUp, GearDown;
        public PcmClip[] Pops = new PcmClip[0];
        /// <summary>One global gain per group so the relative levels inside a group are kept (no per-sample normalisation, which would flatten rpm-dependent loudness).</summary>
        public float EngineGain = 1f, SkidGain = 1f, EventGain = 1f;
        public readonly List<string> Notes = new List<string>();

        public const int SeamFrames = 441;   // ~10 ms at 44.1 kHz

        /// <summary>
        /// Engine set rule (documented in the brief outcome): an explicit <paramref name="requested"/> id wins; otherwise the car id decides by model year
        /// (NSX NA1 1990-1996 = C30A, NA2 1997+ = C32B); if that engine is not in the bank, the engine with the most exterior layers is used.
        /// </summary>
        public static string ChooseEngine(string carId, string requested, ICollection<string> available)
        {
            if (!string.IsNullOrEmpty(requested)) return Match(requested, available);
            string id = (carId ?? "").ToLowerInvariant();
            string want = null;
            foreach (string y in new[] { "1990", "1991", "1992", "1993", "1994", "1995", "1996" }) if (id.Contains(y)) want = "C30A";
            foreach (string y in new[] { "1997", "1998", "1999", "2000", "2001", "2002", "2003", "2004", "2005" }) if (id.Contains(y)) want = "C32B";
            return want != null ? Match(want, available) : null;
        }

        static string Match(string want, ICollection<string> available)
        {
            foreach (string a in available) if (string.Equals(a, want, StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        /// <summary>Distinct engine prefixes that have exterior "on" samples (e.g. C30A, C32B).</summary>
        public static List<string> EnginesIn(Fsb5Bank bank)
        {
            var found = new List<string>();
            foreach (Fsb5Sample s in bank.Samples)
            {
                if (!TryParseEngine(s.Name, out string eng, out bool interior, out bool on, out float rpm) || interior || !on) continue;
                if (!found.Contains(eng)) found.Add(eng);
            }
            return found;
        }

        public static bool TryParseEngine(string name, out string engine, out bool interior, out bool on, out float rpm)
        {
            engine = ""; interior = false; on = false; rpm = 0f;
            if (string.IsNullOrEmpty(name)) return false;
            string[] p = name.Split('_');
            if (p.Length != 4) return false;
            if (p[1] == "eng") interior = false; else if (p[1] == "int") interior = true; else return false;
            if (p[2] == "on") on = true; else if (p[2] == "off") on = false; else return false;
            if (!float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out rpm) || rpm < 100f || rpm > 30000f) return false;
            engine = p[0];
            return p[0].Length > 0;
        }

        /// <summary>
        /// Loads the sample set for <paramref name="engineId"/> (null = pick by <see cref="ChooseEngine"/> / the richest engine). Returns null with
        /// <paramref name="why"/> set when the bank has no usable engine layer; the caller then plays the procedural voice.
        /// </summary>
        public static CarSamples Load(Fsb5Bank bank, string carId, string requestedEngine, string skidName, out string why)
        {
            why = "";
            if (bank == null || !bank.Ok) { why = bank == null ? "no bank" : "bank not usable: " + bank.Status + " (" + bank.Detail + ")"; return null; }
            List<string> engines = EnginesIn(bank);
            if (engines.Count == 0) { why = "bank has no <engine>_eng_on_<rpm> samples"; return null; }
            string engine = ChooseEngine(carId, requestedEngine, engines);
            var cs = new CarSamples();
            if (engine == null)
            {
                if (!string.IsNullOrEmpty(requestedEngine)) { why = "requested engine '" + requestedEngine + "' is not in the bank (" + string.Join(",", engines) + ")"; return null; }
                engine = engines[0];
                int best = -1;
                foreach (string e in engines) { int n = CountLayer(bank, e, false, true); if (n > best) { best = n; engine = e; } }
                cs.Notes.Add("engine set by richest exterior layer: " + engine);
            }
            cs.EngineId = engine;

            var onExt = new List<PcmClip>(); var offExt = new List<PcmClip>(); var onInt = new List<PcmClip>(); var offInt = new List<PcmClip>();
            foreach (Fsb5Sample s in bank.Samples)
            {
                if (!TryParseEngine(s.Name, out string eng, out bool interior, out bool on, out float rpm) || !string.Equals(eng, engine, StringComparison.OrdinalIgnoreCase)) continue;
                PcmClip clip = Read(bank, s, rpm, true);
                if (clip == null) { why = "cannot read sample " + s.Name; return null; }
                (interior ? (on ? onInt : offInt) : (on ? onExt : offExt)).Add(clip);
            }
            cs.OnExt = Layer(onExt); cs.OffExt = Layer(offExt); cs.OnInt = Layer(onInt); cs.OffInt = Layer(offInt);
            if (cs.OnExt.Empty || cs.OffExt.Empty) { why = "engine " + engine + " lacks an exterior " + (cs.OnExt.Empty ? "on" : "off") + " layer"; return null; }
            if (cs.OnInt.Empty || cs.OffInt.Empty) cs.Notes.Add("engine " + engine + " has no interior layers; interior view uses the exterior set");

            cs.Skid = ReadNamed(bank, string.IsNullOrEmpty(skidName) ? "Common_vehicle_TV_skid_2" : skidName, true);
            cs.RevLimit = ReadNamed(bank, "Common_vehicle_Revlimit", false);
            cs.GearUp = ReadNamed(bank, "Common_vehicle_ext_gearup", false);
            cs.GearDown = ReadNamed(bank, "Common_vehicle_ext_geardn", false);
            var pops = new List<PcmClip>();
            foreach (Fsb5Sample s in bank.Samples)
                if (s.Name.StartsWith("common_exhaust_pop_", StringComparison.OrdinalIgnoreCase)) { PcmClip c = Read(bank, s, 0f, false); if (c != null) pops.Add(c); }
            cs.Pops = pops.ToArray();
            if (cs.Skid == null) cs.Notes.Add("skid sample missing: tyre sound uses the procedural hiss");
            if (cs.RevLimit == null) cs.Notes.Add("rev limiter sample missing");
            if (cs.GearUp == null && cs.GearDown == null) cs.Notes.Add("gear-shift samples missing");
            if (cs.Pops.Length == 0) cs.Notes.Add("no exhaust pops (backfire off)");

            cs.EngineGain = GainFor(0.22f, cs.OnExt, cs.OffExt, cs.OnInt, cs.OffInt);
            cs.SkidGain = cs.Skid != null ? GainFor(0.30f, cs.Skid) : 1f;
            var ev = new List<PcmClip>(cs.Pops);
            if (cs.RevLimit != null) ev.Add(cs.RevLimit);
            if (cs.GearUp != null) ev.Add(cs.GearUp);
            if (cs.GearDown != null) ev.Add(cs.GearDown);
            cs.EventGain = ev.Count > 0 ? GainFor(0.30f, ev.ToArray()) : 1f;
            return cs;
        }

        static int CountLayer(Fsb5Bank bank, string engine, bool interior, bool on)
        {
            int n = 0;
            foreach (Fsb5Sample s in bank.Samples)
                if (TryParseEngine(s.Name, out string e, out bool i, out bool o, out _) && i == interior && o == on && string.Equals(e, engine, StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }

        static PcmClip ReadNamed(Fsb5Bank bank, string name, bool loop)
        {
            Fsb5Sample s = bank.Find(name);
            return s == null ? null : Read(bank, s, 0f, loop);
        }

        static PcmClip Read(Fsb5Bank bank, Fsb5Sample s, float rpm, bool loop)
        {
            if (!bank.TryReadMono(s, out float[] raw)) return null;
            return new PcmClip { Name = s.Name, SampleRate = s.SampleRate, Rpm = rpm, Data = loop ? MakeLoop(raw, SeamFrames) : raw };
        }

        static EngineLayer Layer(List<PcmClip> clips)
        {
            clips.Sort((a, b) => a.Rpm.CompareTo(b.Rpm));
            var l = new EngineLayer { Clips = clips.ToArray(), Rpm = new float[clips.Count] };
            for (int i = 0; i < clips.Count; i++) l.Rpm[i] = clips[i].Rpm;
            return l;
        }

        /// <summary>Median RMS of the clips -> the gain that brings the median to <paramref name="targetRms"/> (clamped, so a silent bank cannot blow up).</summary>
        static float GainFor(float targetRms, params EngineLayer[] layers)
        {
            var all = new List<PcmClip>();
            foreach (EngineLayer l in layers) all.AddRange(l.Clips);
            return GainFor(targetRms, all.ToArray());
        }

        static float GainFor(float targetRms, params PcmClip[] clips)
        {
            if (clips.Length == 0) return 1f;
            var rms = new float[clips.Length];
            for (int i = 0; i < clips.Length; i++) rms[i] = Rms(clips[i].Data);
            Array.Sort(rms);
            float med = rms[rms.Length / 2];
            if (med < 1e-5f) return 1f;
            float g = targetRms / med;
            return g < 0.1f ? 0.1f : (g > 10f ? 10f : g);
        }

        static float Rms(float[] d)
        {
            if (d.Length == 0) return 0f;
            double s = 0;
            for (int i = 0; i < d.Length; i++) s += (double)d[i] * d[i];
            return (float)Math.Sqrt(s / d.Length);
        }

        /// <summary>
        /// Turns a recording into a click-free loop: the last <paramref name="seam"/> frames are cross-faded (equal power) into the first ones, and the clip
        /// is shortened by that amount, so frame L-1 flows into frame 0. A recording that already loops seamlessly loses nothing audible.
        /// </summary>
        public static float[] MakeLoop(float[] raw, int seam)
        {
            int x = Math.Min(seam, raw.Length / 8);
            if (x < 2) return (float[])raw.Clone();
            int len = raw.Length - x;
            var o = new float[len];
            Array.Copy(raw, x, o, x, len - x);
            for (int i = 0; i < x; i++)
            {
                double a = (i + 0.5) / x * Math.PI * 0.5;   // 0 -> 1
                o[i] = (float)(raw[i] * Math.Sin(a) + raw[len + i] * Math.Cos(a));
            }
            return o;
        }
    }
}
