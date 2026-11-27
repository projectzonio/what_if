using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace NightRacer.Physics.Harness;

public sealed class HarnessOptions
{
    public string? PluginPath { get; set; }

    public string? VehiclePath { get; set; }

    public string? LimitsPath { get; set; }

    public string? ConfigPath { get; set; }

    public string? HandlingPath { get; set; }

    public string OutDir { get; set; } = "artifacts/physics-harness";

    public int[] Rates { get; set; } = { 50, 100 };

    public string[]? ScenarioNames { get; set; }

    public SupportMode Support { get; set; } = SupportMode.Suspension;

    public bool Determinism { get; set; }

    public bool Strict { get; set; }

    public bool List { get; set; }

    public bool Help { get; set; }
}

public sealed record CheckResult(string Name, bool Pass, string Detail);

public sealed class RunResult
{
    public string Scenario { get; init; } = "";

    public int Hz { get; init; }

    /// <summary>pass | fail | skipped | xfail (documented expected failure)</summary>
    public string Verdict { get; init; } = "";

    public string? Reason { get; init; }

    public Dictionary<string, double?> Metrics { get; init; } = new();

    public List<CheckResult> Checks { get; init; } = new();

    public string? Csv { get; init; }

    public string? CsvSha256 { get; init; }

    public long Steps { get; init; }

    public bool? Deterministic { get; init; }
}

public static class Runner
{
    public const int ExitPass = 0;
    public const int ExitFail = 1;
    public const int ExitRefused = 2;
    public const string HandlingEnvVar = "NIGHTRACER_HANDLING_JSON";

    private static readonly JsonSerializerOptions SummaryJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public static string Usage => string.Join(
        '\n',
        "NightRacer.Physics.Harness - headless physics scenarios on the reference fixture (RG-024)",
        "",
        "  --plugin <dll>      plugin assembly (trusted first-party DLL, loaded in-process, no sandbox)   [required]",
        "  --vehicle <json>    VehicleSpec JSON (schemas/physics/v1/vehicle-spec.schema.json)             [required]",
        "  --limits <json>     scenario limits (benchmarks/physics-harness/limits.json)                   [required]",
        "  --config <json>     PhysicsConfig JSON (fixedDt is overridden by --hz; default: SDK defaults)",
        "  --handling <json>   plugin-owned handling file; exposed to the plugin as env " + HandlingEnvVar,
        "  --out <dir>         output directory for CSV logs and summary.json (default artifacts/physics-harness)",
        "  --hz <list>         fixed step rates, default 50,100",
        "  --scenarios <list>  comma-separated subset (see --list), default all",
        "  --support <mode>    suspension (default; plugin forces carry the car) | planar (locked height/pitch/roll, for plugins without suspension)",
        "  --determinism       run every scenario twice and require identical CSV hashes",
        "  --strict            skipped scenarios and documented expected failures (xfail) count as failures",
        "  --list              list scenarios and exit",
        "",
        "Exit code: 0 all pass, 1 a scenario failed (or --strict with a skip/xfail), 2 refused input.");

