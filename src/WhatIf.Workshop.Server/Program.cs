using System.Globalization;
using WhatIf.Workshop.Server;

var options = new WorkshopServerOptions
{
    SuppressConsoleLogging = true
};

for (int i = 0; i < args.Length; i++)
{
    string arg = args[i];
    string NextValue()
    {
        if (i + 1 >= args.Length)
        {
            throw new ArgumentException($"Missing value after '{arg}'.");
        }
        return args[++i];
    }

    try
    {
        switch (arg)
        {
            case "--port":
                options.Port = int.Parse(NextValue(), CultureInfo.InvariantCulture);
                break;
            case "--state-dir":
                options.StateDir = NextValue();
                break;
            case "--data-dir":
                options.DataDir = NextValue();
                break;
            case "--modules-file":
                options.ModulesFilePath = NextValue();
                break;
            case "--nologo":
                break;
            case "--help":
            case "-h":
                Console.WriteLine("Usage: WhatIf.Workshop.Server [--port <0..65535>] [--state-dir <dir>] [--data-dir <dir>] [--modules-file <file>]");
                return 0;
            default:
                Console.Error.WriteLine($"Unknown argument '{arg}'.");
                return 2;
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 2;
    }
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
    $"(data={host.DataDir}, state={host.StateDir}, modules={host.ModulesFilePath})");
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
