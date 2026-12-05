using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WhatIf.Workshop;
using WhatIf.Workshop.Server;

// WI-064: per-unit telemetry from fw-lab (parser, quality, registry, WS message) + POST /v0/zonio/units/{id}/control.
// Payload samples: the FW snprintf formats under D:/workspace/zonio_app/FW/zrfw/** (path:line next to each sample).
// The weather sample was additionally captured live from fw-lab (viz/server.mjs, run_20261201_220820_default, instance i1, topic .../weather/1).
internal static class ZonioTelemetryTests
{
    private const string T0 = "2026-12-01T12:00:00.000Z";

    // esp8266/weather/veml_bme/veml_bme_zrt_v14/mqtt_logic.cpp:127-137 (publishWeatherData) + live capture 2026-12-01
    private const string WeatherData = "{\"temp\":22.5,\"hum\":45.0,\"pres\":1012,\"lux\":123.5}";
    // same file: sensors topic as captured live (keys bme280, veml7700, ...)
    private const string WeatherSensors = "{\"bme280\":true,\"veml7700\":true,\"veml_ar\":true,\"adaptiveSampling\":false,\"fixedIntervalS\":5,\"veml_step\":1,\"veml_range\":\"G1/4_IT200\"}";
    // esp32c3/weather/v1/mqtt_logic.cpp:84-92 (data, same format) and :146-155 (health)
    private const string WeatherC3Health = "{\"bme_ok\":true,\"bme_fails\":0,\"bme_age_s\":2,\"veml_ok\":false,\"veml_fails\":3,\"veml_age_s\":40,\"oled_ok\":true,\"oled_fails\":0,\"oled_age_s\":1}";
    // esp8266/d1_relay/light_switch/v3/mqtt_logic.cpp:81-84 (state is the bare string) and :86-99 (status)
    private const string LightStatus = "{\"status\":\"online\",\"ip\":\"192.168.1.50\",\"rssi\":-55,\"device\":\"d1-8266-relay-light-zrfw\",\"firmware\":\"v0.6.0-crypto-v2\",\"relay\":\"ON\",\"auto_mode\":true,\"manual_override\":false}";
    // esp32s3/blind_controller/v1/mqtt_logic.cpp:43-45 (state = motion name), :47-53 (position), :55-61 (status)
    private const string BlindPosition = "{\"position\":40,\"target\":100,\"motion\":\"opening\"}";
    private const string BlindStatus = "{\"status\":\"online\",\"device\":\"esp32s3-blind-zrfw\",\"firmware\":\"v1.4.0-crypto-v2\",\"travel_ms\":2000}";
    // esp32c3/contact_sensor/v1/mqtt_logic.cpp:60-70 (state), :72-81 (event)
    private const string ContactState = "{\"state\":\"open\",\"seq\":7,\"wake\":3,\"pub\":120,\"tamper\":false}";
    private const string ContactEvent = "{\"edge\":\"opened\",\"state\":\"open\",\"seq\":7,\"age_ms\":15}";
    // ESP32/ambient_light_controller/v1/mqtt_logic.cpp:83-90 (state), :99-103 (exposition)
    private const string AmbientState = "{\"out\":62.5,\"sp\":500,\"in\":480.2,\"out_lux\":1200,\"mode\":\"auto\",\"in_on\":true,\"out_on\":true}";
    private const string AmbientStateIndoorOffline = "{\"out\":10.0,\"sp\":500,\"in\":-1.0,\"out_lux\":0,\"mode\":\"safe\",\"in_on\":false,\"out_on\":false}";
    private const string AmbientExposition = "{\"E\":0.800,\"Eraw\":0.800,\"pen\":400}";

    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        TestParser(check);
        await TestRegistryQualityAsync(repoRoot, check);
        await TestLiveHostValuesControlAndWsAsync(repoRoot, check);
    }

    // ---------------------------------------------------------------------------------------------------------------- parser

    private static ZonioTelemetryMetric? M(ZonioTelemetry.ParseResult r, string key) => r.Metrics.FirstOrDefault(m => m.key == key);

    private static ZonioTelemetry.ParseResult Parse(string family, string sub, string? plain, out ZonioTelemetry.ParseOutcome outcome)
    {
        outcome = ZonioTelemetry.TryParse(family, sub, plain, T0, out ZonioTelemetry.ParseResult r);
        return r;
    }

    private static void TestParser(Action<string, bool, string> check)
    {
        ZonioTelemetry.ParseResult w = Parse("weather", "data", WeatherData, out var o1);
        check("Parser weather data: temp 22.5 degC, hum 45 %RH, pres 1012 hPa, lux 123.5 lx",
            o1 == ZonioTelemetry.ParseOutcome.Parsed
            && M(w, "temp") is { hasNum: true, numValue: 22.5, unit: "\u00B0C" }
            && M(w, "hum") is { hasNum: true, numValue: 45.0, unit: "%RH" }
            && M(w, "pres") is { hasNum: true, numValue: 1012, unit: "hPa" }
            && M(w, "lux") is { hasNum: true, numValue: 123.5, unit: "lx" }
            && M(w, "temp")!.sourceTopic == "data" && M(w, "temp")!.updatedUtc == T0,
            string.Join(",", w.Metrics.Select(m => m.key + "=" + m.numValue)));

        ZonioTelemetry.ParseResult ws = Parse("weather", "sensors", WeatherSensors, out var o2);
        check("Parser weather sensors: bme280/veml7700 flags as text (not numbers)",
            o2 == ZonioTelemetry.ParseOutcome.Parsed && M(ws, "bme280") is { hasNum: false, textValue: "true" } && M(ws, "veml7700") is { textValue: "true" },
            $"{o2}");

        ZonioTelemetry.ParseResult h = Parse("weather_c3", "health", WeatherC3Health, out var o3);
        check("Parser weather_c3 health: veml_ok=false is kept as the text 'false'",
            o3 == ZonioTelemetry.ParseOutcome.Parsed && M(h, "veml_ok") is { textValue: "false" } && M(h, "bme_ok") is { textValue: "true" },
            $"{o3}");

        ZonioTelemetry.ParseResult c3 = Parse("weather_c3", "data", WeatherData, out var o4);
        check("Parser weather_c3 data uses the same keys as weather", o4 == ZonioTelemetry.ParseOutcome.Parsed && M(c3, "temp") is { numValue: 22.5 }, $"{o4}");

        ZonioTelemetry.ParseResult ls = Parse("light", "state", "ON", out var o5);
        check("Parser light state 'ON' -> relay ON metric + controllable relay actuator",
            o5 == ZonioTelemetry.ParseOutcome.Parsed && M(ls, "relay") is { textValue: "ON", hasNum: false }
            && ls.Actuators.Count == 1 && ls.Actuators[0] is { id: "relay", state: "ON", controllable: true, hasLevel: true, level: 100 },
            $"{o5} act={ls.Actuators.Count}");
        Parse("light", "state", "\"OFF\"", out var o5b);
        Parse("light", "state", "TOGGLE", out var o5c);
        check("Parser light state accepts a quoted OFF, rejects anything but ON/OFF (Malformed)",
            o5b == ZonioTelemetry.ParseOutcome.Parsed && o5c == ZonioTelemetry.ParseOutcome.Malformed, $"{o5b}/{o5c}");

        ZonioTelemetry.ParseResult lst = Parse("light", "status", LightStatus, out var o6);
        check("Parser light status: relay ON, auto_mode true, manual_override false, rssi -55 dBm",
            o6 == ZonioTelemetry.ParseOutcome.Parsed && M(lst, "relay") is { textValue: "ON" } && M(lst, "auto_mode") is { textValue: "true" }
            && M(lst, "manual_override") is { textValue: "false" } && M(lst, "rssi") is { hasNum: true, numValue: -55, unit: "dBm" }
            && lst.Actuators.Any(a => a.id == "relay" && a.state == "ON"),
            $"{o6}");

        ZonioTelemetry.ParseResult bs = Parse("blind", "state", "opening", out var o7);
        ZonioTelemetry.ParseResult bp = Parse("blind", "position", BlindPosition, out var o8);
        ZonioTelemetry.ParseResult bst = Parse("blind", "status", BlindStatus, out var o9);
        check("Parser blind: state=motion text, position 40 % -> target 100 %, actuator blind level 40, travel 2000 ms",
            o7 == ZonioTelemetry.ParseOutcome.Parsed && M(bs, "motion") is { textValue: "opening" }
            && o8 == ZonioTelemetry.ParseOutcome.Parsed && M(bp, "position") is { numValue: 40, unit: "%" } && M(bp, "target") is { numValue: 100 }
            && bp.Actuators.Count == 1 && bp.Actuators[0] is { id: "blind", state: "opening", level: 40, hasLevel: true, controllable: true }
            && o9 == ZonioTelemetry.ParseOutcome.Parsed && M(bst, "travel_ms") is { numValue: 2000, unit: "ms" },
            $"{o7}/{o8}/{o9}");

        ZonioTelemetry.ParseResult cs = Parse("contact_c3", "state", ContactState, out var o10);
        ZonioTelemetry.ParseResult ce = Parse("contact_c3", "event", ContactEvent, out var o11);
        check("Parser contact_c3: state open, seq 7, tamper false; event edge opened, age_ms 15",
            o10 == ZonioTelemetry.ParseOutcome.Parsed && M(cs, "state") is { textValue: "open" } && M(cs, "seq") is { numValue: 7 } && M(cs, "tamper") is { textValue: "false" }
            && o11 == ZonioTelemetry.ParseOutcome.Parsed && M(ce, "edge") is { textValue: "opened" } && M(ce, "age_ms") is { numValue: 15 },
            $"{o10}/{o11}");

        ZonioTelemetry.ParseResult asx = Parse("ambient_light", "state", AmbientState, out var o12);
        ZonioTelemetry.ParseResult asOff = Parse("ambient_light", "state", AmbientStateIndoorOffline, out var o13);
        ZonioTelemetry.ParseResult aex = Parse("ambient_light", "exposition", AmbientExposition, out var o14);
        check("Parser ambient_light: out 62.5 %, sp 500 lx, in 480.2 lx, pwm actuator level 62.5 (not controllable)",
            o12 == ZonioTelemetry.ParseOutcome.Parsed && M(asx, "out") is { numValue: 62.5 } && M(asx, "in") is { numValue: 480.2, unit: "lx" } && M(asx, "mode") is { textValue: "auto" }
            && asx.Actuators.Count == 1 && asx.Actuators[0] is { id: "pwm", level: 62.5, hasLevel: true, controllable: false }
            && o14 == ZonioTelemetry.ParseOutcome.Parsed && M(aex, "pen") is { numValue: 400 },
            $"{o12}/{o14}");
        check("Parser ambient_light: indoor offline (in_on=false, in=-1.0) yields NO 'in' metric (-1 is not a measurement)",
            o13 == ZonioTelemetry.ParseOutcome.Parsed && M(asOff, "in") == null && M(asOff, "in_on") is { textValue: "false" }, $"{o13}");

        Parse("weather", "data", "{\"temp\":nan,\"hum\":45.0}", out var o15);
        Parse("weather", "data", "{\"temp\":\"nan\"}", out var o16);
        Parse("weather", "data", "not json", out var o17);
        Parse("weather", "data", null, out var o18);
        Parse("weather", "network", "{\"ip\":\"1.2.3.4\"}", out var o19);
        Parse("radar", "data", "{\"temp\":1}", out var o20);
        check("Parser: invalid JSON (FW prints nan), string-typed number, non-JSON, null plain -> Malformed; unmodelled sub-topic/family -> Ignored; never a 0 value",
            o15 == ZonioTelemetry.ParseOutcome.Malformed && o16 == ZonioTelemetry.ParseOutcome.Malformed && o17 == ZonioTelemetry.ParseOutcome.Malformed
            && o18 == ZonioTelemetry.ParseOutcome.Malformed && o19 == ZonioTelemetry.ParseOutcome.Ignored && o20 == ZonioTelemetry.ParseOutcome.Ignored,
            $"{o15}/{o16}/{o17}/{o18}/{o19}/{o20}");

        check("SubTopic: bare base -> data; base/x -> x; sibling index weather/10 is NOT under weather/1",
            ZonioTelemetry.SubTopic("zonio/sim/fw_twin/weather/1", "zonio/sim/fw_twin/weather/1") == "data"
            && ZonioTelemetry.SubTopic("zonio/sim/fw_twin/weather/1", "zonio/sim/fw_twin/weather/1/status") == "status"
            && ZonioTelemetry.SubTopic("zonio/sim/fw_twin/weather/1", "zonio/sim/fw_twin/weather/10") == null
            && ZonioTelemetry.SubTopic("zonio/sim/fw_twin/weather/1", "zonio/sim/fw_twin/weather/10/status") == null,
            "");
    }

    // ---------------------------------------------------------------------------------------------------------------- registry (fake clock)

    private sealed class FakeClock : IClock
    {
        public DateTime Now = DateTime.Parse(T0, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);
        public DateTime UtcNow => Now;
        public string Source => "fake";
    }

    private static object Ev(int n, string kind, string topic, string? plain, string enc, string ts = T0) => new
    {
        eventId = "evt_" + n,
        tsWall = ts,
        severity = "info",
        kind,
        summary = "t",
        data = new { topic, enc, plain, len = 10, retain = false },
        entity = topic
    };

    private static string Events(params object[] evts) => JsonSerializer.Serialize(new { runId = "run_t", events = evts });

    private static string Snapshot(params (string Id, string Family, string Base)[] inst) => JsonSerializer.Serialize(new
    {
        run = new { runId = "run_t" },
        instances = inst.Select(i => new { instanceId = i.Id, family = i.Family, @base = i.Base, mode = "seeded", provision = false, exited = false }).ToArray(),
        gate = new { connected = true, pending = Array.Empty<object>() }
    });

    private const string B = "zonio/sim/fw_twin/";

    private static async Task TestRegistryQualityAsync(string repoRoot, Action<string, bool, string> check)
    {
        string stateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi064-reg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stateDir);
        int port = FreePort();
        await using var mock = new TelemetryMockUpstream(port);
        mock.Start();
        try
        {
            var clock = new FakeClock();
            var store = new ZonioRequestStore(stateDir);
            var hub = new WorkshopEventHub(clock);
            await using var reg = new ZonioUnitRegistry(
                new ZonioObserverOptions { UpstreamUrl = mock.BaseUrl, RequestTimeoutMs = 1000 },
                store, hub, new Dictionary<string, BuildingDef>(), clock);

            string snap = Snapshot(("i1", "weather", B + "weather/1"), ("i2", "light", B + "light/1"), ("i3", "ambient_light", B + "ambient_light/1"),
                ("i4", "contact_c3", B + "contact_c3/1"), ("i5", "blind", B + "blind/1"), ("i6", "weather_c3", B + "weather_c3/1"));
            string evts = Events(
                Ev(1, "mqtt.publish", B + "weather/1", WeatherData, "aes fw->srv"),
                Ev(2, "mqtt.publish", B + "light/1/state", "ON", "plain"),
                Ev(3, "mqtt.publish", B + "ambient_light/1/state", AmbientStateIndoorOffline, "plain"),
                Ev(4, "mqtt.publish", B + "contact_c3/1/state", null, "binary"),
                Ev(5, "mqtt.publish", B + "blind/1/position", null, "binary"),
                Ev(6, "mqtt.publish", B + "weather/1/network", "{\"ip\":\"1.2.3.4\"}", "plain"));
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation { RunId = "run_t", IsNewRun = true, SnapshotJson = snap, EventsJson = evts });

            ZonioUnitDescriptor U(string id) => reg.GetUnitsResponse().units.First(u => u.simInstanceId == id);
            ZonioUnitDescriptor weather = U("i1"), light = U("i2"), ambient = U("i3"), contact = U("i4"), blind = U("i5"), wc3 = U("i6");

            check("Registry: weather unit gets values temp 22.5 / hum 45 / pres 1012 / lux 123.5, quality ok, lastTelemetryUtc = event tsWall",
                weather.telemetryQuality == "ok" && weather.values.Any(v => v.key == "temp" && v.hasNum && v.numValue == 22.5)
                && weather.values.Count(v => v.hasNum) == 4 && weather.lastTelemetryUtc == T0,
                $"{weather.telemetryQuality} {string.Join(",", weather.values.Select(v => v.key))} last={weather.lastTelemetryUtc}");
            check("Registry: light (event-driven family) with readable state 'ON' -> relay actuator ON, quality ok",
                light.telemetryQuality == "ok" && light.actuators.Any(a => a.id == "relay" && a.state == "ON" && a.controllable),
                $"{light.telemetryQuality}");
            check("Registry: ambient_light with indoor sensor offline exposes no 'in' value",
                ambient.telemetryQuality == "ok" && ambient.values.All(v => v.key != "in") && ambient.values.Any(v => v.key == "out" && v.numValue == 10.0),
                $"{ambient.telemetryQuality}");
            check("Registry: binary payload (data.plain == null) -> unreadable, NO values and NO 0-valued measurement (contact_c3, blind)",
                contact.telemetryQuality == "unreadable" && contact.values.Length == 0 && contact.actuators.Length == 0
                && blind.telemetryQuality == "unreadable" && blind.values.Length == 0,
                $"{contact.telemetryQuality}/{blind.telemetryQuality}");
            check("Registry: unit that never published stays stale with empty values (weather_c3), not 0",
                wc3.telemetryQuality == "stale" && wc3.values.Length == 0 && wc3.lastTelemetryUtc == "", $"{wc3.telemetryQuality}");
            check("Registry: telemetry is not persisted in units.v0 state (values empty in the store)",
                store.GetPersistedUnits().All(u => u.values.Length == 0 && u.actuators.Length == 0),
                $"{store.GetPersistedUnits().Count} persisted");

            // +16 s (> 15 s stale timeout), no new events: periodic families go stale, event-driven light stays ok
            clock.Now = clock.Now.AddSeconds(16);
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation { RunId = "run_t", EventsJson = Events() });
            check($"Registry: after 16 s without samples weather and ambient_light are stale (timeout {ZonioTelemetry.StaleTimeoutMs} ms), light/relay stays ok",
                U("i1").telemetryQuality == "stale" && U("i3").telemetryQuality == "stale" && U("i2").telemetryQuality == "ok"
                && U("i1").values.Length == 4,
                $"{U("i1").telemetryQuality}/{U("i3").telemetryQuality}/{U("i2").telemetryQuality}");

            // fresh sample brings weather back to ok
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation
            {
                RunId = "run_t",
                EventsJson = Events(Ev(7, "mqtt.publish", B + "weather/1", "{\"temp\":25.5,\"hum\":44.0,\"pres\":1011,\"lux\":120.0}", "plain", "2026-12-01T12:00:16.000Z"))
            });
            check("Registry: a new sample (temp 25.5, tsWall T0+16 s) returns weather to ok with the new value",
                U("i1").telemetryQuality == "ok" && U("i1").values.First(v => v.key == "temp").numValue == 25.5, $"{U("i1").telemetryQuality}");

            // upstream outage: grace period, then stale for the event-driven family too
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation { RunId = "run_t", UpstreamOffline = true });
            string qWithinGrace = U("i2").telemetryQuality;
            clock.Now = clock.Now.AddSeconds(16);
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation { RunId = "run_t", UpstreamOffline = true });
            string qAfter = U("i2").telemetryQuality;
            check("Registry: upstream offline < 15 s keeps light ok, offline >= 15 s makes it stale (values kept, flagged)",
                qWithinGrace == "ok" && qAfter == "stale" && U("i2").actuators.Any(a => a.id == "relay"), $"{qWithinGrace}->{qAfter}");
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation
            {
                RunId = "run_t",
                EventsJson = Events(Ev(8, "mqtt.publish", B + "light/1/state", "OFF", "plain", "2026-12-01T12:00:32.000Z"))
            });
            check("Registry: upstream back + new light state OFF -> ok, relay OFF", U("i2").telemetryQuality == "ok" && U("i2").actuators.Any(a => a.id == "relay" && a.state == "OFF"),
                $"{U("i2").telemetryQuality}");

            // fw.exit with non-zero code / spawn error -> fault
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation
            {
                RunId = "run_t",
                EventsJson = Events(
                    new { eventId = "evt_9", tsWall = T0, severity = "error", kind = "fw.exit", summary = "x", data = new { instanceId = "i2", code = 3 }, entity = "i2" },
                    new { eventId = "evt_10", tsWall = T0, severity = "error", kind = "fw.exit", summary = "spawn failed", data = new { error = "spawn ENOENT" }, entity = "i6" })
            });
            check("Registry: fw.exit code 3 (light) and spawn error (weather_c3) -> telemetryQuality fault",
                U("i2").telemetryQuality == "fault" && U("i6").telemetryQuality == "fault", $"{U("i2").telemetryQuality}/{U("i6").telemetryQuality}");

            // new run clears telemetry
            await reg.OnPollObservedAsync(new ZonioReadObserver.ZonioPollObservation { RunId = "run_t2", IsNewRun = true, SnapshotJson = snap.Replace("run_t", "run_t2"), EventsJson = Events() });
            check("Registry: a new runId drops all accumulated telemetry (weather back to stale, no values)",
                U("i1").telemetryQuality == "stale" && U("i1").values.Length == 0 && U("i2").telemetryQuality == "stale", $"{U("i1").telemetryQuality}");
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(stateDir);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- live host

    private static async Task TestLiveHostValuesControlAndWsAsync(string repoRoot, Action<string, bool, string> check)
    {
        string root = Path.Combine(repoRoot, "artifacts", "tmp", "wi064-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        int port = FreePort();
        await using var mock = new TelemetryMockUpstream(port);
        mock.AddInstance("i1", "weather", B + "weather/1");
        mock.AddInstance("i2", "light", B + "light/1");
        mock.AddEvent("mqtt.publish", B + "weather/1", WeatherData, "aes fw->srv");
        mock.AddEvent("mqtt.publish", B + "light/1/state", null, "binary");
        mock.Start();
        try
        {
            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = Path.Combine(root, "state"),
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 40,
                SuppressConsoleLogging = true,
                LogDir = Path.Combine(root, "logs")
            });
            await host.StartAsync();
            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

            using var ws = new ClientWebSocket();
            using var wsCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await ws.ConnectAsync(new Uri(baseUrl.Replace("http://", "ws://", StringComparison.Ordinal) + "/v0/events"), wsCts.Token);
            using var wsc = new WsCollector(ws, wsCts.Token);

            ZonioUnitsResponse? first = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.units.Any(x => x.simInstanceId == "i1" && x.telemetryQuality == "ok") && u.units.Any(x => x.simInstanceId == "i2" && x.telemetryQuality == "unreadable"),
                6000);
            ZonioUnitDescriptor? w = first?.units.FirstOrDefault(x => x.simInstanceId == "i1");
            check("Live GET /v0/zonio/units: weather temp 22.5 ok; light with undecodable payload is unreadable with no values (JSON roundtrip)",
                w != null && w.values.Any(v => v.key == "temp" && v.hasNum && v.numValue == 22.5)
                && first!.units.First(x => x.simInstanceId == "i2").values.Length == 0,
                first == null ? "timeout" : string.Join(",", first.units.Select(x => x.simInstanceId + ":" + x.telemetryQuality)));

            string tmpl(string key, string cmd) => JsonSerializer.Serialize(new { idempotencyKey = key, command = cmd });
            async Task<(HttpStatusCode S, string Body)> Control(string unit, string body, string? hw = null)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/v0/zonio/units/" + Uri.EscapeDataString(unit) + "/control")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                if (hw != null)
                {
                    req.Headers.Add("x-fwtwin-hw-token", hw);
                }
                using HttpResponseMessage resp = await http.SendAsync(req);
                return (resp.StatusCode, await resp.Content.ReadAsStringAsync());
            }

            var c1 = await Control("sim:i1", tmpl("wi064-k1", "bme temp 25.5"));
            ZonioUnitControlResponse? cr = JsonSerializer.Deserialize<ZonioUnitControlResponse>(c1.Body, WorkshopProtocol.JsonOptions);
            check("POST /control: 200, status sent, forwarded as /ai/v1/control fw.control {instanceId i1, command 'bme temp 25.5'}",
                c1.S == HttpStatusCode.OK && cr != null && cr.status == "sent" && !cr.replayed && cr.simInstanceId == "i1"
                && mock.Controls.Count == 1 && mock.Controls[0].Contains("\"action\":\"fw.control\"") && mock.Controls[0].Contains("\"instanceId\":\"i1\"")
                && mock.Controls[0].Contains("\"command\":\"bme temp 25.5\""),
                $"{c1.S} {c1.Body} upstream={string.Join(";", mock.Controls)}");

            var c2 = await Control("sim:i1", tmpl("wi064-k1", "bme temp 25.5"));
            ZonioUnitControlResponse? cr2 = JsonSerializer.Deserialize<ZonioUnitControlResponse>(c2.Body, WorkshopProtocol.JsonOptions);
            check("POST /control idempotent replay: same key + same command -> 200 replayed=true, upstream NOT called again",
                c2.S == HttpStatusCode.OK && cr2 != null && cr2.replayed && mock.Controls.Count == 1, $"{c2.S} upstream calls={mock.Controls.Count}");

            var c3 = await Control("sim:i1", tmpl("wi064-k1", "bme temp 30"));
            check("POST /control: same key with a different command -> 409 idempotency-key-mismatch", c3.S == HttpStatusCode.Conflict && c3.Body.Contains("idempotency-key-mismatch"), $"{c3.S} {c3.Body}");

            var c4 = await Control("sim:i1", tmpl("wi064-k4", "bme; rm -rf"));
            var c5 = await Control("sim:i1", JsonSerializer.Serialize(new { command = "button press" }));
            var c6 = await Control("sim:nope", tmpl("wi064-k6", "button press"));
            var c7 = await Control("sim:i1", tmpl("wi064-k7", "button press"), hw: "token");
            var c8 = await Control("sim:i1", "{not json");
            var c9 = await Control("sim:i1", tmpl("wi064-k9", "bad cmd"));
            check("POST /control rejects: bad command 400 invalid-command, missing key 400 invalid-idempotency-key, unknown unit 404, hw token 403, bad JSON 400",
                c4.S == HttpStatusCode.BadRequest && c4.Body.Contains("invalid-command")
                && c5.S == HttpStatusCode.BadRequest && c5.Body.Contains("invalid-idempotency-key")
                && c6.S == HttpStatusCode.NotFound && c6.Body.Contains("unit-not-found")
                && c7.S == HttpStatusCode.Forbidden && c7.Body.Contains("real-hardware-forbidden")
                && c8.S == HttpStatusCode.BadRequest && c8.Body.Contains("invalid-json")
                && mock.Controls.Count == 2, // only k1 and the 'bad cmd' (sent before this check) reached upstream; no rejected request did
                $"{c4.S}/{c5.S}/{c6.S}/{c7.S}/{c8.S} upstream={mock.Controls.Count}");
            check("POST /control: upstream rejects the command (HTTP 400) -> 502 fw-control-failed",
                c9.S == HttpStatusCode.BadGateway && c9.Body.Contains("fw-control-failed"), $"{c9.S} {c9.Body}");

            // upstream now publishes the new reading -> GET shows it and WS carries a lightweight zonio-unit-telemetry (no zonio-units-delta for the sample)
            await Task.Delay(500); // let the initial burst (units delta + first telemetry messages) arrive, then mark
            int mark = wsc.Mark();
            mock.AddEvent("mqtt.publish", B + "weather/1", "{\"temp\":25.5,\"hum\":44.0,\"pres\":1011,\"lux\":120.0}", "aes fw->srv");
            ZonioUnitTelemetryEventMessage? tel = await wsc.WaitForAsync<ZonioUnitTelemetryEventMessage>(
                "zonio-unit-telemetry", mark,
                m => m.unitId == "sim:i1" && m.values.Any(v => v.key == "temp" && v.numValue == 25.5), 6000);
            check("WS zonio-unit-telemetry carries unitId sim:i1, quality ok, temp 25.5 (and only the lightweight message, fields protocol/type/runId/values/actuators)",
                tel != null && tel.telemetryQuality == "ok" && tel.type == "zonio-unit-telemetry" && tel.runId == "run_live" && tel.lastTelemetryUtc.Length > 0,
                tel == null ? "timeout; types=" + string.Join(",", wsc.Types(mark)) : $"{tel.telemetryQuality} {tel.runId}");
            ZonioUnitsResponse after = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            check("GET /v0/zonio/units after the new sample: weather temp 25.5", after.units.First(x => x.simInstanceId == "i1").values.First(v => v.key == "temp").numValue == 25.5, "");

            await Task.Delay(300);
            int deltasAfter = wsc.Types(mark).Count(t => t == "zonio-units-delta");
            check("Subsequent telemetry sample in the same online state produces 0 zonio-units-delta (deltas after the sample: " + deltasAfter + ")", deltasAfter == 0, string.Join(",", wsc.Types(mark)));

            // request log: control requests are written (status + detail with the command)
            await Task.Delay(200);
            string logPath = host.RequestLogPath ?? "";
            string logText = "";
            if (logPath.Length > 0)
            {
                using var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                logText = await sr.ReadToEndAsync();
            }
            check("Request log contains the control POSTs (200 with cmd detail, 400 invalid-command, 409 idempotency-key-mismatch)",
                logText.Contains("/v0/zonio/units/sim:i1/control", StringComparison.Ordinal) && logText.Contains("cmd=\"bme temp 25.5\"", StringComparison.Ordinal)
                && logText.Contains("invalid-command", StringComparison.Ordinal) && logText.Contains("idempotency-key-mismatch", StringComparison.Ordinal),
                logPath.Length == 0 ? "no log path" : logText.Split('\n').Where(l => l.Contains("control")).Take(4).Aggregate("", (a, b) => a + b.Trim() + " | "));

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", wsCts.Token);
            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(root);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- helpers

    private static async Task<T?> WaitForAsync<T>(Func<Task<T>> fetch, Func<T, bool> predicate, int timeoutMs) where T : class
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                T val = await fetch();
                if (predicate(val))
                {
                    return val;
                }
            }
            catch
            {
            }
            await Task.Delay(30);
        }
        return null;
    }

    private static async Task<T> GetJsonAsync<T>(HttpClient http, string url)
    {
        using HttpResponseMessage resp = await http.GetAsync(url);
        string body = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(body, WorkshopProtocol.JsonOptions)!;
    }

    // Reads the whole /v0/events stream in the background so a test can mark a position and look only at what came after it.
    private sealed class WsCollector : IDisposable
    {
        private readonly object _gate = new();
        private readonly List<(string Type, string Text)> _msgs = new();
        private readonly Task _reader;

        public WsCollector(ClientWebSocket ws, CancellationToken ct) => _reader = Task.Run(() => ReadAsync(ws, ct));

        private async Task ReadAsync(ClientWebSocket ws, CancellationToken ct)
        {
            byte[] buffer = new byte[16384];
            try
            {
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    using var ms = new MemoryStream();
                    while (true)
                    {
                        WebSocketReceiveResult res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                        if (res.MessageType == WebSocketMessageType.Close)
                        {
                            return;
                        }
                        ms.Write(buffer, 0, res.Count);
                        if (res.EndOfMessage)
                        {
                            break;
                        }
                    }
                    string text = Encoding.UTF8.GetString(ms.ToArray());
                    using JsonDocument doc = JsonDocument.Parse(text);
                    string type = doc.RootElement.TryGetProperty("type", out JsonElement t) ? t.GetString() ?? "" : "";
                    lock (_gate)
                    {
                        _msgs.Add((type, text));
                    }
                }
            }
            catch
            {
            }
        }

        public int Mark()
        {
            lock (_gate)
            {
                return _msgs.Count;
            }
        }

        public List<string> Types(int from)
        {
            lock (_gate)
            {
                return _msgs.Skip(from).Select(m => m.Type).ToList();
            }
        }

        public async Task<T?> WaitForAsync<T>(string type, int from, Func<T, bool> predicate, int timeoutMs) where T : class
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                List<string> texts;
                lock (_gate)
                {
                    texts = _msgs.Skip(from).Where(m => m.Type == type).Select(m => m.Text).ToList();
                }
                foreach (string text in texts)
                {
                    T? parsed = JsonSerializer.Deserialize<T>(text, WorkshopProtocol.JsonOptions);
                    if (parsed != null && predicate(parsed))
                    {
                        return parsed;
                    }
                }
                await Task.Delay(30);
            }
            return null;
        }

        public void Dispose()
        {
        }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    // Minimal fw-lab stand-in: /api/families, /ai/v1/{health,snapshot,summary,events?since=,control}. Events accumulate and honour `since`
    // like the real /ai/v1/events cursor; POST /ai/v1/control records the body (command "bad cmd" is answered 400).
    private sealed class TelemetryMockUpstream : IAsyncDisposable
    {
        private readonly int _port;
        private readonly object _gate = new();
        private readonly List<(string Id, string Family, string Base)> _instances = new();
        private readonly List<string> _events = new();
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;
        private Task? _loop;

        public TelemetryMockUpstream(int port) => _port = port;
        public string BaseUrl => $"http://127.0.0.1:{_port}";
        public List<string> Controls { get; } = new();

        public void AddInstance(string id, string family, string @base)
        {
            lock (_gate)
            {
                _instances.Add((id, family, @base));
            }
        }

        public void AddEvent(string kind, string topic, string? plain, string enc)
        {
            lock (_gate)
            {
                int n = _events.Count + 1;
                _events.Add(JsonSerializer.Serialize(new
                {
                    eventId = "evt_" + n,
                    tsWall = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                    severity = "info",
                    kind,
                    summary = "mqtt",
                    data = new { topic, enc, plain, len = 10, retain = false },
                    entity = topic
                }));
            }
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _loop = Task.Run(() => ServeAsync(_listener, _cts.Token));
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                _cts?.Cancel();
                _listener?.Stop();
                _listener?.Close();
            }
            catch
            {
            }
            if (_loop != null)
            {
                try
                {
                    await _loop;
                }
                catch
                {
                }
            }
        }

        private async Task ServeAsync(HttpListener l, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await l.GetContextAsync();
                }
                catch
                {
                    break;
                }
                string path = ctx.Request.Url?.AbsolutePath ?? "/";
                string query = ctx.Request.Url?.Query ?? "";
                string body = "";
                if (ctx.Request.HttpMethod == "POST")
                {
                    using var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    body = await r.ReadToEndAsync();
                }
                int status = 200;
                string json;
                lock (_gate)
                {
                    if (path == "/api/families")
                    {
                        json = "[{\"id\":\"weather\",\"label\":\"weather\",\"mode\":\"seeded\"},{\"id\":\"light\",\"label\":\"light\",\"mode\":\"seeded\"}]";
                    }
                    else if (path == "/ai/v1/health")
                    {
                        json = "{\"ok\":true,\"mode\":\"standalone-lab\",\"run\":{\"runId\":\"run_live\",\"state\":\"running\"}}";
                    }
                    else if (path == "/ai/v1/snapshot")
                    {
                        json = JsonSerializer.Serialize(new
                        {
                            run = new { runId = "run_live" },
                            instances = _instances.Select(i => new { instanceId = i.Id, family = i.Family, @base = i.Base, mode = "seeded", provision = false, exited = false }).ToArray(),
                            gate = new { connected = true, pending = Array.Empty<object>() }
                        });
                    }
                    else if (path == "/ai/v1/summary")
                    {
                        json = "{\"runId\":\"run_live\",\"total\":0,\"counts\":{\"bySeverity\":{\"warn\":0,\"error\":0}}}";
                    }
                    else if (path == "/ai/v1/events")
                    {
                        int since = 0;
                        int idx = query.IndexOf("since=evt_", StringComparison.Ordinal);
                        if (idx >= 0)
                        {
                            string rest = query.Substring(idx + "since=evt_".Length);
                            int amp = rest.IndexOf('&');
                            int.TryParse(amp >= 0 ? rest.Substring(0, amp) : rest, out since);
                        }
                        json = "{\"runId\":\"run_live\",\"events\":[" + string.Join(",", _events.Skip(since)) + "]}";
                    }
                    else if (path == "/ai/v1/control" && ctx.Request.HttpMethod == "POST")
                    {
                        Controls.Add(body);
                        if (body.Contains("\"command\":\"bad cmd\"", StringComparison.Ordinal))
                        {
                            status = 400;
                            json = "{\"error\":\"unknown command\"}";
                        }
                        else
                        {
                            json = "{\"ok\":true}";
                        }
                    }
                    else
                    {
                        status = 404;
                        json = "{\"error\":\"not-found\"}";
                    }
                }
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, ct);
                ctx.Response.Close();
            }
        }
    }
}
