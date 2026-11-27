using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>One lap (bot or manual). Times are simulated seconds (fixed steps), not wall clock.</summary>
    [Serializable]
    public class LapRecord
    {
        public string label, deviceAtStart, deviceAtEnd;
        public bool completed;
        public float lapTimeS, totalSimTimeS, progressM, maxOffsetM, maxSpeedMps;
        public int steps, wallEnters, wallStaySteps, otherHullEnters, teleports, autoResets, rejectedSteps, deviceSwitches;
        public long shiftUpDelivered, shiftDownDelivered;
        public bool faulted, allFinite;
        public string pluginIdentityStart, pluginIdentityEnd;
    }

    // One JSON report per test (schema nr-input-test-1). The process exit code is 0 all passed, 1 a check failed, 2 refused data.
    [Serializable]
    public class InputReport
    {
        public string schema = "nr-input-test-1";
        public string scenario, status = "running", error = "";
        public int exitCode;
        public string unityVersion, platform, scriptingBackend, sdkAssembly, settingsSource, plugin;
        public float hz, fixedDt;
        public List<PhysMetric> metrics = new List<PhysMetric>();
        public List<PhysCheck> checks = new List<PhysCheck>();
        public List<LapRecord> laps = new List<LapRecord>();
        public List<string> notes = new List<string>();

        public bool Check(string name, bool pass, string detail = "")
        {
            checks.Add(new PhysCheck { name = name, pass = pass, detail = detail });
            return pass;
        }

        public void Metric(string name, double value, string unit = "") { metrics.Add(new PhysMetric { name = name, value = value, unit = unit }); }

        public static string F(double v) { return v.ToString("G6", System.Globalization.CultureInfo.InvariantCulture); }
    }
}
