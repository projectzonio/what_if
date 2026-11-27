using System;
using System.Collections;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Read-only Reality 1 client (D-019, D-043): consumes WS /v0/events (zonio-state) and polls
    /// GET /v0/zonio/{state,series,runs}. If the server returns 404 (zonio-observer-disabled),
    /// Reality 1 stays disabled and Reality 2 continues unchanged.
    /// </summary>
    public sealed class ZonioWorkshopClient : MonoBehaviour
    {
        public WorkshopClient Client;

        public bool Probed { get; private set; }
        public bool Reality1Enabled { get; private set; }
        public ZonioStateResponse LatestState { get; private set; }
        public ZonioRunsResponse LatestRuns { get; private set; }
        public ZonioRingBuffer Series { get; } = new ZonioRingBuffer();

        public int StateVersion { get; private set; }
        public int SeriesVersion { get; private set; }
        public long LastSampleRecvTicks { get; private set; }
        public double LastDisplayLatencyMs { get; private set; }

        long _lastSeq;
        string _currentRunId = "";
        Coroutine _pollRoutine;

        public void Begin(WorkshopClient client)
        {
            Client = client;
            Client.OnZonioState += HandleWsZonioState;
            if (_pollRoutine == null) _pollRoutine = StartCoroutine(PollLoop());
        }

        void OnDestroy()
        {
            if (Client != null) Client.OnZonioState -= HandleWsZonioState;
        }

        public void RecordDisplayed(long recvTicks)
        {
            if (recvTicks <= 0) return;
            long now = Stopwatch.GetTimestamp();
            LastDisplayLatencyMs = (now - recvTicks) * 1000.0 / Stopwatch.Frequency;
        }

        void HandleWsZonioState(ZonioStateResponse state, long recvTicks)
        {
            if (!Reality1Enabled || state == null) return;
            ApplyState(state, recvTicks);
        }

        void ApplyState(ZonioStateResponse state, long recvTicks)
        {
            if (!string.IsNullOrEmpty(state.runId) && !string.Equals(state.runId, _currentRunId, StringComparison.Ordinal))
            {
                _currentRunId = state.runId;
                _lastSeq = 0;
                Series.Clear();
                SeriesVersion++;
            }
            LatestState = state;
            LastSampleRecvTicks = recvTicks;
            StateVersion++;
        }

        IEnumerator PollLoop()
        {
            // Initial probe: 404 zonio-observer-disabled => Reality 2 only.
            ZonioStateResponse init = null;
            long initStatus = 0;
            string initErr = null;
            yield return Client.Get<ZonioStateResponse>("/v0/zonio/state", r =>
            {
                init = r.Body;
                initStatus = r.Status;
                initErr = r.Error;
            });
            Probed = true;
            if (initStatus == 404 || init == null || initErr != null)
            {
                Reality1Enabled = false;
                Debug.Log("WORKSHOP reality1 disabled (status=" + initStatus + " err=" + (initErr ?? "null") + ")");
                yield break;
            }

            Reality1Enabled = true;
            ApplyState(init, Stopwatch.GetTimestamp());
            Debug.Log("WORKSHOP reality1 enabled runId=" + init.runId + " conn=" + init.connectionState);

            float nextRunsPoll = 0f;
            while (true)
            {
                long recvTicks = Stopwatch.GetTimestamp();
                ZonioStateResponse state = null;
                yield return Client.Get<ZonioStateResponse>("/v0/zonio/state", r => { if (r.Ok) state = r.Body; });
                if (state != null) ApplyState(state, recvTicks);

                ZonioSeriesResponse series = null;
                string seriesPath = "/v0/zonio/series?sinceSeq=" + _lastSeq + "&maxPoints=" + ZonioRingBuffer.Capacity;
                yield return Client.Get<ZonioSeriesResponse>(seriesPath, r => { if (r.Ok) series = r.Body; });
                if (series != null) ApplySeries(series);

                if (Time.unscaledTime >= nextRunsPoll)
                {
                    nextRunsPoll = Time.unscaledTime + 5f;
                    ZonioRunsResponse runs = null;
                    yield return Client.Get<ZonioRunsResponse>("/v0/zonio/runs", r => { if (r.Ok) runs = r.Body; });
                    if (runs != null) LatestRuns = runs;
                }

                yield return new WaitForSecondsRealtime(1.0f);
            }
        }

        void ApplySeries(ZonioSeriesResponse resp)
        {
            bool changed = false;
            if (resp.resetSeries || (!string.IsNullOrEmpty(resp.runId) && !string.Equals(resp.runId, _currentRunId, StringComparison.Ordinal)))
            {
                _currentRunId = resp.runId ?? "";
                _lastSeq = 0;
                Series.Clear();
                changed = true;
            }
            if (resp.points != null && resp.points.Length > 0)
            {
                for (int i = 0; i < resp.points.Length; i++)
                {
                    var pt = resp.points[i];
                    if (pt == null || pt.seq <= _lastSeq) continue;
                    Series.PushCopy(pt);
                    _lastSeq = pt.seq;
                    changed = true;
                }
            }
            if (changed) SeriesVersion++;
        }
    }
}
