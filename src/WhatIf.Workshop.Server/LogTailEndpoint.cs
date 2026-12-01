using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace WhatIf.Workshop.Server;

/// <summary>Body of <c>GET /v0/log/tail</c> (WI-056): the last lines of the server request log, oldest first.</summary>
public sealed class LogTailResponse
{
    public string protocol = WorkshopProtocol.Version;

    /// <summary>Log file name only (never the full path: the client is a player, not an admin of the host disk).</summary>
    public string file = "";

    /// <summary>False when the server runs without a request log (<c>DisableRequestLog</c>) or the file does not exist yet; <c>lines</c> is then empty.</summary>
    public bool available;

    public int requested;
    public int count;
    public string[] lines = Array.Empty<string>();
}

/// <summary>
/// <c>GET /v0/log/tail?n=&lt;lines&gt;</c> (WI-056): the console command <c>//log [n] server</c> reads the server side of the log view through it.
/// Source is the request log of WI-055 (<see cref="RequestLog"/>), read with <see cref="FileShare.ReadWrite"/> while the server keeps writing.
/// </summary>
public static class LogTailEndpoint
{
    public const int DefaultLines = 20;
    public const int MaxLines = 500;                      // návrh, nezměřeno: enough for a popup, small enough for one response

    // The tail is read backwards in blocks until n+1 line breaks are seen. The cap bounds the work for a pathological file with huge lines.
    const int BlockBytes = 16 * 1024;                     // návrh, nezměřeno
    const long MaxScanBytes = 4L * 1024 * 1024;           // návrh, nezměřeno

    public static void Map(WebApplication app, RequestLog requestLog)
    {
        app.MapGet("/v0/log/tail", async (HttpContext ctx) =>
        {
            int n = DefaultLines;
            if (ctx.Request.Query.TryGetValue("n", out Microsoft.Extensions.Primitives.StringValues raw) && !string.IsNullOrWhiteSpace(raw.ToString()))
            {
                if (!int.TryParse(raw.ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n) || n < 1)
                {
                    ctx.Items[RequestLog.ErrorCodeItem] = "invalid-n";
                    await WriteAsync(ctx, StatusCodes.Status400BadRequest, new ErrorResponse
                    {
                        protocol = WorkshopProtocol.Version,
                        error = "invalid-n",
                        message = "Query 'n' must be an integer >= 1 (max " + MaxLines + ")."
                    });
                    return;
                }
            }
            await WriteAsync(ctx, StatusCodes.Status200OK, ReadTail(requestLog.FilePath, n));
        });
    }

    /// <summary>Last <paramref name="n"/> lines (clamped to 1..<see cref="MaxLines"/>) of <paramref name="path"/>; a missing file is "not available", not an error.</summary>
    public static LogTailResponse ReadTail(string? path, int n)
    {
        int want = Math.Clamp(n, 1, MaxLines);
        var resp = new LogTailResponse { requested = want };
        if (string.IsNullOrEmpty(path))
        {
            return resp;
        }
        resp.file = Path.GetFileName(path);
        if (!File.Exists(path))
        {
            return resp;
        }

        resp.available = true;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length;
            long pos = len;
            var bytes = new List<byte[]>();               // blocks, newest first
            long scanned = 0;
            int breaks = 0;
            while (pos > 0 && scanned < MaxScanBytes && breaks <= want)
            {
                int take = (int)Math.Min(BlockBytes, pos);
                pos -= take;
                var block = new byte[take];
                fs.Seek(pos, SeekOrigin.Begin);
                int got = 0;
                while (got < take)
                {
                    int r = fs.Read(block, got, take - got);
                    if (r <= 0) break;
                    got += r;
                }
                scanned += take;
                for (int i = 0; i < got; i++)
                {
                    if (block[i] == (byte)'\n') breaks++;
                }
                bytes.Add(block);
            }
            bytes.Reverse();                              // oldest block first
            string text = Encoding.UTF8.GetString(bytes.SelectMany(b => b).ToArray());
            string[] all = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
            int skip = Math.Max(0, all.Length - want);
            // a partial first line (the scan stopped inside it) is dropped unless the whole file was read
            if (pos > 0 && skip == 0 && all.Length > 0) skip = 1;
            resp.lines = all.Skip(skip).ToArray();
        }
        catch (IOException)
        {
            resp.lines = Array.Empty<string>();
        }
        resp.count = resp.lines.Length;
        return resp;
    }

    static Task WriteAsync<T>(HttpContext ctx, int status, T payload)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        string json = JsonSerializer.Serialize(payload, WorkshopProtocol.JsonOptions);
        return ctx.Response.WriteAsync(json, Encoding.UTF8, ctx.RequestAborted);
    }
}
