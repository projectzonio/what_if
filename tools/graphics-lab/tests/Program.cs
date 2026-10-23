using NightRacer.GraphicsLab;

// RG-076 dependency-free tests: exit code 0 = all passed, 1 = a check failed. No Unity: the player-side apply/restore is tested in the player
// (--graphics-lab-selftest); here the preset contract, the requested-vs-effective comparison and the frame statistics.
var failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : "")}");
    if (!ok) failures++;
}

// capabilities of the current KN5 player (RG-076 audit): no soft shadows, no post-processing, MSAA up to 8x
var player = new GraphicsLabCapabilities { SoftShadows = false, PostProcessing = false, Hdr = false, MaxMsaa = 8, SoftShadowsWhy = "stripped", PostProcessingWhy = "no PostProcessData", HdrWhy = "no tonemapping" };
const string Head = "{\"schema\":\"nightracer.graphics-lab.v1\",\"name\":\"t\"";

GraphicsLabConfig Ok(string json, GraphicsLabCapabilities caps, out List<string> errors)
{
    errors = new List<string>();
    return GraphicsLabConfig.Parse(json, caps, errors);
}

// --- 1. accepted presets -------------------------------------------------------------------------------------------------------
{
    var c = Ok(Head + "}", player, out var e);
    Check("minimal preset accepted (everything inherited)", c != null && e.Count == 0, string.Join("; ", e));
    string full = "{\"schema\":\"nightracer.graphics-lab.v1\",\"name\":\"fhd-max.v1\",\"resolution\":\"1920x1080\",\"fullscreen\":\"exclusive\",\"light\":true,\"lightIntensity\":1.1,"
        + "\"shadows\":\"hard\",\"shadowResolution\":2048,\"shadowDistance\":150,\"shadowCascades\":4,\"msaa\":8,\"postAA\":\"none\",\"postProcessing\":\"off\",\"hdr\":false,"
        + "\"anisoTrack\":16,\"anisoCar\":0,\"textureTrack\":\"high\",\"textureCar\":\"baseline\",\"renderScale\":1.25,\"vsync\":0,\"frameCap\":-1}";
    c = Ok(full, player, out e);
    Check("full preset accepted", c != null && e.Count == 0, string.Join("; ", e));
    Check("full preset values parsed", c != null && c.Width == 1920 && c.Height == 1080 && c.msaa == 8 && c.shadowDistance == 150 && c.anisoCar == 0 && c.renderScale == 1.25 && c.frameCap == -1 && c.light == true);
    c = Ok(Head + ",\"vsync\":0,\"frameCap\":30}", player, out e);
    Check("frame cap with vsync 0 accepted", c != null, string.Join("; ", e));
    c = Ok("﻿ " + Head + " }\r\n", player, out e);
    Check("BOM and whitespace tolerated", c != null, string.Join("; ", e));
    c = Ok(Head + ",\"name\":\"x\"}", null, out e);
    Check("duplicate key refused even without capabilities", c == null && e.Count == 1 && e[0].Contains("duplicate"), string.Join("; ", e));
}

