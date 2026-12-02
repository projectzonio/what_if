using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WhatIf.Workshop.Server;

internal static class ZonioObserverTests
{
    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        await TestReality2DefaultProfileDisablesZonioObserverAsync(repoRoot, check);
        await TestReality1StateMachineViewerAndWebSocketAsync(repoRoot, check);
        await TestConfigurableUpstreamPrefixAndBearerTokenAsync(repoRoot, check);
        TestCliArgsAndEnvPrecedence(check);
        TestDashboardUrlHttpsValidation(repoRoot, check);
    }

    private static async Task TestReality2DefaultProfileDisablesZonioObserverAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi030-r2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);
        try
        {
            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                SuppressConsoleLogging = true
            });
            await host.StartAsync();

            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

            foreach (string path in new[] { "/v0/zonio/state", "/v0/zonio/series", "/v0/zonio/runs" })
            {
                using HttpResponseMessage resp = await http.GetAsync(baseUrl + path);
                string body = await resp.Content.ReadAsStringAsync();
                using JsonDocument doc = JsonDocument.Parse(body);
                bool ok = resp.StatusCode == HttpStatusCode.NotFound
                    && doc.RootElement.TryGetProperty("protocol", out JsonElement p) && p.GetString() == "v0"
                    && doc.RootElement.TryGetProperty("error", out JsonElement e) && e.GetString() == "zonio-observer-disabled";
                check($"Reality 2 default modules.v0.json disables {path} (404 zonio-observer-disabled)", ok, $"{resp.StatusCode}: {body}");
            }

            await host.StopAsync();
        }
        finally
        {
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestReality1StateMachineViewerAndWebSocketAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempRoot = Path.Combine(repoRoot, "artifacts", "tmp", "wi030-r1-" + Guid.NewGuid().ToString("N"));
        string tempStateDir = Path.Combine(tempRoot, "state");
        string runsRoot = Path.Combine(tempRoot, "runs");
        string alarmsPath = Path.Combine(tempRoot, "alarms.jsonl");
        string poolPath = Path.Combine(tempRoot, "task_pool.json");
        Directory.CreateDirectory(tempStateDir);
        Directory.CreateDirectory(runsRoot);

        File.WriteAllText(poolPath, "{\"tasks\":[{\"id\":\"WI-030\",\"status\":\"in_progress\"}]}", Encoding.UTF8);

        int mockPort = GetFreeTcpPort();
        await using var mockZonio = new MockZonioUpstreamServer(mockPort);
        mockZonio.SetRun("run_001", "running", "PASS", 10);
        mockZonio.SetEvents(
            MakeEvent("evt_1", 1.0, 40.0, 800.0, 22.5),
            MakeEvent("evt_2", 2.0, 42.0, 820.0, 22.7));
        mockZonio.Start();

        try
        {
            string reality1Modules = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json");
            check("data/workshop/modules.reality1.v0.json exists", File.Exists(reality1Modules), reality1Modules);

            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = reality1Modules,
                ZonioUpstreamUrl = mockZonio.BaseUrl,
                ZonioRunsRoot = runsRoot,
                ZonioPollIntervalMs = 50,
                ZonioPoolStatusPath = poolPath,
                ZonioSupervisorAlarmsPath = alarmsPath,
                SuppressConsoleLogging = true
            });
            await host.StartAsync();

            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

            // 1. Connect WebSocket to /v0/events and wait for initial zonio-state
            using var ws = new ClientWebSocket();
            using var wsCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await ws.ConnectAsync(new Uri(baseUrl.Replace("http://", "ws://", StringComparison.Ordinal) + "/v0/events"), wsCts.Token);

            ZonioStateResponse? s1 = await WaitForStateAsync(http, baseUrl, s => s.runId == "run_001" && s.lastEventId == "evt_2", 5000);
            check("Initial NEW_RUN syncs run_001 and evt_2",
                s1 != null && s1.connectionState == "live" && s1.gapCount == 0 && Math.Abs(s1.pwmPct - 42.0) < 0.01,
                s1 == null ? "timeout" : $"conn={s1.connectionState}, sync={s1.syncMode}, last={s1.lastEventId}");

            // 2. CONTIGUOUS: add evt_3
            mockZonio.SetEvents(MakeEvent("evt_3", 3.0, 45.0, 850.0, 23.0));
            ZonioStateResponse? sContig = await WaitForStateAsync(http, baseUrl, s => s.lastEventId == "evt_3" && s.syncMode == "contiguous", 5000);
            check("CONTIGUOUS transition advances evt_3 without gap",
                sContig != null && sContig.connectionState == "live" && sContig.gapCount == 0 && !sContig.resyncRequired,
                sContig == null ? "timeout" : $"sync={sContig.syncMode}, gaps={sContig.gapCount}");

            // Verify WS zonio-state frame arrived
            bool gotZonioWs = false;
            for (int i = 0; i < 10; i++)
            {
                string msg = await ReceiveWsTextAsync(ws, wsCts.Token);
                using JsonDocument wsDoc = JsonDocument.Parse(msg);
                if (wsDoc.RootElement.TryGetProperty("type", out JsonElement t) && t.GetString() == "zonio-state"
                    && wsDoc.RootElement.TryGetProperty("protocol", out JsonElement p) && p.GetString() == "v0")
                {
                    gotZonioWs = true;
                    break;
                }
            }
            check("WS /v0/events emits zonio-state frame with protocol v0", gotZonioWs, "");

            // 3. CURSOR_EVICTED: jump from evt_3 to evt_10
            int snapBeforeEvict = mockZonio.FullSnapshotCount;
            mockZonio.SetEvents(MakeEvent("evt_10", 10.0, 60.0, 1000.0, 24.0));
            ZonioStateResponse? sEvicted = await WaitForStateAsync(http, baseUrl, s => s.gapCount >= 1 && s.lastEventId == "evt_10", 5000);
            ZonioSeriesResponse seriesAfterEvict = await GetJsonAsync<ZonioSeriesResponse>(http, baseUrl + "/v0/zonio/series?sinceSeq=0&maxPoints=600");
            bool hasGapPoint = seriesAfterEvict.points.Any(pt => pt.quality == "gap");
            check("CURSOR_EVICTED increments gapCount, forces full snapshot, and inserts quality=gap marker",
                sEvicted != null
                && sEvicted.gapCount == 1
                && sEvicted.resyncRequired
                && sEvicted.syncMode == "cursor_evicted"
                && mockZonio.FullSnapshotCount > snapBeforeEvict
                && hasGapPoint,
                sEvicted == null ? "timeout" : $"gaps={sEvicted.gapCount}, resync={sEvicted.resyncRequired}, fullSnaps={mockZonio.FullSnapshotCount - snapBeforeEvict}, hasGapPoint={hasGapPoint}");

            // 4. NEW_RUN: switch to run_002
            mockZonio.SetRun("run_002", "running", "RUNNING", 1);
            mockZonio.SetEvents(MakeEvent("evt_1", 1.0, 50.0, 900.0, 23.5));
            ZonioStateResponse? sNewRun = await WaitForStateAsync(http, baseUrl, s => s.runId == "run_002" && s.syncMode == "new_run", 5000);
            ZonioSeriesResponse seriesNewRun = await GetJsonAsync<ZonioSeriesResponse>(http, baseUrl + "/v0/zonio/series?sinceSeq=10&maxPoints=600");
            ZonioRunsResponse runsResp = await GetJsonAsync<ZonioRunsResponse>(http, baseUrl + "/v0/zonio/runs");
            check("NEW_RUN resets series, updates runId to run_002, and preserves run_001 in /v0/zonio/runs",
                sNewRun != null
                && seriesNewRun.resetSeries
                && seriesNewRun.runId == "run_002"
                && runsResp.runs.Any(r => r.runId == "run_001")
                && runsResp.runs.Any(r => r.runId == "run_002"),
                sNewRun == null ? "timeout" : $"runId={sNewRun.runId}, reset={seriesNewRun.resetSeries}, runs={runsResp.runs.Length}");

            // 5. FINISHED_ARCHIVE: write report.json for run_002 and stop upstream
            string run2Dir = Path.Combine(runsRoot, "run_002");
            Directory.CreateDirectory(run2Dir);
            File.WriteAllText(
                Path.Combine(run2Dir, "report.json"),
                "{\"schema\":\"zonio-grow-led-v4-soak-report.v1\",\"scenarioId\":\"soak-v4\",\"profileId\":\"default\",\"verdict\":\"PASS\",\"durationSec\":120.5,\"observations\":240,\"metrics\":{\"pwmPct\":55.0,\"measuredLux\":1234.0,\"canopyTempC\":24.5}}",
                Encoding.UTF8);

            await mockZonio.StopAsync();
            ZonioStateResponse? sArchived = await WaitForStateAsync(http, baseUrl, s => s.connectionState == "archived" && s.syncMode == "archive", 5000);
            check("FINISHED_ARCHIVE loads report.json when upstream stops",
                sArchived != null && sArchived.verdict == "PASS" && Math.Abs(sArchived.pwmPct - 55.0) < 0.01,
                sArchived == null ? "timeout" : $"conn={sArchived.connectionState}, verdict={sArchived.verdict}");

            // 6. UPSTREAM_OFFLINE: restart mock on run_003 (no report.json), then stop mock
            await mockZonio.RestartAsync();
            mockZonio.SetRun("run_003", "running", "RUNNING", 1);
            mockZonio.SetEvents(MakeEvent("evt_1", 1.0, 30.0, 600.0, 21.0));
            ZonioStateResponse? sRun3 = await WaitForStateAsync(http, baseUrl, s => s.runId == "run_003", 5000);
            await mockZonio.StopAsync();
            ZonioStateResponse? sOffline = await WaitForStateAsync(http, baseUrl, s => s.connectionState == "offline" && s.syncMode == "offline", 5000);
            check("UPSTREAM_OFFLINE keeps run_003, sets staleSinceUtc and labActivityState=offline",
                sRun3 != null
                && sOffline != null
                && sOffline.runId == "run_003"
                && !string.IsNullOrWhiteSpace(sOffline.staleSinceUtc)
                && sOffline.labActivityState == "offline",
                sOffline == null ? "timeout" : $"conn={sOffline.connectionState}, stale={sOffline.staleSinceUtc}, lab={sOffline.labActivityState}");

            // 7. labActivityState = waiting_user from alarms.jsonl
            File.WriteAllText(alarmsPath, "{\"alarm\":\"wait\",\"summary\":\"USER-001 pending\"}\n", Encoding.UTF8);
            ZonioStateResponse? sWait = await WaitForStateAsync(http, baseUrl, s => s.labActivityState == "waiting_user", 5000);
            check("labActivityState maps unclosed wait alarm to waiting_user",
                sWait != null && sWait.pendingDecisionSummary == "USER-001 pending",
                sWait == null ? "timeout" : $"lab={sWait.labActivityState}");

            // 8. Static /viewer/ endpoints (200 OK, UTF-8, no external CDN, interactive controls, HTTPS-only dashboardUrl)
            using HttpResponseMessage htmlResp = await http.GetAsync(baseUrl + "/viewer/");
            string html = await htmlResp.Content.ReadAsStringAsync();
            using HttpResponseMessage jsResp = await http.GetAsync(baseUrl + "/viewer/viewer.js");
            string js = await jsResp.Content.ReadAsStringAsync();
            using HttpResponseMessage cssResp = await http.GetAsync(baseUrl + "/viewer/viewer.css");
            bool noCdn = !html.Contains("cdn.", StringComparison.OrdinalIgnoreCase)
                && !html.Contains("unpkg.com", StringComparison.OrdinalIgnoreCase)
                && !js.Contains("cdn.", StringComparison.OrdinalIgnoreCase);
            bool hasInteractiveControls = html.Contains("https://localhost:3000/home.html", StringComparison.Ordinal)
                && html.Contains("toggle-pwm", StringComparison.Ordinal)
                && html.Contains("toggle-lux", StringComparison.Ordinal)
                && html.Contains("toggle-temp", StringComparison.Ordinal)
                && html.Contains("Last 60", StringComparison.Ordinal)
                && html.Contains("Last 200", StringComparison.Ordinal)
                && html.Contains("All 600", StringComparison.Ordinal)
                && html.Contains("window-offset", StringComparison.Ordinal)
                && html.Contains("run-select", StringComparison.Ordinal)
                && html.Contains("point-detail", StringComparison.Ordinal)
                && js.Contains("protocol === \"https:\"", StringComparison.Ordinal)
                && js.Contains("HTTPS-only", StringComparison.Ordinal)
                && js.Contains("/v0/zonio/runs", StringComparison.Ordinal)
                && !js.Contains("method: \"POST\"", StringComparison.OrdinalIgnoreCase);
            check("GET /viewer/ serves static HTML/JS/CSS with 0 external CDNs, HTTPS-only check, and interactive controls",
                htmlResp.StatusCode == HttpStatusCode.OK
                && jsResp.StatusCode == HttpStatusCode.OK
                && cssResp.StatusCode == HttpStatusCode.OK
                && html.Contains("viewer.js", StringComparison.Ordinal)
                && js.Contains("/v0/zonio/state", StringComparison.Ordinal)
                && js.Contains("/v0/zonio/series", StringComparison.Ordinal)
                && noCdn
                && hasInteractiveControls,
                $"html={htmlResp.StatusCode}, js={jsResp.StatusCode}, css={cssResp.StatusCode}, interactive={hasInteractiveControls}");

            // 9. Verify 100% HTTP GET only on Zonio upstream
            bool onlyGet = mockZonio.ObservedMethods.All(m => string.Equals(m, "GET", StringComparison.OrdinalIgnoreCase));
            check("ZonioReadObserver sent 100% HTTP GET requests and 0 writes",
                onlyGet && mockZonio.ObservedMethods.Count > 0,
                $"total={mockZonio.ObservedMethods.Count}, methods={string.Join(",", mockZonio.ObservedMethods.Distinct())}");

            await host.StopAsync();
        }
        finally
        {
            await mockZonio.DisposeAsync();
            TryDeleteDir(tempRoot);
        }
    }

    private static async Task TestConfigurableUpstreamPrefixAndBearerTokenAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempRoot = Path.Combine(repoRoot, "artifacts", "tmp", "wi033-prefix-" + Guid.NewGuid().ToString("N"));
        string tempStateDir = Path.Combine(tempRoot, "state");
        Directory.CreateDirectory(tempStateDir);

        const string testToken = "test-readonly-token-value";
        int mockPort = GetFreeTcpPort();
        await using var mockZonio = new MockZonioUpstreamServer(mockPort, "/api/ai-bridge/v1");
        mockZonio.SetRun("run_bridge_01", "running", "PASS", 3);
        mockZonio.SetEvents(MakeEvent("evt_1", 1.0, 50.0, 910.0, 23.1));
        mockZonio.Start();

        try
        {
            string reality1Modules = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json");
            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = reality1Modules,
                ZonioUpstreamUrl = mockZonio.BaseUrl,
                ZonioUpstreamPathPrefix = "/api/ai-bridge/v1/",
                ZonioUpstreamBearerToken = testToken,
                ZonioPollIntervalMs = 50,
                SuppressConsoleLogging = true
            });
            await host.StartAsync();

            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);
            ZonioStateResponse? state = await WaitForStateAsync(http, baseUrl, s => s.runId == "run_bridge_01" && s.lastEventId == "evt_1", 5000);

            bool allGet = mockZonio.ObservedMethods.Count > 0
                && mockZonio.ObservedMethods.All(m => string.Equals(m, "GET", StringComparison.OrdinalIgnoreCase));
            bool allBearer = mockZonio.ObservedAuthHeaders.Count > 0
                && mockZonio.ObservedAuthHeaders.All(h => string.Equals(h, $"Bearer {testToken}", StringComparison.Ordinal));
            bool allPrefixed = mockZonio.ObservedPaths.Count > 0
                && mockZonio.ObservedPaths.All(p => p.StartsWith("/api/ai-bridge/v1/", StringComparison.Ordinal));

            check("Configurable UpstreamPathPrefix (/api/ai-bridge/v1) + Bearer token sends 100% GET with Authorization header",
                state != null
                && state.dashboardUrl == "https://localhost:3000/home.html"
                && allGet
                && allBearer
                && allPrefixed,
                state == null ? "timeout" : $"reqs={mockZonio.ObservedMethods.Count}, allGet={allGet}, allBearer={allBearer}, allPrefixed={allPrefixed}");

            await host.StopAsync();
        }
        finally
        {
            await mockZonio.DisposeAsync();
            TryDeleteDir(tempRoot);
        }
    }

    private static void TestCliArgsAndEnvPrecedence(Action<string, bool, string> check)
    {
        var envMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ZONIO_UPSTREAM_URL"] = "http://127.0.0.1:4999",
            ["ZONIO_UPSTREAM_PREFIX"] = "/env-prefix/",
            ["ZONIO_UPSTREAM_TOKEN"] = "env-default-secret",
            ["CUSTOM_ZONIO_TOKEN"] = "env-custom-secret",
            ["ZONIO_DASHBOARD_URL"] = "https://env.example.local:3000/home.html",
            ["ZONIO_POLL_MS"] = "250",
            ["ZONIO_RUNS_ROOT"] = "D:/workspace/runs-env"
        };
        string? GetEnv(string name) => envMap.TryGetValue(name, out string? v) ? v : null;

        WorkshopServerOptions fromEnv = WorkshopServerHost.ParseCliArgs(Array.Empty<string>(), GetEnv);
        check("ParseCliArgs applies env fallbacks when CLI flags are omitted",
            fromEnv.ZonioUpstreamUrl == "http://127.0.0.1:4999"
            && fromEnv.ZonioUpstreamPathPrefix == "/env-prefix"
            && fromEnv.ZonioUpstreamBearerToken == "env-default-secret"
            && fromEnv.ZonioDashboardUrl == "https://env.example.local:3000/home.html"
            && fromEnv.ZonioPollIntervalMs == 250
            && fromEnv.ZonioRunsRoot == "D:/workspace/runs-env",
            "");

        WorkshopServerOptions fromCli = WorkshopServerHost.ParseCliArgs(new[]
        {
            "--zonio-upstream-url", "https://localhost:3000",
            "--zonio-upstream-prefix", "/api/ai-bridge/v1/",
            "--zonio-upstream-token-env", "CUSTOM_ZONIO_TOKEN",
            "--zonio-dashboard-url", "https://localhost:3000/custom.html",
            "--zonio-poll-ms", "100",
            "--zonio-runs-root", "D:/workspace/runs-cli"
        }, GetEnv);
        check("ParseCliArgs gives CLI flags precedence over env variables",
            fromCli.ZonioUpstreamUrl == "https://localhost:3000"
            && fromCli.ZonioUpstreamPathPrefix == "/api/ai-bridge/v1"
            && fromCli.ZonioUpstreamTokenEnv == "CUSTOM_ZONIO_TOKEN"
            && fromCli.ZonioUpstreamBearerToken == "env-custom-secret"
            && fromCli.ZonioDashboardUrl == "https://localhost:3000/custom.html"
            && fromCli.ZonioPollIntervalMs == 100
            && fromCli.ZonioRunsRoot == "D:/workspace/runs-cli",
            "");
    }

    private static void TestDashboardUrlHttpsValidation(string repoRoot, Action<string, bool, string> check)
    {
        bool observerRejectedHttp = false;
        try
        {
            _ = new ZonioReadObserver(new ZonioObserverOptions { DashboardUrl = "http://127.0.0.1:4173" });
        }
        catch (ArgumentException)
        {
            observerRejectedHttp = true;
        }
        check("ZonioReadObserver rejects http:// DashboardUrl with ArgumentException", observerRejectedHttp, "");

        bool hostRejectedHttp = false;
        try
        {
            _ = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                ZonioDashboardUrl = "http://127.0.0.1:4173",
                SuppressConsoleLogging = true
            });
        }
        catch (ArgumentException)
        {
            hostRejectedHttp = true;
        }
        check("WorkshopServerHost.Build rejects http:// ZonioDashboardUrl with ArgumentException", hostRejectedHttp, "");

        bool cliRejectedHttp = false;
        try
        {
            _ = WorkshopServerHost.ParseCliArgs(new[] { "--zonio-dashboard-url", "http://127.0.0.1:4173" });
        }
        catch (ArgumentException)
        {
            cliRejectedHttp = true;
        }
        check("ParseCliArgs rejects http:// --zonio-dashboard-url with ArgumentException", cliRejectedHttp, "");

        string customHttps = ZonioReadObserver.ValidateDashboardUrl("https://zonio.local:8443/lab");
        string defaultHttps = ZonioReadObserver.ValidateDashboardUrl(null);
        check("ValidateDashboardUrl accepts https:// URLs and defaults to https://localhost:3000/home.html",
            customHttps == "https://zonio.local:8443/lab"
            && defaultHttps == "https://localhost:3000/home.html",
            "");
    }

    private static async Task<ZonioStateResponse?> WaitForStateAsync(
        HttpClient http,
        string baseUrl,
        Func<ZonioStateResponse, bool> predicate,
        int timeoutMs)
    {
        // WI-076: the callers pass 5000 ms, which is enough on an idle machine but failed (line 139, CURSOR_EVICTED) while a concurrent
        // `dotnet build` starved the server's 100 ms poll loop. Polling returns as soon as the predicate holds, so a longer bound costs nothing
        // on a green run; a real hang still ends in null (= failed check) after at most MinWaitMs, it is not hidden.
        const int MinWaitMs = 20000;
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(Math.Max(timeoutMs, MinWaitMs));
        while (DateTime.UtcNow < deadline)
        {
            ZonioStateResponse state = await GetJsonAsync<ZonioStateResponse>(http, baseUrl + "/v0/zonio/state");
            if (predicate(state))
            {
                return state;
            }
            await Task.Delay(30);
        }
        return null;
    }

    private static async Task<T> GetJsonAsync<T>(HttpClient http, string url)
    {
        using HttpResponseMessage resp = await http.GetAsync(url);
        string body = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(body, WorkshopProtocol.JsonOptions)!;
    }

    private static async Task<string> ReceiveWsTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return "{}";
            }
            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static object MakeEvent(string eventId, double simTimeSec, double pwmPct, double measuredLux, double canopyTempC) => new
    {
        eventId,
        tsWall = "2026-11-27T10:00:00Z",
        severity = "info",
        kind = "telemetry",
        summary = "tick",
        data = new { simTimeSec, pwmPct, measuredLux, canopyTempC }
    };

    private static void TryDeleteDir(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    private sealed class MockZonioUpstreamServer : IAsyncDisposable
    {
        private readonly int _port;
        private readonly string _pathPrefix;
        private readonly object _gate = new();
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;
        private Task? _loopTask;

        private string _runId = "run_001";
        private string _runState = "running";
        private string _verdict = "RUNNING";
        private int _observations;
        private List<object> _events = new();
        private int _etagCounter = 1;

        public string BaseUrl => $"http://127.0.0.1:{_port}";
        public ConcurrentBag<string> ObservedMethods { get; } = new();
        public ConcurrentBag<string> ObservedPaths { get; } = new();
        public ConcurrentBag<string?> ObservedAuthHeaders { get; } = new();
        public int FullSnapshotCount { get; private set; }

        public MockZonioUpstreamServer(int port, string pathPrefix = "/ai/v1")
        {
            _port = port;
            _pathPrefix = pathPrefix.TrimEnd('/');
        }

        public void SetRun(string runId, string state, string verdict, int observations)
        {
            lock (_gate)
            {
                _runId = runId;
                _runState = state;
                _verdict = verdict;
                _observations = observations;
                _etagCounter++;
            }
        }

        public void SetEvents(params object[] events)
        {
            lock (_gate)
            {
                _events = new List<object>(events);
            }
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _loopTask = Task.Run(() => ServeAsync(_listener, _cts.Token));
        }

        public Task RestartAsync()
        {
            Start();
            return Task.CompletedTask;
        }

        public async Task StopAsync()
        {
            _cts?.Cancel();
            if (_listener != null)
            {
                try
                {
                    _listener.Stop();
                    _listener.Close();
                }
                catch
                {
                }
                _listener = null;
            }
            if (_loopTask != null)
            {
                try
                {
                    await _loopTask;
                }
                catch
                {
                }
                _loopTask = null;
            }
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            _cts?.Dispose();
            _cts = null;
        }

        private async Task ServeAsync(HttpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync();
                }
                catch
                {
                    break;
                }

                ObservedMethods.Add(ctx.Request.HttpMethod);
                string path = ctx.Request.Url?.AbsolutePath ?? "/";
                ObservedPaths.Add(path);
                ObservedAuthHeaders.Add(ctx.Request.Headers["Authorization"]);
                string query = ctx.Request.Url?.Query ?? "";

                string json;
                lock (_gate)
                {
                    if (path == $"{_pathPrefix}/health")
                    {
                        json = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            mode = "grow-led-soak",
                            scenarioId = "soak-v4",
                            profileId = "default",
                            durationSec = 10.0,
                            observations = _observations,
                            run = new { runId = _runId, state = _runState },
                            problems = new { total = 0, recent = Array.Empty<object>() }
                        });
                    }
                    else if (path == $"{_pathPrefix}/snapshot")
                    {
                        bool hasEtagParam = query.Contains("etag=", StringComparison.Ordinal);
                        if (!hasEtagParam)
                        {
                            FullSnapshotCount++;
                        }
                        string currentEtag = $"etag-{_etagCounter}";
                        if (hasEtagParam && query.Contains($"etag={currentEtag}", StringComparison.Ordinal))
                        {
                            json = JsonSerializer.Serialize(new { changed = false, etag = currentEtag });
                        }
                        else
                        {
                            object snap = new
                            {
                                scenarioId = "soak-v4",
                                verdict = _verdict,
                                run = new { runId = _runId, state = _runState },
                                latestFirmware = new { simTimeSec = 2.0, pwmPct = 42.0, measuredLux = 820.0, canopyTempC = 22.7 }
                            };
                            json = hasEtagParam
                                ? JsonSerializer.Serialize(new { changed = true, etag = currentEtag, snapshot = snap })
                                : JsonSerializer.Serialize(snap);
                        }
                    }
                    else if (path == $"{_pathPrefix}/summary")
                    {
                        json = JsonSerializer.Serialize(new
                        {
                            runId = _runId,
                            total = _events.Count,
                            counts = new { bySeverity = new { info = _events.Count, warn = 0, error = 0 } }
                        });
                    }
                    else if (path == $"{_pathPrefix}/events")
                    {
                        json = JsonSerializer.Serialize(new { runId = _runId, events = _events });
                        _events.Clear();
                    }
                    else
                    {
                        ctx.Response.StatusCode = 404;
                        json = "{\"error\":\"not-found\"}";
                    }
                }

                byte[] bytes = Encoding.UTF8.GetBytes(json);
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, ct);
                ctx.Response.Close();
            }
        }
    }
}
