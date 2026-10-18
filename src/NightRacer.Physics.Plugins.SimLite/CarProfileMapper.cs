using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NightRacer.Physics.Plugins.SimLite
{
    /// <summary>Result of <see cref="CarProfileMapper.Map"/>: a partial handling JSON (only mapped keys), a human-readable report and, on failure, why.</summary>
    public sealed class CarMappingResult
    {
        public string HandlingJson = "";
        public List<string> Report = new List<string>();
        public string Error = "";
        public bool Ok => Error.Length == 0;
    }

    /// <summary>
    /// sim-lite's own mapping layer (RG-071): turns a plugin-neutral car definition (nightracer.car-definition v1, written by tools/car-import) into this plugin's
    /// handling JSON. The definition is never shaped by this plugin; everything sim-lite specific (up to 12-point torque table, shift points scaled from the plugin's
    /// defaults) happens here. Only values with status exact or approximated are mapped; a missing or "default" value keeps the plugin default and is reported.
    /// The result is parsed back with <see cref="SimLiteHandling.TryParse"/>, so a file this mapper accepts is a file the plugin accepts. Load-time/tool code, never called from Step.
    /// </summary>
    public static class CarProfileMapper
    {
        private const int TableSize = 12;

        public static CarMappingResult Map(string carDefinitionJson)
        {
            var res = new CarMappingResult();
            if (!MiniJson.TryParse(carDefinitionJson, out object root, out string err)) { res.Error = "car definition is not valid JSON: " + err; return res; }
            if (!(root is Dictionary<string, object> top) || !(top.TryGetValue("schema", out object sc) && sc as string == "nightracer.car-definition")
                || !(top.TryGetValue("schemaVersion", out object sv) && sv is double v1 && v1 == 1.0) || !(top.TryGetValue("values", out object vals) && vals is Dictionary<string, object> values))
            { res.Error = "not a nightracer.car-definition v1 file"; return res; }
            string carId = top.TryGetValue("carId", out object id) ? id as string ?? "" : "";

            SimLiteParams def = new SimLiteParams();
            var engine = new List<KeyValuePair<string, string>>();
            var trans = new List<KeyValuePair<string, string>>();

            double idle = def.IdleRpm, redline = def.RedlineRpm;
            bool idleMapped = Usable(values, "engine.idleRpm", out object idleV, out string idleSt) && idleV is double;
            if (idleMapped) { idle = (double)idleV; engine.Add(Kv("idleRpm", Fmt(idle))); res.Report.Add("engine.idleRpm -> engine.idleRpm = " + Fmt(idle) + " (" + idleSt + ")"); }
            else res.Report.Add("engine.idleRpm: not mapped (" + Why(values, "engine.idleRpm") + "), plugin default " + Fmt(def.IdleRpm) + " kept");

            bool redMapped = Usable(values, "engine.redlineRpm", out object redV, out string redSt) && redV is double;
            if (redMapped) { redline = (double)redV; engine.Add(Kv("redlineRpm", Fmt(redline))); res.Report.Add("engine.redlineRpm -> engine.redlineRpm = " + Fmt(redline) + " (" + redSt + ")"); }
            else res.Report.Add("engine.redlineRpm: not mapped (" + Why(values, "engine.redlineRpm") + "), plugin default " + Fmt(def.RedlineRpm) + " kept");

            double peakNm = 0;
            bool peakMapped = Usable(values, "engine.peakTorqueNm", out object pkV, out string pkSt) && pkV is double;
            if (peakMapped) peakNm = (double)pkV;
            double peakRpm = double.NaN;
            if (Usable(values, "engine.peakTorqueRpm", out object prV, out _) && prV is double pr) peakRpm = pr;

            if (Usable(values, "engine.torqueCurveNm", out object curveV, out string curveSt) && TryCurve(curveV, out double[][] curve))
            {
                if (!peakMapped) { foreach (double[] p in curve) peakNm = Math.Max(peakNm, p[1]); }
                var rpm = new List<double>();
                for (int i = 0; i < TableSize; i++) rpm.Add(Math.Round(idle + (redline - idle) * i / (TableSize - 1)));
                if (!double.IsNaN(peakRpm) && peakRpm > idle && peakRpm < redline)
                {
                    int nearest = 1;
                    for (int i = 1; i < TableSize - 1; i++) if (Math.Abs(rpm[i] - peakRpm) < Math.Abs(rpm[nearest] - peakRpm)) nearest = i;
                    rpm[nearest] = Math.Round(peakRpm);
                }

                var factor = new List<string>();
                var rpmText = new List<string>();
                foreach (double r in rpm)
                {
                    rpmText.Add(Fmt(r));
                    factor.Add(Fmt(Math.Round(Math.Min(1.5, Interp(curve, r) / peakNm), 4)));
                }

                engine.Add(Kv("peakTorqueNm", Fmt(Math.Round(peakNm, 2))));
                engine.Add(Kv("torqueRpm", "[" + string.Join(", ", rpmText) + "]"));
                engine.Add(Kv("torqueFactor", "[" + string.Join(", ", factor) + "]"));
                res.Report.Add("engine.torqueCurveNm -> engine.torqueRpm/torqueFactor = " + TableSize + "-point table, linear interpolation of " + curve.Length + " points, factor = Nm / " + Fmt(Math.Round(peakNm, 2)) + " (" + curveSt + ")");
                res.Report.Add("engine.peakTorqueNm -> engine.peakTorqueNm = " + Fmt(Math.Round(peakNm, 2)) + " (" + (peakMapped ? pkSt : "approximated: maximum of the curve") + ")");
            }
            else res.Report.Add("engine.torqueCurveNm: not mapped (" + Why(values, "engine.torqueCurveNm") + "), plugin default torque table and peak kept");

            // shift points: the plugin's own defaults scaled with the redline (approximated); the plugin's no-hunting rule validates the result below
            if (redMapped)
            {
                double s = redline / def.RedlineRpm;
                trans.Add(Kv("upshiftRpm", Fmt(Math.Round(def.UpshiftRpm * s))));
                trans.Add(Kv("upshiftRpmLight", Fmt(Math.Round(def.UpshiftRpmLight * s))));
                trans.Add(Kv("downshiftRpm", Fmt(Math.Round(def.DownshiftRpm * s))));
                trans.Add(Kv("downshiftRpmLight", Fmt(Math.Round(def.DownshiftRpmLight * s))));
                res.Report.Add("shift points -> transmission.upshiftRpm/upshiftRpmLight/downshiftRpm/downshiftRpmLight = plugin defaults x " + Fmt(Math.Round(s, 4)) + " (redline / " + Fmt(def.RedlineRpm) + ") (approximated)");
            }

            if (Usable(values, "transmission.gearRatios", out object gV, out string gSt) && Json(gV, out double[] gears))
            {
                trans.Add(Kv("gearRatios", "[" + string.Join(", ", Array.ConvertAll(gears, Fmt)) + "]"));
                res.Report.Add("transmission.gearRatios -> transmission.gearRatios = " + gears.Length + " gears (" + gSt + ")");
            }
            else res.Report.Add("transmission.gearRatios: not mapped (" + Why(values, "transmission.gearRatios") + "), plugin default gears kept");
            MapNumber(values, "transmission.reverseRatio", "reverseRatio", trans, res.Report, "transmission");
            MapNumber(values, "transmission.finalDrive", "finalDrive", trans, res.Report, "transmission");

            res.Report.Add("kept at the plugin defaults (no readable source): tyre, wheel, suspension, steering, brakes and assists, aero and rolling resistance; engine limiterHysteresisRpm/engineBrakeNm/launchRpm; transmission efficiency, shift timing, reverse limits");
            if (Usable(values, "engine.inertiaKgM2", out object inV, out string inSt) && inV is double inertia)
            {
                engine.Add(Kv("engineInertiaKgM2", Fmt(inertia)));
                res.Report.Add("engine.inertiaKgM2 -> engine.engineInertiaKgM2 = " + Fmt(inertia) + " (" + inSt + ")");
            }
            else res.Report.Add("engine.inertiaKgM2: not mapped (" + Why(values, "engine.inertiaKgM2") + "), plugin default " + Fmt(Math.Round(def.EngineInertiaKgM2, 4)) + " kept");

            var sb = new StringBuilder();
            sb.Append("{\n  \"schemaVersion\": ").Append(SimLiteHandling.SchemaVersion).Append(",\n  \"name\": \"").Append(Esc(carId)).Append(" (sim-lite mapping)\"");
            Section(sb, "engine", engine);
            Section(sb, "transmission", trans);
            sb.Append("\n}\n");
            res.HandlingJson = sb.ToString();

            if (!SimLiteHandling.TryParse(res.HandlingJson, out _, out string why)) { res.Error = "sim-lite rejects the mapped handling: " + why; }
            return res;
        }

        private static bool Usable(Dictionary<string, object> values, string path, out object value, out string status)
        {
            value = null;
            status = "";
            if (!values.TryGetValue(path, out object o) || !(o is Dictionary<string, object> rec)) return false;
            status = rec.TryGetValue("status", out object st) ? st as string ?? "" : "";
            if (status != "exact" && status != "approximated") return false;
            return rec.TryGetValue("value", out value) && value != null;
        }

        private static string Why(Dictionary<string, object> values, string path)
        {
            if (!values.TryGetValue(path, out object o) || !(o is Dictionary<string, object> rec)) return "not in the definition";
            string st = rec.TryGetValue("status", out object s) ? s as string ?? "?" : "?";
            return st == "default" ? "no source has it" : "status " + st;
        }

        private static void MapNumber(Dictionary<string, object> values, string path, string key, List<KeyValuePair<string, string>> into, List<string> report, string section)
        {
            if (Usable(values, path, out object v, out string st) && v is double d)
            {
                into.Add(Kv(key, Fmt(d)));
                report.Add(path + " -> " + section + "." + key + " = " + Fmt(d) + " (" + st + ")");
            }
            else report.Add(path + ": not mapped (" + Why(values, path) + "), plugin default kept");
        }

        private static bool Json(object o, out double[] list)
        {
            list = null;
            if (!(o is List<object> l)) return false;
            var r = new double[l.Count];
            for (int i = 0; i < r.Length; i++) { if (!(l[i] is double d)) return false; r[i] = d; }
            list = r;
            return r.Length > 0;
        }

        private static bool TryCurve(object o, out double[][] curve)
        {
            curve = null;
            if (!(o is List<object> l) || l.Count < 2) return false;
            var r = new double[l.Count][];
            for (int i = 0; i < r.Length; i++)
            {
                if (!Json(l[i], out double[] pair) || pair.Length != 2) return false;
                r[i] = pair;
            }

            for (int i = 1; i < r.Length; i++) if (r[i][0] <= r[i - 1][0]) return false;
            curve = r;
            return true;
        }

        private static double Interp(double[][] c, double x)
        {
            if (x <= c[0][0]) return c[0][1];
            for (int i = 1; i < c.Length; i++)
                if (x <= c[i][0]) { double t = (x - c[i - 1][0]) / (c[i][0] - c[i - 1][0]); return c[i - 1][1] + t * (c[i][1] - c[i - 1][1]); }
            return c[c.Length - 1][1];
        }

        private static KeyValuePair<string, string> Kv(string k, string v) => new KeyValuePair<string, string>(k, v);

        private static string Fmt(double d) => d.ToString("R", CultureInfo.InvariantCulture);

        private static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

        private static void Section(StringBuilder sb, string name, List<KeyValuePair<string, string>> items)
        {
            if (items.Count == 0) return;
            sb.Append(",\n  \"").Append(name).Append("\": {\n");
            for (int i = 0; i < items.Count; i++)
                sb.Append("    \"").Append(items[i].Key).Append("\": ").Append(items[i].Value).Append(i + 1 < items.Count ? ",\n" : "\n");
            sb.Append("  }");
        }
    }
}
