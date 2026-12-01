using WhatIf.Workshop.Server;

if (args.Any(a => a is "--help" or "-h"))
{
    Console.WriteLine(
        "Usage: WhatIf.Workshop.Server [--port <0..65535>] [--state-dir <dir>] [--data-dir <dir>] [--modules-file <file>] " +
        "[--zonio-upstream-url <url>] [--zonio-upstream-prefix <prefix>] [--zonio-upstream-token-env <ENV_NAME>] " +
        "[--zonio-dashboard-url <https-url>] [--zonio-poll-ms <ms>] [--zonio-runs-root <dir>] " +
        "[--log-dir <dir>] [--log-level debug|info|warn|error]");
    return 0;
}

WorkshopServerOptions options;
try
{
    options = WorkshopServerHost.ParseCliArgs(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 2;
}

using var shutdownCts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    shutdownCts.Cancel();
};
AppDomain.CurrentDomain.ProcessExit += (_, _) =>
{
    try
    {
        shutdownCts.Cancel();
    }
    catch (ObjectDisposedException)
    {
    }
};

await using WorkshopServerHost host = WorkshopServerHost.Build(options);
await host.StartAsync(shutdownCts.Token);

Console.WriteLine(
    $"WhatIf.Workshop.Server ({WorkshopProtocol.Version}) listening on {host.BaseUri.GetLeftPart(UriPartial.Authority)} " +
    $"(data={host.DataDir}, state={host.StateDir}, modules={host.ModulesFilePath}, requestLog={host.RequestLogPath ?? "off"}, dashboard={host.DashboardUrl})");
Console.Out.Flush();

try
{
    await Task.Delay(Timeout.Infinite, shutdownCts.Token);
}
catch (OperationCanceledException)
{
}

await host.StopAsync();
return 0;
