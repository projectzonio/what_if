using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace WhatIf.Workshop.Server;

public sealed class WorkshopServerOptions
{
    public const int DefaultPort = 5280;

    public int Port { get; set; } = DefaultPort;
    public string? DataDir { get; set; }
    public string? StateDir { get; set; }
    public string? ModulesFilePath { get; set; }
    public Action<ModuleRegistry>? ConfigureRegistry { get; set; }
    public bool SuppressConsoleLogging { get; set; } = true;
    public string? ZonioUpstreamUrl { get; set; }
    public string? ZonioUpstreamPathPrefix { get; set; }
    public string? ZonioUpstreamTokenEnv { get; set; }
    public string? ZonioUpstreamBearerToken { get; set; }
    public string? ZonioRunsRoot { get; set; }
    public int ZonioPollIntervalMs { get; set; } = ZonioObserverOptions.DefaultPollIntervalMs;
    public string? ZonioPoolStatusPath { get; set; }
    public string? ZonioSupervisorAlarmsPath { get; set; }
    public string? ZonioSupervisorStatePath { get; set; }
    public string? ZonioDashboardUrl { get; set; }

    /// <summary>Directory of <c>server-requests.log</c> (WI-055). Null = <c>&lt;state-dir&gt;/logs</c>; the lab launcher passes its run directory.</summary>
    public string? LogDir { get; set; }

    /// <summary>Minimum level of the request log; Debug adds successful GET polling lines.</summary>
    public RequestLogLevel LogLevel { get; set; } = RequestLogLevel.Info;

    /// <summary>Tests that build many hosts can switch the file log off.</summary>
    public bool DisableRequestLog { get; set; }
}

public sealed class WorkshopServerHost : IAsyncDisposable
{
    public const string SiteFileName = "site.v0.json";
    public const string ModulesFileName = "modules.v0.json";
    public const string ZonioObserverRole = ZonioReadObserver.RoleName;
    public const string ZonioUnitBridgeRole = ZonioControlClient.RoleName;

    private readonly WebApplication _app;
    private readonly WorkshopEventHub _eventHub;
    private readonly WorkshopStateStore _stateStore;
    private readonly IZonioObserver? _zonioObserver;
    private readonly IZonioUnitBridge? _zonioUnitBridge;
    private readonly RequestLog _requestLog;
    private readonly List<string> _boundAddresses = new();

    public string DataDir { get; }
    public string StateDir => _stateStore.StateDir;
    public string ModulesFilePath { get; }
    public string DashboardUrl { get; }
    public string? RequestLogPath => _requestLog.FilePath;
    public RequestLog Log => _requestLog;
    public IReadOnlyList<string> BoundAddresses => _boundAddresses;
    public Uri BaseUri { get; private set; } = new("http://127.0.0.1:0");
    public int BoundPort => BaseUri.Port;

    private WorkshopServerHost(
        WebApplication app,
        WorkshopEventHub eventHub,
        WorkshopStateStore stateStore,
        IZonioObserver? zonioObserver,
        IZonioUnitBridge? zonioUnitBridge,
        RequestLog requestLog,
        string dataDir,
        string modulesFilePath,
        string dashboardUrl)
    {
        _app = app;
        _eventHub = eventHub;
        _stateStore = stateStore;
        _zonioObserver = zonioObserver;
        _zonioUnitBridge = zonioUnitBridge;
        _requestLog = requestLog;
        DataDir = dataDir;
        ModulesFilePath = modulesFilePath;
        DashboardUrl = dashboardUrl;
    }

    public static WorkshopServerHost Build(WorkshopServerOptions? options = null)
    {
        WorkshopServerOptions effective = options ?? new WorkshopServerOptions();
        if (effective.Port < 0 || effective.Port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"Port must be in 0..65535 (got {effective.Port}).");
        }

        string repoRoot = FindRepoRoot();
        string dataDir = Path.GetFullPath(
            !string.IsNullOrWhiteSpace(effective.DataDir)
                ? effective.DataDir!
                : Path.Combine(repoRoot, "data", "workshop"));
        string stateDir = Path.GetFullPath(
            !string.IsNullOrWhiteSpace(effective.StateDir)
                ? effective.StateDir!
                : Path.Combine(repoRoot, "artifacts", "workshop"));

        string modulesPath = ResolveModulesFilePath(effective.ModulesFilePath, stateDir, dataDir);
        if (!File.Exists(modulesPath))
        {
            throw new FileNotFoundException($"Workshop modules selection file not found: '{modulesPath}'.", modulesPath);
        }

        string sitePath = Path.Combine(dataDir, SiteFileName);
        if (!File.Exists(sitePath))
        {
            throw new FileNotFoundException($"Workshop site file not found: '{sitePath}'.", sitePath);
        }

        string resolvedDashboardUrl = ResolveDashboardUrl(effective.ZonioDashboardUrl, Environment.GetEnvironmentVariable);
        string resolvedUpstreamUrl = !string.IsNullOrWhiteSpace(effective.ZonioUpstreamUrl)
            ? effective.ZonioUpstreamUrl!.Trim()
            : (Environment.GetEnvironmentVariable("ZONIO_UPSTREAM_URL")?.Trim() is { Length: > 0 } envUp
                ? envUp
                : ZonioObserverOptions.DefaultUpstreamUrl);
        string resolvedUpstreamPrefix = effective.ZonioUpstreamPathPrefix != null
            ? ZonioReadObserver.NormalizePathPrefix(effective.ZonioUpstreamPathPrefix)
            : (Environment.GetEnvironmentVariable("ZONIO_UPSTREAM_PREFIX") is string envPrefix
                ? ZonioReadObserver.NormalizePathPrefix(envPrefix)
                : ZonioObserverOptions.DefaultUpstreamPathPrefix);
        string? resolvedBearerToken = !string.IsNullOrWhiteSpace(effective.ZonioUpstreamBearerToken)
            ? effective.ZonioUpstreamBearerToken
            : ReadOptionalTokenFromEnv(effective.ZonioUpstreamTokenEnv, Environment.GetEnvironmentVariable);
        string? resolvedRunsRoot = !string.IsNullOrWhiteSpace(effective.ZonioRunsRoot)
            ? effective.ZonioRunsRoot
            : (Environment.GetEnvironmentVariable("ZONIO_RUNS_ROOT")?.Trim() is { Length: > 0 } envRuns
                ? envRuns
                : null);
        int resolvedPollMs = effective.ZonioPollIntervalMs;
        if (resolvedPollMs == ZonioObserverOptions.DefaultPollIntervalMs
            && Environment.GetEnvironmentVariable("ZONIO_POLL_MS")?.Trim() is { Length: > 0 } envPollRaw)
        {
            resolvedPollMs = ParsePositiveInt(envPollRaw, "ZONIO_POLL_MS");
        }

