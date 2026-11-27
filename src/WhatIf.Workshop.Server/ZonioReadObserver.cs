using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WhatIf.Workshop.Server;

public interface IZonioObserver : IAsyncDisposable
{
    event Action<ZonioStateResponse>? StateChanged;

    Task StartAsync(CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
    ZonioStateResponse GetState();
    ZonioSeriesResponse GetSeries(long sinceSeq = 0, int maxPoints = 600);
    ZonioRunsResponse GetRuns();
}

public sealed class ZonioObserverOptions
{
    public const string DefaultUpstreamUrl = "http://127.0.0.1:4174";
    public const string DefaultUpstreamPathPrefix = "/ai/v1";
    public const string DefaultUpstreamTokenEnvName = "ZONIO_UPSTREAM_TOKEN";
    public const string DefaultDashboardUrl = "https://localhost:3000/home.html";
    public const int DefaultPollIntervalMs = 1000;
    public const int DefaultRequestTimeoutMs = 2000;

    public string UpstreamUrl { get; set; } = DefaultUpstreamUrl;
    public string UpstreamPathPrefix { get; set; } = DefaultUpstreamPathPrefix;
    public string? UpstreamBearerToken { get; set; }
    public string? RunsRoot { get; set; }
    public int PollIntervalMs { get; set; } = DefaultPollIntervalMs;
    public string? PoolStatusPath { get; set; }
    public string? SupervisorAlarmsPath { get; set; }
    public string? SupervisorStatePath { get; set; }
    public string DashboardUrl { get; set; } = DefaultDashboardUrl;
    public int RequestTimeoutMs { get; set; } = DefaultRequestTimeoutMs;
}

public sealed class ZonioReadObserver : IZonioObserver
{
    public const string RoleName = "zonio-observer";
    public const string DefaultImplementation = "http-read-v1";
    private const int MaxSeriesCapacity = 20000;
    private const int MaxEventBatchLimit = 500;
    private static readonly Regex EventIdRegex = new(@"^evt_(\d+)$", RegexOptions.Compiled);

    private readonly ZonioObserverOptions _options;
    private readonly HttpClient _http;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private readonly List<ZonioSeriesPoint> _series = new();
    private readonly Dictionary<string, ZonioRunSummary> _runsById = new(StringComparer.Ordinal);
    private readonly List<string> _runOrder = new();

    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private int _disposed;

    private string? _knownRunId;
    private long _lastSeq;
    private string? _lastEventId;
    private string? _lastEtag;
    private ZonioStateResponse _state;
    private string _lastBroadcastFingerprint = "";

    public event Action<ZonioStateResponse>? StateChanged;
    internal Func<ZonioPollObservation, CancellationToken, Task>? PollObservedAsync;

    public sealed class ZonioPollObservation
    {
        public string RunId = "";
        public bool IsNewRun;
        public bool CursorEvicted;
        public string? SnapshotJson;
        public string? EventsJson;
        public bool UpstreamOffline;
    }

    public ZonioReadObserver(ZonioObserverOptions? options = null, IClock? clock = null)
    {
        _options = options ?? new ZonioObserverOptions();
        _clock = clock ?? new SystemUtcClock();

        string validatedDashboardUrl = ValidateDashboardUrl(_options.DashboardUrl);

        int timeoutMs = Math.Max(200, _options.RequestTimeoutMs);
        _http = new HttpClient
        {
            Timeout = TimeSpan.FromMilliseconds(timeoutMs)
        };
        if (!string.IsNullOrWhiteSpace(_options.UpstreamBearerToken))
        {
            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _options.UpstreamBearerToken.Trim());
        }

        _state = new ZonioStateResponse
        {
            protocol = WorkshopProtocol.Version,
            connectionState = "offline",
            syncMode = "offline",
            dashboardUrl = validatedDashboardUrl,
            sampleQuality = "stale",
            verdict = "INCONCLUSIVE",
            labActivityState = "idle"
        };
    }