// --- 2. refused presets: every one must fail with a reason, nothing silently ignored -------------------------------------------
foreach (var (name, json, expect) in new (string, string, string)[]
{
    ("not JSON", "msaa=4", "invalid JSON"),
    ("array root", "[1]", "invalid JSON"),
    ("unknown key", Head + ",\"bloom\":true}", "unknown key 'bloom'"),
    ("unknown key (case)", Head + ",\"MSAA\":4}", "unknown key 'MSAA'"),
    ("wrong schema", "{\"schema\":\"x\",\"name\":\"t\"}", "schema must be"),
    ("missing schema", "{\"name\":\"t\"}", "schema must be"),
    ("missing name", "{\"schema\":\"nightracer.graphics-lab.v1\"}", "name is required"),
    ("bad name", Head.Replace("\"t\"", "\"Max Grafika\"") + "}", "name is required"),
    ("nested object", Head + ",\"shadows\":{\"mode\":\"hard\"}}", "nested"),
    ("null", Head + ",\"msaa\":null}", "null is not allowed"),
    ("string for int", Head + ",\"msaa\":\"4\"}", "msaa must be an integer"),
    ("fraction for int", Head + ",\"msaa\":4.5}", "msaa must be an integer"),
    ("number for bool", Head + ",\"light\":1}", "light must be true or false"),
    ("msaa 3", Head + ",\"msaa\":3}", "msaa must be one of"),
    ("msaa 16", Head + ",\"msaa\":16}", "msaa must be one of"),
    ("shadow resolution 4096", Head + ",\"shadowResolution\":4096}", "shadowResolution must be one of"),
    ("shadow distance 5", Head + ",\"shadowDistance\":5}", "shadowDistance must be 10..300"),
    ("cascades 3", Head + ",\"shadowCascades\":3}", "shadowCascades must be one of"),
    ("render scale 0.25", Head + ",\"renderScale\":0.25}", "renderScale must be 0.5..2"),
    ("aniso 1", Head + ",\"anisoTrack\":1}", "anisoTrack must be one of"),
    ("texture ultra", Head + ",\"textureTrack\":\"ultra\"}", "textureTrack must be one of"),
    ("resolution text", Head + ",\"resolution\":\"fullhd\"}", "resolution must be WxH"),
    ("resolution tiny", Head + ",\"resolution\":\"320x200\"}", "resolution must be WxH"),
    ("fullscreen mode", Head + ",\"fullscreen\":\"exclusive-ish\"}", "fullscreen must be one of"),
    ("intensity 9", Head + ",\"lightIntensity\":9}", "lightIntensity must be 0..8"),
    ("vsync 3", Head + ",\"vsync\":3}", "vsync must be one of"),
    ("frame cap 10", Head + ",\"frameCap\":10}", "frameCap must be -1"),
    ("frame cap with vsync", Head + ",\"vsync\":1,\"frameCap\":60}", "Unity ignores the frame cap"),
    ("shadows without light", Head + ",\"light\":false,\"shadows\":\"hard\"}", "need the light on"),
    ("soft shadows in this player", Head + ",\"shadows\":\"soft\"}", "unsupported in this player: stripped"),
    ("fxaa in this player", Head + ",\"postAA\":\"fxaa\"}", "unsupported in this player: no PostProcessData"),
    ("smaa in this player", Head + ",\"postAA\":\"smaa\"}", "unsupported in this player"),
    ("post-processing in this player", Head + ",\"postProcessing\":\"on\"}", "unsupported in this player"),
    ("hdr in this player", Head + ",\"hdr\":true}", "hdr true unsupported"),
    ("sky dome", Head + ",\"sky\":\"dome\"}", "sky must be one of"),   // RG-083
    ("sun pitch 120", Head + ",\"sunPitch\":120}", "sunPitch must be -10..90"),
    ("sun heading 400", Head + ",\"sunHeading\":400}", "sunHeading must be 0..360"),
    ("sun colour name", Head + ",\"sunColor\":\"orange\"}", "sunColor must be 6 hex digits"),
    ("fog mode", Head + ",\"fog\":\"thick\"}", "fog must be one of"),
    ("fog distance 10", Head + ",\"fog\":\"exp2\",\"fogDistance\":10}", "fogDistance must be 30..5000"),
    ("fog distance without fog", Head + ",\"fogDistance\":500}", "fogDistance needs fog"),
    ("clouds mode", Head + ",\"sky\":\"gradient\",\"clouds\":\"storm\"}", "clouds must be one of"),   // RG-083 rework 1
    ("clouds without gradient sky", Head + ",\"clouds\":\"drift\"}", "clouds 'drift' need sky 'gradient'"),
    ("trailing content", Head + "} x", "trailing content"),
    ("NaN text", Head + ",\"renderScale\":NaN}", "invalid JSON"),
})
{
    var c = Ok(json, player, out var e);
    Check("refused: " + name, c == null && e.Exists(x => x.Contains(expect)), e.Count == 0 ? "accepted" : string.Join("; ", e));
}

