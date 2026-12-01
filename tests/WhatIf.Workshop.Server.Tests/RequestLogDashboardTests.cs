using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using WhatIf.Workshop.Server;

/// <summary>
/// WI-055: server request log (format, levels, error codes, live middleware) and GET /v0/zonio/dashboard (reachability probe).
/// The positive HTTPS path (self-signed loopback app answering) is measured live against the Zonio app by the lab run, not here:
/// a test certificate would have to be imported into the Windows key store on C: (PD-007).
/// </summary>
internal static class RequestLogDashboardTests
{
    static readonly Regex HttpLine = new(
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z (DEBUG|INFO |WARN |ERROR) http  (GET|POST|PUT|DELETE|HEAD) \S+ status=\d{3} err=\S+ ms=\d+\.\d( .*)?$",
        RegexOptions.CultureInvariant);

    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        TestFormatAndClassify(check);
        TestCliArgs(check);
        await TestLiveRequestLogAsync(repoRoot, check);
        await TestDashboardProbeAsync(repoRoot, check);
    }

    static void TestFormatAndClassify(Action<string, bool, string> check)
    {
        string line = RequestLog.FormatLine(
            new DateTimeOffset(2026, 12, 1, 13, 40, 0, 123, TimeSpan.Zero),
            RequestLogLevel.Warn,
            "http",
            RequestLog.FormatHttp("POST", "/v0/zonio/units", 404, "zonio-observer-disabled", 3.25, null));
        check("RequestLog line has UTC, level, category, method, path, status, err, ms",
            line == "2026-12-01T13:40:00.123Z WARN  http  POST /v0/zonio/units status=404 err=zonio-observer-disabled ms=3.3"
            || line == "2026-12-01T13:40:00.123Z WARN  http  POST /v0/zonio/units status=404 err=zonio-observer-disabled ms=3.2",
            line);
        check("RequestLog http line matches the oracle regex", HttpLine.IsMatch(line), line);
        check("RequestLog: no error code is written as err=-",
            RequestLog.FormatHttp("GET", "/v0/health", 200, null, 1, null).Contains(" err=- ", StringComparison.Ordinal), "");
        check("RequestLog levels: GET 200 debug, POST 202 info, 4xx warn, 5xx error",
            RequestLog.ClassifyHttp("GET", 200) == RequestLogLevel.Debug
            && RequestLog.ClassifyHttp("POST", 202) == RequestLogLevel.Info
            && RequestLog.ClassifyHttp("GET", 404) == RequestLogLevel.Warn
            && RequestLog.ClassifyHttp("POST", 503) == RequestLogLevel.Error, "");
        bool badLevelRejected = false;
        try { RequestLog.ParseLevel("loud"); } catch (ArgumentException) { badLevelRejected = true; }
        check("RequestLog.ParseLevel accepts debug|info|warn|error and rejects others",
            RequestLog.ParseLevel("DEBUG") == RequestLogLevel.Debug && RequestLog.ParseLevel("warn") == RequestLogLevel.Warn && badLevelRejected, "");
    }

    static void TestCliArgs(Action<string, bool, string> check)
    {
        WorkshopServerOptions o = WorkshopServerHost.ParseCliArgs(
            new[] { "--log-dir", "D:/x/run1", "--log-level", "debug" }, _ => null);
        check("ParseCliArgs reads --log-dir and --log-level",
            o.LogDir == "D:/x/run1" && o.LogLevel == RequestLogLevel.Debug, $"dir={o.LogDir} level={o.LogLevel}");
        WorkshopServerOptions d = WorkshopServerHost.ParseCliArgs(Array.Empty<string>(), _ => null);
        check("ParseCliArgs default: log dir unset (state-dir/logs), level Info", d.LogDir == null && d.LogLevel == RequestLogLevel.Info, "");
    }

    static string NewTempDir(string repoRoot)
    {
        string dir = Path.Combine(repoRoot, "artifacts", "tmp", "workshop-server-tests", "wi055-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static string[] ReadLines(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        return sr.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
    }

    static async Task TestLiveRequestLogAsync(string repoRoot, Action<string, bool, string> check)
    {
        string root = NewTempDir(repoRoot);
        string logDir = Path.Combine(root, "logs-info");
        string logDirDebug = Path.Combine(root, "logs-debug");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            string? path;
            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = Path.Combine(root, "state"),
                LogDir = logDir
            }))
            {
                await host.StartAsync();
                string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);
                path = host.RequestLogPath;
                await http.GetAsync(baseUrl + "/v0/health");
                await http.GetAsync(baseUrl + "/v0/does-not-exist");
                // Reality 2 modules (default modules.v0.json): Zonio writes are 404 zonio-observer-disabled
                await http.PostAsync(baseUrl + "/v0/zonio/units", new StringContent("{}"));
            }

            check("Request log file is created in --log-dir", path != null && File.Exists(path) && path.StartsWith(Path.GetFullPath(logDir), StringComparison.OrdinalIgnoreCase), path ?? "null");
            string[] lines = path != null && File.Exists(path) ? ReadLines(path) : Array.Empty<string>();
            string[] httpLines = lines.Where(l => l.Contains(" http  ", StringComparison.Ordinal)).ToArray();
            check("Every http line matches the documented shape", httpLines.Length > 0 && httpLines.All(HttpLine.IsMatch), string.Join(" | ", httpLines.Where(l => !HttpLine.IsMatch(l))));
            check("Info level drops successful GET polling (GET /v0/health 200 not logged)",
                !httpLines.Any(l => l.Contains("GET /v0/health status=200", StringComparison.Ordinal)), "");
            check("404 fallback is logged as WARN with err=not-found",
                httpLines.Any(l => l.Contains("WARN  http  GET /v0/does-not-exist status=404 err=not-found", StringComparison.Ordinal)), string.Join(" | ", httpLines));
            check("POST to disabled Zonio route is logged with its protocol error code",
                httpLines.Any(l => l.Contains("POST /v0/zonio/units status=404 err=zonio-observer-disabled", StringComparison.Ordinal)), string.Join(" | ", httpLines));
            check("Server start lines (category srv) are logged",
                lines.Any(l => l.Contains(" srv   build modules=", StringComparison.Ordinal) && l.Contains("reality1=off", StringComparison.Ordinal))
                && lines.Any(l => l.Contains(" srv   listening http://127.0.0.1:", StringComparison.Ordinal)), "");

            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = Path.Combine(root, "state"),
                LogDir = logDirDebug,
                LogLevel = RequestLogLevel.Debug
            }))
            {
                await host.StartAsync();
                await http.GetAsync(host.BaseUri.GetLeftPart(UriPartial.Authority) + "/v0/health");
                path = host.RequestLogPath;
            }
            string[] dbg = path != null ? ReadLines(path) : Array.Empty<string>();
            check("--log-level debug keeps successful GET lines (debug output behind a switch, not deleted)",
                dbg.Any(l => l.Contains("DEBUG http  GET /v0/health status=200 err=-", StringComparison.Ordinal)), "");

            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = Path.Combine(root, "state-nolog"),
                DisableRequestLog = true
            }))
            {
                await host.StartAsync();
                check("DisableRequestLog: no file", host.RequestLogPath == null && !Directory.Exists(Path.Combine(root, "state-nolog", "logs")), "");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    static int FreeLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    static async Task TestDashboardProbeAsync(string repoRoot, Action<string, bool, string> check)
    {
        // 1) nothing listens: reachable=false, per-address tcp error, logged as WARN dash line
        int closedPort = FreeLoopbackPort();
        string root = NewTempDir(repoRoot);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            string dashUrl = $"https://127.0.0.1:{closedPort}/home.html";
            string? logPath;
            string json;
            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = Path.Combine(root, "state"),
                LogDir = Path.Combine(root, "logs"),
                ZonioDashboardUrl = dashUrl
            }))
            {
                await host.StartAsync();
                HttpResponseMessage r = await http.GetAsync(host.BaseUri.GetLeftPart(UriPartial.Authority) + "/v0/zonio/dashboard");
                json = await r.Content.ReadAsStringAsync();
                logPath = host.RequestLogPath;
                check("GET /v0/zonio/dashboard answers 200", r.StatusCode == HttpStatusCode.OK, ((int)r.StatusCode).ToString());

                string b = host.BaseUri.GetLeftPart(UriPartial.Authority);
                HttpResponseMessage badResp = await http.GetAsync(b + "/v0/zonio/dashboard?url=" + Uri.EscapeDataString("http://127.0.0.1:3000/home.html"));
                string badJson = await badResp.Content.ReadAsStringAsync();
                check("GET /v0/zonio/dashboard?url=http://... is 400 invalid-dashboard-url",
                    badResp.StatusCode == HttpStatusCode.BadRequest && badJson.Contains("invalid-dashboard-url", StringComparison.Ordinal), badJson);
                string other = $"https://127.0.0.1:{closedPort}/other.html";
                HttpResponseMessage ov = await http.GetAsync(b + "/v0/zonio/dashboard?url=" + Uri.EscapeDataString(other));
                DashboardProbeResponse? ovp = JsonSerializer.Deserialize<DashboardProbeResponse>(await ov.Content.ReadAsStringAsync(), WorkshopProtocol.JsonOptions);
                check("GET /v0/zonio/dashboard?url=https://... probes the given URL", ovp != null && ovp.url == other && !ovp.reachable, ovp?.url ?? "null");
            }
            DashboardProbeResponse? p = JsonSerializer.Deserialize<DashboardProbeResponse>(json, WorkshopProtocol.JsonOptions);
            check("Dashboard closed port: reachable=false, url echoed, loopback=true, tcp error per address",
                p != null && !p.reachable && p.url == dashUrl && p.loopback
                && p.addresses.Length == 1 && p.addresses[0].address == "127.0.0.1" && !p.addresses[0].tcp && p.addresses[0].error.Length > 0
                && p.error.StartsWith("tcp ", StringComparison.Ordinal),
                json);
            string[] lines = logPath != null ? ReadLines(logPath) : Array.Empty<string>();
            check("Dashboard probe is logged (WARN dash ... reachable=false)",
                lines.Any(l => l.Contains("WARN  dash  probe url=" + dashUrl + " reachable=false", StringComparison.Ordinal)), string.Join(" | ", lines));

            // 2) a plain TCP listener (no TLS): tcp ok, HTTPS fails -> still not reachable, error names https
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int openPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var acceptCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Task acceptLoop = Task.Run(async () =>
            {
                try
                {
                    while (!acceptCts.IsCancellationRequested)
                    {
                        using TcpClient c = await listener.AcceptTcpClientAsync(acceptCts.Token);
                        c.Client.Shutdown(SocketShutdown.Both);
                    }
                }
                catch (OperationCanceledException) { }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
            });
            DashboardProbeResponse tls = await DashboardProbe.ProbeAsync($"https://127.0.0.1:{openPort}/home.html", 2000, CancellationToken.None);
            acceptCts.Cancel();
            listener.Stop();
            try { await acceptLoop; } catch (Exception) { }
            check("Dashboard TCP open but no TLS: tcp=true, reachable=false, error starts with https",
                tls.addresses.Length == 1 && tls.addresses[0].tcp && !tls.reachable && tls.error.StartsWith("https", StringComparison.Ordinal),
                $"tcp={(tls.addresses.Length > 0 && tls.addresses[0].tcp)} reachable={tls.reachable} error={tls.error}");

            DashboardProbeResponse bad = await DashboardProbe.ProbeAsync("http://127.0.0.1:3000/home.html", 500, CancellationToken.None);
            check("Dashboard probe rejects non-https URL without connecting", !bad.reachable && bad.error.StartsWith("invalid-url", StringComparison.Ordinal) && bad.addresses.Length == 0, bad.error);

            DashboardProbeResponse lh = await DashboardProbe.ProbeAsync($"https://localhost:{closedPort}/home.html", 1000, CancellationToken.None);
            check("Dashboard probe of localhost lists every resolved address with its own TCP result",
                lh.addresses.Length >= 1 && lh.addresses.All(a => !a.tcp) && lh.loopback,
                DashboardProbe.FormatAddresses(lh.addresses));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
