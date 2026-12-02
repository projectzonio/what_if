using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

// WI-064: per-unit telemetry from fw-lab. Source: /ai/v1/events kind "mqtt.publish", data.plain (WI-057 §3.1: no MQTT client here).
// Payload formats are the FW snprintf formats under D:/workspace/zonio_app/FW/zrfw/** (see tests for path:line).
// Rule: a metric that could not be read is ABSENT (hasNum=false/no entry); it is never reported as 0.
public static class ZonioTelemetry
{
    // navrh, nezmereno: 3x the weather `data` period measured in WI-064 (5000 ms, fw-lab run 2026-12-01). Applies to periodic families only.
    public const int StaleTimeoutMs = 15000;

    public enum ParseOutcome
    {
        Ignored,    // sub-topic carries no telemetry we model
        Parsed,
        Malformed   // payload is not what the FW format says (not JSON, nan, wrong shape) -> counts as unreadable
    }

    public sealed class ParseResult
    {
        public List<ZonioTelemetryMetric> Metrics { get; } = new();
        public List<ZonioActuatorState> Actuators { get; } = new();
    }

    // Families whose FW publishes `data`/`state` on a fixed period (weather: fixedIntervalS 5 measured; ambient_light ~200 ms measured).
    // light / blind / contact_c3 publish on change (+ slow heartbeat): old samples there are still valid, only an upstream outage makes them stale.
    public static bool IsPeriodicFamily(string family) =>
        family == "weather" || family == "weather_c3" || family == "ambient_light";

    public static bool IsSupportedFamily(string family) =>
        family == "weather" || family == "weather_c3" || family == "light" || family == "blind"
        || family == "contact_c3" || family == "ambient_light";

    // topic == base -> "data" (weather publishes its measurements on the bare base topic); topic under base -> the remaining sub-topic; else null.
    public static string? SubTopic(string baseTopic, string topic)
    {
        if (string.IsNullOrEmpty(baseTopic) || string.IsNullOrEmpty(topic))
        {
            return null;
        }
        if (string.Equals(topic, baseTopic, StringComparison.Ordinal))
        {
            return "data";
        }
        if (topic.Length > baseTopic.Length + 1
            && topic.StartsWith(baseTopic, StringComparison.Ordinal)
            && topic[baseTopic.Length] == '/')
        {
            return topic.Substring(baseTopic.Length + 1);
        }
        return null;
    }

    public static bool IsModelledSubTopic(string family, string sub)
    {
        switch (family)
        {
            case "weather": return sub == "data" || sub == "sensors";
            case "weather_c3": return sub == "data" || sub == "sensors" || sub == "health";
            case "light": return sub == "state" || sub == "status";
            case "blind": return sub == "state" || sub == "position" || sub == "status";
            case "contact_c3": return sub == "state" || sub == "event";
            case "ambient_light": return sub == "state" || sub == "exposition";
            default: return false;
        }
    }

