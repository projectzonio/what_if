using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace WhatIf.Workshop.Server;

/// <summary>Severity of one log line. Lines below the configured minimum are dropped, never deleted from the code (WI-055 logging convention).</summary>
public enum RequestLogLevel
{
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3
}

/// <summary>
/// Server request log of the Workshop (WI-055). One UTF-8 text line per HTTP request and per diagnostic event, written to
/// <c>&lt;logDir&gt;/server-requests.log</c>:
/// <code>2026-12-01T13:40:00.123Z INFO  http  POST /v0/zonio/units status=202 err=- ms=12.3 requestId=req_0001 reqStatus=pending</code>
/// Fields: UTC time, level, category, then category-specific text. Category <c>http</c> always carries method, path, status,
/// error code (<c>-</c> when none) and duration. The QA oracle (<c>tools/whatif-workshop/lab-oracle.ps1</c> and the client
/// <c>--oracle-scenario</c> step <c>expect.serverLog</c>) parses exactly this shape, so keep the field order stable.
/// The file is opened with <see cref="FileShare.ReadWrite"/> so the oracle can read it while the server runs.
/// </summary>
public sealed class RequestLog : IDisposable
{
    public const string FileName = "server-requests.log";

    /// <summary><c>HttpContext.Items</c> key: protocol error code of the response (set by the endpoint helpers).</summary>
    public const string ErrorCodeItem = "wi055.errorCode";

    /// <summary><c>HttpContext.Items</c> key: extra <c>key=value</c> text appended to the http line (requestId, request status).</summary>
    public const string DetailItem = "wi055.detail";

    readonly object _gate = new();
    readonly StreamWriter? _writer;

    public string? FilePath { get; }
    public RequestLogLevel MinLevel { get; }

    /// <param name="logDir">Directory of the log file; null or empty disables file output (lines are then dropped).</param>
    /// <param name="minLevel">Lines below this level are not written. Default Info: successful GET polling is Debug (see <see cref="ClassifyHttp"/>).</param>
    public RequestLog(string? logDir, RequestLogLevel minLevel = RequestLogLevel.Info)
    {
        MinLevel = minLevel;
        if (string.IsNullOrWhiteSpace(logDir))
        {
            return;
        }

        string dir = Path.GetFullPath(logDir);
        Directory.CreateDirectory(dir);
        FilePath = Path.Combine(dir, FileName);
        var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
    }

    public static RequestLogLevel ParseLevel(string raw)
    {
        return raw.Trim().ToLowerInvariant() switch
        {
            "debug" => RequestLogLevel.Debug,
            "info" => RequestLogLevel.Info,
            "warn" or "warning" => RequestLogLevel.Warn,
            "error" => RequestLogLevel.Error,
            _ => throw new ArgumentException($"--log-level must be debug|info|warn|error (got '{raw}').", nameof(raw))
        };
    }

    public bool IsEnabled(RequestLogLevel level) => _writer != null && level >= MinLevel;

    /// <summary>Writes one line <c>&lt;utc&gt; &lt;LEVEL&gt; &lt;category&gt; &lt;message&gt;</c>. Thread-safe; never throws (a broken log must not break a request).</summary>
    public void Write(RequestLogLevel level, string category, string message)
    {
        if (!IsEnabled(level))
        {
            return;
        }

        string line = FormatLine(DateTimeOffset.UtcNow, level, category, message);
        lock (_gate)
        {
            try
            {
                _writer!.WriteLine(line);
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    public static string FormatLine(DateTimeOffset utc, RequestLogLevel level, string category, string message)
    {
        return utc.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)
            + " " + LevelTag(level).PadRight(5)
            + " " + (string.IsNullOrWhiteSpace(category) ? "misc" : category).PadRight(5)
            + " " + message;
    }

    public static string LevelTag(RequestLogLevel level) => level switch
    {
        RequestLogLevel.Debug => "DEBUG",
        RequestLogLevel.Info => "INFO",
        RequestLogLevel.Warn => "WARN",
        _ => "ERROR"
    };

    /// <summary>
    /// Level of an http line. Successful GETs are Debug because the client polls state/units/requests every second and the
    /// Info log would otherwise be unreadable; every write (POST etc.), every 4xx (Warn) and 5xx (Error) is always visible.
    /// </summary>
    public static RequestLogLevel ClassifyHttp(string method, int status)
    {
        if (status >= 500) return RequestLogLevel.Error;
        if (status >= 400) return RequestLogLevel.Warn;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) return RequestLogLevel.Debug;
        return RequestLogLevel.Info;
    }

    public static string FormatHttp(string method, string pathAndQuery, int status, string? errorCode, double elapsedMs, string? detail)
    {
        var sb = new StringBuilder(128);
        sb.Append(method).Append(' ').Append(pathAndQuery)
          .Append(" status=").Append(status.ToString(CultureInfo.InvariantCulture))
          .Append(" err=").Append(string.IsNullOrEmpty(errorCode) ? "-" : errorCode)
          .Append(" ms=").Append(elapsedMs.ToString("F1", CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(detail))
        {
            sb.Append(' ').Append(detail);
        }
        return sb.ToString();
    }

    /// <summary>ASP.NET middleware: one http line per request after the endpoint ran (status, error code and detail come from <c>HttpContext.Items</c>).</summary>
    public async Task InvokeAsync(HttpContext ctx, Func<Task> next)
    {
        long start = Stopwatch.GetTimestamp();
        Exception? failure = null;
        try
        {
            await next();
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            int status = failure != null && !ctx.Response.HasStarted ? StatusCodes.Status500InternalServerError : ctx.Response.StatusCode;
            RequestLogLevel level = ClassifyHttp(ctx.Request.Method, status);
            if (IsEnabled(level))
            {
                double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                string? err = ctx.Items.TryGetValue(ErrorCodeItem, out object? e) ? e as string : null;
                if (failure != null && string.IsNullOrEmpty(err))
                {
                    err = "exception:" + failure.GetType().Name;
                }
                string? detail = ctx.Items.TryGetValue(DetailItem, out object? d) ? d as string : null;
                string path = ctx.Request.Path.Value + ctx.Request.QueryString.Value;
                Write(level, "http", FormatHttp(ctx.Request.Method, path, status, err, ms, detail));
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
        }
    }
}
