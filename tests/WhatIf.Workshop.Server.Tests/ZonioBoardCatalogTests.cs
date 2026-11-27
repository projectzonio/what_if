using System.Net;
using System.Text.Json;
using WhatIf.Workshop.Server;

internal static class ZonioBoardCatalogTests
{
    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        TestCatalogFileLoadsAndCoversAllSocs(repoRoot, check);
        TestFormatTerminalUid(check);
        TestValidationRejectsDuplicatesAndBrokenReferences(check);
        await TestLiveHttpEndpointReality1AndReality2Async(repoRoot, check);
    }

    private static void TestCatalogFileLoadsAndCoversAllSocs(string repoRoot, Action<string, bool, string> check)
    {
        string catalogPath = Path.Combine(repoRoot, "data", "workshop", ZonioBoardCatalog.CatalogFileName);
        bool exists = File.Exists(catalogPath);
        check("zonio-boards.v0.json exists", exists, catalogPath);
        if (!exists)
        {
            return;
        }

        ZonioBoardCatalogResponse catalog = ZonioBoardCatalog.LoadFromFile(catalogPath);
        check("zonio-boards.v0.json protocol == v0", catalog.protocol == WorkshopProtocol.Version, catalog.protocol);
        check("zonio-boards.v0.json catalogVersion == zonio-boards.v0", catalog.catalogVersion == ZonioBoardCatalog.CatalogVersion, catalog.catalogVersion);
        check("zonio-boards.v0.json notes mark provisional", catalog.notes.Contains("provisional", StringComparison.OrdinalIgnoreCase), catalog.notes);

        string[] expectedSocs = { "esp32", "esp32c3", "esp32c6", "esp32s3", "esp8266", "esp32s2" };
        var foundSocs = new HashSet<string>(catalog.boards.Select(b => b.socId), StringComparer.Ordinal);
        bool allSocsCovered = expectedSocs.All(foundSocs.Contains);
        check("zonio-boards.v0.json covers all 6 SoCs", allSocsCovered, string.Join(",", foundSocs));

        bool allBoardsProvisionalDims = catalog.boards.All(b => b.dimensionsProvisional && b.pinPitchMm == 2.54f && !string.IsNullOrWhiteSpace(b.identityStatus));
        check("zonio-boards.v0.json boards have dimensionsProvisional, 2.54mm pitch, identityStatus", allBoardsProvisionalDims, "");

        bool hasBreadboard = catalog.protoBoards.Any(p => p.protoId == "breadboard-400" && p.kind == "breadboard" && p.hasPowerRails);
        bool hasPerfboard = catalog.protoBoards.Any(p => p.protoId == "perfboard-50x70" && p.kind == "perfboard" && !p.hasPowerRails);
        check("zonio-boards.v0.json includes breadboard-400 and perfboard-50x70", hasBreadboard && hasPerfboard, "");

        bool hasModules = catalog.modules.Length >= 12;
        bool hasBindings = catalog.familyBindings.Length >= 18;
        check("zonio-boards.v0.json has >=12 modules and >=18 familyBindings", hasModules && hasBindings, $"modules={catalog.modules.Length}, bindings={catalog.familyBindings.Length}");
    }

    private static void TestFormatTerminalUid(Action<string, bool, string> check)
    {
        string simple = ZonioBoardCatalog.FormatTerminalUid("u_1", "gpio_8");
        check("FormatTerminalUid simple", simple == "u_1:pin:gpio_8", simple);

        string sub = ZonioBoardCatalog.FormatTerminalUid("u_1", "sda", "bme280");
        check("FormatTerminalUid with subComponentId", sub == "u_1:bme280:pin:sda", sub);

        bool threwEmptyUnit = false;
        try
        {
            ZonioBoardCatalog.FormatTerminalUid("", "gpio_8");
        }
        catch (ArgumentException)
        {
            threwEmptyUnit = true;
        }
        check("FormatTerminalUid rejects empty unitId", threwEmptyUnit, "");

        bool threwEmptyPin = false;
        try
        {
            ZonioBoardCatalog.FormatTerminalUid("u_1", " ");
        }
        catch (ArgumentException)
        {
            threwEmptyPin = true;
        }
        check("FormatTerminalUid rejects empty pinId", threwEmptyPin, "");
    }

    private static void TestValidationRejectsDuplicatesAndBrokenReferences(Action<string, bool, string> check)
    {
        static ZonioBoardCatalogResponse MakeValidCatalog() => new()
        {
            protocol = "v0",
            catalogVersion = "zonio-boards.v0",
            boards = new[]
            {
                new BoardModelSpec
                {
                    boardId = "b1",
                    socId = "esp32",
                    pins = new[]
                    {
                        new TerminalPinSpec { pinId = "3v3" },
                        new TerminalPinSpec { pinId = "gnd" }
                    }
                }
            },
            modules = new[]
            {
                new PeripheralModuleSpec
                {
                    moduleId = "m1",
                    pins = new[] { new TerminalPinSpec { pinId = "vcc" } }
                }
            },
            protoBoards = new[]
            {
                new ProtoBoardSpec
                {
                    protoId = "p1",
                    holes = new[] { new TerminalPinSpec { pinId = "a1" } }
                }
            },
            familyBindings = new[]
            {
                new ZonioBoardFamilyBinding
                {
                    familyId = "f1",
                    socId = "esp32",
                    boardId = "b1",
                    moduleIds = new[] { "m1" },
                    protoId = "p1"
                }
            }
        };

        bool ExpectInvalid(Action<ZonioBoardCatalogResponse> mutate)
        {
            ZonioBoardCatalogResponse c = MakeValidCatalog();
            mutate(c);
            try
            {
                ZonioBoardCatalog.Validate(c, "test");
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        check("Validate rejects duplicate boardId", ExpectInvalid(c =>
            c.boards = new[] { c.boards[0], new BoardModelSpec { boardId = "b1", socId = "esp32" } }), "");

        check("Validate rejects duplicate moduleId", ExpectInvalid(c =>
            c.modules = new[] { c.modules[0], new PeripheralModuleSpec { moduleId = "m1" } }), "");

        check("Validate rejects duplicate protoId", ExpectInvalid(c =>
            c.protoBoards = new[] { c.protoBoards[0], new ProtoBoardSpec { protoId = "p1" } }), "");

        check("Validate rejects duplicate pinId on board", ExpectInvalid(c =>
            c.boards[0].pins = new[] { new TerminalPinSpec { pinId = "3v3" }, new TerminalPinSpec { pinId = "3v3" } }), "");

        check("Validate rejects unknown boardId in familyBinding", ExpectInvalid(c =>
            c.familyBindings[0].boardId = "missing"), "");

        check("Validate rejects unknown moduleId in familyBinding", ExpectInvalid(c =>
            c.familyBindings[0].moduleIds = new[] { "missing-mod" }), "");

        check("Validate rejects unknown protoId in familyBinding", ExpectInvalid(c =>
            c.familyBindings[0].protoId = "missing-proto"), "");
    }

    private static async Task TestLiveHttpEndpointReality1AndReality2Async(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempRoot = Path.Combine(repoRoot, "artifacts", "tmp", "wi051-http-" + Guid.NewGuid().ToString("N"));
        string stateR1 = Path.Combine(tempRoot, "r1");
        string stateR2 = Path.Combine(tempRoot, "r2");
        Directory.CreateDirectory(stateR1);
        Directory.CreateDirectory(stateR2);

        try
        {
            // Reality 1: modules.reality1.v0.json -> 200 OK
            await using (WorkshopServerHost hostR1 = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = stateR1,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                SuppressConsoleLogging = true
            }))
            {
                await hostR1.StartAsync();
                using var http = new HttpClient();
                string url = hostR1.BaseUri.GetLeftPart(UriPartial.Authority) + "/v0/zonio/board-catalog";
                using HttpResponseMessage resp = await http.GetAsync(url);
                string body = await resp.Content.ReadAsStringAsync();
                ZonioBoardCatalogResponse? parsed = JsonSerializer.Deserialize<ZonioBoardCatalogResponse>(body, WorkshopProtocol.JsonOptions);
                bool okR1 = resp.StatusCode == HttpStatusCode.OK
                    && parsed != null
                    && parsed.protocol == "v0"
                    && parsed.catalogVersion == "zonio-boards.v0"
                    && parsed.boards.Length >= 6
                    && parsed.modules.Length >= 12
                    && parsed.protoBoards.Length >= 2
                    && parsed.familyBindings.Length >= 18;
                check("GET /v0/zonio/board-catalog returns 200 in Reality 1", okR1, $"{resp.StatusCode} boards={parsed?.boards.Length}");
                await hostR1.StopAsync();
            }

            // Reality 2: modules.v0.json -> 404 zonio-observer-disabled
            await using (WorkshopServerHost hostR2 = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = stateR2,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.v0.json"),
                SuppressConsoleLogging = true
            }))
            {
                await hostR2.StartAsync();
                using var http = new HttpClient();
                string url = hostR2.BaseUri.GetLeftPart(UriPartial.Authority) + "/v0/zonio/board-catalog";
                using HttpResponseMessage resp = await http.GetAsync(url);
                string body = await resp.Content.ReadAsStringAsync();
                using JsonDocument doc = JsonDocument.Parse(body);
                bool okR2 = resp.StatusCode == HttpStatusCode.NotFound
                    && doc.RootElement.TryGetProperty("error", out JsonElement err)
                    && err.GetString() == "zonio-observer-disabled";
                check("GET /v0/zonio/board-catalog returns 404 zonio-observer-disabled in Reality 2", okR2, $"{resp.StatusCode}: {body}");
                await hostR2.StopAsync();
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch
            {
                // Best-effort temp cleanup in artifacts/tmp.
            }
        }
    }
}
