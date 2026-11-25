using System;
using System.Collections.Generic;

namespace WhatIf.PlanetViewer
{
    [Serializable] public class Check { public string name; public bool pass; public string detail; }

    [Serializable] public class PhaseTime { public string phase; public double seconds; public double privateMiB; }

    [Serializable]
    public class MemorySnapshot
    {
        public double privateMiB, workingSetMiB, peakWorkingSetMiB, peakPrivateMiB;
        public double unityAllocatedMiB, unityReservedMiB, graphicsDriverMiB;
        public int graphicsMemorySizeMiB;
    }

    // JSON report DTO for WhatIfRunner (kn5-stream-<series>.json). Keeps the fields read by
    // run-kn5.ps1, run-viewer.ps1, tools/agent-port/*.py, tools/veg-lab, and tools/review/manual-test.py.
    [Serializable]
    public class WhatIfReport
    {
        public string schema = "whatif-stream-1";
        public string status = "running";   // pass | fail | refused
        public int exitCode;
        public string mode, series, error = "";
        public string unityVersion, backend, buildKind, graphicsApi, adapter, processorName, osVersion;
        public int renderWidth, renderHeight, qualityLevel;
        public string kn5File;

        public double processStartToProcessCodeS, loadSeconds, processStartToDrivableS;
        public List<PhaseTime> phases = new List<PhaseTime>();
        public MemorySnapshot memoryAtDrivable, memoryAtEnd;

        public string metricsFile = "";
        public List<Check> checks = new List<Check>();
        public List<string> notes = new List<string>();
    }
}