    public static ParseOutcome TryParse(string family, string sub, string? plain, string sampleUtc, out ParseResult result)
    {
        result = new ParseResult();
        if (!IsModelledSubTopic(family, sub))
        {
            return ParseOutcome.Ignored;
        }
        if (string.IsNullOrWhiteSpace(plain))
        {
            return ParseOutcome.Malformed;
        }

        // raw (non-JSON) payloads: light/state "ON"|"OFF", blind/state motion name
        if (family == "light" && sub == "state")
        {
            string v = plain.Trim().Trim('"');
            if (v != "ON" && v != "OFF")
            {
                return ParseOutcome.Malformed;
            }
            AddText(result, "relay", v, sub, sampleUtc);
            AddRelay(result, v);
            return ParseOutcome.Parsed;
        }
        if (family == "blind" && sub == "state")
        {
            string v = plain.Trim().Trim('"');
            if (v.Length == 0 || v.Length > 32 || v.IndexOfAny(new[] { '{', '}', '\n', '\r' }) >= 0)
            {
                return ParseOutcome.Malformed;
            }
            AddText(result, "motion", v, sub, sampleUtc);
            return ParseOutcome.Parsed;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(plain);
            JsonElement el = doc.RootElement;
            if (el.ValueKind != JsonValueKind.Object)
            {
                return ParseOutcome.Malformed;
            }
            int before = result.Metrics.Count;
            switch (family)
            {
                case "weather":
                case "weather_c3":
                    if (sub == "data")
                    {
                        Num(el, result, "temp", "\u00B0C", sub, sampleUtc);
                        Num(el, result, "hum", "%RH", sub, sampleUtc);
                        Num(el, result, "pres", "hPa", sub, sampleUtc);
                        Num(el, result, "lux", "lx", sub, sampleUtc);
                    }
                    else if (sub == "sensors")
                    {
                        Flag(el, result, "bme280", sub, sampleUtc);
                        Flag(el, result, "veml7700", sub, sampleUtc);
                        Flag(el, result, "oled", sub, sampleUtc);
                    }
                    else // health (weather_c3)
                    {
                        Flag(el, result, "bme_ok", sub, sampleUtc);
                        Flag(el, result, "veml_ok", sub, sampleUtc);
                        Flag(el, result, "oled_ok", sub, sampleUtc);
                    }
                    break;
                case "light": // status
                    Text(el, result, "relay", sub, sampleUtc);
                    Flag(el, result, "auto_mode", sub, sampleUtc);
                    Flag(el, result, "manual_override", sub, sampleUtc);
                    Num(el, result, "rssi", "dBm", sub, sampleUtc);
                    if (el.TryGetProperty("relay", out JsonElement relay) && relay.ValueKind == JsonValueKind.String)
                    {
                        AddRelay(result, relay.GetString() ?? "");
                    }
                    break;
                case "blind":
                    if (sub == "position")
                    {
                        Num(el, result, "position", "%", sub, sampleUtc);
                        Num(el, result, "target", "%", sub, sampleUtc);
                        Text(el, result, "motion", sub, sampleUtc);
                        ZonioActuatorState blind = new() { id = "blind", controllable = true };
                        if (el.TryGetProperty("motion", out JsonElement motion) && motion.ValueKind == JsonValueKind.String)
                        {
                            blind.state = motion.GetString() ?? "";
                        }
                        if (el.TryGetProperty("position", out JsonElement pos) && pos.ValueKind == JsonValueKind.Number)
                        {
                            blind.level = pos.GetDouble();
                            blind.hasLevel = true;
                        }
                        if (blind.state.Length > 0 || blind.hasLevel)
                        {
                            result.Actuators.Add(blind);
                        }
                    }
                    else // status
                    {
                        Num(el, result, "travel_ms", "ms", sub, sampleUtc);
                    }
                    break;
                case "contact_c3":
                    if (sub == "state")
                    {
                        Text(el, result, "state", sub, sampleUtc);
                        Num(el, result, "seq", "", sub, sampleUtc);
                        Num(el, result, "wake", "", sub, sampleUtc);
                        Num(el, result, "pub", "", sub, sampleUtc);
                        Flag(el, result, "tamper", sub, sampleUtc);
                    }
                    else // event
                    {
                        Text(el, result, "edge", sub, sampleUtc);
                        Num(el, result, "age_ms", "ms", sub, sampleUtc);
                    }
                    break;
                case "ambient_light":
                    if (sub == "state")
                    {
                        Num(el, result, "out", "%", sub, sampleUtc);
                        Num(el, result, "sp", "lx", sub, sampleUtc);
                        // FW prints "in":-1.0 while the indoor sensor is offline: that is "no measurement", not -1 lx.
                        bool inOn = el.TryGetProperty("in_on", out JsonElement inOnEl) && inOnEl.ValueKind == JsonValueKind.True;
                        if (inOn)
                        {
                            Num(el, result, "in", "lx", sub, sampleUtc);
                        }
                        Num(el, result, "out_lux", "lx", sub, sampleUtc);
                        Text(el, result, "mode", sub, sampleUtc);
                        Flag(el, result, "in_on", sub, sampleUtc);
                        Flag(el, result, "out_on", sub, sampleUtc);
                        ZonioActuatorState pwm = new() { id = "pwm", controllable = false };
                        if (el.TryGetProperty("mode", out JsonElement mode) && mode.ValueKind == JsonValueKind.String)
                        {
                            pwm.state = mode.GetString() ?? "";
                        }
                        if (el.TryGetProperty("out", out JsonElement outEl) && outEl.ValueKind == JsonValueKind.Number)
                        {
                            pwm.level = outEl.GetDouble();
                            pwm.hasLevel = true;
                        }
                        if (pwm.state.Length > 0 || pwm.hasLevel)
                        {
                            result.Actuators.Add(pwm);
                        }
                    }
                    else // exposition
                    {
                        Num(el, result, "E", "", sub, sampleUtc);
                        Num(el, result, "Eraw", "", sub, sampleUtc);
                        Num(el, result, "pen", "lx", sub, sampleUtc);
                    }
                    break;
            }

            // an object without a single field we model (e.g. {"temp":"nan"}) is not a sample
            return result.Metrics.Count > before || result.Actuators.Count > 0 ? ParseOutcome.Parsed : ParseOutcome.Malformed;
        }
        catch (JsonException)
        {
            result = new ParseResult();
            return ParseOutcome.Malformed;
        }
    }

