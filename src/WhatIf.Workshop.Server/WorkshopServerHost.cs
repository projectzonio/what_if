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
}

public sealed class WorkshopServerHost : IAsyncDisposable
{
    public const string SiteFileName = "site.v0.json";
    public const string ModulesFileName = "modules.v0.json";

    private readonly WebApplication _app;
    private readonly WorkshopEventHub _eventHub;
    private readonly WorkshopStateStore _stateStore;
    private readonly List<string> _boundAddresses = new();

    public string DataDir { get; }
    public string StateDir => _stateStore.StateDir;
    public string ModulesFilePath { get; }
    public IReadOnlyList<string> BoundAddresses => _boundAddresses;
    public Uri BaseUri { get; private set; } = new("http://127.0.0.1:0");
    public int BoundPort => BaseUri.Port;

    private WorkshopServerHost(
        WebApplication app,
        WorkshopEventHub eventHub,
        WorkshopStateStore stateStore,
        string dataDir,
        string modulesFilePath)
    {
        _app = app;
        _eventHub = eventHub;
        _stateStore = stateStore;
        DataDir = dataDir;
        ModulesFilePath = modulesFilePath;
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

        var moduleContext = new ModuleContext();
        ModuleRegistry registry = WorkshopDefaults.CreateRegistry(moduleContext);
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
        IElevator elevator = registry.Resolve<IElevator>(WorkshopRoles.Elevator, selection, moduleContext);

        var stateStore = new WorkshopStateStore(stateDir);
        var eventHub = new WorkshopEventHub(clock);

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
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15)
        });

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
            eventHub);

        return new WorkshopServerHost(app, eventHub, stateStore, dataDir, modulesPath);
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
        _eventHub.Start();
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        await _eventHub.DisposeAsync();
        await _app.StopAsync(ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _eventHub.DisposeAsync();
        await _app.DisposeAsync();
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
        WorkshopEventHub eventHub)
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
                slots = floor.slots ?? Array.Empty<SlotDef>()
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

    private static Task WriteErrorAsync(HttpContext ctx, int statusCode, string code, string message)
    {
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
