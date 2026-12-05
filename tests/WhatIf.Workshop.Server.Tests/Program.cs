using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using WhatIf.Workshop;
using WhatIf.Workshop.Server;

// Console test runner for WhatIf.Workshop.Server (WI-014): exit 0 = ALL PASSED, 1 = a check failed.
internal static class Program
{
    private const double Eps = 1e-6;
    private static int _failures;

    private static void Check(string name, bool ok, string detail = "")
    {
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? " :: " + detail : "")}");
        if (!ok)
        {
            _failures++;
        }
    }

    private sealed class CustomTestElevator : IElevator
    {
        public ElevatorResult Request(ElevatorRequest r)
        {
            return new ElevatorResult
            {
                ok = true,
                reason = "custom-test-elevator",
                floorIndex = r.toFloor,
                x = 111.25,
                y = 222.5,
                z = 33.75,
                durationSeconds = 7.5
            };
        }
    }

    private static async Task<int> Main()
    {
        string repoRoot = WorkshopServerHost.FindRepoRoot();

        TestServerProjectConstraintsAndModuleDecoupling(repoRoot);
        TestSkyscraperAndSiteDataFiles(repoRoot);
        TestSiteLayoutGenerator(repoRoot);
        await TestLiveServerEndpointsWebSocketPersistenceAndModuleSwapAsync(repoRoot);
        await ZonioObserverTests.RunAllAsync(repoRoot, Check);
        await ZonioUnitBridgeTests.RunAllAsync(repoRoot, Check);
        await ZonioTelemetryTests.RunAllAsync(repoRoot, Check);
        await ZonioBoardCatalogTests.RunAllAsync(repoRoot, Check);
        await RequestLogDashboardTests.RunAllAsync(repoRoot, Check);
        await LogTailTests.RunAllAsync(repoRoot, Check);
        await WorkshopSpawnTests.RunAllAsync(repoRoot, Check);
        await WorkshopMountTests.RunAllAsync(repoRoot, Check);

        Console.WriteLine(_failures == 0
            ? "ALL WhatIf.Workshop.Server.Tests PASSED"
            : $"FAILED {_failures} check(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestServerProjectConstraintsAndModuleDecoupling(string repoRoot)
    {
        string csprojPath = Path.Combine(repoRoot, "src", "WhatIf.Workshop.Server", "WhatIf.Workshop.Server.csproj");
        Check("WhatIf.Workshop.Server.csproj exists", File.Exists(csprojPath), csprojPath);

        XDocument doc = XDocument.Load(csprojPath);
        string sdk = doc.Root?.Attribute("Sdk")?.Value ?? "";
        string tfm = "";
        foreach (XElement el in doc.Descendants("TargetFramework"))
        {
            tfm = el.Value.Trim();
        }
        int pkgCount = 0;
        foreach (XElement _ in doc.Descendants("PackageReference"))
        {
            pkgCount++;
        }
        bool refsWorkshop = false;
        foreach (XElement el in doc.Descendants("ProjectReference"))
        {
            string inc = el.Attribute("Include")?.Value ?? "";
            if (inc.Contains("WhatIf.Workshop.csproj", StringComparison.Ordinal))
            {
                refsWorkshop = true;
            }
        }

        Check("Server csproj uses Microsoft.NET.Sdk.Web on net8.0 with 0 NuGet packages and references WhatIf.Workshop",
            sdk == "Microsoft.NET.Sdk.Web" && tfm == "net8.0" && pkgCount == 0 && refsWorkshop,
            $"sdk={sdk}, tfm={tfm}, packages={pkgCount}, refsWorkshop={refsWorkshop}");

        string serverSrcDir = Path.Combine(repoRoot, "src", "WhatIf.Workshop.Server");
        bool referencesConcreteImpl = false;
        string concreteHit = "";
        string[] forbiddenTokens = { "TeleportElevator", "SystemClock", "new BuildingGenerator" };
        foreach (string csFile in Directory.GetFiles(serverSrcDir, "*.cs", SearchOption.AllDirectories))
        {
            string src = File.ReadAllText(csFile);
            foreach (string token in forbiddenTokens)
            {
                if (src.Contains(token, StringComparison.Ordinal))
                {
                    referencesConcreteImpl = true;
                    concreteHit = $"{Path.GetFileName(csFile)}:{token}";
                    break;
                }
            }
        }
        Check("Server resolves implementations solely via ModuleRegistry (no direct concrete class coupling)",
            !referencesConcreteImpl,
            concreteHit);

        string protocolDocPath = Path.Combine(repoRoot, "architecture", "workshop", "PROTOCOL-v0.md");
        Check("PROTOCOL-v0.md exists", File.Exists(protocolDocPath), protocolDocPath);
    }

    private static void TestSkyscraperAndSiteDataFiles(string repoRoot)
    {
        string dataDir = Path.Combine(repoRoot, "data", "workshop");
        string buildingPath = Path.Combine(dataDir, "building.skyscraper.v0.json");
        string sitePath = Path.Combine(dataDir, "site.v0.json");
        string modulesPath = Path.Combine(dataDir, "modules.v0.json");

        Check("data/workshop files exist",
            File.Exists(buildingPath) && File.Exists(sitePath) && File.Exists(modulesPath));

        BuildingSpec spec = JsonSerializer.Deserialize<BuildingSpec>(
            File.ReadAllText(buildingPath, Encoding.UTF8),
            WorkshopProtocol.JsonOptions)!;
        BuildingDef building = BuildingGenerator.Generate(spec);

        Check("building.skyscraper.v0 has 108 floors and totalHeight = 414.8 m +- 0.01 m",
            building.floors.Length == 108 && Math.Abs(building.totalHeight - 414.8) <= 0.01,
            string.Format(CultureInfo.InvariantCulture, "floors={0}, totalHeight={1:F3}", building.floors.Length, building.totalHeight));

        Check("building.skyscraper.v0 footprint 160 x 120 m and core (62, 50) 36 x 20 m",
            Math.Abs(building.width - 160.0) < Eps
            && Math.Abs(building.depth - 120.0) < Eps
            && Math.Abs(building.core.x - 62.0) < Eps
            && Math.Abs(building.core.z - 50.0) < Eps
            && Math.Abs(building.core.width - 36.0) < Eps
            && Math.Abs(building.core.depth - 20.0) < Eps);

        int elevCount = 0;
        int stairCount = 0;
        bool shaftsInsideCore = true;
        bool shaftsOverlap = false;
        ShaftDef[] shafts = building.core.shafts;
        for (int i = 0; i < shafts.Length; i++)
        {
            ShaftDef s = shafts[i];
            if (s.kind == ShaftKinds.Elevator)
            {
                elevCount++;
            }
            else if (s.kind == ShaftKinds.Stair)
            {
                stairCount++;
            }

            if (!RectInside(s.x, s.z, s.width, s.depth, building.core.x, building.core.z, building.core.width, building.core.depth))
            {
                shaftsInsideCore = false;
            }
            for (int j = 0; j < i; j++)
            {
                ShaftDef prev = shafts[j];
                if (RectsOverlap(s.x, s.z, s.width, s.depth, prev.x, prev.z, prev.width, prev.depth))
                {
                    shaftsOverlap = true;
                }
            }
        }
        Check("building.skyscraper.v0 has 8 elevators + 2 stairs inside core without overlap",
            elevCount == 8 && stairCount == 2 && shaftsInsideCore && !shaftsOverlap,
            $"elevators={elevCount}, stairs={stairCount}, insideCore={shaftsInsideCore}, overlap={shaftsOverlap}");

        string[] expectedBandIds = { "tech-base", "datacenter", "karting", "shooting", "tech-mid", "tech-top" };
        var actualBandIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (FloorBandSpec b in spec.bands)
        {
            actualBandIds.Add(b.id);
        }
        bool allBandsNamed = true;
        foreach (string expected in expectedBandIds)
        {
            if (!actualBandIds.Contains(expected))
            {
                allBandsNamed = false;
            }
        }
        Check("building.skyscraper.v0 defines all 6 named bands", allBandsNamed);

        FloorDef floor5 = building.floors[5];
        int floor5InteriorCols = CountInteriorColumns(floor5);
        Check("floor 5 (karting) has 0 interior columns",
            floor5.bandId == "karting" && floor5InteriorCols == 0 && floor5.columns.Length > 0,
            $"bandId={floor5.bandId}, totalCols={floor5.columns.Length}, interiorCols={floor5InteriorCols}");

        SiteDef site = JsonSerializer.Deserialize<SiteDef>(
            File.ReadAllText(sitePath, Encoding.UTF8),
            WorkshopProtocol.JsonOptions)!;

        bool hasBuildingPlot = false;
        bool hasSubstationPlot = false;
        bool hasGeneratorPlot = false;
        bool hasRange300Plot = false;
        bool hasStreetPlot = false;
        bool plotsOverlap = false;
        string overlapDetail = "";

        for (int i = 0; i < site.plots.Length; i++)
        {
            PlotDef p = site.plots[i];
            if (p.kind == PlotKinds.Building
                && p.buildingId == "building.skyscraper.v0"
                && Math.Abs(p.width - 160.0) < Eps
                && Math.Abs(p.depth - 120.0) < Eps)
            {
                hasBuildingPlot = true;
            }
            if (p.kind == PlotKinds.Substation
                && Math.Abs(p.width - 40.0) < Eps
                && Math.Abs(p.depth - 60.0) < Eps)
            {
                hasSubstationPlot = true;
            }
            if (p.kind == PlotKinds.GeneratorYard
                && Math.Abs(p.width * p.depth - 2700.0) <= 100.0)
            {
                hasGeneratorPlot = true;
            }
            if ((p.id == "range-300" || p.kind == "range-300")
                && Math.Max(p.width, p.depth) >= 300.0 - Eps
                && Math.Min(p.width, p.depth) >= 20.0 - Eps)
            {
                hasRange300Plot = true;
            }
            if (p.kind == PlotKinds.Street)
            {
                hasStreetPlot = true;
            }

            for (int j = 0; j < i; j++)
            {
                PlotDef prev = site.plots[j];
                if (RectsOverlap(p.x, p.z, p.width, p.depth, prev.x, prev.z, prev.width, prev.depth))
                {
                    plotsOverlap = true;
                    overlapDetail = $"{prev.id} overlaps {p.id}";
                }
            }
        }

        Check("site.v0.json contains building (160x120), substation (40x60), generator-yard (~2700 m2), range-300 (>=300x20), and streets",
            hasBuildingPlot && hasSubstationPlot && hasGeneratorPlot && hasRange300Plot && hasStreetPlot);
        Check("site.v0.json plots do not overlap", !plotsOverlap, overlapDetail);
    }

    private static void TestSiteLayoutGenerator(string repoRoot)
    {
        Check("PlotKinds.Range300 is \"range-300\"",
            string.Equals(PlotKinds.Range300, "range-300", StringComparison.Ordinal),
            PlotKinds.Range300);
        Check("SiteLayoutGenerator.Range300PlotKind aliases PlotKinds.Range300",
            string.Equals(SiteLayoutGenerator.Range300PlotKind, PlotKinds.Range300, StringComparison.Ordinal),
            SiteLayoutGenerator.Range300PlotKind);

        string siteJson = File.ReadAllText(Path.Combine(repoRoot, "data", "workshop", "site.v0.json"), Encoding.UTF8);
        SiteDef site = JsonSerializer.Deserialize<SiteDef>(siteJson, WorkshopProtocol.JsonOptions)!;

        SiteElementDef[] first = SiteLayoutGenerator.Generate(site);
        SiteElementDef[] second = SiteLayoutGenerator.Generate(site);

        bool deterministic = first.Length == second.Length && first.Length > 0;
        for (int i = 0; deterministic && i < first.Length; i++)
        {
            SiteElementDef a = first[i];
            SiteElementDef b = second[i];
            if (!string.Equals(a.plotId, b.plotId, StringComparison.Ordinal)
                || !string.Equals(a.kind, b.kind, StringComparison.Ordinal)
                || a.x != b.x
                || a.y != b.y
                || a.z != b.z
                || a.width != b.width
                || a.height != b.height
                || a.depth != b.depth)
            {
                deterministic = false;
            }
        }
        Check("SiteLayoutGenerator is deterministic on site.v0.json", deterministic, $"elements={first.Length}");

        var plotsById = new Dictionary<string, PlotDef>(StringComparer.Ordinal);
        foreach (PlotDef p in site.plots)
        {
            plotsById[p.id] = p;
        }

        bool allInside = true;
        string insideDetail = "";
        bool anyOverlap = false;
        string overlapDetail = "";

        var elementsByPlot = new Dictionary<string, List<SiteElementDef>>(StringComparer.Ordinal);
        foreach (SiteElementDef el in first)
        {
            if (!plotsById.TryGetValue(el.plotId, out PlotDef? plot))
            {
                allInside = false;
                insideDetail = $"unknown plotId '{el.plotId}'";
                break;
            }
            if (el.width <= 0 || el.height <= 0 || el.depth <= 0 || el.y < -Eps
                || !RectInside(el.x, el.z, el.width, el.depth, 0.0, 0.0, plot.width, plot.depth))
            {
                allInside = false;
                insideDetail = $"{el.plotId}/{el.kind} ({el.x},{el.y},{el.z} {el.width}x{el.height}x{el.depth}) outside {plot.width}x{plot.depth}";
                break;
            }
            if (!elementsByPlot.TryGetValue(el.plotId, out List<SiteElementDef>? list))
            {
                list = new List<SiteElementDef>();
                elementsByPlot[el.plotId] = list;
            }
            for (int j = 0; j < list.Count; j++)
            {
                SiteElementDef prev = list[j];
                if (RectsOverlap(el.x, el.z, el.width, el.depth, prev.x, prev.z, prev.width, prev.depth))
                {
                    anyOverlap = true;
                    overlapDetail = $"{el.plotId}: {prev.kind} overlaps {el.kind}";
                    break;
                }
            }
            list.Add(el);
        }
        Check("SiteLayoutGenerator elements lie inside their plots", allInside, insideDetail);
        Check("SiteLayoutGenerator elements on the same plot do not overlap", !anyOverlap, overlapDetail);

        // Verify range-300: firing-line, target-line at 300 m, backstop-berm, 2 side-berms
        List<SiteElementDef> rangeEls = elementsByPlot.TryGetValue("range-300", out var rList) ? rList : new List<SiteElementDef>();
        SiteElementDef? firingLine = rangeEls.Find(e => e.kind == SiteElementKinds.FiringLine);
        SiteElementDef? targetLine = rangeEls.Find(e => e.kind == SiteElementKinds.TargetLine);
        int backstops = rangeEls.FindAll(e => e.kind == SiteElementKinds.BackstopBerm).Count;
        int sideBerms = rangeEls.FindAll(e => e.kind == SiteElementKinds.SideBerm).Count;
        double rangeDistance = (firingLine != null && targetLine != null)
            ? Math.Abs((targetLine.x + targetLine.width * 0.5) - (firingLine.x + firingLine.width * 0.5))
            : -1.0;
        Check("range-300 has firing-line, target-line at 300 m, backstop-berm, and 2 side-berms",
            firingLine != null && targetLine != null && backstops == 1 && sideBerms == 2 && Math.Abs(rangeDistance - 300.0) < Eps,
            $"dist={rangeDistance}, backstops={backstops}, sideBerms={sideBerms}");

        // Verify substation: 4 transformers, 1 control-house, fence
        List<SiteElementDef> subEls = elementsByPlot.TryGetValue("substation", out var sList) ? sList : new List<SiteElementDef>();
        int transformers = subEls.FindAll(e => e.kind == SiteElementKinds.Transformer).Count;
        int controlHouses = subEls.FindAll(e => e.kind == SiteElementKinds.ControlHouse).Count;
        int subFences = subEls.FindAll(e => e.kind == SiteElementKinds.Fence).Count;
        Check("substation has 4 transformers, 1 control-house, and perimeter fence",
            transformers == 4 && controlHouses == 1 && subFences == 4,
            $"transformers={transformers}, controlHouses={controlHouses}, fences={subFences}");

        // Verify generator-yard: generator containers and fence
        List<SiteElementDef> genEls = elementsByPlot.TryGetValue("generator-yard", out var gList) ? gList : new List<SiteElementDef>();
        int genContainers = genEls.FindAll(e => e.kind == SiteElementKinds.GeneratorContainer).Count;
        int genFences = genEls.FindAll(e => e.kind == SiteElementKinds.Fence).Count;
        Check("generator-yard has generator containers and perimeter fence",
            genContainers == 27 && genFences == 4,
            $"containers={genContainers}, fences={genFences}");

        // Verify unknown / non-outdoor plot kinds return empty
        var unknownSite = new SiteDef
        {
            id = "unknown-site",
            plots = new[]
            {
                new PlotDef { id = "p-unknown", kind = "helipad", x = 0, z = 0, width = 50, depth = 50 },
                new PlotDef { id = "p-empty", kind = PlotKinds.Empty, x = 50, z = 0, width = 50, depth = 50 },
                new PlotDef { id = "p-street", kind = PlotKinds.Street, x = 0, z = 50, width = 100, depth = 12 },
                new PlotDef { id = "p-building", kind = PlotKinds.Building, x = 0, z = 70, width = 100, depth = 100 }
            }
        };
        SiteElementDef[] unknownResult = SiteLayoutGenerator.Generate(unknownSite);
        Check("unknown and non-outdoor plot kinds return empty", unknownResult.Length == 0, $"count={unknownResult.Length}");

        // Verify Z-major range-300 orientation
        var zRangeSite = new SiteDef
        {
            id = "z-range",
            plots = new[] { new PlotDef { id = "r-z", kind = PlotKinds.Range300, x = 0, z = 0, width = 30, depth = 320 } }
        };
        SiteElementDef[] zRangeEls = SiteLayoutGenerator.Generate(zRangeSite);
        SiteElementDef? zFiring = Array.Find(zRangeEls, e => e.kind == SiteElementKinds.FiringLine);
        SiteElementDef? zTarget = Array.Find(zRangeEls, e => e.kind == SiteElementKinds.TargetLine);
        double zDist = (zFiring != null && zTarget != null)
            ? Math.Abs((zTarget.z + zTarget.depth * 0.5) - (zFiring.z + zFiring.depth * 0.5))
            : -1.0;
        Check("Z-major range-300 places firing-line and target-line 300 m apart along Z",
            zFiring != null && zTarget != null && Math.Abs(zDist - 300.0) < Eps,
            $"zDist={zDist}");

        // Dimension sweep: every integer (width, depth) must either throw ArgumentException or produce valid non-overlapping elements
        CheckPlotDimensionSweep("substation", PlotKinds.Substation, 20, 60, 30, 80);
        CheckPlotDimensionSweep("generator-yard", PlotKinds.GeneratorYard, 5, 80, 5, 80);
        CheckPlotDimensionSweep("range-300 X-major", PlotKinds.Range300, 300, 340, 3, 40);
        CheckPlotDimensionSweep("range-300 Z-major", PlotKinds.Range300, 3, 40, 300, 340);
    }

    private static void CheckPlotDimensionSweep(string label, string plotKind, int minW, int maxW, int minD, int maxD)
    {
        int accepted = 0;
        string firstFailure = "";

        for (int w = minW; w <= maxW && firstFailure.Length == 0; w++)
        {
            for (int d = minD; d <= maxD && firstFailure.Length == 0; d++)
            {
                var site = new SiteDef
                {
                    id = "sweep",
                    plots = new[]
                    {
                        new PlotDef { id = "p", kind = plotKind, x = 0, z = 0, width = w, depth = d }
                    }
                };

                SiteElementDef[] els;
                try
                {
                    els = SiteLayoutGenerator.Generate(site);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                accepted++;
                for (int i = 0; i < els.Length && firstFailure.Length == 0; i++)
                {
                    SiteElementDef el = els[i];
                    if (el.width <= 0 || el.height <= 0 || el.depth <= 0 || el.y < -Eps
                        || !RectInside(el.x, el.z, el.width, el.depth, 0.0, 0.0, w, d))
                    {
                        firstFailure = $"{w}x{d}: {el.kind} ({el.x},{el.y},{el.z} {el.width}x{el.height}x{el.depth}) outside";
                        break;
                    }
                    for (int j = 0; j < i; j++)
                    {
                        SiteElementDef prev = els[j];
                        if (RectsOverlap(el.x, el.z, el.width, el.depth, prev.x, prev.z, prev.width, prev.depth))
                        {
                            firstFailure = $"{w}x{d}: {prev.kind} overlaps {el.kind}";
                            break;
                        }
                    }
                }
            }
        }

        Check($"{label} sweep ({minW}-{maxW} x {minD}-{maxD}) has >= 1 valid size and no invalid/overlapping layouts",
            accepted > 0 && firstFailure.Length == 0,
            firstFailure.Length > 0 ? firstFailure : $"accepted={accepted}");
    }

    private static async Task TestLiveServerEndpointsWebSocketPersistenceAndModuleSwapAsync(string repoRoot)
    {
        string tempStateDir = Path.Combine(
            repoRoot,
            "artifacts",
            "tmp",
            "workshop-server-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        try
        {
            ShaftDef? elevShaft = null;
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = tempStateDir
            }))
            {
                await host.StartAsync();

                Check("Server binds exclusively to 127.0.0.1 on a free port",
                    host.BoundAddresses.Count == 1
                    && host.BaseUri.Host == "127.0.0.1"
                    && IPAddress.Parse(host.BaseUri.Host).Equals(IPAddress.Loopback)
                    && host.BoundPort > 0,
                    string.Join(", ", host.BoundAddresses));

                string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

                // 1) GET /v0/health
                (HttpStatusCode healthCode, string healthJson) = await GetRawAsync(http, baseUrl + "/v0/health");
                HealthResponse health = DeserializeWithProtocolV0<HealthResponse>(healthJson, "GET /v0/health");
                Check("GET /v0/health returns 200 ok=true",
                    healthCode == HttpStatusCode.OK && health.ok && health.service == WorkshopProtocol.ServiceName);

                // 2) GET /v0/site
                (HttpStatusCode siteCode, string siteJson) = await GetRawAsync(http, baseUrl + "/v0/site");
                SiteDef site = DeserializeWithProtocolV0<SiteDef>(siteJson, "GET /v0/site");
                Check("GET /v0/site returns SiteDef with plots",
                    siteCode == HttpStatusCode.OK && site.id == "site.workshop.v0" && site.plots.Length >= 5);

                // 3) GET /v0/modules
                (HttpStatusCode modCode, string modJson) = await GetRawAsync(http, baseUrl + "/v0/modules");
                ModulesResponse modules = DeserializeWithProtocolV0<ModulesResponse>(modJson, "GET /v0/modules");
                Check("GET /v0/modules returns manifests from registry.GetManifests() + active selection",
                    modCode == HttpStatusCode.OK
                    && modules.manifests.Length >= 3
                    && modules.selection.TryGet(WorkshopRoles.Clock, out string clockImpl) && clockImpl == "pc"
                    && modules.selection.TryGet(WorkshopRoles.Elevator, out string elevImpl) && elevImpl == "teleport"
                    && modules.selection.TryGet(WorkshopRoles.BuildingGenerator, out string genImpl) && genImpl == "grid-v0");

                // 4) GET /v0/clock
                (HttpStatusCode clockCode, string clockJson) = await GetRawAsync(http, baseUrl + "/v0/clock");
                ClockResponse clockResp = DeserializeWithProtocolV0<ClockResponse>(clockJson, "GET /v0/clock");
                bool validClockUtc = DateTimeOffset.TryParse(clockResp.utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedUtc)
                    && Math.Abs((DateTimeOffset.UtcNow - parsedUtc).TotalSeconds) < 30.0;
                Check("GET /v0/clock returns UTC timestamp and source=pc",
                    clockCode == HttpStatusCode.OK && clockResp.source == "pc" && validClockUtc,
                    clockResp.utc);

                // 5) GET /v0/buildings/{id} (header without columns/slots)
                (HttpStatusCode bldCode, string bldJson) = await GetRawAsync(http, baseUrl + "/v0/buildings/building.skyscraper.v0");
                BuildingHeaderResponse header = DeserializeWithProtocolV0<BuildingHeaderResponse>(bldJson, "GET /v0/buildings/{id}");
                using (JsonDocument bldDoc = JsonDocument.Parse(bldJson))
                {
                    bool hasColumnsOrSlots = JsonContainsProperty(bldDoc.RootElement, "columns")
                        || JsonContainsProperty(bldDoc.RootElement, "slots");
                    Check("GET /v0/buildings/building.skyscraper.v0 header omits columns and slots",
                        bldCode == HttpStatusCode.OK
                        && !hasColumnsOrSlots
                        && header.floorCount == 108
                        && header.floors.Length == 108
                        && Math.Abs(header.totalHeight - 414.8) <= 0.01
                        && header.core.shafts.Length == 10,
                        $"bytes={bldJson.Length}, hasColumnsOrSlots={hasColumnsOrSlots}");
                }
                elevShaft = header.core.shafts[0];

                // 6) GET /v0/buildings/{id}/floors/5
                (HttpStatusCode flrCode, string flrJson) = await GetRawAsync(http, baseUrl + "/v0/buildings/building.skyscraper.v0/floors/5");
                FloorDef floor5 = DeserializeWithProtocolV0<FloorDef>(flrJson, "GET /v0/buildings/{id}/floors/5");
                int interiorCols = CountInteriorColumns(floor5);
                Check("GET /v0/buildings/building.skyscraper.v0/floors/5 returns full FloorDef with 0 interior columns",
                    flrCode == HttpStatusCode.OK
                    && floor5.index == 5
                    && floor5.bandId == "karting"
                    && Math.Abs(floor5.height - 12.0) < Eps
                    && interiorCols == 0
                    && floor5.columns.Length > 0
                    && floor5.slots.Length > 0,
                    $"cols={floor5.columns.Length}, interiorCols={interiorCols}, slots={floor5.slots.Length}");

                // 7) 404 checks for unknown building id and floor index
                (HttpStatusCode unkBldCode, string unkBldJson) = await GetRawAsync(http, baseUrl + "/v0/buildings/missing-building");
                ErrorResponse unkBldErr = DeserializeWithProtocolV0<ErrorResponse>(unkBldJson, "404 unknown building");
                (HttpStatusCode unkFlrCode, string unkFlrJson) = await GetRawAsync(http, baseUrl + "/v0/buildings/building.skyscraper.v0/floors/108");
                ErrorResponse unkFlrErr = DeserializeWithProtocolV0<ErrorResponse>(unkFlrJson, "404 unknown floor");
                Check("Unknown building id and out-of-range floor index return 404 with JSON error",
                    unkBldCode == HttpStatusCode.NotFound && !string.IsNullOrEmpty(unkBldErr.error)
                    && unkFlrCode == HttpStatusCode.NotFound && !string.IsNullOrEmpty(unkFlrErr.error));

                // 8) WebSocket /v0/events (clock 1 Hz + occupant-moved) and POST /v0/elevator/request
                using var ws = new ClientWebSocket();
                using var wsCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                Uri wsUri = new($"ws://127.0.0.1:{host.BoundPort}/v0/events");
                await ws.ConnectAsync(wsUri, wsCts.Token);

                string firstEventJson = await ReceiveWebSocketTextAsync(ws, wsCts.Token);
                ClockEventMessage clockEvent = DeserializeWithProtocolV0<ClockEventMessage>(firstEventJson, "WS clock event");
                Check("WebSocket /v0/events delivers 1 Hz clock event",
                    clockEvent.type == "clock" && clockEvent.source == "pc" && !string.IsNullOrEmpty(clockEvent.utc),
                    firstEventJson);

                // Rejected ride (far from shaft door) does not persist state
                var badReq = new ElevatorRequest
                {
                    buildingId = "building.skyscraper.v0",
                    shaftId = elevShaft.id,
                    fromFloor = 0,
                    toFloor = 5,
                    occupantId = "player-rejected",
                    x = 1.0,
                    y = 0.0,
                    z = 1.0
                };
                (HttpStatusCode badRideCode, string badRideJson) = await PostRawAsync(http, baseUrl + "/v0/elevator/request", badReq);
                ElevatorResult badRide = DeserializeWithProtocolV0<ElevatorResult>(badRideJson, "POST /v0/elevator/request rejected");
                Check("POST /v0/elevator/request rejects out-of-reach occupant",
                    badRideCode == HttpStatusCode.OK && !badRide.ok && badRide.reason == "out-of-door-reach");

                // Valid elevator ride from floor 0 to floor 5
                var goodReq = new ElevatorRequest
                {
                    buildingId = "building.skyscraper.v0",
                    shaftId = elevShaft.id,
                    fromFloor = 0,
                    toFloor = 5,
                    occupantId = "player-alpha",
                    x = elevShaft.landingX,
                    y = 0.0,
                    z = elevShaft.landingZ
                };
                (HttpStatusCode goodRideCode, string goodRideJson) = await PostRawAsync(http, baseUrl + "/v0/elevator/request", goodReq);
                ElevatorResult goodRide = DeserializeWithProtocolV0<ElevatorResult>(goodRideJson, "POST /v0/elevator/request ok");
                Check("POST /v0/elevator/request teleports occupant to floor 5 landing",
                    goodRideCode == HttpStatusCode.OK
                    && goodRide.ok
                    && goodRide.floorIndex == 5
                    && Math.Abs(goodRide.x - elevShaft.landingX) < Eps
                    && Math.Abs(goodRide.y - floor5.elevation) < Eps
                    && Math.Abs(goodRide.z - elevShaft.landingZ) < Eps);

                // Read WebSocket messages until occupant-moved arrives (clock ticks may interleave)
                OccupantMovedEventMessage? movedEvent = null;
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    string evtJson = await ReceiveWebSocketTextAsync(ws, wsCts.Token);
                    using JsonDocument evtDoc = JsonDocument.Parse(evtJson);
                    string evtType = evtDoc.RootElement.GetProperty("type").GetString() ?? "";
                    if (evtType == "occupant-moved")
                    {
                        movedEvent = DeserializeWithProtocolV0<OccupantMovedEventMessage>(evtJson, "WS occupant-moved event");
                        break;
                    }
                }

                Check("WebSocket /v0/events delivers occupant-moved event after elevator ride",
                    movedEvent != null
                    && movedEvent.occupantId == "player-alpha"
                    && movedEvent.buildingId == "building.skyscraper.v0"
                    && movedEvent.shaftId == elevShaft.id
                    && movedEvent.fromFloor == 0
                    && movedEvent.toFloor == 5
                    && movedEvent.floorIndex == 5
                    && Math.Abs(movedEvent.y - floor5.elevation) < Eps);

                await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", wsCts.Token);

                string persistedStatePath = Path.Combine(tempStateDir, WorkshopStateStore.StateFileName);
                string[] leftoverTmp = Directory.GetFiles(tempStateDir, "*.tmp");
                Check("state.v0.json written atomically without leftover .tmp files",
                    File.Exists(persistedStatePath) && leftoverTmp.Length == 0,
                    persistedStatePath);

                await host.StopAsync();
            }

            // 9) Module swap solely by editing modules.v0.json copy in state-dir + state survival across restart
            var swappedSelection = new ModuleSelection()
                .Set(WorkshopRoles.Clock, "pc")
                .Set(WorkshopRoles.Elevator, "custom-test")
                .Set(WorkshopRoles.BuildingGenerator, "grid-v0");
            string stateModulesCopy = Path.Combine(tempStateDir, WorkshopServerHost.ModulesFileName);
            File.WriteAllText(
                stateModulesCopy,
                JsonSerializer.Serialize(swappedSelection, WorkshopProtocol.IndentedJsonOptions) + "\n",
                new UTF8Encoding(false));

            await using (WorkshopServerHost restarted = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                StateDir = tempStateDir,
                ConfigureRegistry = reg => reg.Register<IElevator>(
                    WorkshopRoles.Elevator,
                    "custom-test",
                    _ => new CustomTestElevator())
            }))
            {
                await restarted.StartAsync();
                string baseUrl2 = restarted.BaseUri.GetLeftPart(UriPartial.Authority);

                (HttpStatusCode stateCode, string stateJson) = await GetRawAsync(http, baseUrl2 + "/v0/state");
                StateResponse loadedState = DeserializeWithProtocolV0<StateResponse>(stateJson, "GET /v0/state after restart");
                Check("Server restart preserves occupant position from state.v0.json",
                    stateCode == HttpStatusCode.OK
                    && loadedState.occupants.Length == 1
                    && loadedState.occupants[0].occupantId == "player-alpha"
                    && loadedState.occupants[0].floorIndex == 5
                    && Math.Abs(loadedState.occupants[0].x - elevShaft!.landingX) < Eps);

                (HttpStatusCode mod2Code, string mod2Json) = await GetRawAsync(http, baseUrl2 + "/v0/modules");
                ModulesResponse mod2 = DeserializeWithProtocolV0<ModulesResponse>(mod2Json, "GET /v0/modules swapped");
                Check("Swapped modules.v0.json in state-dir activates custom-test elevator",
                    mod2Code == HttpStatusCode.OK
                    && mod2.selection.TryGet(WorkshopRoles.Elevator, out string activeElev)
                    && activeElev == "custom-test");

                var customReq = new ElevatorRequest
                {
                    buildingId = "building.skyscraper.v0",
                    shaftId = "any-shaft",
                    fromFloor = 0,
                    toFloor = 42,
                    occupantId = "player-beta",
                    x = 0.0,
                    y = 0.0,
                    z = 0.0
                };
                (HttpStatusCode customCode, string customJson) = await PostRawAsync(http, baseUrl2 + "/v0/elevator/request", customReq);
                ElevatorResult customRes = DeserializeWithProtocolV0<ElevatorResult>(customJson, "POST /v0/elevator/request swapped");
                Check("Swapped elevator implementation serves POST /v0/elevator/request without code change",
                    customCode == HttpStatusCode.OK
                    && customRes.ok
                    && customRes.reason == "custom-test-elevator"
                    && customRes.floorIndex == 42
                    && Math.Abs(customRes.x - 111.25) < Eps
                    && Math.Abs(customRes.durationSeconds - 7.5) < Eps);

                await restarted.StopAsync();
            }
        }
        finally
        {
            if (Directory.Exists(tempStateDir))
            {
                try
                {
                    Directory.Delete(tempStateDir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }

    private static T DeserializeWithProtocolV0<T>(string json, string context)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        bool hasV0 = doc.RootElement.TryGetProperty("protocol", out JsonElement p)
            && p.ValueKind == JsonValueKind.String
            && p.GetString() == WorkshopProtocol.Version;
        if (!hasV0)
        {
            Check($"{context} includes \"protocol\": \"v0\"", false, json);
        }
        return JsonSerializer.Deserialize<T>(json, WorkshopProtocol.JsonOptions)!;
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetRawAsync(HttpClient http, string url)
    {
        using HttpResponseMessage resp = await http.GetAsync(url);
        string body = await resp.Content.ReadAsStringAsync();
        return (resp.StatusCode, body);
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostRawAsync<T>(HttpClient http, string url, T bodyObj)
    {
        string reqJson = JsonSerializer.Serialize(bodyObj, WorkshopProtocol.JsonOptions);
        using var content = new StringContent(reqJson, Encoding.UTF8, "application/json");
        using HttpResponseMessage resp = await http.PostAsync(url, content);
        string respBody = await resp.Content.ReadAsStringAsync();
        return (resp.StatusCode, respBody);
    }

    private static async Task<string> ReceiveWebSocketTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        using var ms = new MemoryStream();
        while (true)
        {
            WebSocketReceiveResult result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException("WebSocket closed unexpectedly while waiting for message.");
            }
            ms.Write(buffer, 0, result.Count);
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    private static bool JsonContainsProperty(JsonElement element, string propertyName)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty prop in element.EnumerateObject())
                {
                    if (string.Equals(prop.Name, propertyName, StringComparison.Ordinal)
                        || JsonContainsProperty(prop.Value, propertyName))
                    {
                        return true;
                    }
                }
                return false;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    if (JsonContainsProperty(item, propertyName))
                    {
                        return true;
                    }
                }
                return false;
            default:
                return false;
        }
    }

    private static int CountInteriorColumns(FloorDef floor)
    {
        int count = 0;
        for (int i = 0; i < floor.columns.Length; i++)
        {
            if (!floor.columns[i].isPerimeter)
            {
                count++;
            }
        }
        return count;
    }

    private static bool RectInside(double x, double z, double w, double d, double bx, double bz, double bw, double bd)
    {
        return x >= bx - Eps && z >= bz - Eps && x + w <= bx + bw + Eps && z + d <= bz + bd + Eps;
    }

    private static bool RectsOverlap(double ax, double az, double aw, double ad, double bx, double bz, double bw, double bd)
    {
        return ax < bx + bw - Eps && bx < ax + aw - Eps && az < bz + bd - Eps && bz < az + ad - Eps;
    }
}