        var stateStore = new WorkshopStateStore(stateDir);
        var moduleContext = new ModuleContext();
        ModuleRegistry registry = WorkshopDefaults.CreateRegistry(moduleContext);
        var zonioOpts = new ZonioObserverOptions
        {
            UpstreamUrl = resolvedUpstreamUrl,
            UpstreamPathPrefix = resolvedUpstreamPrefix,
            UpstreamBearerToken = resolvedBearerToken,
            RunsRoot = resolvedRunsRoot,
            PollIntervalMs = resolvedPollMs,
            PoolStatusPath = ResolveOptionalExistingPath(
                effective.ZonioPoolStatusPath,
                Path.Combine(repoRoot, ".planning", "what-if", "task_pool.json")),
            SupervisorAlarmsPath = ResolveOptionalExistingPath(
                effective.ZonioSupervisorAlarmsPath,
                Path.Combine(repoRoot, "artifacts", "pool-supervisor", "alarms.jsonl")),
            SupervisorStatePath = ResolveOptionalExistingPath(
                effective.ZonioSupervisorStatePath,
                Path.Combine(repoRoot, "artifacts", "pool-supervisor", "state.json")),
            DashboardUrl = resolvedDashboardUrl
        };

        registry.Register<IZonioObserver>(
            ZonioObserverRole,
            ZonioReadObserver.DefaultImplementation,
            _ => new ZonioReadObserver(zonioOpts));

        WorkshopEventHub? eventHub = null;
        Dictionary<string, BuildingDef>? buildingsRef = null;
        IClock? clockRef = null;
        WorkshopMountService? mountService = null;
        registry.Register<IZonioUnitBridge>(
            ZonioUnitBridgeRole,
            ZonioControlClient.DefaultImplementation,
            _ =>
            {
                var requestStore = new ZonioRequestStore(stateDir);
                mountService ??= new WorkshopMountService(stateDir, buildingsRef!, clockRef);
                var unitRegistry = new ZonioUnitRegistry(zonioOpts, requestStore, eventHub!, buildingsRef!, clockRef, mountService);
                return new ZonioControlClient(zonioOpts, requestStore, unitRegistry, eventHub!, buildingsRef!, clockRef);
            });
        effective.ConfigureRegistry?.Invoke(registry);

        ModuleSelection selection = ReadJsonFile<ModuleSelection>(modulesPath);
        SiteDef site = ReadJsonFile<SiteDef>(sitePath);

        IBuildingGenerator buildingGenerator = registry.Resolve<IBuildingGenerator>(
            WorkshopRoles.BuildingGenerator,
            selection,
            moduleContext);