{
    var weak = new GraphicsLabCapabilities { MaxMsaa = 4 };
    var c = Ok(Head + ",\"msaa\":8}", weak, out var e);
    Check("msaa above the adapter maximum refused", c == null && e.Exists(x => x.Contains("max 4x")), string.Join("; ", e));
    c = Ok(Head + ",\"msaa\":4}", weak, out e);
    Check("msaa at the adapter maximum accepted", c != null, string.Join("; ", e));
    var capable = new GraphicsLabCapabilities { SoftShadows = true, PostProcessing = true, Hdr = true, MaxMsaa = 8 };
    c = Ok(Head + ",\"shadows\":\"soft\",\"postAA\":\"smaa\",\"hdr\":true}", capable, out e);
    Check("capability-gated values accepted when the player supports them", c != null, string.Join("; ", e));
    c = Ok(Head + ",\"bloom\":1,\"msaa\":3,\"vsync\":7}", player, out e);
    Check("structural errors (unknown key) refuse before value validation", c == null && e.Count == 1 && e[0].Contains("bloom"), string.Join("; ", e));
}

// --- 2b. RG-083 atmosphere keys ---------------------------------------------------------------------------------------------------
{
    var c = Ok(Head + ",\"sky\":\"gradient\",\"sunPitch\":-5,\"sunHeading\":350,\"sunColor\":\"ffe6bf\",\"ambient\":\"sky\",\"fog\":\"linear\",\"fogDistance\":800,\"shadows\":\"soft\"}",
        new GraphicsLabCapabilities { SoftShadows = true, MaxMsaa = 8 }, out var e);
    Check("atmosphere preset accepted", c != null && c.HasAtmosphere, string.Join("; ", e));
    var good = new GraphicsLabState { sky = "gradient", sunPitch = -5, sunHeading = 350.02, sunColor = "FFE6BF", ambient = "sky", fog = "linear", fogDistance = 800.2, shadows = "soft", postAA = "none" };
    Check("atmosphere: matching state has no mismatch", c != null && c.Mismatches(good).Count == 0, c == null ? "" : string.Join(" | ", c.Mismatches(good)));
    good.sunHeading = 10; good.fog = "exp2"; good.sky = "off";
    var mm = c == null ? new List<string>() : c.Mismatches(good);
    Check("atmosphere: heading / fog / sky differences reported", mm.Exists(x => x.StartsWith("sunHeading")) && mm.Exists(x => x.StartsWith("fog requested")) && mm.Exists(x => x.StartsWith("sky ")), string.Join(" | ", mm));
    c = Ok(Head + ",\"sky\":\"gradient\",\"clouds\":\"drift\"}", null, out e);
    Check("clouds preset accepted, read-back compared", c != null && c.HasAtmosphere && c.Mismatches(new GraphicsLabState { sky = "gradient", clouds = "drift", postAA = "none" }).Count == 0
        && c.Mismatches(new GraphicsLabState { sky = "gradient", clouds = "off", postAA = "none" }).Exists(x => x.StartsWith("clouds requested")), string.Join("; ", e));
    c = Ok(Head + ",\"sunHeading\":359.99}", null, out e);
    Check("heading wrap: 359.99 vs 0.0 differ by 0.01", c != null && c.Mismatches(new GraphicsLabState { sunHeading = 0.0, postAA = "none" }).Count == 0);
    Check("no atmosphere key: HasAtmosphere false", Ok(Head + "}", null, out e).HasAtmosphere == false);
}

