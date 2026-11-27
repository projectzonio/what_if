using System;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Serializable DTOs for /v0/zonio/* and WS /v0/events (zonio-state), matching
    /// src/WhatIf.Workshop.Server/ProtocolModels.cs:169-255 for UnityEngine.JsonUtility.
    /// </summary>
    [Serializable]
    public sealed class ZonioStateResponse
    {
        public string protocol = "v0";
        public string connectionState = "offline";
        public string syncMode = "offline";
        public bool resyncRequired;
        public string lastEventId = "";
        public int gapCount;
        public string updatedUtc = "";
        public string staleSinceUtc = "";
        public string dashboardUrl = "https://localhost:3000/home.html";
        public string runId = "";
        public string mode = "";
        public string runtimeVersion = "";
        public string fwBuildSha = "";
        public string scenarioId = "";
        public string scenarioHash = "";
        public string seed = "";
        public string configHash = "";
        public string inputDatasetHash = "";
        public double simTimeSec = -1.0;
        public long simTick;
        public double pwmPct;
        public double measuredLux;
        public double canopyTempC;
        public double ambientTempC;
        public string safetyMode = "";
        public string sampleQuality = "stale";
        public int warnCount;
        public int errorCount;
        public string verdict = "INCONCLUSIVE";
        public string labActivityState = "idle";
        public string activeTicketId = "";
        public string pendingDecisionSummary = "";
    }

    [Serializable]
    public sealed class ZonioSeriesPoint
    {
        public long seq;
        public string tsWall = "";
        public double simTimeSec = -1.0;
        public double pwmPct;
        public double measuredLux;
        public double canopyTempC;
        public string quality = "ok";
    }

    [Serializable]
    public sealed class ZonioSeriesResponse
    {
        public string protocol = "v0";
        public string runId = "";
        public bool resetSeries;
        public ZonioSeriesPoint[] points = Array.Empty<ZonioSeriesPoint>();
    }

    [Serializable]
    public sealed class ZonioRunSummary
    {
        public string runId = "";
        public string scenarioId = "";
        public string profileId = "";
        public string verdict = "";
        public double durationSec;
        public int observations;
        public string baselineRunId = "";
        public string candidateRunId = "";
        public string evidencePath = "";
    }

    [Serializable]
    public sealed class ZonioRunsResponse
    {
        public string protocol = "v0";
        public string currentRunId = "";
        public ZonioRunSummary[] runs = Array.Empty<ZonioRunSummary>();
    }

    [Serializable]
    public sealed class ZonioStateEventMessage
    {
        public string protocol = "v0";
        public string type = "zonio-state";
        public ZonioStateResponse state = new ZonioStateResponse();
    }

    /// <summary>
    /// Pre-allocated fixed-capacity circular buffer of ZonioSeriesPoint (0 runtime allocations).
    /// </summary>
    public sealed class ZonioRingBuffer
    {
        public const int Capacity = 600;
        readonly ZonioSeriesPoint[] _slots;
        int _head;
        int _count;

        public ZonioRingBuffer()
        {
            _slots = new ZonioSeriesPoint[Capacity];
            for (int i = 0; i < Capacity; i++) _slots[i] = new ZonioSeriesPoint();
        }

        public int Count => _count;

        public void Clear()
        {
            _head = 0;
            _count = 0;
        }

        public void PushCopy(ZonioSeriesPoint src)
        {
            if (src == null) return;
            int idx = (_head + _count) % Capacity;
            if (_count == Capacity)
            {
                _head = (_head + 1) % Capacity;
            }
            else
            {
                _count++;
            }
            var dst = _slots[idx];
            dst.seq = src.seq;
            dst.tsWall = src.tsWall ?? "";
            dst.simTimeSec = src.simTimeSec;
            dst.pwmPct = src.pwmPct;
            dst.measuredLux = src.measuredLux;
            dst.canopyTempC = src.canopyTempC;
            dst.quality = src.quality ?? "ok";
        }

        public ZonioSeriesPoint GetAt(int logicalIndex)
        {
            if (logicalIndex < 0 || logicalIndex >= _count) return null;
            return _slots[(_head + logicalIndex) % Capacity];
        }
    }
}