        string[] buildingFiles = Directory.GetFiles(dataDir, "building.*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(buildingFiles, StringComparer.Ordinal);

        var buildings = new Dictionary<string, BuildingDef>(StringComparer.Ordinal);
        var buildingHeaders = new Dictionary<string, BuildingHeaderResponse>(StringComparer.Ordinal);
        buildingsRef = buildings;

        for (int i = 0; i < buildingFiles.Length; i++)
        {
            BuildingSpec spec = ReadJsonFile<BuildingSpec>(buildingFiles[i]);
            BuildingDef generated = buildingGenerator.Generate(spec);
            if (buildings.ContainsKey(generated.id))
            {
                throw new InvalidOperationException($"Duplicate building id '{generated.id}' in '{dataDir}'.");
            }

            buildings[generated.id] = generated;
            buildingHeaders[generated.id] = CreateBuildingHeader(generated);
            moduleContext.AddBuilding(generated);
        }

        ValidateSiteBuildings(site, buildings);

        IClock clock = registry.Resolve<IClock>(WorkshopRoles.Clock, selection, moduleContext);
        clockRef = clock;
        IElevator elevator = registry.Resolve<IElevator>(WorkshopRoles.Elevator, selection, moduleContext);
        eventHub = new WorkshopEventHub(clock);

        IZonioObserver? zonioObserver = null;
        if (selection.TryGet(ZonioObserverRole, out _))
        {
            zonioObserver = registry.Resolve<IZonioObserver>(ZonioObserverRole, selection, moduleContext);
        }

        IZonioUnitBridge? zonioUnitBridge = null;
        if (zonioObserver != null && selection.TryGet(ZonioUnitBridgeRole, out _))
        {
            zonioUnitBridge = registry.Resolve<IZonioUnitBridge>(ZonioUnitBridgeRole, selection, moduleContext);
            if (zonioObserver is ZonioReadObserver concreteObserver)
            {
                concreteObserver.PollObservedAsync = zonioUnitBridge.OnPollObservedAsync;
            }
        }
        mountService ??= (zonioUnitBridge as ZonioControlClient)?.MountService ?? new WorkshopMountService(stateDir, buildings, clock);

        ZonioBoardCatalogResponse? zonioBoardCatalog = null;
        if (zonioObserver != null)
        {
            string boardCatalogPath = Path.Combine(dataDir, ZonioBoardCatalog.CatalogFileName);
            if (File.Exists(boardCatalogPath))
            {
                zonioBoardCatalog = ZonioBoardCatalog.LoadFromFile(boardCatalogPath);
            }
        }

        if (zonioObserver != null)
        {
            long lastBroadcastMs = 0;
            zonioObserver.StateChanged += state =>
            {
                long nowMs = Environment.TickCount64;
                long prevMs = Volatile.Read(ref lastBroadcastMs);
                if (nowMs - prevMs < 250)
                {
                    return;
                }
                if (Interlocked.CompareExchange(ref lastBroadcastMs, nowMs, prevMs) != prevMs)
                {
                    return;
                }

                var msg = new ZonioStateEventMessage
                {
                    protocol = WorkshopProtocol.Version,
                    type = "zonio-state",
                    state = state
                };
                _ = Task.Run(() => eventHub.BroadcastZonioStateAsync(msg));
            };
        }

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        if (effective.SuppressConsoleLogging)
        {
            builder.Logging.ClearProviders();
        }

        builder.WebHost.UseUrls();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            // Protocol v0 has no authentication: strictly loopback IPv4 127.0.0.1 only.
            kestrel.Listen(IPAddress.Loopback, effective.Port);
        });

        WebApplication app = builder.Build();

        // WI-055: request log first in the pipeline so every endpoint (incl. 404 fallback and WebSocket upgrade) gets one line.
        var requestLog = new RequestLog(
            effective.DisableRequestLog
                ? null
                : (!string.IsNullOrWhiteSpace(effective.LogDir) ? effective.LogDir : Path.Combine(stateDir, "logs")),
            effective.LogLevel);
        app.Use((ctx, next) => requestLog.InvokeAsync(ctx, () => next(ctx)));
        requestLog.Write(
            RequestLogLevel.Info,
            "srv",
            "build modules=" + modulesPath
            + " reality1=" + (zonioObserver != null ? "on" : "off")
            + " bridge=" + (zonioUnitBridge != null ? "on" : "off")
            + " upstream=" + resolvedUpstreamUrl + resolvedUpstreamPrefix
            + " dashboard=" + resolvedDashboardUrl
            + " logLevel=" + RequestLog.LevelTag(effective.LogLevel));

        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15)
        });

        string viewerDir = ResolveViewerDir(repoRoot);
        MapProtocolV0Endpoints(
            app,
            site,
            registry,
            selection,
            clock,
            elevator,
            buildings,
            buildingHeaders,
            stateStore,
            eventHub,
            zonioObserver,
            zonioUnitBridge,
            mountService,
            zonioBoardCatalog,
            viewerDir,
            resolvedDashboardUrl,
            requestLog);

        return new WorkshopServerHost(app, eventHub, stateStore, zonioObserver, zonioUnitBridge, requestLog, dataDir, modulesPath, resolvedDashboardUrl);
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        await _app.StartAsync(ct);

        IServer server = _app.Services.GetRequiredService<IServer>();
        ICollection<string>? addresses = server.Features.Get<IServerAddressesFeature>()?.Addresses;
        _boundAddresses.Clear();
        if (addresses != null)
        {
            foreach (string addr in addresses)
            {
                _boundAddresses.Add(addr);
            }
        }

        if (_boundAddresses.Count == 0)
        {
            throw new InvalidOperationException("WorkshopServerHost started without any bound Kestrel addresses.");
        }

        BaseUri = new Uri(_boundAddresses[0], UriKind.Absolute);
        _requestLog.Write(RequestLogLevel.Info, "srv", "listening " + BaseUri.GetLeftPart(UriPartial.Authority) + " state=" + StateDir);
        _eventHub.Start();
        if (_zonioObserver != null)
        {
            await _zonioObserver.StartAsync(ct);
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_zonioObserver != null)
        {
            await _zonioObserver.StopAsync(ct);
        }
        await _eventHub.DisposeAsync();
        await _app.StopAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_zonioObserver != null)
        {
            await _zonioObserver.DisposeAsync();
        }
        if (_zonioUnitBridge != null)
        {
            await _zonioUnitBridge.DisposeAsync();
        }
        await _eventHub.DisposeAsync();
        await _app.DisposeAsync();
        _requestLog.Dispose();
    }

    private static void MapProtocolV0Endpoints(
        WebApplication app,
        SiteDef site,
        ModuleRegistry registry,
        ModuleSelection selection,
        IClock clock,
        IElevator elevator,
        Dictionary<string, BuildingDef> buildings,
        Dictionary<string, BuildingHeaderResponse> buildingHeaders,
        WorkshopStateStore stateStore,
        WorkshopEventHub eventHub,
        IZonioObserver? zonioObserver,
        IZonioUnitBridge? zonioUnitBridge,
        WorkshopMountService mountService,
        ZonioBoardCatalogResponse? zonioBoardCatalog,
        string viewerDir,
        string dashboardUrl,
        RequestLog requestLog)
    {
        app.MapGet("/v0/health", (HttpContext ctx) =>
        {
            var body = new HealthResponse
            {
                protocol = WorkshopProtocol.Version,
                ok = true,
                service = WorkshopProtocol.ServiceName,
                utc = WorkshopProtocol.FormatUtc(clock.UtcNow)
            };
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, body);
        });

        app.MapGet("/v0/site", (HttpContext ctx) =>
        {
            var body = new SiteResponse
            {
                protocol = WorkshopProtocol.Version,
                id = site.id ?? "",
                name = site.name ?? "",
                plots = site.plots ?? Array.Empty<PlotDef>()
            };
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, body);
        });

        app.MapGet("/v0/modules", (HttpContext ctx) =>
        {
            var body = new ModulesResponse
            {
                protocol = WorkshopProtocol.Version,
                manifests = registry.GetManifests(),
                selection = selection
            };
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, body);
        });

        app.MapGet("/v0/clock", (HttpContext ctx) =>
        {
            var body = new ClockResponse
            {
                protocol = WorkshopProtocol.Version,
                utc = WorkshopProtocol.FormatUtc(clock.UtcNow),
                source = clock.Source ?? ""
            };
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, body);
        });

        app.MapGet("/v0/state", (HttpContext ctx) =>
        {
            StateResponse snapshot = stateStore.GetSnapshot();
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, snapshot);
        });

        app.MapGet("/v0/buildings/{id}", (HttpContext ctx, string id) =>
        {
            if (!buildingHeaders.TryGetValue(id, out BuildingHeaderResponse? header))
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "building-not-found",
                    $"Unknown building id '{id}'.");
            }

            return WriteJsonAsync(ctx, StatusCodes.Status200OK, header);
        });

        app.MapGet("/v0/buildings/{id}/floors/{index}", (HttpContext ctx, string id, string index) =>
        {
            if (!buildings.TryGetValue(id, out BuildingDef? building))
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "building-not-found",
                    $"Unknown building id '{id}'.");
            }

            if (!int.TryParse(index, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int floorIndex)
                || floorIndex < 0
                || floorIndex >= building.floors.Length)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "floor-not-found",
                    $"Unknown floor index '{index}' for building '{id}' (valid range 0..{building.floors.Length - 1}).");
            }

            FloorDef floor = building.floors[floorIndex];
            var body = new FloorResponse
            {
                protocol = WorkshopProtocol.Version,
                index = floor.index,
                elevation = floor.elevation,
                height = floor.height,
                slabThickness = floor.slabThickness,
                bandId = floor.bandId ?? "",
                columns = floor.columns ?? Array.Empty<ColumnDef>(),
                slots = floor.slots ?? Array.Empty<SlotDef>(),
                homeFloorplan = floor.homeFloorplan
            };
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, body);
        });

        app.MapPost("/v0/elevator/request", async (HttpContext ctx) =>
        {
            ElevatorRequest? req;
            try
            {
                req = await JsonSerializer.DeserializeAsync<ElevatorRequest>(
                    ctx.Request.Body,
                    WorkshopProtocol.JsonOptions,
                    ctx.RequestAborted);
            }
            catch (JsonException ex)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "invalid-json", ex.Message);
                return;
            }

            if (req == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "missing-request", "Request body must contain an ElevatorRequest JSON object.");
                return;
            }

            ElevatorResult result = elevator.Request(req);
            if (result.ok)
            {
                string nowUtc = WorkshopProtocol.FormatUtc(clock.UtcNow);
                if (!string.IsNullOrWhiteSpace(req.occupantId))
                {
                    stateStore.UpdateOccupant(
                        req.occupantId,
                        req.buildingId ?? "",
                        result.floorIndex,
                        result.x,
                        result.y,
                        result.z,
                        nowUtc);
                }

                var movedEvt = new OccupantMovedEventMessage
                {
                    protocol = WorkshopProtocol.Version,
                    type = "occupant-moved",
                    occupantId = req.occupantId ?? "",
                    buildingId = req.buildingId ?? "",
                    shaftId = req.shaftId ?? "",
                    fromFloor = req.fromFloor,
                    toFloor = req.toFloor,
                    floorIndex = result.floorIndex,
                    x = result.x,
                    y = result.y,
                    z = result.z,
                    utc = nowUtc
                };
                await eventHub.BroadcastOccupantMovedAsync(movedEvt, ctx.RequestAborted);
            }

            var response = new ElevatorResponse
            {
                protocol = WorkshopProtocol.Version,
                ok = result.ok,
                reason = result.reason ?? "",
                floorIndex = result.floorIndex,
                x = result.x,
                y = result.y,
                z = result.z,
                durationSeconds = result.durationSeconds
            };
            await WriteJsonAsync(ctx, StatusCodes.Status200OK, response);
        });

        app.Map("/v0/events", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                await WriteErrorAsync(
                    ctx,
                    StatusCodes.Status400BadRequest,
                    "websocket-required",
                    "WebSocket upgrade is required for /v0/events.");
                return;
            }

            using System.Net.WebSockets.WebSocket ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await eventHub.HandleClientAsync(ws, ctx.RequestAborted);
        });

        app.MapGet("/v0/zonio/state", (HttpContext ctx) =>
        {
            if (zonioObserver == null)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "zonio-observer-disabled",
                    "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
            }
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, zonioObserver.GetState());
        });

        app.MapGet("/v0/zonio/series", (HttpContext ctx) =>
        {
            if (zonioObserver == null)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "zonio-observer-disabled",
                    "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
            }
            long sinceSeq = 0;
            if (ctx.Request.Query.TryGetValue("sinceSeq", out Microsoft.Extensions.Primitives.StringValues sinceRaw)
                && long.TryParse(sinceRaw.ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long parsedSince))
            {
                sinceSeq = parsedSince;
            }
            int maxPoints = 600;
            if (ctx.Request.Query.TryGetValue("maxPoints", out Microsoft.Extensions.Primitives.StringValues maxRaw)
                && int.TryParse(maxRaw.ToString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsedMax))
            {
                maxPoints = parsedMax;
            }
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, zonioObserver.GetSeries(sinceSeq, maxPoints));
        });

        app.MapGet("/v0/zonio/runs", (HttpContext ctx) =>
        {
            if (zonioObserver == null)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "zonio-observer-disabled",
                    "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
            }
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, zonioObserver.GetRuns());
        });

        app.MapGet("/v0/zonio/board-catalog", (HttpContext ctx) =>
        {
            if (zonioObserver == null)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "zonio-observer-disabled",
                    "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
            }
            if (zonioBoardCatalog == null)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "board-catalog-not-found",
                    $"Board catalog '{ZonioBoardCatalog.CatalogFileName}' was not found in data directory.");
            }
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, zonioBoardCatalog);
        });

        app.MapGet("/v0/zonio/units", (HttpContext ctx) =>
        {
            if (zonioObserver == null)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "zonio-observer-disabled",
                    "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
            }
            if (zonioUnitBridge == null)
            {
                return WriteErrorAsync(
                    ctx,
                    StatusCodes.Status404NotFound,
                    "zonio-unit-bridge-disabled",
                    "Role 'zonio-unit-bridge' is not enabled in the active ModuleSelection.");
            }
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, zonioUnitBridge.GetUnits());
        });

        app.MapPost("/v0/zonio/units", async (HttpContext ctx) =>
        {
            if (zonioObserver == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-observer-disabled", "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
                return;
            }
            if (zonioUnitBridge == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-unit-bridge-disabled", "Role 'zonio-unit-bridge' is not enabled in the active ModuleSelection.");
                return;
            }
            string rawBody = await ReadBodyStringAsync(ctx);
            string? hwToken = ctx.Request.Headers["x-fwtwin-hw-token"].FirstOrDefault();
            ZonioControlOutcome outcome = await zonioUnitBridge.CreateUnitAsync(rawBody, hwToken, ctx.RequestAborted);
            await WriteControlOutcomeAsync(ctx, outcome);
        });

        app.MapPost("/v0/zonio/units/{unitId}/remove", async (HttpContext ctx, string unitId) =>
        {
            if (zonioObserver == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-observer-disabled", "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
                return;
            }
            if (zonioUnitBridge == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-unit-bridge-disabled", "Role 'zonio-unit-bridge' is not enabled in the active ModuleSelection.");
                return;
            }
            string rawBody = await ReadBodyStringAsync(ctx);
            string? hwToken = ctx.Request.Headers["x-fwtwin-hw-token"].FirstOrDefault();
            ZonioControlOutcome outcome = await zonioUnitBridge.RemoveUnitAsync(unitId, rawBody, hwToken, ctx.RequestAborted);
            await WriteControlOutcomeAsync(ctx, outcome);
        });

        app.MapPost("/v0/zonio/units/{unitId}/placement", async (HttpContext ctx, string unitId) =>
        {
            if (zonioObserver == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-observer-disabled", "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
                return;
            }
            if (zonioUnitBridge == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-unit-bridge-disabled", "Role 'zonio-unit-bridge' is not enabled in the active ModuleSelection.");
                return;
            }
            string rawBody = await ReadBodyStringAsync(ctx);
            string? hwToken = ctx.Request.Headers["x-fwtwin-hw-token"].FirstOrDefault();
            ZonioControlOutcome outcome = await zonioUnitBridge.MutatePlacementAsync(unitId, rawBody, hwToken, ctx.RequestAborted);
            await WriteControlOutcomeAsync(ctx, outcome);
        });

        app.MapPost("/v0/zonio/units/{unitId}/control", async (HttpContext ctx, string unitId) =>
        {
            if (zonioObserver == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-observer-disabled", "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
                return;
            }
            if (zonioUnitBridge == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-unit-bridge-disabled", "Role 'zonio-unit-bridge' is not enabled in the active ModuleSelection.");
                return;
            }
            string rawBody = await ReadBodyStringAsync(ctx);
            string? hwToken = ctx.Request.Headers["x-fwtwin-hw-token"].FirstOrDefault();
            ZonioControlOutcome outcome = await zonioUnitBridge.ControlUnitAsync(unitId, rawBody, hwToken, ctx.RequestAborted);
            await WriteControlOutcomeAsync(ctx, outcome);
        });

        app.MapPost("/v0/zonio/links", async (HttpContext ctx) =>
        {
            if (zonioObserver == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-observer-disabled", "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
                return;
            }
            if (zonioUnitBridge == null)
            {
                await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-unit-bridge-disabled", "Role 'zonio-unit-bridge' is not enabled in the active ModuleSelection.");
                return;
            }
            string rawBody = await ReadBodyStringAsync(ctx);
            string? hwToken = ctx.Request.Headers["x-fwtwin-hw-token"].FirstOrDefault();
            ZonioControlOutcome outcome = await zonioUnitBridge.LinkAsync(rawBody, hwToken, ctx.RequestAborted);
            await WriteControlOutcomeAsync(ctx, outcome);
        });

        app.MapGet("/v0/zonio/requests/{requestId}", (HttpContext ctx, string requestId) =>
        {
            if (zonioObserver == null)
            {
                return WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-observer-disabled", "Role 'zonio-observer' is not enabled in the active ModuleSelection.");
            }
            if (zonioUnitBridge == null)
            {
                return WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "zonio-unit-bridge-disabled", "Role 'zonio-unit-bridge' is not enabled in the active ModuleSelection.");
            }
            ZonioAssemblyRequestResponse? req = zonioUnitBridge.GetRequest(requestId);
            if (req == null)
            {
                return WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "request-not-found", $"Unknown requestId '{requestId}'.");
            }
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, req);
        });

        // WI-055: the client opens the Zonio dashboard only after this check says reachable; before, the HUD button opened
        // https://localhost:3000 blind (ZonioHudPanel) and the player saw "connection refused" without any trace in a log.
        // ?url= lets the client probe the URL it would actually open (its own --zonio-dashboard-url); https only.
        app.MapGet("/v0/zonio/dashboard", async (HttpContext ctx) =>
        {
            string target = dashboardUrl;
            if (ctx.Request.Query.TryGetValue("url", out Microsoft.Extensions.Primitives.StringValues rawUrl) && !string.IsNullOrWhiteSpace(rawUrl.ToString()))
            {
                try
                {
                    target = ZonioReadObserver.ValidateDashboardUrl(rawUrl.ToString());
                }
                catch (ArgumentException ex)
                {
                    await WriteErrorAsync(ctx, StatusCodes.Status400BadRequest, "invalid-dashboard-url", ex.Message);
                    return;
                }
            }
            DashboardProbeResponse probe = await DashboardProbe.ProbeAsync(target, DashboardProbe.DefaultTimeoutMs, ctx.RequestAborted);
            probe.checkedUtc = WorkshopProtocol.FormatUtc(clock.UtcNow);
            ctx.Items[RequestLog.DetailItem] = "reachable=" + (probe.reachable ? "true" : "false") + " url=" + probe.url;
            requestLog.Write(
                probe.reachable ? RequestLogLevel.Info : RequestLogLevel.Warn,
                "dash",
                "probe url=" + probe.url + " reachable=" + (probe.reachable ? "true" : "false")
                + " http=" + probe.httpStatus.ToString(CultureInfo.InvariantCulture)
                + " addresses=" + DashboardProbe.FormatAddresses(probe.addresses)
                + " error=" + (string.IsNullOrEmpty(probe.error) ? "-" : probe.error));
            await WriteJsonAsync(ctx, StatusCodes.Status200OK, probe);
        });

        // WI-087: Semantic openings, spawnable fixtures (windows, luminaires, wall touch anchors), and parent-child mount links.
        app.MapGet("/v0/workshop/mounts", (HttpContext ctx) =>
        {
            string buildingId = ctx.Request.Query.TryGetValue("buildingId", out Microsoft.Extensions.Primitives.StringValues bRaw)
                && !string.IsNullOrWhiteSpace(bRaw.ToString())
                ? bRaw.ToString()
                : "building.skyscraper.v0";
            int floorIndex = 0;
            if (ctx.Request.Query.TryGetValue("floorIndex", out Microsoft.Extensions.Primitives.StringValues fRaw)
                && int.TryParse(fRaw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedFloor))
            {
                floorIndex = parsedFloor;
            }
            ZonioUnitDescriptor[] activeUnits = (zonioUnitBridge as ZonioControlClient)?.GetActiveUnitsSnapshot()
                ?? zonioUnitBridge?.GetUnits().units
                ?? Array.Empty<ZonioUnitDescriptor>();
            WorkshopMountsResponse body = mountService.GetMountsResponse(buildingId, floorIndex, activeUnits);
            return WriteJsonAsync(ctx, StatusCodes.Status200OK, body);
        });

        app.MapPost("/v0/workshop/fixtures", async (HttpContext ctx) =>
        {
            string rawBody = await ReadBodyStringAsync(ctx);
            ZonioUnitDescriptor[] activeUnits = (zonioUnitBridge as ZonioControlClient)?.GetActiveUnitsSnapshot()
                ?? zonioUnitBridge?.GetUnits().units
                ?? Array.Empty<ZonioUnitDescriptor>();
            (int status, WorkshopFixtureResponse? resp, ErrorResponse? err) = mountService.CreateFixture(rawBody, activeUnits);
            if (err != null)
            {
                await WriteJsonAsync(ctx, status, err);
                return;
            }
            await WriteJsonAsync(ctx, status, resp!);
        });

        app.MapPost("/v0/workshop/fixtures/{spawnId}/placement", async (HttpContext ctx, string spawnId) =>
        {
            string rawBody = await ReadBodyStringAsync(ctx);
            ZonioUnitDescriptor[] activeUnits = (zonioUnitBridge as ZonioControlClient)?.GetActiveUnitsSnapshot()
                ?? zonioUnitBridge?.GetUnits().units
                ?? Array.Empty<ZonioUnitDescriptor>();
            (int status, WorkshopFixtureResponse? resp, ErrorResponse? err) = mountService.MutateFixturePlacement(spawnId, rawBody, activeUnits);
            if (err != null)
            {
                await WriteJsonAsync(ctx, status, err);
                return;
            }
            await WriteJsonAsync(ctx, status, resp!);
        });

        app.MapPost("/v0/workshop/fixtures/{spawnId}/remove", async (HttpContext ctx, string spawnId) =>
        {
            string rawBody = await ReadBodyStringAsync(ctx);
            ZonioUnitDescriptor[] activeUnits = (zonioUnitBridge as ZonioControlClient)?.GetActiveUnitsSnapshot()
                ?? zonioUnitBridge?.GetUnits().units
                ?? Array.Empty<ZonioUnitDescriptor>();
            (int status, WorkshopFixtureResponse? resp, ErrorResponse? err) = mountService.RemoveFixture(spawnId, rawBody, activeUnits);
            if (err != null)
            {
                await WriteJsonAsync(ctx, status, err);
                return;
            }
            await WriteJsonAsync(ctx, status, resp!);
        });

        // WI-056: tail of the server request log for the console command //log [n] server (LogTailEndpoint.cs).
        LogTailEndpoint.Map(app, requestLog);

        app.MapGet("/viewer/", (HttpContext ctx) => WriteStaticFileAsync(ctx, Path.Combine(viewerDir, "index.html"), "text/html; charset=utf-8"));
        app.MapGet("/viewer/index.html", (HttpContext ctx) => WriteStaticFileAsync(ctx, Path.Combine(viewerDir, "index.html"), "text/html; charset=utf-8"));
        app.MapGet("/viewer/viewer.js", (HttpContext ctx) => WriteStaticFileAsync(ctx, Path.Combine(viewerDir, "viewer.js"), "application/javascript; charset=utf-8"));
        app.MapGet("/viewer/viewer.css", (HttpContext ctx) => WriteStaticFileAsync(ctx, Path.Combine(viewerDir, "viewer.css"), "text/css; charset=utf-8"));

        app.MapFallback((HttpContext ctx) =>
        {
            return WriteErrorAsync(
                ctx,
                StatusCodes.Status404NotFound,
                "not-found",
                $"Endpoint '{ctx.Request.Method} {ctx.Request.Path}' does not exist in Workshop protocol v0.");
        });
    }

    private static BuildingHeaderResponse CreateBuildingHeader(BuildingDef building)
    {
        FloorDef[] srcFloors = building.floors ?? Array.Empty<FloorDef>();
        var floorHeaders = new FloorHeaderDef[srcFloors.Length];
        for (int i = 0; i < srcFloors.Length; i++)
        {
            FloorDef f = srcFloors[i];
            floorHeaders[i] = new FloorHeaderDef
            {
                index = f.index,
                elevation = f.elevation,
                height = f.height,
                slabThickness = f.slabThickness,
                bandId = f.bandId ?? ""
            };
        }

        return new BuildingHeaderResponse
        {
            protocol = WorkshopProtocol.Version,
            id = building.id ?? "",
            width = building.width,
            depth = building.depth,
            slabThickness = building.slabThickness,
            floorCount = srcFloors.Length,
            totalHeight = building.totalHeight,
            core = building.core,
            floors = floorHeaders
        };
    }

    private static void ValidateSiteBuildings(SiteDef site, Dictionary<string, BuildingDef> buildings)
    {
        if (site.plots == null)
        {
            return;
        }

        for (int i = 0; i < site.plots.Length; i++)
        {
            PlotDef? p = site.plots[i];
            if (p != null && string.Equals(p.kind, PlotKinds.Building, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(p.buildingId))
            {
                if (!buildings.ContainsKey(p.buildingId))
                {
                    throw new InvalidOperationException(
                        $"Site '{site.id}' plot '{p.id}' references unknown buildingId '{p.buildingId}'.");
                }
            }
        }
    }

    private static string ResolveModulesFilePath(string? explicitModulesFile, string stateDir, string dataDir)
    {
        if (!string.IsNullOrWhiteSpace(explicitModulesFile))
        {
            return Path.GetFullPath(explicitModulesFile);
        }

        string stateOverride = Path.Combine(stateDir, ModulesFileName);
        if (File.Exists(stateOverride))
        {
            return stateOverride;
        }

        return Path.Combine(dataDir, ModulesFileName);
    }

    private static T ReadJsonFile<T>(string path)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);
        T? parsed = JsonSerializer.Deserialize<T>(json, WorkshopProtocol.JsonOptions);
        if (parsed == null)
        {
            throw new InvalidOperationException($"Failed to deserialize {typeof(T).Name} from '{path}'.");
        }
        return parsed;
    }

    private static async Task<string> ReadBodyStringAsync(HttpContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(ctx.RequestAborted);
    }

    private static Task WriteControlOutcomeAsync(HttpContext ctx, ZonioControlOutcome outcome)
    {
        if (outcome.Error != null)
        {
            ctx.Items[RequestLog.ErrorCodeItem] = outcome.Error.error;
            return WriteJsonAsync(ctx, outcome.StatusCode, outcome.Error);
        }
        if (outcome.ControlResponse != null)
        {
            ZonioUnitControlResponse c = outcome.ControlResponse;
            ctx.Items[RequestLog.DetailItem] = "unitId=" + c.unitId + " sim=" + c.simInstanceId + " cmd=\"" + c.command + "\" ctlStatus=" + c.status
                + (c.replayed ? " replayed=true" : "");
            return WriteJsonAsync(ctx, outcome.StatusCode, outcome.ControlResponse);
        }
        if (outcome.Response != null)
        {
            // request log: which assembly request this POST created and its first status (oracle evidence)
            ZonioAssemblyRequestResponse r = outcome.Response;
            if (!string.IsNullOrEmpty(r.errorCode))
            {
                ctx.Items[RequestLog.ErrorCodeItem] = r.errorCode;
            }
            ctx.Items[RequestLog.DetailItem] = "requestId=" + r.requestId + " op=" + r.operation + " reqStatus=" + r.status
                + (string.IsNullOrEmpty(r.unitId) ? "" : " unitId=" + r.unitId);
        }
        return WriteJsonAsync(ctx, outcome.StatusCode, outcome.Response);
    }

    private static Task WriteErrorAsync(HttpContext ctx, int statusCode, string code, string message)
    {
        ctx.Items[RequestLog.ErrorCodeItem] = code;
        var err = new ErrorResponse
        {
            protocol = WorkshopProtocol.Version,
            error = code,
            message = message
        };
        return WriteJsonAsync(ctx, statusCode, err);
    }

    private static Task WriteJsonAsync<T>(HttpContext ctx, int statusCode, T payload)
    {
        ctx.Response.StatusCode = statusCode;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        string json = JsonSerializer.Serialize(payload, WorkshopProtocol.JsonOptions);
        return ctx.Response.WriteAsync(json, Encoding.UTF8, ctx.RequestAborted);
    }

    private static string? ResolveOptionalExistingPath(string? explicitPath, string defaultCandidate)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Path.GetFullPath(explicitPath);
        }
        return File.Exists(defaultCandidate) ? defaultCandidate : null;
    }

    private static string ResolveViewerDir(string repoRoot)
    {
        string outputViewer = Path.Combine(AppContext.BaseDirectory, "wwwroot", "viewer");
        if (Directory.Exists(outputViewer))
        {
            return outputViewer;
        }
        return Path.Combine(repoRoot, "src", "WhatIf.Workshop.Server", "wwwroot", "viewer");
    }

    private static async Task WriteStaticFileAsync(HttpContext ctx, string filePath, string contentType)
    {
        if (!File.Exists(filePath))
        {
            await WriteErrorAsync(ctx, StatusCodes.Status404NotFound, "viewer-file-not-found", $"Static file '{Path.GetFileName(filePath)}' not found.");
            return;
        }
        ctx.Response.StatusCode = StatusCodes.Status200OK;
        ctx.Response.ContentType = contentType;
        string content = await File.ReadAllTextAsync(filePath, Encoding.UTF8, ctx.RequestAborted);
        await ctx.Response.WriteAsync(content, Encoding.UTF8, ctx.RequestAborted);
    }

    public static WorkshopServerOptions ParseCliArgs(string[] args, Func<string, string?>? getEnv = null)
    {
        Func<string, string?> env = getEnv ?? Environment.GetEnvironmentVariable;
        var options = new WorkshopServerOptions
        {
            SuppressConsoleLogging = true
        };

        bool sawUpstreamUrl = false;
        bool sawUpstreamPrefix = false;
        bool sawTokenEnv = false;
        bool sawDashboardUrl = false;
        bool sawPollMs = false;
        bool sawRunsRoot = false;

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
                case "--zonio-upstream-url":
                    options.ZonioUpstreamUrl = NextValue();
                    sawUpstreamUrl = true;
                    break;
                case "--zonio-upstream-prefix":
                    options.ZonioUpstreamPathPrefix = ZonioReadObserver.NormalizePathPrefix(NextValue());
                    sawUpstreamPrefix = true;
                    break;
                case "--zonio-upstream-token-env":
                    options.ZonioUpstreamTokenEnv = NextValue();
                    sawTokenEnv = true;
                    break;
                case "--zonio-dashboard-url":
                    options.ZonioDashboardUrl = ZonioReadObserver.ValidateDashboardUrl(NextValue());
                    sawDashboardUrl = true;
                    break;
                case "--zonio-poll-ms":
                    options.ZonioPollIntervalMs = ParsePositiveInt(NextValue(), "--zonio-poll-ms");
                    sawPollMs = true;
                    break;
                case "--zonio-runs-root":
                    options.ZonioRunsRoot = NextValue();
                    sawRunsRoot = true;
                    break;
                case "--log-dir":
                    options.LogDir = NextValue();
                    break;
                case "--log-level":
                    options.LogLevel = RequestLog.ParseLevel(NextValue());
                    break;
                case "--nologo":
                    break;
                default:
                    throw new ArgumentException($"Unknown argument '{arg}'.");
            }
        }

        if (!sawUpstreamUrl)
        {
            string? envUrl = env("ZONIO_UPSTREAM_URL");
            if (!string.IsNullOrWhiteSpace(envUrl))
            {
                options.ZonioUpstreamUrl = envUrl.Trim();
            }
        }

        if (!sawUpstreamPrefix)
        {
            string? envPrefix = env("ZONIO_UPSTREAM_PREFIX");
            if (envPrefix != null)
            {
                options.ZonioUpstreamPathPrefix = ZonioReadObserver.NormalizePathPrefix(envPrefix);
            }
        }

        if (!sawTokenEnv)
        {
            options.ZonioUpstreamTokenEnv = ZonioObserverOptions.DefaultUpstreamTokenEnvName;
        }
        options.ZonioUpstreamBearerToken = ReadOptionalTokenFromEnv(options.ZonioUpstreamTokenEnv, env);

        if (!sawDashboardUrl)
        {
            options.ZonioDashboardUrl = ResolveDashboardUrl(null, env);
        }

        if (!sawPollMs)
        {
            string? envPoll = env("ZONIO_POLL_MS");
            if (!string.IsNullOrWhiteSpace(envPoll))
            {
                options.ZonioPollIntervalMs = ParsePositiveInt(envPoll, "ZONIO_POLL_MS");
            }
        }

        if (!sawRunsRoot)
        {
            string? envRuns = env("ZONIO_RUNS_ROOT");
            if (!string.IsNullOrWhiteSpace(envRuns))
            {
                options.ZonioRunsRoot = envRuns.Trim();
            }
        }

        return options;
    }

    private static string ResolveDashboardUrl(string? explicitUrl, Func<string, string?> getEnv)
    {
        if (!string.IsNullOrWhiteSpace(explicitUrl))
        {
            return ZonioReadObserver.ValidateDashboardUrl(explicitUrl);
        }

        string? envDash = getEnv("ZONIO_DASHBOARD_URL");
        if (!string.IsNullOrWhiteSpace(envDash))
        {
            return ZonioReadObserver.ValidateDashboardUrl(envDash);
        }

        return ZonioObserverOptions.DefaultDashboardUrl;
    }

    private static string? ReadOptionalTokenFromEnv(string? envVarName, Func<string, string?> getEnv)
    {
        string name = string.IsNullOrWhiteSpace(envVarName)
            ? ZonioObserverOptions.DefaultUpstreamTokenEnvName
            : envVarName.Trim();
        string? value = getEnv(name);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static int ParsePositiveInt(string raw, string sourceName)
    {
        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value <= 0)
        {
            throw new ArgumentException($"{sourceName} must be a positive integer (got '{raw}').", sourceName);
        }
        return value;
    }

    public static string FindRepoRoot()
    {
        string[] candidates =
        {
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory
        };

        for (int i = 0; i < candidates.Length; i++)
        {
            DirectoryInfo? dir = new(candidates[i]);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "WhatIf.sln")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }

        return Directory.GetCurrentDirectory();
    }
}