    public static string ValidateDashboardUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return ZonioObserverOptions.DefaultDashboardUrl;
        }

        string trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Zonio DashboardUrl must be an absolute https:// URI (got '{trimmed}').", nameof(rawUrl));
        }

        return trimmed.TrimEnd('/');
    }

    public static string NormalizePathPrefix(string? prefix)
    {
        if (prefix == null)
        {
            return ZonioObserverOptions.DefaultUpstreamPathPrefix;
        }

        string trimmed = prefix.Trim().TrimEnd('/');
        if (trimmed.Length == 0)
        {
            return "";
        }

        return trimmed.StartsWith('/') ? trimmed : "/" + trimmed;
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        if (_pollTask != null)
        {
            return Task.CompletedTask;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _pollTask = Task.Run(() => RunPollLoopAsync(_cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_cts != null)
        {
            _cts.Cancel();
        }

        if (_pollTask != null)
        {
            try
            {
                await _pollTask;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopAsync();
        _cts?.Dispose();
        _http.Dispose();
    }

    public ZonioStateResponse GetState()
    {
        lock (_gate)
        {
            return CloneState(_state);
        }
    }

    public ZonioSeriesResponse GetSeries(long sinceSeq = 0, int maxPoints = 600)
    {
        int clampedMax = Math.Clamp(maxPoints <= 0 ? 600 : maxPoints, 1, 2000);
        lock (_gate)
        {
            bool resetSeries = string.Equals(_state.syncMode, "new_run", StringComparison.Ordinal);
            List<ZonioSeriesPoint> selected;

            if (sinceSeq > 0 && sinceSeq > _lastSeq)
            {
                resetSeries = true;
                selected = TakeTail(_series, clampedMax);
            }
            else if (sinceSeq > 0)
            {
                selected = new List<ZonioSeriesPoint>();
                for (int i = 0; i < _series.Count; i++)
                {
                    if (_series[i].seq > sinceSeq)
                    {
                        selected.Add(ClonePoint(_series[i]));
                    }
                }
                if (selected.Count > clampedMax)
                {
                    selected = selected.GetRange(selected.Count - clampedMax, clampedMax);
                }
            }
            else
            {
                selected = TakeTail(_series, clampedMax);
            }

            return new ZonioSeriesResponse
            {
                protocol = WorkshopProtocol.Version,
                runId = _state.runId,
                resetSeries = resetSeries,
                points = selected.ToArray()
            };
        }
    }

    public ZonioRunsResponse GetRuns()
    {
        lock (_gate)
        {
            var list = new ZonioRunSummary[_runOrder.Count];
            for (int i = 0; i < _runOrder.Count; i++)
            {
                list[i] = CloneRun(_runsById[_runOrder[i]]);
            }

            return new ZonioRunsResponse
            {
                protocol = WorkshopProtocol.Version,
                currentRunId = _knownRunId ?? "",
                runs = list
            };
        }
    }

    internal async Task PollOnceAsync(CancellationToken ct = default)
    {
        string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
        string baseUrl = (_options.UpstreamUrl ?? ZonioObserverOptions.DefaultUpstreamUrl).TrimEnd('/');
        string prefix = NormalizePathPrefix(_options.UpstreamPathPrefix);
        string apiBase = baseUrl + prefix;

        JsonDocument? healthDoc = await TryGetJsonAsync($"{apiBase}/health", ct);
        if (healthDoc == null)
        {
            HandleUpstreamUnavailable(nowUtc);
            return;
        }

        using (healthDoc)
        {
            JsonElement root = healthDoc.RootElement;
            bool healthOk = TryGetBool(root, "ok", out bool okVal) && okVal;
            string runId = ExtractRunId(root);
            string runState = ExtractRunState(root);
            string mode = GetString(root, "mode");
            string scenarioId = GetString(root, "scenarioId");
            string profileId = GetString(root, "profileId");
            double durationSec = TryGetDouble(root, "durationSec", out double dur) ? dur : 0.0;
            int observations = TryGetInt(root, "observations", out int obs) ? obs : 0;
            string fwBuildSha = ExtractGitSha(root);
            int healthWarnCount = ExtractHealthProblemCount(root);

            if (string.IsNullOrWhiteSpace(runId))
            {
                HandleUpstreamUnavailable(nowUtc);
                return;
            }

            bool isNewRun = !string.Equals(runId, _knownRunId, StringComparison.Ordinal);
            bool initialConnect = _knownRunId == null;
            string? observedSnapJson = null;
            string? observedEventsJson = null;
            bool observedCursorEvicted = false;

            if (isNewRun)
            {
                if (!initialConnect && !string.IsNullOrWhiteSpace(_knownRunId))
                {
                    CloseCurrentRunIntoHistory(_knownRunId!);
                }

                JsonDocument? snapDoc = await TryGetJsonAsync($"{apiBase}/snapshot", ct);
                JsonDocument? sumDoc = await TryGetJsonAsync($"{apiBase}/summary", ct);
                JsonDocument? evtDoc = await TryGetJsonAsync($"{apiBase}/events?limit={MaxEventBatchLimit}", ct);

                if (snapDoc != null)
                {
                    observedSnapJson = snapDoc.RootElement.GetRawText();
                }
                if (evtDoc != null)
                {
                    observedEventsJson = evtDoc.RootElement.GetRawText();
                }

                lock (_gate)
                {
                    _series.Clear();
                    _knownRunId = runId;
                    _lastSeq = 0;
                    _lastEventId = null;
                    _lastEtag = null;

                    _state.runId = runId;
                    _state.mode = mode;
                    _state.scenarioId = scenarioId;
                    _state.fwBuildSha = fwBuildSha;
                    _state.connectionState = "live";
                    _state.syncMode = "new_run";
                    _state.resyncRequired = false;
                    _state.staleSinceUtc = "";
                    _state.updatedUtc = nowUtc;
                    _state.warnCount = healthWarnCount;

                    if (snapDoc != null)
                    {
                        ApplySnapshotLocked(snapDoc.RootElement);
                    }
                    if (sumDoc != null)
                    {
                        ApplySummaryLocked(sumDoc.RootElement);
                    }
                    if (evtDoc != null)
                    {
                        ApplyInitialEventsLocked(evtDoc.RootElement, nowUtc);
                    }

                    EnsureRunEntryLocked(runId, scenarioId, profileId, _state.verdict, durationSec, observations, "");
                    UpdateLabActivityLocked(healthOk, runState, observations, eventsAdded: true, upstreamOnline: true);
                }

                snapDoc?.Dispose();
                sumDoc?.Dispose();
                evtDoc?.Dispose();
            }
            else
            {
                string eventsUrl = string.IsNullOrWhiteSpace(_lastEventId)
                    ? $"{apiBase}/events?limit={MaxEventBatchLimit}"
                    : $"{apiBase}/events?since={Uri.EscapeDataString(_lastEventId)}&limit={MaxEventBatchLimit}";

                using JsonDocument? evtDoc = await TryGetJsonAsync(eventsUrl, ct);
                if (evtDoc == null)
                {
                    HandleUpstreamUnavailable(nowUtc);
                    return;
                }

                List<ParsedEvent> parsedEvents = ParseEvents(evtDoc.RootElement);
                bool cursorEvicted = false;
                bool batchNonContiguous = false;
                long expectedNext = _lastSeq + 1;

                if (parsedEvents.Count > 0)
                {
                    if (parsedEvents[0].Seq != expectedNext)
                    {
                        cursorEvicted = true;
                    }
                    else
                    {
                        for (int i = 1; i < parsedEvents.Count; i++)
                        {
                            if (parsedEvents[i].Seq != parsedEvents[i - 1].Seq + 1)
                            {
                                batchNonContiguous = true;
                                break;
                            }
                        }
                    }
                }

                if (cursorEvicted || batchNonContiguous)
                {
                    observedCursorEvicted = true;
                    using JsonDocument? fullSnap = await TryGetJsonAsync($"{apiBase}/snapshot", ct);
                    using JsonDocument? fullSum = await TryGetJsonAsync($"{apiBase}/summary", ct);
                    if (fullSnap != null)
                    {
                        observedSnapJson = fullSnap.RootElement.GetRawText();
                    }
                    observedEventsJson = evtDoc.RootElement.GetRawText();

                    lock (_gate)
                    {
                        _state.gapCount++;
                        _state.resyncRequired = true;
                        _state.connectionState = "live";
                        _state.syncMode = "cursor_evicted";
                        _state.staleSinceUtc = "";
                        _state.updatedUtc = nowUtc;
                        _state.sampleQuality = "gap";

                        long gapSeq = _lastSeq + 1;
                        AppendSeriesPointLocked(new ZonioSeriesPoint
                        {
                            seq = gapSeq,
                            tsWall = nowUtc,
                            simTimeSec = _state.simTimeSec,
                            pwmPct = _state.pwmPct,
                            measuredLux = _state.measuredLux,
                            canopyTempC = _state.canopyTempC,
                            quality = "gap"
                        });

                        if (fullSnap != null)
                        {
                            ApplySnapshotLocked(fullSnap.RootElement);
                        }
                        if (fullSum != null)
                        {
                            ApplySummaryLocked(fullSum.RootElement);
                        }

                        AppendParsedEventsLocked(parsedEvents, nowUtc, keepGapQualityOnState: true);
                        EnsureRunEntryLocked(runId, _state.scenarioId, profileId, _state.verdict, durationSec, observations, "");
                        UpdateLabActivityLocked(healthOk, runState, observations, parsedEvents.Count > 0, upstreamOnline: true);
                    }
                }
                else
                {
                    string snapUrl = string.IsNullOrWhiteSpace(_lastEtag)
                        ? $"{apiBase}/snapshot?etag="
                        : $"{apiBase}/snapshot?etag={Uri.EscapeDataString(_lastEtag)}";
                    using JsonDocument? snapDoc = await TryGetJsonAsync(snapUrl, ct);
                    if (snapDoc != null
                        && !(snapDoc.RootElement.TryGetProperty("changed", out JsonElement chEl) && chEl.ValueKind == JsonValueKind.False))
                    {
                        observedSnapJson = snapDoc.RootElement.GetRawText();
                    }
                    observedEventsJson = evtDoc.RootElement.GetRawText();

                    lock (_gate)
                    {
                        _state.connectionState = "live";
                        _state.syncMode = "contiguous";
                        _state.resyncRequired = false;
                        _state.staleSinceUtc = "";
                        _state.updatedUtc = nowUtc;
                        if (!string.IsNullOrWhiteSpace(mode))
                        {
                            _state.mode = mode;
                        }
                        if (!string.IsNullOrWhiteSpace(scenarioId))
                        {
                            _state.scenarioId = scenarioId;
                        }
                        if (!string.IsNullOrWhiteSpace(fwBuildSha))
                        {
                            _state.fwBuildSha = fwBuildSha;
                        }

                        if (snapDoc != null)
                        {
                            ApplySnapshotLocked(snapDoc.RootElement);
                        }

                        AppendParsedEventsLocked(parsedEvents, nowUtc, keepGapQualityOnState: false);
                        if (parsedEvents.Count == 0 && _state.sampleQuality == "gap")
                        {
                            _state.sampleQuality = "ok";
                        }

                        EnsureRunEntryLocked(runId, _state.scenarioId, profileId, _state.verdict, durationSec, observations, "");
                        UpdateLabActivityLocked(healthOk, runState, observations, parsedEvents.Count > 0, upstreamOnline: true);
                    }
                }
            }

            if (PollObservedAsync != null)
            {
                await PollObservedAsync(new ZonioPollObservation
                {
                    RunId = runId,
                    IsNewRun = isNewRun,
                    CursorEvicted = observedCursorEvicted,
                    SnapshotJson = observedSnapJson,
                    EventsJson = observedEventsJson,
                    UpstreamOffline = false
                }, ct);
            }
        }

        NotifyIfStateChanged();
    }

    private void HandleUpstreamUnavailable(string nowUtc)
    {
        if (!string.IsNullOrWhiteSpace(_knownRunId) && !string.IsNullOrWhiteSpace(_options.RunsRoot))
        {
            string reportPath = Path.Combine(_options.RunsRoot, _knownRunId, "report.json");
            if (File.Exists(reportPath) && TryApplyArchiveReport(_knownRunId!, reportPath, nowUtc))
            {
                NotifyIfStateChanged();
                return;
            }
        }

        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(_state.staleSinceUtc))
            {
                _state.staleSinceUtc = nowUtc;
            }
            _state.connectionState = "offline";
            _state.syncMode = "offline";
            _state.sampleQuality = "stale";
            _state.updatedUtc = nowUtc;
            UpdateLabActivityLocked(healthOk: false, runState: "", observations: 0, eventsAdded: false, upstreamOnline: false);
        }

        NotifyIfStateChanged();
        if (PollObservedAsync != null)
        {
            _ = Task.Run(() => PollObservedAsync(new ZonioPollObservation
            {
                RunId = _knownRunId ?? "",
                UpstreamOffline = true
            }, CancellationToken.None));
        }
    }

    private bool TryApplyArchiveReport(string runId, string reportPath, string nowUtc)
    {
        try
        {
            string json = File.ReadAllText(reportPath, Encoding.UTF8);
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            string verdict = GetString(root, "verdict");
            if (string.IsNullOrWhiteSpace(verdict))
            {
                verdict = "INCONCLUSIVE";
            }
            string scenarioId = GetString(root, "scenarioId");
            string profileId = GetString(root, "profileId");
            double durationSec = TryGetDouble(root, "durationSec", out double dur) ? dur : 0.0;
            int observations = TryGetInt(root, "observations", out int obs) ? obs : 0;
            string baselineRunId = "";
            string candidateRunId = "";
            if (root.TryGetProperty("referenceComparison", out JsonElement refComp) && refComp.ValueKind == JsonValueKind.Object)
            {
                baselineRunId = GetString(refComp, "baselineRunId");
                candidateRunId = GetString(refComp, "candidateRunId");
            }

            lock (_gate)
            {
                _state.runId = runId;
                _state.connectionState = "archived";
                _state.syncMode = "archive";
                _state.resyncRequired = false;
                _state.staleSinceUtc = "";
                _state.updatedUtc = nowUtc;
                _state.verdict = verdict;
                if (!string.IsNullOrWhiteSpace(scenarioId))
                {
                    _state.scenarioId = scenarioId;
                }
                _state.sampleQuality = "ok";

                if (root.TryGetProperty("metrics", out JsonElement metrics) && metrics.ValueKind == JsonValueKind.Object)
                {
                    ApplyTelemetryFieldsLocked(metrics);
                }

                EnsureRunEntryLocked(runId, _state.scenarioId, profileId, verdict, durationSec, observations, reportPath, baselineRunId, candidateRunId);
                UpdateLabActivityLocked(healthOk: false, runState: "archived", observations: observations, eventsAdded: false, upstreamOnline: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void ApplySnapshotLocked(JsonElement root)
    {
        JsonElement snap = root;
        if (root.TryGetProperty("etag", out JsonElement etagEl) && etagEl.ValueKind == JsonValueKind.String)
        {
            _lastEtag = etagEl.GetString();
        }
        if (root.TryGetProperty("changed", out JsonElement changedEl) && changedEl.ValueKind == JsonValueKind.False)
        {
            return;
        }
        if (root.TryGetProperty("snapshot", out JsonElement innerSnap) && innerSnap.ValueKind == JsonValueKind.Object)
        {
            snap = innerSnap;
        }

        string scenarioId = GetString(snap, "scenarioId");
        if (!string.IsNullOrWhiteSpace(scenarioId))
        {
            _state.scenarioId = scenarioId;
        }
        string scenarioHash = GetString(snap, "scenarioHash");
        if (!string.IsNullOrWhiteSpace(scenarioHash))
        {
            _state.scenarioHash = scenarioHash;
        }
        string seed = GetString(snap, "seed");
        if (!string.IsNullOrWhiteSpace(seed))
        {
            _state.seed = seed;
        }
        string configHash = GetString(snap, "configHash");
        if (!string.IsNullOrWhiteSpace(configHash))
        {
            _state.configHash = configHash;
        }
        string inputHash = GetString(snap, "inputDatasetHash");
        if (!string.IsNullOrWhiteSpace(inputHash))
        {
            _state.inputDatasetHash = inputHash;
        }
        string runtimeVersion = GetString(snap, "runtimeVersion");
        if (!string.IsNullOrWhiteSpace(runtimeVersion))
        {
            _state.runtimeVersion = runtimeVersion;
        }
        string verdict = GetString(snap, "verdict");
        if (!string.IsNullOrWhiteSpace(verdict))
        {
            _state.verdict = verdict;
        }

        if (snap.TryGetProperty("run", out JsonElement runEl) && runEl.ValueKind == JsonValueKind.Object)
        {
            string runVerdict = GetString(runEl, "verdict");
            if (!string.IsNullOrWhiteSpace(runVerdict))
            {
                _state.verdict = runVerdict;
            }
            else if (string.Equals(GetString(runEl, "state"), "running", StringComparison.OrdinalIgnoreCase))
            {
                _state.verdict = "RUNNING";
            }
        }

        string gitSha = ExtractGitSha(snap);
        if (!string.IsNullOrWhiteSpace(gitSha))
        {
            _state.fwBuildSha = gitSha;
        }

        if (snap.TryGetProperty("latestSafety", out JsonElement safetyEl) && safetyEl.ValueKind == JsonValueKind.Object)
        {
            string sm = GetString(safetyEl, "safetyMode");
            if (string.IsNullOrWhiteSpace(sm))
            {
                sm = GetString(safetyEl, "mode");
            }
            if (!string.IsNullOrWhiteSpace(sm))
            {
                _state.safetyMode = sm;
            }
        }

        if (snap.TryGetProperty("latestFirmware", out JsonElement fwEl) && fwEl.ValueKind == JsonValueKind.Object)
        {
            ApplyTelemetryFieldsLocked(fwEl);
        }
        if (snap.TryGetProperty("oracle", out JsonElement oracleEl) && oracleEl.ValueKind == JsonValueKind.Object)
        {
            ApplyTelemetryFieldsLocked(oracleEl);
        }
        ApplyTelemetryFieldsLocked(snap);
    }

    private void ApplyTelemetryFieldsLocked(JsonElement el)
    {
        if (TryGetDouble(el, "simTimeSec", out double simT))
        {
            _state.simTimeSec = simT;
        }
        if (TryGetLong(el, "simTick", out long tick))
        {
            _state.simTick = tick;
        }
        if (TryGetDouble(el, "pwmPct", out double pwm) || TryGetDouble(el, "lightPct", out pwm))
        {
            _state.pwmPct = pwm;
        }
        if (TryGetDouble(el, "measuredLux", out double lux) || TryGetDouble(el, "lux", out lux))
        {
            _state.measuredLux = lux;
        }
        if (TryGetDouble(el, "canopyTempC", out double canopy))
        {
            _state.canopyTempC = canopy;
        }
        if (TryGetDouble(el, "ambientTempC", out double ambient))
        {
            _state.ambientTempC = ambient;
        }
        string sm = GetString(el, "safetyMode");
        if (!string.IsNullOrWhiteSpace(sm))
        {
            _state.safetyMode = sm;
        }
    }

    private void ApplySummaryLocked(JsonElement sumEl)
    {
        if (sumEl.TryGetProperty("counts", out JsonElement countsEl)
            && countsEl.TryGetProperty("bySeverity", out JsonElement bySev)
            && bySev.ValueKind == JsonValueKind.Object)
        {
            if (TryGetInt(bySev, "warn", out int wc))
            {
                _state.warnCount = wc;
            }
            if (TryGetInt(bySev, "error", out int ec))
            {
                _state.errorCount = ec;
            }
        }
    }

    private void ApplyInitialEventsLocked(JsonElement evtRoot, string nowUtc)
    {
        List<ParsedEvent> events = ParseEvents(evtRoot);
        AppendParsedEventsLocked(events, nowUtc, keepGapQualityOnState: false);
    }

    private void AppendParsedEventsLocked(List<ParsedEvent> events, string nowUtc, bool keepGapQualityOnState)
    {
        for (int i = 0; i < events.Count; i++)
        {
            ParsedEvent evt = events[i];
            _lastSeq = evt.Seq;
            _lastEventId = evt.EventId;
            _state.lastEventId = evt.EventId;

            if (evt.HasSimTimeSec)
            {
                _state.simTimeSec = evt.SimTimeSec;
            }
            if (evt.HasPwmPct)
            {
                _state.pwmPct = evt.PwmPct;
            }
            if (evt.HasMeasuredLux)
            {
                _state.measuredLux = evt.MeasuredLux;
            }
            if (evt.HasCanopyTempC)
            {
                _state.canopyTempC = evt.CanopyTempC;
            }
            if (evt.HasAmbientTempC)
            {
                _state.ambientTempC = evt.AmbientTempC;
            }

            if (string.Equals(evt.Severity, "warn", StringComparison.OrdinalIgnoreCase))
            {
                _state.warnCount++;
            }
            else if (string.Equals(evt.Severity, "error", StringComparison.OrdinalIgnoreCase))
            {
                _state.errorCount++;
            }

            AppendSeriesPointLocked(new ZonioSeriesPoint
            {
                seq = evt.Seq,
                tsWall = string.IsNullOrWhiteSpace(evt.TsWall) ? nowUtc : evt.TsWall,
                simTimeSec = evt.HasSimTimeSec ? evt.SimTimeSec : _state.simTimeSec,
                pwmPct = evt.HasPwmPct ? evt.PwmPct : _state.pwmPct,
                measuredLux = evt.HasMeasuredLux ? evt.MeasuredLux : _state.measuredLux,
                canopyTempC = evt.HasCanopyTempC ? evt.CanopyTempC : _state.canopyTempC,
                quality = string.Equals(evt.Severity, "error", StringComparison.OrdinalIgnoreCase) ? "fault" : "ok"
            });

            if (!keepGapQualityOnState)
            {
                _state.sampleQuality = string.Equals(evt.Severity, "error", StringComparison.OrdinalIgnoreCase) ? "fault" : "ok";
            }
        }
    }

    private void AppendSeriesPointLocked(ZonioSeriesPoint point)
    {
        if (_series.Count >= MaxSeriesCapacity)
        {
            _series.RemoveAt(0);
        }
        _series.Add(point);
    }

    private void CloseCurrentRunIntoHistory(string previousRunId)
    {
        lock (_gate)
        {
            if (_runsById.TryGetValue(previousRunId, out ZonioRunSummary? summary))
            {
                if (string.IsNullOrWhiteSpace(summary.verdict) || summary.verdict == "RUNNING")
                {
                    summary.verdict = _state.verdict;
                }
            }
        }
    }

    private void EnsureRunEntryLocked(
        string runId,
        string scenarioId,
        string profileId,
        string verdict,
        double durationSec,
        int observations,
        string evidencePath,
        string baselineRunId = "",
        string candidateRunId = "")
    {
        if (!_runsById.TryGetValue(runId, out ZonioRunSummary? summary))
        {
            summary = new ZonioRunSummary { runId = runId };
            _runsById[runId] = summary;
            _runOrder.Add(runId);
        }

        if (!string.IsNullOrWhiteSpace(scenarioId))
        {
            summary.scenarioId = scenarioId;
        }
        if (!string.IsNullOrWhiteSpace(profileId))
        {
            summary.profileId = profileId;
        }
        if (!string.IsNullOrWhiteSpace(verdict))
        {
            summary.verdict = verdict;
        }
        if (durationSec > 0)
        {
            summary.durationSec = durationSec;
        }
        if (observations > 0)
        {
            summary.observations = observations;
        }
        if (!string.IsNullOrWhiteSpace(evidencePath))
        {
            summary.evidencePath = evidencePath;
        }
        if (!string.IsNullOrWhiteSpace(baselineRunId))
        {
            summary.baselineRunId = baselineRunId;
        }
        if (!string.IsNullOrWhiteSpace(candidateRunId))
        {
            summary.candidateRunId = candidateRunId;
        }
    }

    private void UpdateLabActivityLocked(bool healthOk, string runState, int observations, bool eventsAdded, bool upstreamOnline)
    {
        (bool waitingUser, string pendingSummary) = ReadWaitingAlarm();
        string activeTicket = ReadActiveTicketId();
        _state.activeTicketId = activeTicket;
        _state.pendingDecisionSummary = pendingSummary;

        if (waitingUser)
        {
            _state.labActivityState = "waiting_user";
            return;
        }

        if (upstreamOnline && healthOk && (observations > 0 || eventsAdded))
        {
            _state.labActivityState = "measuring";
            return;
        }

        if ((upstreamOnline && healthOk) || HasAliveSupervisorWorker())
        {
            _state.labActivityState = "process_alive";
            return;
        }

        if (!upstreamOnline && !string.IsNullOrWhiteSpace(_knownRunId))
        {
            _state.labActivityState = "offline";
            return;
        }

        if (!string.IsNullOrWhiteSpace(activeTicket))
        {
            _state.labActivityState = "ticket_claimed";
            return;
        }

        _state.labActivityState = "idle";
    }

    private (bool Waiting, string Summary) ReadWaitingAlarm()
    {
        string? path = _options.SupervisorAlarmsPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return (false, "");
        }

        try
        {
            bool waiting = false;
            string summary = "";
            foreach (string line in File.ReadLines(path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;
                string alarm = GetString(root, "alarm");
                bool resolved = TryGetBool(root, "resolved", out bool res) && res;
                if (string.Equals(alarm, "wait", StringComparison.OrdinalIgnoreCase) && !resolved)
                {
                    waiting = true;
                    summary = GetString(root, "summary");
                    if (string.IsNullOrWhiteSpace(summary))
                    {
                        summary = GetString(root, "message");
                    }
                }
                else if (resolved || string.Equals(alarm, "done", StringComparison.OrdinalIgnoreCase))
                {
                    waiting = false;
                    summary = "";
                }
            }
            return (waiting, summary);
        }
        catch
        {
            return (false, "");
        }
    }

    private string ReadActiveTicketId()
    {
        string? path = _options.PoolStatusPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return "";
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("tasks", out JsonElement tasks) || tasks.ValueKind != JsonValueKind.Array)
            {
                return "";
            }
            foreach (JsonElement task in tasks.EnumerateArray())
            {
                string status = GetString(task, "status");
                if (string.Equals(status, "in_progress", StringComparison.OrdinalIgnoreCase))
                {
                    return GetString(task, "id");
                }
            }
            return "";
        }
        catch
        {
            return "";
        }
    }

    private bool HasAliveSupervisorWorker()
    {
        string? path = _options.SupervisorStatePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            using JsonDocument doc = JsonDocument.Parse(json);
            if (TryGetBool(doc.RootElement, "running", out bool r) && r)
            {
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private void NotifyIfStateChanged()
    {
        ZonioStateResponse snapshot;
        string fingerprint;
        lock (_gate)
        {
            snapshot = CloneState(_state);
            fingerprint = $"{snapshot.connectionState}|{snapshot.syncMode}|{snapshot.lastEventId}|{snapshot.gapCount}|{snapshot.runId}|{snapshot.verdict}|{snapshot.labActivityState}|{snapshot.pwmPct:F3}|{snapshot.measuredLux:F3}|{snapshot.canopyTempC:F3}|{snapshot.resyncRequired}";
            if (string.Equals(fingerprint, _lastBroadcastFingerprint, StringComparison.Ordinal))
            {
                return;
            }
            _lastBroadcastFingerprint = fingerprint;
        }

        StateChanged?.Invoke(snapshot);
    }

    private async Task RunPollLoopAsync(CancellationToken ct)
    {
        int intervalMs = Math.Max(25, _options.PollIntervalMs);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(intervalMs));
        try
        {
            await PollOnceAsync(ct);
            while (await timer.WaitForNextTickAsync(ct))
            {
                await PollOnceAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<JsonDocument?> TryGetJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }
            string json = await resp.Content.ReadAsStringAsync(ct);
            return JsonDocument.Parse(json);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private sealed class ParsedEvent
    {
        public string EventId = "";
        public long Seq;
        public string TsWall = "";
        public string Severity = "";
        public bool HasSimTimeSec;
        public double SimTimeSec;
        public bool HasPwmPct;
        public double PwmPct;
        public bool HasMeasuredLux;
        public double MeasuredLux;
        public bool HasCanopyTempC;
        public double CanopyTempC;
        public bool HasAmbientTempC;
        public double AmbientTempC;
    }

    private static List<ParsedEvent> ParseEvents(JsonElement root)
    {
        var list = new List<ParsedEvent>();
        if (!root.TryGetProperty("events", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (JsonElement item in arr.EnumerateArray())
        {
            string eventId = GetString(item, "eventId");
            Match m = EventIdRegex.Match(eventId);
            if (!m.Success || !long.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seq))
            {
                continue;
            }

            var parsed = new ParsedEvent
            {
                EventId = eventId,
                Seq = seq,
                TsWall = GetString(item, "tsWall"),
                Severity = GetString(item, "severity")
            };

            ExtractEventTelemetry(item, parsed);
            if (item.TryGetProperty("data", out JsonElement dataEl) && dataEl.ValueKind == JsonValueKind.Object)
            {
                ExtractEventTelemetry(dataEl, parsed);
            }
            if (item.TryGetProperty("payload", out JsonElement payloadEl) && payloadEl.ValueKind == JsonValueKind.Object)
            {
                ExtractEventTelemetry(payloadEl, parsed);
            }

            list.Add(parsed);
        }

        return list;
    }

    private static void ExtractEventTelemetry(JsonElement el, ParsedEvent parsed)
    {
        if (TryGetDouble(el, "simTimeSec", out double st))
        {
            parsed.HasSimTimeSec = true;
            parsed.SimTimeSec = st;
        }
        if (TryGetDouble(el, "pwmPct", out double pwm) || TryGetDouble(el, "lightPct", out pwm))
        {
            parsed.HasPwmPct = true;
            parsed.PwmPct = pwm;
        }
        if (TryGetDouble(el, "measuredLux", out double lux) || TryGetDouble(el, "lux", out lux))
        {
            parsed.HasMeasuredLux = true;
            parsed.MeasuredLux = lux;
        }
        if (TryGetDouble(el, "canopyTempC", out double canopy))
        {
            parsed.HasCanopyTempC = true;
            parsed.CanopyTempC = canopy;
        }
        if (TryGetDouble(el, "ambientTempC", out double ambient))
        {
            parsed.HasAmbientTempC = true;
            parsed.AmbientTempC = ambient;
        }
    }

    private static string ExtractRunId(JsonElement healthRoot)
    {
        if (healthRoot.TryGetProperty("run", out JsonElement runEl) && runEl.ValueKind == JsonValueKind.Object)
        {
            string nested = GetString(runEl, "runId");
            if (!string.IsNullOrWhiteSpace(nested))
            {
                return nested;
            }
        }
        return GetString(healthRoot, "runId");
    }

    private static string ExtractRunState(JsonElement healthRoot)
    {
        if (healthRoot.TryGetProperty("run", out JsonElement runEl) && runEl.ValueKind == JsonValueKind.Object)
        {
            return GetString(runEl, "state");
        }
        return "";
    }

    private static string ExtractGitSha(JsonElement root)
    {
        string direct = GetString(root, "fwBuildSha");
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }
        if (root.TryGetProperty("git", out JsonElement gitEl) && gitEl.ValueKind == JsonValueKind.Object)
        {
            string sha = GetString(gitEl, "sha");
            if (!string.IsNullOrWhiteSpace(sha))
            {
                return sha;
            }
            return GetString(gitEl, "commit");
        }
        return "";
    }

    private static int ExtractHealthProblemCount(JsonElement root)
    {
        if (root.TryGetProperty("problems", out JsonElement probs)
            && probs.ValueKind == JsonValueKind.Object
            && TryGetInt(probs, "total", out int total))
        {
            return total;
        }
        return 0;
    }

    private static string GetString(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String)
        {
            return val.GetString() ?? "";
        }
        return "";
    }

    private static bool TryGetBool(JsonElement el, string prop, out bool value)
    {
        if (el.TryGetProperty(prop, out JsonElement val) && (val.ValueKind == JsonValueKind.True || val.ValueKind == JsonValueKind.False))
        {
            value = val.GetBoolean();
            return true;
        }
        value = false;
        return false;
    }

    private static bool TryGetInt(JsonElement el, string prop, out int value)
    {
        if (el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out value))
        {
            return true;
        }
        value = 0;
        return false;
    }

    private static bool TryGetLong(JsonElement el, string prop, out long value)
    {
        if (el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt64(out value))
        {
            return true;
        }
        value = 0;
        return false;
    }

    private static bool TryGetDouble(JsonElement el, string prop, out double value)
    {
        if (el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out value))
        {
            return true;
        }
        value = 0.0;
        return false;
    }

    private static List<ZonioSeriesPoint> TakeTail(List<ZonioSeriesPoint> source, int count)
    {
        int start = Math.Max(0, source.Count - count);
        var result = new List<ZonioSeriesPoint>(source.Count - start);
        for (int i = start; i < source.Count; i++)
        {
            result.Add(ClonePoint(source[i]));
        }
        return result;
    }

    private static ZonioStateResponse CloneState(ZonioStateResponse src) => new()
    {
        protocol = src.protocol,
        connectionState = src.connectionState,
        syncMode = src.syncMode,
        resyncRequired = src.resyncRequired,
        lastEventId = src.lastEventId,
        gapCount = src.gapCount,
        updatedUtc = src.updatedUtc,
        staleSinceUtc = src.staleSinceUtc,
        dashboardUrl = src.dashboardUrl,
        runId = src.runId,
        mode = src.mode,
        runtimeVersion = src.runtimeVersion,
        fwBuildSha = src.fwBuildSha,
        scenarioId = src.scenarioId,
        scenarioHash = src.scenarioHash,
        seed = src.seed,
        configHash = src.configHash,
        inputDatasetHash = src.inputDatasetHash,
        simTimeSec = src.simTimeSec,
        simTick = src.simTick,
        pwmPct = src.pwmPct,
        measuredLux = src.measuredLux,
        canopyTempC = src.canopyTempC,
        ambientTempC = src.ambientTempC,
        safetyMode = src.safetyMode,
        sampleQuality = src.sampleQuality,
        warnCount = src.warnCount,
        errorCount = src.errorCount,
        verdict = src.verdict,
        labActivityState = src.labActivityState,
        activeTicketId = src.activeTicketId,
        pendingDecisionSummary = src.pendingDecisionSummary
    };

    private static ZonioSeriesPoint ClonePoint(ZonioSeriesPoint p) => new()
    {
        seq = p.seq,
        tsWall = p.tsWall,
        simTimeSec = p.simTimeSec,
        pwmPct = p.pwmPct,
        measuredLux = p.measuredLux,
        canopyTempC = p.canopyTempC,
        quality = p.quality
    };

    private static ZonioRunSummary CloneRun(ZonioRunSummary r) => new()
    {
        runId = r.runId,
        scenarioId = r.scenarioId,
        profileId = r.profileId,
        verdict = r.verdict,
        durationSec = r.durationSec,
        observations = r.observations,
        baselineRunId = r.baselineRunId,
        candidateRunId = r.candidateRunId,
        evidencePath = r.evidencePath
    };

    private sealed class SystemUtcClock : IClock
    {
        public string Source => "pc";
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