    private static void AddRelay(ParseResult r, string state)
    {
        if (state == "ON" || state == "OFF")
        {
            r.Actuators.Add(new ZonioActuatorState { id = "relay", state = state, level = state == "ON" ? 100 : 0, hasLevel = true, controllable = true });
        }
    }

    private static void AddText(ParseResult r, string key, string value, string sub, string utc) =>
        r.Metrics.Add(new ZonioTelemetryMetric { key = key, textValue = value, hasNum = false, sourceTopic = sub, updatedUtc = utc });

    private static void Num(JsonElement el, ParseResult r, string key, string unit, string sub, string utc)
    {
        if (el.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)
            && !double.IsNaN(d) && !double.IsInfinity(d))
        {
            r.Metrics.Add(new ZonioTelemetryMetric { key = key, numValue = d, hasNum = true, unit = unit, sourceTopic = sub, updatedUtc = utc });
        }
    }

    private static void Text(JsonElement el, ParseResult r, string key, string sub, string utc)
    {
        if (el.TryGetProperty(key, out JsonElement v) && v.ValueKind == JsonValueKind.String)
        {
            AddText(r, key, v.GetString() ?? "", sub, utc);
        }
    }

    private static void Flag(JsonElement el, ParseResult r, string key, string sub, string utc)
    {
        if (el.TryGetProperty(key, out JsonElement v) && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
        {
            AddText(r, key, v.ValueKind == JsonValueKind.True ? "true" : "false", sub, utc);
        }
    }

    internal static ZonioTelemetryMetric[] CloneMetrics(ZonioTelemetryMetric[]? src)
    {
        if (src == null || src.Length == 0)
        {
            return Array.Empty<ZonioTelemetryMetric>();
        }
        var copy = new ZonioTelemetryMetric[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            ZonioTelemetryMetric m = src[i];
            copy[i] = new ZonioTelemetryMetric
            {
                key = m.key ?? "",
                numValue = m.numValue,
                textValue = m.textValue ?? "",
                hasNum = m.hasNum,
                unit = m.unit ?? "",
                sourceTopic = m.sourceTopic ?? "",
                updatedUtc = m.updatedUtc ?? ""
            };
        }
        return copy;
    }

    internal static ZonioActuatorState[] CloneActuators(ZonioActuatorState[]? src)
    {
        if (src == null || src.Length == 0)
        {
            return Array.Empty<ZonioActuatorState>();
        }
        var copy = new ZonioActuatorState[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            ZonioActuatorState a = src[i];
            copy[i] = new ZonioActuatorState
            {
                id = a.id ?? "",
                state = a.state ?? "",
                level = a.level,
                hasLevel = a.hasLevel,
                controllable = a.controllable
            };
        }
        return copy;
    }

    // Per-unit accumulated state (owned by ZonioUnitRegistry, guarded by its lock; never persisted).
    internal sealed class UnitState
    {
        public readonly Dictionary<string, ZonioTelemetryMetric> Metrics = new(StringComparer.Ordinal);
        public readonly Dictionary<string, ZonioActuatorState> Actuators = new(StringComparer.Ordinal);
        public DateTime LastSampleUtc = DateTime.MinValue;
        public string LastSampleText = "";
        public bool UnreadableSeen;

        public void Apply(ParseResult r, DateTime sampleUtc, string sampleText)
        {
            for (int i = 0; i < r.Metrics.Count; i++)
            {
                Metrics[r.Metrics[i].key] = r.Metrics[i];
            }
            for (int i = 0; i < r.Actuators.Count; i++)
            {
                Actuators[r.Actuators[i].id] = r.Actuators[i];
            }
            if (sampleUtc >= LastSampleUtc)
            {
                LastSampleUtc = sampleUtc;
                LastSampleText = sampleText;
            }
        }

        public string Quality(string family, string lifecycleState, bool faultInstance, DateTime now, TimeSpan? offlineFor)
        {
            if (faultInstance || string.Equals(lifecycleState, "fault", StringComparison.Ordinal))
            {
                return ZonioTelemetryQuality.Fault;
            }
            if (string.Equals(lifecycleState, "removed", StringComparison.Ordinal))
            {
                return ZonioTelemetryQuality.Stale;
            }
            if (Metrics.Count == 0)
            {
                return UnreadableSeen ? ZonioTelemetryQuality.Unreadable : ZonioTelemetryQuality.Stale;
            }
            TimeSpan timeout = TimeSpan.FromMilliseconds(StaleTimeoutMs);
            if (offlineFor.HasValue && offlineFor.Value >= timeout)
            {
                return ZonioTelemetryQuality.Stale;
            }
            if (IsPeriodicFamily(family) && now - LastSampleUtc > timeout)
            {
                return ZonioTelemetryQuality.Stale;
            }
            return ZonioTelemetryQuality.Ok;
        }

        public void Fill(ZonioUnitDescriptor d, string quality)
        {
            d.telemetryQuality = quality;
            d.lastTelemetryUtc = LastSampleText;
            if (string.Equals(d.lifecycleState, "removed", StringComparison.Ordinal))
            {
                d.values = Array.Empty<ZonioTelemetryMetric>();
                d.actuators = Array.Empty<ZonioActuatorState>();
                return;
            }
            var keys = new List<string>(Metrics.Keys);
            keys.Sort(StringComparer.Ordinal);
            var vals = new ZonioTelemetryMetric[keys.Count];
            for (int i = 0; i < keys.Count; i++)
            {
                vals[i] = CloneMetrics(new[] { Metrics[keys[i]] })[0];
            }
            var ak = new List<string>(Actuators.Keys);
            ak.Sort(StringComparer.Ordinal);
            var acts = new ZonioActuatorState[ak.Count];
            for (int i = 0; i < ak.Count; i++)
            {
                acts[i] = CloneActuators(new[] { Actuators[ak[i]] })[0];
            }
            d.values = vals;
            d.actuators = acts;
        }
    }

    public static string Fingerprint(ZonioUnitDescriptor d)
    {
        var sb = new StringBuilder(d.telemetryQuality);
        for (int i = 0; i < d.values.Length; i++)
        {
            ZonioTelemetryMetric m = d.values[i];
            sb.Append('|').Append(m.key).Append('=').Append(m.hasNum ? m.numValue.ToString("R", CultureInfo.InvariantCulture) : m.textValue);
        }
        for (int i = 0; i < d.actuators.Length; i++)
        {
            ZonioActuatorState a = d.actuators[i];
            sb.Append('|').Append(a.id).Append(':').Append(a.state).Append(a.hasLevel ? a.level.ToString("R", CultureInfo.InvariantCulture) : "");
        }
        return sb.ToString();
    }
}
