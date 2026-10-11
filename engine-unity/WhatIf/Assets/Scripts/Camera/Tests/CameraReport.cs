using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightRacer.Game
{
    [Serializable]
    public class CamCheck { public string name; public bool pass; public string detail; }

    [Serializable]
    public class CamMetric { public string name; public double value; public string unit; }

    /// <summary>Jitter / clipping numbers of one segment of one run (see benchmarks/game-unity/camera/README.md for the definitions).</summary>
    [Serializable]
    public class SegmentStats
    {
        public string segment;
        /// <summary>Frames in the segment whose two neighbours are in it too (the second difference needs three).</summary>
        public int triples;
        public double carInCameraRmsMm, carInCameraMaxMm;
        public double cameraYawRmsDeg, cameraYawMaxDeg;
        public double cameraWorldRmsMm, cameraWorldMaxMm;
        public double carWorldRmsMm;
    }

    /// <summary>One JSON report per test (schema nr-camera-test-1). The process exit code is 0 all passed, 1 a check failed, 2 refused data.</summary>
    [Serializable]
    public class CameraReport
    {
        public string schema = "nr-camera-test-1";
        public string scenario, status = "running", error = "";
        public int exitCode;
        public string unityVersion, platform, scriptingBackend, sdkAssembly, settingsSource, plugin, profile, frameRateMethod;
        public float renderFps, fixedHz, fixedDt;
        public List<CamMetric> metrics = new List<CamMetric>();
        public List<CamCheck> checks = new List<CamCheck>();
        public List<SegmentStats> segments = new List<SegmentStats>();
        public List<string> notes = new List<string>();

        public bool Check(string name, bool pass, string detail = "")
        {
            checks.Add(new CamCheck { name = name, pass = pass, detail = detail });
            return pass;
        }

        public void Metric(string name, double value, string unit = "") { metrics.Add(new CamMetric { name = name, value = value, unit = unit }); }

        public static string F(double v) { return v.ToString("G6", System.Globalization.CultureInfo.InvariantCulture); }
    }
}