    public static HarnessOptions ParseArgs(string[] args)
    {
        var o = new HarnessOptions();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new RefusedInputException($"argument {a} needs a value");
            switch (a)
            {
                case "--plugin": o.PluginPath = Next(); break;
                case "--vehicle": o.VehiclePath = Next(); break;
                case "--limits": o.LimitsPath = Next(); break;
                case "--config": o.ConfigPath = Next(); break;
                case "--handling": o.HandlingPath = Next(); break;
                case "--out": o.OutDir = Next(); break;
                case "--hz": o.Rates = ParseRates(Next()); break;
                case "--scenarios": o.ScenarioNames = Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries); break;
                case "--support":
                    o.Support = Next() switch
                    {
                        "suspension" => SupportMode.Suspension,
                        "planar" => SupportMode.Planar,
                        var v => throw new RefusedInputException($"--support: unknown mode '{v}'"),
                    };
                    break;
                case "--determinism": o.Determinism = true; break;
                case "--strict": o.Strict = true; break;
                case "--list": o.List = true; break;
                case "--help": case "-h": o.Help = true; break;
                default: throw new RefusedInputException($"unknown argument '{a}'");
            }
        }

        return o;
    }

    private static int[] ParseRates(string text)
    {
        var rates = new List<int>();
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int hz) || hz < 20 || hz > 1000)
            {
                throw new RefusedInputException($"--hz: '{part}' is not an integer rate in 20..1000");
            }

            rates.Add(hz);
        }

        return rates.Count > 0 ? rates.ToArray() : throw new RefusedInputException("--hz: no rate given");
    }

    /// <summary>Runs the harness. Returns the exit code; never throws for bad input (that is exit code 2).</summary>
    public static int Execute(HarnessOptions o, TextWriter log, TextWriter err)
    {
        try
        {
            return ExecuteCore(o, log);
        }
        catch (RefusedInputException ex)
        {
            err.WriteLine("REFUSED: " + ex.Message);
            return ExitRefused;
        }
    }

    private static int ExecuteCore(HarnessOptions o, TextWriter log)
    {
        if (o.Help)
        {
            log.WriteLine(Usage);
            return ExitPass;
        }

        if (o.List)
        {
            foreach (ScenarioDef d in Scenarios.All)
            {
                log.WriteLine($"{d.Name,-18} {d.Description}");
            }

            return ExitPass;
        }

        string pluginPath = o.PluginPath ?? throw new RefusedInputException("--plugin is required");
        string vehiclePath = o.VehiclePath ?? throw new RefusedInputException("--vehicle is required");
        string limitsPath = o.LimitsPath ?? throw new RefusedInputException("--limits is required");

        ScenarioDef[] selected = Scenarios.All;
        if (o.ScenarioNames != null)
        {
            selected = o.ScenarioNames.Select(n => Scenarios.Find(n) ?? throw new RefusedInputException($"--scenarios: unknown scenario '{n}' (see --list)")).ToArray();
        }

        VehicleSpec spec = Inputs.LoadVehicle(vehiclePath);
        PhysicsConfig baseConfig = Inputs.LoadConfig(o.ConfigPath);
        if (!File.Exists(limitsPath))
        {
            throw new RefusedInputException("limits: file not found: " + limitsPath);
        }

        LimitsFile limits = LimitsFile.Parse(File.ReadAllText(limitsPath));
        if (o.HandlingPath != null)
        {
            if (!File.Exists(o.HandlingPath))
            {
                throw new RefusedInputException("handling: file not found: " + o.HandlingPath);
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(o.HandlingPath));
            }
            catch (JsonException ex)
            {
                throw new RefusedInputException("handling: invalid JSON: " + ex.Message);
            }

            Environment.SetEnvironmentVariable(HandlingEnvVar, Path.GetFullPath(o.HandlingPath));
        }

        Func<IPhysicsPlugin> factory = Inputs.LoadPlugin(pluginPath);
        PhysicsPluginInfo info = Preflight(factory, spec, baseConfig, o.Rates);
        string pluginName = info.Name ?? "unnamed";
        Directory.CreateDirectory(o.OutDir);

        var results = new List<RunResult>();
        foreach (int hz in o.Rates)
        {
            PhysicsConfig config = WithRate(baseConfig, hz);
            var ctx = new ScenarioContext { NewPlugin = factory, Spec = spec, Config = config, Support = o.Support };
            foreach (ScenarioDef def in selected)
            {
                RunResult r = RunOne(def, ctx, info, limits, hz, o, pluginName);
                results.Add(r);
                PrintResult(log, r);
            }
        }

        int pass = results.Count(r => r.Verdict == "pass");
        int fail = results.Count(r => r.Verdict == "fail");
        int skipped = results.Count(r => r.Verdict == "skipped");
        int xfail = results.Count(r => r.Verdict == "xfail");
        int exit = fail > 0 || (o.Strict && (skipped > 0 || xfail > 0)) ? ExitFail : ExitPass;

        var summary = new
        {
            schema = "nightracer.physics-harness.summary/1",
            tool = new { runtime = RuntimeInformation.FrameworkDescription, os = RuntimeInformation.OSDescription, sdkApi = PhysicsSdk.CurrentApi.ToString() },
            plugin = new
            {
                name = info.Name,
                version = info.Version,
                requiredApi = info.RequiredApi.ToString(),
                provides = info.Provides.ToString(),
                dll = Path.GetFileName(pluginPath),
                dllSha256 = Inputs.Sha256File(pluginPath),
            },
            inputs = new
            {
                vehicle = Path.GetFileName(vehiclePath),
                vehicleSha256 = Inputs.Sha256File(vehiclePath),
                limits = Path.GetFileName(limitsPath),
                limitsSha256 = Inputs.Sha256File(limitsPath),
                config = o.ConfigPath == null ? null : Path.GetFileName(o.ConfigPath),
                handling = o.HandlingPath == null ? null : Path.GetFileName(o.HandlingPath),
                handlingSha256 = o.HandlingPath == null ? null : Inputs.Sha256File(o.HandlingPath),
            },
            support = o.Support.ToString().ToLowerInvariant(),
            seed = baseConfig.Seed,
            rates = o.Rates,
            determinismChecked = o.Determinism,
            fixtureNote = "Reference fixture only: not evidence of engine collisions or solver behaviour (RG-023/RG-028/RG-037).",
            totals = new { pass, fail, skipped, xfail },
            exitCode = exit,
            results,
        };
        File.WriteAllText(Path.Combine(o.OutDir, "summary.json"), JsonSerializer.Serialize(summary, SummaryJson) + "\n", new UTF8Encoding(false));
        log.WriteLine($"summary: pass={pass} fail={fail} skipped={skipped} xfail={xfail} exit={exit} -> {Path.Combine(o.OutDir, "summary.json")}");
        return exit;
    }

    private static PhysicsConfig WithRate(PhysicsConfig b, int hz) => new()
    {
        FixedDt = (float)(1.0 / hz),
        Gravity = b.Gravity,
        AirDensity = b.AirDensity,
        MaxForceN = b.MaxForceN,
        MaxTorqueNm = b.MaxTorqueNm,
        Seed = b.Seed,
    };

    private static PhysicsPluginInfo Preflight(Func<IPhysicsPlugin> factory, VehicleSpec spec, PhysicsConfig config, int[] rates)
    {
        IPhysicsPlugin plugin;
        try
        {
            plugin = factory();
        }
        catch (Exception ex)
        {
            throw new RefusedInputException("plugin: construction failed: " + (ex.InnerException ?? ex).Message);
        }

        PhysicsPluginInfo info = plugin.Info;
        CompatibilityResult compat = PhysicsSdk.CheckCompatibility(PhysicsSdk.CurrentApi, PhysicsCapabilities.PerWheelForces, in info);
        if (compat != CompatibilityResult.Compatible)
        {
            throw new RefusedInputException($"plugin '{info.Name}' is not compatible with SDK {PhysicsSdk.CurrentApi}: {compat}");
        }

        try
        {
            plugin.Initialize(WithRate(config, rates[0]), spec);
        }
        catch (Exception ex)
        {
            throw new RefusedInputException($"plugin '{info.Name}' refused the vehicle/config: {ex.Message}");
        }

        return info;
    }

    private static RunResult RunOne(ScenarioDef def, ScenarioContext ctx, PhysicsPluginInfo info, LimitsFile limits, int hz, HarnessOptions o, string pluginName)
    {
        PhysicsCapabilities missing = def.Needs & ~info.Provides;
        if (missing != PhysicsCapabilities.None)
        {
            return new RunResult { Scenario = def.Name, Hz = hz, Verdict = "skipped", Reason = "skipped (capability): plugin does not provide " + missing };
        }

        ScenarioLimits? lim = limits.Find(def.Name, pluginName);
        if (lim == null)
        {
            return new RunResult { Scenario = def.Name, Hz = hz, Verdict = "fail", Reason = $"no limits defined for scenario '{def.Name}' and plugin '{pluginName}'" };
        }

        if (lim.NotApplicable != null)
        {
            return new RunResult { Scenario = def.Name, Hz = hz, Verdict = "skipped", Reason = "skipped (not applicable): " + lim.NotApplicable };
        }

        ScenarioOutcome outcome;
        try
        {
            outcome = def.Run(ctx);
        }
        catch (Exception ex)
        {
            return new RunResult { Scenario = def.Name, Hz = hz, Verdict = "fail", Reason = "scenario aborted: " + ex.GetType().Name + ": " + ex.Message };
        }

        var checks = new List<CheckResult>();
        var metrics = outcome.Metrics.Items.ToDictionary(kv => kv.Key, kv => kv.Value);
        if (def.RequireCleanRun)
        {
            foreach (string key in new[] { "rejectedSteps", "pluginExceptions", "nonFiniteStateSteps", "telemetryNonFiniteSteps" })
            {
                double v = metrics[key] ?? double.NaN;
                checks.Add(new CheckResult("clean: " + key + " == 0", v == 0, "value=" + Fmt(v)));
            }
        }

        foreach (CodeCheck cc in outcome.Checks)
        {
            checks.Add(new CheckResult(cc.Name, cc.Pass, cc.Detail));
        }

        foreach ((string name, MetricLimit limit) in lim.Metrics.Select(kv => (kv.Key, kv.Value)))
        {
            double? v = metrics.TryGetValue(name, out double? mv) ? mv : null;
            bool ok = v.HasValue && (limit.Min == null || v.Value >= limit.Min.Value) && (limit.Max == null || v.Value <= limit.Max.Value);
            string range = $"[{(limit.Min.HasValue ? Fmt(limit.Min.Value) : "-inf")}, {(limit.Max.HasValue ? Fmt(limit.Max.Value) : "+inf")}]";
            checks.Add(new CheckResult("limit: " + name, ok, v.HasValue ? $"value={Fmt(v.Value)} limit={range}" : $"value=undefined limit={range}"));
        }

        bool? deterministic = null;
        if (o.Determinism)
        {
            string second = def.Run(ctx).Session.CsvSha256;
            deterministic = second == outcome.Session.CsvSha256;
            checks.Add(new CheckResult("determinism: two runs give the same CSV hash", deterministic.Value, outcome.Session.CsvSha256[..16] + " vs " + second[..16]));
        }

        bool allPass = checks.All(c => c.Pass);
        string verdict = allPass ? "pass" : "fail";
        string? reason = null;
        if (lim.ExpectedFailure != null)
        {
            verdict = allPass ? "fail" : "xfail";
            reason = allPass ? "unexpected pass: expectedFailure annotation is stale (" + lim.ExpectedFailure + ")" : "expected failure: " + lim.ExpectedFailure;
        }

        string csvName = $"{pluginName}_{def.Name}_{hz}hz.csv";
        File.WriteAllText(Path.Combine(o.OutDir, csvName), outcome.Session.CsvText, new UTF8Encoding(false));
        return new RunResult
        {
            Scenario = def.Name,
            Hz = hz,
            Verdict = verdict,
            Reason = reason,
            Metrics = metrics,
            Checks = checks,
            Csv = csvName,
            CsvSha256 = outcome.Session.CsvSha256,
            Steps = outcome.Session.Steps,
            Deterministic = deterministic,
        };
    }

    private static string Fmt(double v) => v.ToString("G6", CultureInfo.InvariantCulture);

    private static void PrintResult(TextWriter log, RunResult r)
    {
        log.WriteLine($"{r.Verdict.ToUpperInvariant(),-7} {r.Scenario,-18} {r.Hz,4} Hz  steps={r.Steps}{(r.Reason != null ? "  " + r.Reason : string.Empty)}");
        foreach (CheckResult c in r.Checks.Where(c => !c.Pass))
        {
            log.WriteLine($"          FAILED {c.Name}: {c.Detail}");
        }
    }
}