/// <summary>Response of <c>GET /v0/zonio/dashboard</c> (WI-055).</summary>
[Serializable]
public sealed class DashboardProbeResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string url = "";
    public bool reachable;
    /// <summary>Empty when reachable; otherwise a short reason (invalid-url, dns, tcp per address, tls, http status, timeout).</summary>
    public string error = "";
    public int httpStatus;
    /// <summary>True when every resolved address is loopback; only then a self-signed certificate is accepted.</summary>
    public bool loopback;
    public double elapsedMs;
    public DashboardAddressProbe[] addresses = Array.Empty<DashboardAddressProbe>();
    public string checkedUtc = "";
}

/// <summary>TCP result of one resolved address (localhost resolves to ::1 and 127.0.0.1; the app may listen on only one of them).</summary>
[Serializable]
public sealed class DashboardAddressProbe
{
    public string address = "";
    public bool tcp;
    public string error = "";
}

/// <summary>
/// Reachability check of the Zonio dashboard URL (WI-055): DNS -> TCP connect per resolved address -> HTTPS GET.
/// A self-signed certificate is tolerated only when all addresses are loopback (local Zonio dev app, see Zonio
/// <c>vanilla_v1.11/doc_23_12_25/debug/README.md</c> "HTTPS note"); a remote host must present a valid certificate.
/// reachable = an HTTP response with status &lt; 500 came back.
/// </summary>
public static class DashboardProbe
{
    public const int DefaultTimeoutMs = 2000; // navrh, nezmereno: long enough for a cold local TLS handshake, short for the player