// --- 3. requested vs effective -------------------------------------------------------------------------------------------------
{
    var c = Ok("{\"schema\":\"nightracer.graphics-lab.v1\",\"name\":\"m\",\"resolution\":\"1920x1080\",\"fullscreen\":\"exclusive\",\"shadows\":\"hard\",\"shadowResolution\":2048,"
        + "\"shadowDistance\":100,\"shadowCascades\":2,\"msaa\":4,\"anisoTrack\":8,\"anisoCar\":0,\"textureTrack\":\"high\",\"renderScale\":0.75,\"vsync\":0,\"frameCap\":-1}", player, out var e);
    GraphicsLabState Good() => new GraphicsLabState
    {
        width = 1920, height = 1080, fullscreen = "exclusive", light = true, lightIntensity = 1.1, shadows = "hard", shadowResolution = 2048, shadowDistance = 100, shadowCascades = 2,
        msaa = 4, anisoMode = "Enable", anisoTrackMin = 8, anisoTrackMax = 8, texturesTrack = 115, anisoCarMin = 1, anisoCarMax = 1, texturesCar = 25, textureTrack = "high", textureCar = "low",
        renderScale = 0.75, vsync = 0, frameCap = -1, postAA = "none",
    };
    Check("matching state: no mismatch", c != null && c.Mismatches(Good()).Count == 0, c == null ? string.Join("; ", e) : string.Join(" | ", c.Mismatches(Good())));
    foreach (var (name, mut, expect) in new (string, Action<GraphicsLabState>, string)[]
    {
        ("resolution", s => s.width = 1280, "resolution requested 1920x1080"),
        ("fullscreen lost", s => s.fullscreen = "borderless", "fullscreen requested exclusive"),
        ("msaa dropped", s => s.msaa = 1, "msaa requested 4"),
        ("shadow map", s => s.shadowResolution = 1024, "shadowResolution requested 2048"),
        ("shadow distance", s => s.shadowDistance = 60, "shadowDistance requested 100"),
        ("cascades", s => s.shadowCascades = 1, "shadowCascades requested 2"),
        ("shadows off", s => s.shadows = "off", "shadows requested hard"),
        ("aniso global off", s => s.anisoMode = "Disable", "anisoTrack requested 8"),
        ("aniso partial", s => s.anisoTrackMin = 1, "anisoTrack requested 8"),
        ("aniso car forced on", s => { s.anisoMode = "ForceEnable"; s.anisoCarMin = 9; s.anisoCarMax = 9; }, "anisoCar requested off"),
        ("texture profile", s => s.textureTrack = "baseline", "textureTrack requested high"),
        ("render scale", s => s.renderScale = 1, "renderScale requested 0.75"),
        ("vsync", s => s.vsync = 1, "vsync requested 0"),
        ("frame cap", s => s.frameCap = 60, "frameCap requested -1"),
    })
    {
        var s = Good(); mut(s);
        var mm = c!.Mismatches(s);
        Check("mismatch detected: " + name, mm.Exists(x => x.Contains(expect)), string.Join(" | ", mm));
    }
    var s2 = Good(); s2.textureCar = "medium"; s2.lightIntensity = 3; s2.shadowDistance = 100.0004;
    Check("keys not in the preset are not compared; float tolerance", c!.Mismatches(s2).Count == 0, string.Join(" | ", c.Mismatches(s2)));
    var empty = Ok("{\"schema\":\"nightracer.graphics-lab.v1\",\"name\":\"e\",\"anisoCar\":16}", player, out e)!;
    var s3 = Good(); s3.texturesCar = 0; s3.anisoCarMin = 0; s3.anisoCarMax = 0;
    Check("aniso on a group without textures is a mismatch, not a silent pass", empty.Mismatches(s3).Exists(x => x.Contains("no textures")));
}

// --- 4. frame statistics (nearest rank, protocol 1.2) -------------------------------------------------------------------------
{
    var f = new List<double>();
    for (int i = 1; i <= 100; i++) f.Add(i);   // 1..100 ms
    var st = FrameStats.Of(f);
    Check("P50 nearest rank", st.p50Ms == 50, st.p50Ms.ToString());
    Check("P95 nearest rank", st.p95Ms == 95, st.p95Ms.ToString());
    Check("P99 nearest rank", st.p99Ms == 99, st.p99Ms.ToString());
    Check("max", st.maxMs == 100);
    Check("frames over 16.67 / 33.33 / 50 ms", st.over16_67 == 84 && st.over33_33 == 67 && st.over50 == 50, st.over16_67 + "/" + st.over33_33 + "/" + st.over50);
    Check("seconds and mean", Math.Abs(st.seconds - 5.05) < 1e-9 && Math.Abs(st.meanMs - 50.5) < 1e-9);
    var one = FrameStats.Of(new List<double> { 16.0 });
    Check("single frame: every percentile is that frame", one.p50Ms == 16 && one.p95Ms == 16 && one.p99Ms == 16 && one.over16_67 == 0);
    Check("empty input", FrameStats.Of(new List<double>()).frames == 0);
    var unsorted = FrameStats.Of(new List<double> { 30, 10, 20 });
    Check("input order irrelevant", unsorted.p50Ms == 20 && unsorted.maxMs == 30);
}

