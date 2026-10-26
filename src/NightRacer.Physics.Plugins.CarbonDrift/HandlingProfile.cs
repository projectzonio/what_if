using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace NightRacer.Physics.Plugins.CarbonDrift
{
    /// <summary>Marks a tunable handling value: its JSON path ("section.name"), allowed range and, for arrays, the allowed length.</summary>
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class ParamAttribute : Attribute
    {
        public ParamAttribute(string path, float min, float max, int minLen = 0, int maxLen = 0)
        {
            Path = path;
            Min = min;
            Max = max;
            MinLen = minLen;
            MaxLen = maxLen;
        }

        public string Path { get; }
        public float Min { get; }
        public float Max { get; }
        public int MinLen { get; }
        public int MaxLen { get; }
        public bool IsArray => MaxLen > 0;
    }

    /// <summary>
    /// All handling data of the carbon-drift plugin (plugin-owned, SDK v1 knows nothing about it). The field initialisers ARE the compiled-in defaults;
    /// handling.default.json next to the project must carry exactly the same values (a test enforces it). A JSON file may be partial: omitted values keep
    /// the default. An invalid file is rejected as a whole. Units: SI except rpm, degrees where the name says so.
    /// </summary>
    public sealed class HandlingProfile
    {
        public const int SchemaVersion = 1;

        // --- tyres: friction circle per wheel, lateral force = mu * load * shape(slip angle). One grip curve per axle: the shape peaks at
        //     <axle>PeakSlipDeg and falls to <axle>SlideRatio when sliding. A low rear ratio lets the rear break away and stay loose, a high front
        //     ratio keeps the front biting so the car can still be steered while sliding.
        [Param("tyres.mu", 0.5f, 2.5f)] public float TyreMu = 1.1f;
        [Param("tyres.frontGrip", 0.5f, 1.5f)] public float FrontGrip = 1.0f;
        [Param("tyres.rearGrip", 0.5f, 1.5f)] public float RearGrip = 1.0f;
        [Param("tyres.frontPeakSlipDeg", 3f, 20f)] public float FrontPeakSlipDeg = 10f;
        [Param("tyres.frontSlideRatio", 0.3f, 0.98f)] public float FrontSlideRatio = 0.92f;
        [Param("tyres.rearPeakSlipDeg", 3f, 20f)] public float RearPeakSlipDeg = 8f;
        [Param("tyres.rearSlideRatio", 0.3f, 0.98f)] public float RearSlideRatio = 0.8f;
        [Param("tyres.lowSpeedMps", 0.5f, 10f)] public float LowSpeedMps = 3f;

        // --- steering: speed-sensitive lock and a rate limit (steer input is a pure target); a drift car keeps more lock at speed
        [Param("steering.speedStartMps", 0f, 100f)] public float SteerSpeedStartMps = 8f;
        [Param("steering.speedEndMps", 1f, 200f)] public float SteerSpeedEndMps = 40f;
        [Param("steering.minScale", 0.05f, 1f)] public float SteerMinScale = 0.5f;
        [Param("steering.rateFullLockPerS", 0.5f, 30f)] public float SteerRate = 4f;
        [Param("steering.returnRatePerS", 0.5f, 30f)] public float SteerReturnRate = 6f;

        // --- yaw damping: a torque that damps only the yaw rate beyond what the steering asks for (clamped to MaxYawRate). Strong in grip mode
        //     (YawDamp), weak in drift mode (YawDampDrift): the blend follows the speed transition below.
        [Param("stability.maxYawRateRadS", 0.3f, 6f)] public float MaxYawRate = 2.2f;
        [Param("stability.yawDampPerS", 0f, 20f)] public float YawDamp = 3f;
        [Param("stability.yawDampDriftPerS", 0f, 20f)] public float YawDampDrift = 1f;
        [Param("stability.handbrakeRelief", 0f, 1f)] public float HandbrakeRelief = 0.9f;
        [Param("stability.minSpeedMps", 0.5f, 20f)] public float StabilityMinSpeed = 3f;

        // --- grip -> drift transition by speed: below TransitionStartMps the car grips like a normal arcade car (rear curve = front curve, strong yaw
        //     damping); above TransitionEndMps the rear uses its own loose curve, the damping is YawDampDrift and the throttle takes rear grip
        //     (PowerOversteerLoss at full throttle). In between everything blends smoothly.
        [Param("drift.transitionStartMps", 0f, 60f)] public float TransitionStartMps = 8f;
        [Param("drift.transitionEndMps", 1f, 100f)] public float TransitionEndMps = 18f;
        [Param("drift.powerOversteerLoss", 0f, 0.8f)] public float PowerOversteerLoss = 0.1f;

        // --- countersteer assist (0 = off): adds steering angle toward the direction of travel once the body side-slip exceeds StartDeg.
        //     Added angle = Strength * (side-slip beyond StartDeg), at most MaxDeg of wheel angle, faded in from MinSpeedMps to 2x that.
        [Param("assist.countersteerStrength", 0f, 2f)] public float CountersteerStrength = 0.7f;
        [Param("assist.countersteerStartDeg", 0f, 30f)] public float CountersteerStartDeg = 6f;
        [Param("assist.countersteerMaxDeg", 0f, 40f)] public float CountersteerMaxDeg = 22f;
        [Param("assist.countersteerMinSpeedMps", 1f, 40f)] public float CountersteerMinSpeed = 6f;

        // --- engine
        [Param("engine.idleRpm", 400f, 2000f)] public float IdleRpm = 900f;
        [Param("engine.redlineRpm", 3000f, 15000f)] public float RedlineRpm = 7000f;
        [Param("engine.limiterHysteresisRpm", 20f, 1000f)] public float LimiterHysteresisRpm = 150f;
        [Param("engine.peakTorqueNm", 20f, 2000f)] public float PeakTorqueNm = 240f;
        [Param("engine.torqueRpm", 0f, 20000f, 2, 12)] public float[] TorqueRpm = { 900f, 2000f, 3500f, 4500f, 6000f, 7000f };
        [Param("engine.torqueFactor", 0f, 1.5f, 2, 12)] public float[] TorqueFactor = { 0.6f, 0.78f, 0.94f, 1f, 0.94f, 0.8f };
        [Param("engine.engineBrakeNm", 0f, 400f)] public float EngineBrakeNm = 60f;
        [Param("engine.launchRpm", 800f, 8000f)] public float LaunchRpm = 3500f;
        [Param("engine.rpmResponseS", 0.005f, 1f)] public float RpmResponseS = 0.06f;

        // --- transmission
        [Param("transmission.gearRatios", 0.3f, 8f, 1, 8)] public float[] GearRatios = { 3.4f, 2.1f, 1.45f, 1.1f, 0.88f };
        [Param("transmission.reverseRatio", 0.5f, 8f)] public float ReverseRatio = 3.3f;
        [Param("transmission.finalDrive", 1f, 10f)] public float FinalDrive = 3.9f;
        [Param("transmission.efficiency", 0.5f, 1f)] public float Efficiency = 0.9f;
        [Param("transmission.shiftTimeS", 0f, 1f)] public float ShiftTimeS = 0.2f;
        [Param("transmission.upshiftRpm", 1000f, 15000f)] public float UpshiftRpm = 6300f;
        [Param("transmission.upshiftRpmLight", 1000f, 15000f)] public float UpshiftRpmLight = 3600f;
        [Param("transmission.downshiftRpm", 500f, 15000f)] public float DownshiftRpm = 2600f;
        [Param("transmission.downshiftRpmLight", 500f, 15000f)] public float DownshiftRpmLight = 1600f;
        [Param("transmission.minShiftIntervalS", 0f, 5f)] public float MinShiftIntervalS = 0.8f;
        [Param("transmission.manualHoldS", 0f, 30f)] public float ManualHoldS = 3f;
        [Param("transmission.reverseTorqueScale", 0.1f, 1f)] public float ReverseTorqueScale = 0.6f;
        [Param("transmission.maxReverseSpeedMps", 1f, 30f)] public float MaxReverseSpeed = 7f;
        [Param("transmission.standstillSpeedMps", 0.05f, 2f)] public float StandstillSpeed = 0.4f;
        [Param("transmission.reverseDwellS", 0f, 3f)] public float ReverseDwellS = 0.25f;
        [Param("transmission.neutralDwellS", 0f, 10f)] public float NeutralDwellS = 0.5f;
        // RG-034 key, ignored since RG-078 (the shift points no longer depend on the throttle); kept so every older handling file still loads
        [Param("transmission.liftHoldS", 0f, 10f)] public float LiftHoldS = 2f;
        // RG-078 gearbox mode: 0 normal, 1 sport, 2 race (JSON: the number or "normal"/"sport"/"race"). Normal uses the four upshiftRpm/downshiftRpm keys above:
        // the Light pair is the calm point, the plain pair the aggressive one. Sport and race use these fractions of the redline, index 0 = sport, 1 = race.
        [Param("transmission.mode", 0f, 2f)] public float Mode = 0f;
        [Param("transmission.upshiftCalmFraction", 0.2f, 0.98f, 2, 2)] public float[] UpshiftCalmFraction = { 0.714f, 0.857f };
        [Param("transmission.upshiftAggressiveFraction", 0.2f, 0.98f, 2, 2)] public float[] UpshiftAggressiveFraction = { 0.943f, 0.971f };
        [Param("transmission.downshiftCalmFraction", 0.1f, 0.9f, 2, 2)] public float[] DownshiftCalmFraction = { 0.371f, 0.471f };
        [Param("transmission.downshiftAggressiveFraction", 0.1f, 0.9f, 2, 2)] public float[] DownshiftAggressiveFraction = { 0.514f, 0.557f };
        // RG-078 driver aggression (brake -> throttle, throttle blip or flat out raise it to 1): held for this long, then falls to 0 over the decay time
        [Param("transmission.aggressionHoldS", 0f, 30f)] public float AggressionHoldS = 4f;
        [Param("transmission.aggressionDecayS", 0.1f, 30f)] public float AggressionDecayS = 3f;

        // --- brakes: torque per wheel at full pedal
        [Param("brakes.maxTorqueNmFront", 100f, 10000f)] public float BrakeTorqueFront = 1800f;
        [Param("brakes.maxTorqueNmRear", 100f, 10000f)] public float BrakeTorqueRear = 1000f;
        [Param("brakes.handbrakeTorqueNmRear", 0f, 10000f)] public float HandbrakeTorqueRear = 1400f;

        // --- suspension: spring rate from the sprung mass share of each wheel
        [Param("suspension.naturalFrequencyHz", 0.5f, 6f)] public float SuspensionHz = 1.8f;
        [Param("suspension.dampingRatio", 0.05f, 2f)] public float SuspensionZeta = 0.55f;
        [Param("suspension.bumpStopStartM", 0f, 0.3f)] public float BumpStopStartM = 0.05f;
        [Param("suspension.bumpStopStiffnessFactor", 1f, 50f)] public float BumpStopStiffnessFactor = 10f;

        // --- aero and rolling resistance
        [Param("aero.dragArea", 0f, 5f)] public float DragArea = 0.65f;
        [Param("aero.downforceArea", 0f, 5f)] public float DownforceArea = 0f;
        [Param("resistance.rollingCoefficient", 0f, 0.1f)] public float RollingCoefficient = 0.012f;

        // --- RG-034 rpm assist (arcade feel): the front axle loses this fraction of its lateral grip at idle rpm, linearly back to full at
        //     FullGripRpmFraction * redline (low rpm = mild understeer, high rpm = the car turns in)
        [Param("rpmAssist.frontGripLossAtIdle", 0f, 0.5f)] public float LowRpmFrontGripLoss = 0.10f;
        [Param("rpmAssist.fullGripRpmFraction", 0.3f, 0.95f)] public float FullGripRpmFraction = 0.7f;

        // --- RG-034 boost (nitro): engine torque multiplier at Boost = 1 (linear in the request); the extra torque fades out between
        //     (MaxSpeedScale - 0.1) x and MaxSpeedScale x the top-gear redline speed, so boost never pushes the car past that
        [Param("boost.torqueScale", 1f, 4f)] public float BoostTorqueScale = 1.6f;
        [Param("boost.maxSpeedScale", 1.05f, 2f)] public float BoostMaxSpeedScale = 1.1f;

        private static readonly FieldInfo[] ParamFields = FindParamFields();

        private static FieldInfo[] FindParamFields()
        {
            var l = new List<FieldInfo>();
            foreach (FieldInfo f in typeof(HandlingProfile).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (f.GetCustomAttribute<ParamAttribute>() != null) l.Add(f);
            return l.ToArray();
        }

        /// <summary>Free text for humans; not part of the comparison.</summary>
        public string Name = "carbon-drift-default";

        public static HandlingProfile Default() => new HandlingProfile();

        public HandlingProfile Clone()
        {
            var c = new HandlingProfile { Name = Name };
            foreach (FieldInfo f in ParamFields)
                f.SetValue(c, f.FieldType == typeof(float[]) ? ((float[])f.GetValue(this)).Clone() : f.GetValue(this));
            return c;
        }

        /// <summary>True if every tunable value is identical (bit-exact for floats). Name is ignored.</summary>
        public bool SameValues(HandlingProfile other)
        {
            if (other == null) return false;
            foreach (FieldInfo f in ParamFields)
            {
                object a = f.GetValue(this), b = f.GetValue(other);
                if (a is float[] fa)
                {
                    var fb = (float[])b;
                    if (fa.Length != fb.Length) return false;
                    for (int i = 0; i < fa.Length; i++) if (fa[i] != fb[i]) return false;
                }
                else if ((float)a != (float)b) return false;
            }
            return true;
        }

        /// <summary>Number of forward gears.</summary>
        public int GearCount => GearRatios.Length;

        /// <summary>Parses a (possibly partial) handling JSON on top of the defaults. On failure nothing is returned and the reason says which value is wrong.</summary>
        public static bool TryParse(string json, out HandlingProfile profile, out string error)
        {
            profile = null;
            if (!MiniJson.TryParse(json, out object root, out error)) { error = "invalid JSON: " + error; return false; }
            if (!(root is Dictionary<string, object> top)) { error = "top level must be a JSON object"; return false; }
            var p = Default();
            var sections = new Dictionary<string, Dictionary<string, FieldInfo>>(StringComparer.Ordinal);
            foreach (FieldInfo f in ParamFields)
            {
                string[] parts = f.GetCustomAttribute<ParamAttribute>().Path.Split('.');
                if (!sections.TryGetValue(parts[0], out var m)) sections[parts[0]] = m = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
                m[parts[1]] = f;
            }

            if (!top.TryGetValue("schemaVersion", out object sv) || !(sv is double sd) || sd != SchemaVersion) { error = "schemaVersion must be " + SchemaVersion; return false; }
            foreach (KeyValuePair<string, object> kv in top)
            {
                if (kv.Key == "schemaVersion") continue;
                if (kv.Key == "name" || kv.Key == "note")
                {
                    if (!(kv.Value is string str)) { error = kv.Key + " must be a string"; return false; }
                    if (kv.Key == "name") p.Name = str;
                    continue;
                }
                if (!sections.TryGetValue(kv.Key, out var fields)) { error = "unknown section '" + kv.Key + "'"; return false; }
                if (!(kv.Value is Dictionary<string, object> body)) { error = "section '" + kv.Key + "' must be an object"; return false; }
                foreach (KeyValuePair<string, object> item in body)
                {
                    if (!fields.TryGetValue(item.Key, out FieldInfo f)) { error = "unknown value '" + kv.Key + "." + item.Key + "'"; return false; }
                    ParamAttribute a = f.GetCustomAttribute<ParamAttribute>();
                    if (a.Path == "transmission.mode" && item.Value is string modeName)
                    {
                        int mi = Array.IndexOf(ModeNames, modeName);
                        if (mi < 0) { error = a.Path + " must be a number 0..2 or one of \"normal\", \"sport\", \"race\""; return false; }
                        p.Mode = mi;
                        continue;
                    }

                    if (a.IsArray)
                    {
                        if (!(item.Value is List<object> list) || list.Count < a.MinLen || list.Count > a.MaxLen)
                        { error = a.Path + " must be an array of " + a.MinLen + ".." + a.MaxLen + " numbers"; return false; }
                        var arr = new float[list.Count];
                        for (int i = 0; i < arr.Length; i++)
                            if (!InRange(list[i], a, out arr[i])) { error = a.Path + "[" + i + "] must be a number in [" + a.Min.ToString(CultureInfo.InvariantCulture) + ", " + a.Max.ToString(CultureInfo.InvariantCulture) + "]"; return false; }
                        f.SetValue(p, arr);
                    }
                    else
                    {
                        if (!InRange(item.Value, a, out float v)) { error = a.Path + " must be a number in [" + a.Min.ToString(CultureInfo.InvariantCulture) + ", " + a.Max.ToString(CultureInfo.InvariantCulture) + "]"; return false; }
                        f.SetValue(p, v);
                    }
                }
            }

            if (!p.Validate(out error)) return false;
            profile = p;
            return true;
        }

        public static readonly string[] ModeNames = { "normal", "sport", "race" };

        /// <summary>Gearbox mode index 0..2 (a fractional or out-of-range Mode is rejected by Validate).</summary>
        public int ModeIndex => (int)Mode;

        /// <summary>Calm and aggressive upshift/downshift rpm of a mode (RG-078). Normal reads the four legacy keys, sport and race scale with the redline.</summary>
        public void ShiftPoints(int mode, out float upCalm, out float upAggr, out float downCalm, out float downAggr)
        {
            if (mode <= 0) { upCalm = UpshiftRpmLight; upAggr = UpshiftRpm; downCalm = DownshiftRpmLight; downAggr = DownshiftRpm; return; }
            int i = mode - 1;
            upCalm = UpshiftCalmFraction[i] * RedlineRpm;
            upAggr = UpshiftAggressiveFraction[i] * RedlineRpm;
            downCalm = DownshiftCalmFraction[i] * RedlineRpm;
            downAggr = DownshiftAggressiveFraction[i] * RedlineRpm;
        }

        private static bool InRange(object o, ParamAttribute a, out float v)
        {
            v = 0f;
            if (!(o is double d) || d < a.Min || d > a.Max) return false;
            v = (float)d;
            return true;
        }

        /// <summary>Cross-field rules: ordering of the rpm values, strictly falling gear ratios and the no-hunting guarantee of the automatic gearbox.</summary>
        public bool Validate(out string reason)
        {
            reason = "";
            if (IdleRpm >= RedlineRpm - 500f) { reason = "engine.idleRpm must be at least 500 below engine.redlineRpm"; return false; }
            if (TorqueRpm.Length != TorqueFactor.Length) { reason = "engine.torqueRpm and engine.torqueFactor must have the same length"; return false; }
            for (int i = 1; i < TorqueRpm.Length; i++)
                if (TorqueRpm[i] <= TorqueRpm[i - 1]) { reason = "engine.torqueRpm must be strictly increasing"; return false; }
            if (TorqueRpm[0] > IdleRpm || TorqueRpm[TorqueRpm.Length - 1] < RedlineRpm) { reason = "engine.torqueRpm must cover idleRpm..redlineRpm"; return false; }
            if (LaunchRpm < IdleRpm || LaunchRpm > RedlineRpm - 500f) { reason = "engine.launchRpm must lie between idleRpm and redlineRpm - 500"; return false; }
            if (SteerSpeedEndMps <= SteerSpeedStartMps) { reason = "steering.speedEndMps must be greater than steering.speedStartMps"; return false; }
            if (TransitionEndMps <= TransitionStartMps) { reason = "drift.transitionEndMps must be greater than drift.transitionStartMps"; return false; }
            if (CountersteerMaxDeg < CountersteerStartDeg && CountersteerStrength > 0f) { reason = "assist.countersteerMaxDeg must not be below assist.countersteerStartDeg"; return false; }
            for (int i = 1; i < GearRatios.Length; i++)
                if (GearRatios[i] >= GearRatios[i - 1]) { reason = "transmission.gearRatios must be strictly decreasing"; return false; }
            if (UpshiftRpm > RedlineRpm - 300f) { reason = "transmission.upshiftRpm must be at least 300 below engine.redlineRpm"; return false; }
            if (UpshiftRpmLight > UpshiftRpm) { reason = "transmission.upshiftRpmLight must not exceed upshiftRpm"; return false; }
            if (DownshiftRpmLight > DownshiftRpm) { reason = "transmission.downshiftRpmLight must not exceed downshiftRpm"; return false; }
            if (DownshiftRpmLight < IdleRpm) { reason = "transmission.downshiftRpmLight must not be below engine.idleRpm"; return false; }
            if (Mode != MathF.Floor(Mode)) { reason = "transmission.mode must be 0, 1 or 2"; return false; }
            // no hunting: right after an upshift the rpm must stay clear of the downshift point and right after a downshift clear of the upshift point,
            // at both ends of the aggression range (the thresholds are linear in it, so the end points are enough), for normal and the selected mode
            double minStep = 1.0;
            for (int i = 1; i < GearRatios.Length; i++)
            {
                double s = GearRatios[i] / GearRatios[i - 1];
                if (s < minStep) minStep = s;
            }

            for (int m = 0; m < ModeNames.Length; m++)
            {
                if (m != 0 && m != ModeIndex) continue;   // an unused mode is not validated: older files must keep loading whatever their gear ratios
                ShiftPoints(m, out float upCalm, out float upAggr, out float downCalm, out float downAggr);
                string tag = m == 0 ? "" : ModeNames[m] + " mode: ";
                if (m > 0)
                {
                    if (upCalm > upAggr || downCalm > downAggr) { reason = tag + "the calm shift points must not exceed the aggressive ones"; return false; }
                    if (upAggr > RedlineRpm - 200f) { reason = tag + "the aggressive upshift point must be at least 200 below engine.redlineRpm"; return false; }
                    if (downCalm < IdleRpm) { reason = tag + "the calm downshift point must not be below engine.idleRpm"; return false; }
                }

                for (int t = 0; t <= 1; t++)
                {
                    double up = t == 0 ? upCalm : upAggr;
                    double down = t == 0 ? downCalm : downAggr;
                    if (GearRatios.Length > 1 && up * minStep < down + 200.0) { reason = tag + "gearbox would hunt: rpm after an upshift (" + (up * minStep).ToString("0", CultureInfo.InvariantCulture) + ") is within 200 rpm of the downshift point (" + down.ToString("0", CultureInfo.InvariantCulture) + ")"; return false; }
                    if (GearRatios.Length > 1 && down / minStep > up - 300.0) { reason = tag + "gearbox would hunt: rpm after a downshift is within 300 rpm of the upshift point"; return false; }
                }
            }

            return true;
        }

        /// <summary>Canonical JSON text (stable order, invariant culture, shortest round-trip floats). handling.default.json is this text for Default().</summary>
        public string ToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"schemaVersion\": ").Append(SchemaVersion).Append(",\n  \"name\": \"").Append(Name).Append('"');
            string section = null;
            foreach (FieldInfo f in ParamFields)
            {
                string[] parts = f.GetCustomAttribute<ParamAttribute>().Path.Split('.');
                if (parts[0] != section)
                {
                    if (section != null) sb.Append("\n  }");
                    sb.Append(",\n  \"").Append(parts[0]).Append("\": {\n");
                    section = parts[0];
                }
                else sb.Append(",\n");
                sb.Append("    \"").Append(parts[1]).Append("\": ");
                if (f.GetValue(this) is float[] arr)
                {
                    sb.Append('[');
                    for (int i = 0; i < arr.Length; i++) sb.Append(i > 0 ? ", " : "").Append(arr[i].ToString("R", CultureInfo.InvariantCulture));
                    sb.Append(']');
                }
                else sb.Append(((float)f.GetValue(this)).ToString("R", CultureInfo.InvariantCulture));
            }

            sb.Append("\n  }\n}\n");
            return sb.ToString();
        }
    }
}