    public static async Task<DashboardProbeResponse> ProbeAsync(string url, int timeoutMs, CancellationToken ct)
    {
        var resp = new DashboardProbeResponse { url = url ?? "" };
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
                || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                resp.error = "invalid-url (https only)";
                return resp;
            }

            IPAddress[] addrs;
            if (IPAddress.TryParse(uri.DnsSafeHost, out IPAddress? literal))
            {
                addrs = new[] { literal };
            }
            else
            {
                try
                {
                    addrs = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, ct);
                }
                catch (System.Net.Sockets.SocketException ex)
                {
                    resp.error = "dns " + uri.DnsSafeHost + ": " + ex.SocketErrorCode;
                    return resp;
                }
            }
            resp.loopback = addrs.Length > 0 && addrs.All(IPAddress.IsLoopback);

            var probes = new DashboardAddressProbe[addrs.Length];
            bool anyTcp = false;
            for (int i = 0; i < addrs.Length; i++)
            {
                probes[i] = await ProbeTcpAsync(addrs[i], uri.Port, timeoutMs, ct);
                anyTcp |= probes[i].tcp;
            }
            resp.addresses = probes;
            if (!anyTcp)
            {
                resp.error = addrs.Length == 0 ? "dns: no address" : "tcp " + FormatAddresses(probes);
                return resp;
            }

            using var handler = new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromMilliseconds(timeoutMs),
                AllowAutoRedirect = false
            };
            if (resp.loopback)
            {
                // local dev app uses a self-signed certificate; accepted ONLY for loopback (never for a remote dashboard)
                handler.SslOptions.RemoteCertificateValidationCallback = static (_, _, _, _) => true;
            }
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
            try
            {
                using HttpResponseMessage r = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
                resp.httpStatus = (int)r.StatusCode;
                resp.reachable = resp.httpStatus < 500;
                if (!resp.reachable)
                {
                    resp.error = "http " + resp.httpStatus.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (HttpRequestException ex)
            {
                resp.error = "https: " + Shorten((ex.InnerException ?? ex).Message);
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                resp.error = "https: timeout " + timeoutMs.ToString(CultureInfo.InvariantCulture) + " ms";
            }
            return resp;
        }
        finally
        {
            resp.elapsedMs = Math.Round(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds, 1);
        }
    }

    static async Task<DashboardAddressProbe> ProbeTcpAsync(IPAddress addr, int port, int timeoutMs, CancellationToken ct)
    {
        var p = new DashboardAddressProbe { address = addr.ToString() };
        using var sock = new System.Net.Sockets.Socket(addr.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            await sock.ConnectAsync(addr, port, cts.Token);
            p.tcp = true;
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            p.error = ex.SocketErrorCode.ToString();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            p.error = "timeout";
        }
        return p;
    }

    public static string FormatAddresses(DashboardAddressProbe[] probes)
    {
        if (probes == null || probes.Length == 0) return "-";
        var sb = new StringBuilder();
        for (int i = 0; i < probes.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('[').Append(probes[i].address).Append("]:").Append(probes[i].tcp ? "ok" : probes[i].error);
        }
        return sb.ToString();
    }

    static string Shorten(string s) => s.Length > 160 ? s.Substring(0, 160) : s;
}
