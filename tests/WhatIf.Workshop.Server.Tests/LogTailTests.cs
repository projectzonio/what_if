using System.Text;
using System.Text.Json;
using WhatIf.Workshop.Server;

/// <summary>WI-056: <c>GET /v0/log/tail</c> (LogTailEndpoint) — the server half of the console command <c>//log</c>.</summary>
internal static class LogTailTests
{
    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        TestReadTail(repoRoot, check);
        await TestLiveEndpointAsync(repoRoot, check);
    }

    static string NewTempDir(string repoRoot)
    {
        string dir = Path.Combine(repoRoot, "artifacts", "tmp", "workshop-server-tests", "wi056-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    static void TestReadTail(string repoRoot, Action<string, bool, string> check)
    {
        string root = NewTempDir(repoRoot);
        try
        {
            LogTailResponse none = LogTailEndpoint.ReadTail(null, 5);
            check("LogTail: no log configured -> available=false, no lines", !none.available && none.count == 0 && none.lines.Length == 0, "");
            LogTailResponse missing = LogTailEndpoint.ReadTail(Path.Combine(root, "nope.log"), 5);
            check("LogTail: missing file -> available=false (not an error)", !missing.available && missing.count == 0, "");

            string path = Path.Combine(root, "server-requests.log");
            File.WriteAllText(path, string.Join("\r\n", Enumerable.Range(1, 50).Select(i => "line " + i)) + "\r\n", new UTF8Encoding(false));
            LogTailResponse t3 = LogTailEndpoint.ReadTail(path, 3);
            check("LogTail: n=3 returns the last three lines, oldest first, no CR",
                t3.available && t3.count == 3 && t3.lines[0] == "line 48" && t3.lines[2] == "line 50" && t3.file == "server-requests.log",
                string.Join("|", t3.lines));
            LogTailResponse all = LogTailEndpoint.ReadTail(path, 500);
            check("LogTail: n larger than the file returns the whole file", all.count == 50 && all.lines[0] == "line 1", all.count.ToString());
            LogTailResponse clamp = LogTailEndpoint.ReadTail(path, 100000);
            check("LogTail: n is clamped to MaxLines", clamp.requested == LogTailEndpoint.MaxLines, clamp.requested.ToString());

            // many blocks: the backwards scan must cross block borders without cutting or duplicating a line
            string big = Path.Combine(root, "big.log");
            File.WriteAllLines(big, Enumerable.Range(1, 5000).Select(i => "2026-12-01T00:00:00.000Z INFO  http  GET /v0/x status=200 n=" + i), new UTF8Encoding(false));
            LogTailResponse b = LogTailEndpoint.ReadTail(big, 400);
            bool consecutive = b.count == 400;
            for (int i = 0; consecutive && i < b.lines.Length; i++)
            {
                consecutive = b.lines[i].EndsWith("n=" + (4601 + i), StringComparison.Ordinal);
            }
            check("LogTail: 400 lines out of a multi-block file are complete and consecutive", consecutive, b.lines.Length > 0 ? b.lines[0] : "(empty)");

            // the file is still being written: a reader must not lock the writer out
            using (var writer = new FileStream(big, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            {
                writer.Write(Encoding.UTF8.GetBytes("appended while read\n"));
                writer.Flush();
                LogTailResponse live = LogTailEndpoint.ReadTail(big, 1);
                check("LogTail: reads a file that another process keeps open for writing", live.count == 1 && live.lines[0] == "appended while read", string.Join("|", live.lines));
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    static async Task TestLiveEndpointAsync(string repoRoot, Action<string, bool, string> check)
    {
        string root = NewTempDir(repoRoot);
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = Path.Combine(root, "state"),
                LogDir = Path.Combine(root, "logs")
            }))
            {
                await host.StartAsync();
                string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);
                await http.GetAsync(baseUrl + "/v0/does-not-exist");   // a WARN http line the tail must show

                HttpResponseMessage ok = await http.GetAsync(baseUrl + "/v0/log/tail?n=50");
                string body = await ok.Content.ReadAsStringAsync();
                using JsonDocument doc = JsonDocument.Parse(body);
                JsonElement r = doc.RootElement;
                string[] lines = r.GetProperty("lines").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
                check("GET /v0/log/tail -> 200, available, file name only",
                    ok.StatusCode == System.Net.HttpStatusCode.OK && r.GetProperty("available").GetBoolean()
                    && r.GetProperty("file").GetString() == RequestLog.FileName, body.Length > 200 ? body[..200] : body);
                check("GET /v0/log/tail shows the server start line and the 404 WARN line",
                    lines.Any(l => l.Contains(" srv   listening ", StringComparison.Ordinal))
                    && lines.Any(l => l.Contains("GET /v0/does-not-exist status=404 err=not-found", StringComparison.Ordinal)), string.Join(" | ", lines));

                HttpResponseMessage one = await http.GetAsync(baseUrl + "/v0/log/tail?n=1");
                using JsonDocument oneDoc = JsonDocument.Parse(await one.Content.ReadAsStringAsync());
                check("GET /v0/log/tail?n=1 returns exactly one line", oneDoc.RootElement.GetProperty("count").GetInt32() == 1, "");

                HttpResponseMessage bad = await http.GetAsync(baseUrl + "/v0/log/tail?n=abc");
                string badBody = await bad.Content.ReadAsStringAsync();
                check("GET /v0/log/tail?n=abc -> 400 invalid-n", bad.StatusCode == System.Net.HttpStatusCode.BadRequest && badBody.Contains("invalid-n", StringComparison.Ordinal), badBody);
            }

            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = Path.Combine(root, "state-nolog"),
                DisableRequestLog = true
            }))
            {
                await host.StartAsync();
                HttpResponseMessage resp = await http.GetAsync(host.BaseUri.GetLeftPart(UriPartial.Authority) + "/v0/log/tail");
                using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                check("GET /v0/log/tail without a request log -> 200, available=false",
                    resp.StatusCode == System.Net.HttpStatusCode.OK && !doc.RootElement.GetProperty("available").GetBoolean(), "");
            }
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }
}
