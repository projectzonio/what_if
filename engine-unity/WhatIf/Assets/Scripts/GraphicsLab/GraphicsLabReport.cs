using System;
using System.Collections.Generic;

namespace NightRacer.GraphicsLab
{
    // RG-076 report written next to the KN5 report: graphics-lab-<series>.json (+ graphics-lab-<series>-frames.csv for measure / apply runs).
    [Serializable]
    public sealed class LabReport
    {
        public string schema = "nightracer.graphics-lab-report.v1";
        public string status = "", mode = "", series = "", error = "";
        public List<string> errors = new List<string>();
        public string configPath = "", configName = "", configSha256 = "", configJson = "";
        public string unityVersion = "", graphicsApi = "", adapter = "", adapterVendor = "", processor = "";
        public CapsReport capabilities;
        public GraphicsLabState original, applied;
        public List<Verification> verifications = new List<Verification>();
        public MeasureReport measure;
        public SelfTestReport selftest;
        public List<string> shots = new List<string>();
        public List<string> notes = new List<string>();
    }

    [Serializable]
    public sealed class CapsReport
    {
        public bool softShadows, postProcessing, hdr;
        public int maxMsaa;
        public string softShadowsWhy = "", postProcessingWhy = "", hdrWhy = "";

        public static CapsReport Of(GraphicsLabCapabilities c)
        {
            return new CapsReport { softShadows = c.SoftShadows, postProcessing = c.PostProcessing, hdr = c.Hdr, maxMsaa = c.MaxMsaa, softShadowsWhy = c.SoftShadowsWhy, postProcessingWhy = c.PostProcessingWhy, hdrWhy = c.HdrWhy };
        }
    }

    [Serializable]
    public sealed class Verification
    {
        public string label = "";
        public float realtimeS;
        public int frame;                              // Time.frameCount of the read-back (a measured frame may contain it)
        public string[] mismatches = new string[0];
    }

    [Serializable]
    public sealed class MeasureReport
    {
        public string kind = "";                       // route-walk (scripted) | manual-drive
        public double warmupS, durationS, walkSpeedMs, routeLengthM;
        public bool routeClosed;
        public string framesCsv = "";
        public FrameStats stats;
        public bool valid;
        public string invalidReason = "";
        public int samples, samplesUnfocused, samplesWrongScreen;
        public double peakPrivateMiB, peakWorkingSetMiB, unityReservedMiBEnd, graphicsDriverMiBEnd;
        public string cpuMainThread = "", gpuFrameTime = "";   // ProfilerRecorder availability in this player, or "unavailable: ..."
        public double cpuMainP50Ms, cpuMainP95Ms, gpuP50Ms, gpuP95Ms;
        public bool frameTimingManagerEnabled;
        public string instrumentation = "";
        public int firstMeasuredFrame;                 // Time.frameCount of CSV index 0
        public LabRenderCountersReport counters;       // RG-090: draw calls / batches / SetPass / triangles / vertices per frame + renderer counts
    }

    [Serializable]
    public sealed class LabCounterStat
    {
        public string name = "", availability = "";
        public int frames;
        public double p50, p95, max, mean;
    }

    [Serializable]
    public sealed class LabRendererSample
    {
        public float atS;
        public int total, enabled, visible;
    }

    [Serializable]
    public sealed class LabRenderCountersReport
    {
        public string note = "";
        public List<LabCounterStat> stats = new List<LabCounterStat>();
        public List<LabRendererSample> renderers = new List<LabRendererSample>();
    }

    [Serializable]
    public sealed class SelfTestReport
    {
        public List<RefusalCase> refusals = new List<RefusalCase>();
        public string[] applyMismatches = new string[0];
        public string[] restoreDifferences = new string[0];
        public GraphicsLabState afterRestore;
        public bool stateRestoredExactly;
    }

    [Serializable]
    public sealed class RefusalCase
    {
        public string name = "", json = "", firstError = "";
        public bool refused;
    }
}