// --- 5. RG-082 material / reflection keys (additive) -----------------------------------------------------------------------------
{
    var c = Ok(Head + ",\"materialNormal\":true,\"materialSpecular\":true,\"materialDetail\":false,\"reflections\":\"car\",\"reflectionResolution\":128,\"reflectionInterval\":2}", player, out var e);
    Check("RG-082 keys accepted", c != null && c.materialNormal == true && c.materialDetail == false && c.reflections == "car" && c.reflectionResolution == 128 && c.reflectionInterval == 2, string.Join("; ", e));
    foreach (var (name, json, expect) in new (string, string, string)[]
    {
        ("reflections bad value", Head + ",\"reflections\":\"ssr\"}", "reflections must be one of"),
        ("reflection resolution 512", Head + ",\"reflections\":\"car\",\"reflectionResolution\":512}", "reflectionResolution must be one of"),
        ("reflection interval 99", Head + ",\"reflections\":\"car\",\"reflectionInterval\":99}", "reflectionInterval must be 0..60"),
        ("probe resolution without car", Head + ",\"reflections\":\"sky\",\"reflectionResolution\":128}", "need reflections 'car'"),
        ("probe interval without reflections", Head + ",\"reflectionInterval\":2}", "need reflections 'car'"),
        ("material key not a bool", Head + ",\"materialNormal\":\"yes\"}", "materialNormal must be true or false"),
    })
    {
        var r = Ok(json, player, out var re);
        Check("RG-082 refused: " + name, r == null && re.Exists(x => x.Contains(expect)), string.Join("; ", re));
    }
    var good = new GraphicsLabState { materials = "normal,spec,refl", materialNormal = true, materialSpecular = true, materialsNormal = 30, materialsSpecular = 200, materialsReflection = 20, reflections = "car", reflectionResolution = 128, reflectionInterval = 2 };
    Check("RG-082 matching state: no mismatch", c != null && c.Mismatches(good).Count == 0, c == null ? "" : string.Join(" | ", c.Mismatches(good)));
    foreach (var (name, mut, expect) in new (string, Action<GraphicsLabState>, string)[]
    {
        ("normal switch off at load", st => st.materialNormal = false, "pass --kn5-materials"),
        ("normal on but no material uses it", st => st.materialsNormal = 0, "no loaded material uses it"),
        ("reflections not attached", st => st.reflections = "unavailable", "reflections requested car"),
        ("no material reads a reflection", st => st.materialsReflection = 0, "no material reads a reflection"),
        ("probe resolution differs", st => st.reflectionResolution = 64, "reflectionResolution requested 128"),
        ("probe interval differs", st => st.reflectionInterval = 0, "reflectionInterval requested 2"),
    })
    {
        var s5 = new GraphicsLabState { materials = good.materials, materialNormal = true, materialSpecular = true, materialsNormal = 30, materialsSpecular = 200, materialsReflection = 20, reflections = "car", reflectionResolution = 128, reflectionInterval = 2 };
        mut(s5);
        var mm = c!.Mismatches(s5);
        Check("RG-082 mismatch: " + name, mm.Exists(x => x.Contains(expect)), string.Join(" | ", mm));
    }
    var none = Ok(Head + "}", player, out _);
    Check("RG-082 keys absent: nothing compared", none!.Mismatches(new GraphicsLabState { reflections = "unavailable" }).Count == 0);
}

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
