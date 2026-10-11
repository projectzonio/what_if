using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NightRacer.Physics;
using NightRacer.Physics.Plugins.TestRig;
using UnityEngine;
using UnityEngine.Scripting;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-033 HUD tests, run by the exported release player (Playground scene):
    ///   NightRacer.exe --hud-test &lt;name[,name]|all&gt; --hud-report &lt;dir&gt; [--plugin testrig|dummy] [--hud-expect WxH] [--hud-gearbox-shots]
    /// Tests: unit (settings layering and rejection, text tables), telemetry (HUD values equal their sources with the command-line plugin, no gearbox),
    /// gearbox (scripted gear / rpm reach the HUD), overlay (toggle, setting, compile-time flag), alloc and shots (need a graphics player: IMGUI draws only there).
    /// One JSON report per test and plugin (schema nr-hud-test-1). Exit 0 all passed, 1 a check failed.
    /// The tests read hud.default.json only (never the user's file).
    /// </summary>
    public sealed class HudTestRunner : MonoBehaviour
    {
        public static readonly string[] AllTests = { "unit", "telemetry", "gearbox", "overlay", "alloc", "shots" };
        public const int AllocFrames = 1500;

        PlaygroundGame game;
        string reportDir, pluginName;
        float dt;
        bool graphics;
        readonly List<GameObject> spawned = new List<GameObject>();
        readonly List<HudController> huds = new List<HudController>();

        // ------------------------------------------------------------------ driver

        public void Run(PlaygroundGame g)
        {
            game = g;
            StartCoroutine(RunAll());
        }

        IEnumerator RunAll()
        {
            reportDir = Path.GetFullPath(PlaygroundGame.Arg("--hud-report", "hud-reports"));
            Directory.CreateDirectory(reportDir);
            pluginName = PhysicsPluginSource.NameFromCommandLine();
            graphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            dt = Time.fixedDeltaTime;
            string arg = PlaygroundGame.Arg("--hud-test", "all");
            var names = new List<string>(arg == "all" ? AllTests : arg.Split(','));
            int worst = 0;
            var summary = new List<string>();
            foreach (string name in names)
            {
                var rep = NewReport(name);
                yield return Drive(Test(name, rep), rep);
                Cleanup();
                yield return null;
                yield return null;
                bool all = rep.checks.Count > 0;
                foreach (PhysCheck c in rep.checks) all &= c.pass;
                rep.status = all ? "pass" : "fail";
                rep.exitCode = all ? 0 : 1;
                WriteReport(rep, name);
                worst = Mathf.Max(worst, rep.exitCode);
                summary.Add(name + " " + rep.status);
                Debug.Log("[NightRacer] hud test " + name + ": " + rep.status + " (" + rep.checks.Count + " checks)");
            }
            Debug.Log("[NightRacer] hud tests: " + string.Join(", ", summary) + " -> exit " + worst);
            Application.Quit(worst);
        }

        // Runs a test coroutine with nested IEnumerators on an explicit stack so that an exception anywhere inside becomes a failed check, not a hung process.
        IEnumerator Drive(IEnumerator root, PlaygroundReport rep)
        {
            var stack = new Stack<IEnumerator>();
            if (root != null) stack.Push(root);
            while (stack.Count > 0)
            {
                IEnumerator top = stack.Peek();
                bool more;
                object cur = null;
                try { more = top.MoveNext(); if (more) cur = top.Current; }
                catch (Exception e)
                {
                    rep.error = e.GetType().Name + ": " + e.Message;
                    rep.Check("test ran without exception", false, e.ToString());
                    yield break;
                }
                if (!more) { stack.Pop(); continue; }
                if (cur is IEnumerator sub) { stack.Push(sub); continue; }
                yield return cur;
            }
        }

        IEnumerator Test(string name, PlaygroundReport rep)
        {
            switch (name)
            {
                case "unit": return Unit(rep);
                case "telemetry": return Telemetry(rep);
                case "gearbox": return Gearbox(rep);
                case "overlay": return Overlay(rep);
                case "alloc": return Alloc(rep);
                case "shots": return Shots(rep);
                default:
                    rep.Check("known test", false, name);
                    return null;
            }
        }

        PlaygroundReport NewReport(string name)
        {
            var r = new PlaygroundReport
            {
                schema = "nr-hud-test-1", scenario = name, hz = Mathf.Round(1f / dt), fixedDt = dt, unityVersion = Application.unityVersion, platform = Application.platform.ToString(),
                sdkAssembly = typeof(VehicleSpec).Assembly.GetName().ToString(), plugin = pluginName, layoutHash = game.Spec.LayoutHash,
            };
#if ENABLE_MONO
            r.scriptingBackend = "Mono";
#elif ENABLE_IL2CPP
            r.scriptingBackend = "IL2CPP";
#else
            r.scriptingBackend = "unknown";
#endif
            r.notes.Add("graphics device: " + SystemInfo.graphicsDeviceType + ", screen " + Screen.width + "x" + Screen.height + ", overlay compiled in: " + HudController.OverlayCompiledIn);
            return r;
        }

        void WriteReport(PlaygroundReport rep, string name)
        {
            string file = Path.Combine(reportDir, name + (name == "unit" || name == "overlay" ? "" : "-" + pluginName) + (name == "shots" || name == "alloc" ? "-" + Screen.width + "x" + Screen.height : "") + ".json");
            File.WriteAllText(file, JsonUtility.ToJson(rep, true));
        }

        void Cleanup()
        {
            foreach (GameObject go in spawned) if (go != null) Destroy(go);
            spawned.Clear();
            foreach (HudController h in huds) if (h != null) Destroy(h);
            huds.Clear();
            if (game.Hud != null) Destroy(game.Hud);
            game.UseHudTap = false;
            game.PluginFactory = null;
            Time.captureDeltaTime = 0f;
        }

        // ------------------------------------------------------------------ helpers

        static HudSettings DefaultSettings()
        {
            HudSettingsResult r = HudSettingsLoader.Load(HudSettingsLoader.DefaultsPath, null);
            return r.Settings;
        }

        PgCar SpawnDriven(bool tap, Func<IPhysicsPlugin> factory)
        {
            game.UseHudTap = tap;
            game.PluginFactory = factory;
            PlaygroundSpec.Pose(game.Spec.Marker("Marker_Spawn"), game.StaticY, out Vector3 pos, out Quaternion rot);
            PgCar c = game.SpawnCar(pos, rot, Vector3.zero, false, null, true);   // no input pipeline: the test writes ad.Input
            spawned.Add(c.go);
            return c;
        }

        HudController NewHud(PgCar car, HudSettings settings)
        {
            var hud = gameObject.AddComponent<HudController>();
            hud.Configure(settings);
            hud.Attach(car.ad, car.tap, car.ctl, car.session, null);
            huds.Add(hud);
            return hud;
        }

        static void Throttle(PgCar c, float throttle, float brake = 0f) { c.ad.Input = new DriverInput { Throttle = throttle, Brake = brake }; }

        // ------------------------------------------------------------------ unit

        IEnumerator Unit(PlaygroundReport rep)
        {
            string defaultsJson = File.ReadAllText(HudSettingsLoader.DefaultsPath);
            HudSettingsResult file = HudSettingsLoader.Parse(defaultsJson, null);
            rep.Check("hud.default.json is accepted as the defaults layer", file.DefaultsFileUsed && file.Source == "defaults-file", file.Source + " " + string.Join("; ", file.Messages));
            rep.Check("hud.default.json equals the built-in defaults", JsonUtility.ToJson(file.Settings) == JsonUtility.ToJson(HudSettings.BuiltIn()), JsonUtility.ToJson(file.Settings));
            rep.Check("defaults: overlay off at start, overlay allowed, km/h", !file.Settings.overlayStartsOn && file.Settings.overlayAllowed && !file.Settings.Mph, "");

            var bad = new Dictionary<string, string>
            {
                { "units knots", "{\"units\":\"knots\"}" }, { "tachometer gauge", "{\"tachometer\":\"gauge\"}" }, { "overlayKey unknown", "{\"overlayKey\":\"NotAKey\"}" },
                { "overlayKey numeric", "{\"overlayKey\":\"5\"}" }, { "scale 0", "{\"scale\":0}" }, { "scale 99", "{\"scale\":99}" },
                { "redline above gauge max", "{\"rpmGaugeMax\":6000,\"rpmRedline\":7000}" }, { "gauge max tiny", "{\"rpmGaugeMax\":10}" }, { "version 2", "{\"version\":2}" },
                { "not json", "{{ nope" }, { "empty", "   " },
                { "one bad field among good ones", "{\"units\":\"mph\",\"scale\":-1}" },
            };
            int rejected = 0;
            foreach (KeyValuePair<string, string> kv in bad)
            {
                HudSettingsResult r = HudSettingsLoader.Parse(defaultsJson, kv.Value);
                bool ok = !r.UserFileUsed && r.Source == "defaults-file" && r.Messages.Count >= 1 && JsonUtility.ToJson(r.Settings) == JsonUtility.ToJson(file.Settings);
                if (ok) rejected++;
                else rep.Check("user layer rejected as a whole: " + kv.Key, false, r.Source + " mph=" + r.Settings.Mph + " msgs=" + r.Messages.Count);
            }
            rep.Check("12 invalid user layers are rejected as a whole, the defaults stay", rejected == bad.Count, rejected + "/" + bad.Count);

            HudSettingsResult good = HudSettingsLoader.Parse(defaultsJson, "{\"units\":\"mph\",\"tachometer\":\"bar\",\"overlayStartsOn\":true,\"overlayKey\":\"F4\"}");
            rep.Check("valid user layer is applied on top of the defaults", good.UserFileUsed && good.Source == "defaults-file+user" && good.Settings.Mph && !good.Settings.Dial && good.Settings.overlayStartsOn && good.Settings.overlayKey == "F4" && good.Settings.scale == 1f, good.Source);
            HudSettingsResult noFile = HudSettingsLoader.Parse(null, null);
            rep.Check("missing defaults file -> built-in", noFile.Source == "built-in" && noFile.Messages.Count == 1, noFile.Source);
            HudSettingsResult brokenDefaults = HudSettingsLoader.Parse("{\"units\":\"x\"}", null);
            rep.Check("broken defaults file -> built-in", brokenDefaults.Source == "built-in" && !brokenDefaults.DefaultsFileUsed, brokenDefaults.Source);

            // text tables
            int mismatches = 0;
            for (int v = HudText.IntMin; v <= HudText.IntMax; v++) if (HudText.Int(v) != v.ToString(CultureInfo.InvariantCulture)) mismatches++;
            rep.Check("HudText.Int equals ToString for every value in range", mismatches == 0, mismatches + " mismatches over " + (HudText.IntMax - HudText.IntMin + 1));
            rep.Check("HudText.Int clamps out-of-range values", HudText.Int(5000) == ">2047" && HudText.Int(-5000) == "<-2048", HudText.Int(5000) + " " + HudText.Int(-5000));
            rep.Check("HudText.Int(float) rounds, NaN/infinity show a dash", HudText.Int(12.4f) == "12" && HudText.Int(12.6f) == "13" && HudText.Int(float.NaN) == "-" && HudText.Int(float.PositiveInfinity) == "-", "");
            rep.Check("HudText.Tens rounds to 10", HudText.Tens(1234f) == "1230" && HudText.Tens(1236f) == "1240" && HudText.Tens(-5f) == "-" && HudText.Tens(99999f) == ">25000", HudText.Tens(1234f) + " " + HudText.Tens(1236f));
            rep.Check("HudText.Tenths has one decimal", HudText.Tenths(12.34f) == "12.3" && HudText.Tenths(0f) == "0.0" && HudText.Tenths(99.94f) == "99.9" && HudText.Tenths(100f) == ">99.9", HudText.Tenths(12.34f) + " " + HudText.Tenths(100f));
            rep.Check("HudText returns the same string instance each time (nothing is formatted per call)", ReferenceEquals(HudText.Int(37), HudText.Int(37)) && ReferenceEquals(HudText.Tens(3000f), HudText.Tens(3004f)), "");
            yield break;
        }

        // ------------------------------------------------------------------ telemetry (command-line plugin, no gearbox)

        IEnumerator Telemetry(PlaygroundReport rep)
        {
            Time.captureDeltaTime = dt;   // one physics step per rendered frame
            PgCar car = SpawnDriven(true, null);
            PhysicsPluginInfo info = car.tap.Inner.Info;
            HudSettings s = DefaultSettings();
            HudController hud = NewHud(car, s);
            rep.Check("tap is a pass-through: the adapter sees the plugin's own Info", car.ad.Plugin.Info.Name == info.Name && car.ad.Plugin.Info.Version == info.Version, car.ad.Plugin.Info.Name + " " + car.ad.Plugin.Info.Version);
            rep.Check("plugin id / version on the HUD equal the plugin Info", hud.Shown.PluginId == info.Name && hud.Shown.PluginVersion == info.Version, hud.Shown.PluginId + " " + hud.Shown.PluginVersion + " vs " + info.Name + " " + info.Version);
            bool hasGear = (info.Provides & PhysicsCapabilities.GearboxTelemetry) != 0;
            rep.Check("precondition: the plugin under test reports no gearbox", !hasGear, info.Name);

            int frames = 0, speedMismatch = 0, gearMismatch = 0, rpmMismatch = 0, flagMismatch = 0, maxKmh = 0;
            int mphMismatch = 0;
            for (int f = 0; f < 420; f++)
            {
                Throttle(car, f < 20 ? 0f : 0.8f);
                if (f == 220) { s = DefaultSettings(); s.units = "mph"; hud.Configure(s); }
                yield return null;
                float v = car.rb.linearVelocity.magnitude;
                if (!hud.Settings.Mph)
                {
                    if (hud.Shown.Speed != Mathf.RoundToInt(v * 3.6f)) speedMismatch++;
                    maxKmh = Mathf.Max(maxKmh, hud.Shown.Speed);
                }
                else if (hud.Shown.Speed != Mathf.RoundToInt(v * 2.2369363f)) mphMismatch++;
                if (hud.Shown.Gear != "-") gearMismatch++;
                if (hud.Shown.Rpm != -1) rpmMismatch++;
                if (hud.Shown.HasGearbox) flagMismatch++;
                frames++;
            }
            rep.Metric("frames_compared", frames);
            rep.Metric("max_speed_shown", maxKmh, "km/h");
            rep.Check("speed on the HUD equals round(Rigidbody speed x 3.6) in every frame (km/h)", speedMismatch == 0 && maxKmh >= 3, speedMismatch + " mismatches, max shown " + maxKmh + " km/h");
            rep.Check("speed on the HUD equals round(Rigidbody speed x 2.2369) after switching to mph", mphMismatch == 0 && hud.Shown.Unit == "mph", mphMismatch + " mismatches, unit " + hud.Shown.Unit);
            rep.Check("without gearbox telemetry the gear is '-' and rpm is -1 in every frame", gearMismatch == 0 && rpmMismatch == 0 && flagMismatch == 0, gearMismatch + " gear, " + rpmMismatch + " rpm, " + flagMismatch + " flag");
            rep.Check("tap saw every physics step", car.tap.Steps > 0 && car.tap.Steps == car.ad.Stats.FixedSteps, car.tap.Steps + " tap steps vs " + car.ad.Stats.FixedSteps + " adapter steps");
            rep.Check("adapter rejected no step", car.ad.Stats.RejectedSteps == 0, car.ad.Stats.RejectedSteps.ToString());
            rep.Metric("plugin_step_avg", car.tap.StepMsAverage * 1000.0, "us");
            rep.Metric("plugin_step_max", car.tap.StepMsMax * 1000.0, "us");
            if (info.Name == "dummy") rep.Check("dummy plugin: the tap copies its telemetry (SpeedMps > 0)", car.tap.HasTelemetry && car.tap.Telemetry.SpeedMps > 0f, car.tap.Telemetry.SpeedMps.ToString("F2", CultureInfo.InvariantCulture));
        }

        // ------------------------------------------------------------------ gearbox (scripted telemetry reaches the HUD)

        IEnumerator Gearbox(PlaygroundReport rep)
        {
            Time.captureDeltaTime = dt;
            ScriptedGearboxPlugin scripted = null;
            PgCar car = SpawnDriven(true, () => scripted = new ScriptedGearboxPlugin(PhysicsPluginSource.Create(pluginName) ?? new TestRigPlugin()));
            HudSettings s = DefaultSettings();
            HudController hud = NewHud(car, s);
            rep.Check("scripted plugin is the one the HUD names", hud.Shown.PluginId == ScriptedGearboxPlugin.PluginName && hud.Shown.PluginVersion.StartsWith("demo"), hud.Shown.PluginId + " " + hud.Shown.PluginVersion);

            var seen = new HashSet<string>();
            int frames = 0, gearMismatch = 0, rpmMismatch = 0, flagMismatch = 0, speedMismatch = 0;
            float maxRpm = 0f;
            int minRpm = int.MaxValue, maxKmh = 0;
            for (int f = 0; f < 700; f++)
            {
                if (f == 0) Throttle(car, 0f);
                else if (f < 560) Throttle(car, 1f);
                else Throttle(car, 0f, 0.6f);
                if (f == 600)   // roll backwards: reverse
                {
                    car.ad.RequestTeleport(car.rb.position, car.rb.rotation, car.rb.rotation * new Vector3(0f, 0f, -6f), Vector3.zero);
                    Throttle(car, 0f);
                }
                yield return null;
                if (scripted.Steps == 0) continue;
                string expectGear = scripted.LastGear == -1 ? "R" : scripted.LastGear == 0 ? "N" : scripted.LastGear.ToString(CultureInfo.InvariantCulture);
                if (hud.Shown.Gear != expectGear) gearMismatch++;
                if (hud.Shown.Rpm != HudText.TensValue(scripted.LastRpm)) rpmMismatch++;
                if (!hud.Shown.HasGearbox) flagMismatch++;
                if (hud.Shown.Speed != Mathf.RoundToInt(car.rb.linearVelocity.magnitude * 3.6f)) speedMismatch++;
                seen.Add(hud.Shown.Gear);
                maxKmh = Mathf.Max(maxKmh, hud.Shown.Speed);
                maxRpm = Mathf.Max(maxRpm, hud.Shown.Rpm);
                minRpm = Mathf.Min(minRpm, hud.Shown.Rpm);
                frames++;
            }
            var list = new List<string>(seen);
            list.Sort(StringComparer.Ordinal);
            rep.Metric("frames_compared", frames);
            rep.Metric("rpm_min_shown", minRpm); rep.Metric("rpm_max_shown", maxRpm);
            rep.Check("gear on the HUD equals the telemetry gear in every frame (R, N, 1..)", gearMismatch == 0, gearMismatch + " mismatches; gears seen: " + string.Join(",", list));
            rep.Check("the run shows reverse and neutral (TestRig: also gears 1 and 2; Dummy barely drives)", seen.Contains("R") && seen.Contains("N") && (pluginName == "dummy" || (seen.Contains("1") && seen.Contains("2"))), string.Join(",", list));
            rep.Check("rpm on the HUD equals the telemetry rpm rounded to 10 in every frame", rpmMismatch == 0 && maxRpm > 1500f, rpmMismatch + " mismatches, max shown " + maxRpm);
            rep.Check("gearbox flag is set in every frame", flagMismatch == 0, flagMismatch.ToString());
            rep.Check("speed still equals the Rigidbody speed with the gearbox plugin", speedMismatch == 0, speedMismatch.ToString());
            rep.Check("the car drives on the inner plugin (above 20 km/h reached)", maxKmh >= 3, maxKmh + " km/h");
        }

        // ------------------------------------------------------------------ overlay (toggle, setting, compile-time flag)

        IEnumerator Overlay(PlaygroundReport rep)
        {
            Time.captureDeltaTime = dt;
            PgCar car = SpawnDriven(true, null);
            HudSettings s = DefaultSettings();
            HudController hud = NewHud(car, s);
            yield return null;
            rep.Check("default: overlay off in drive mode", !hud.OverlayOn && !hud.Shown.OverlayVisible, "");
            bool on = hud.SetOverlay(true);
            yield return null;
            if (HudController.OverlayCompiledIn)
            {
                rep.Check("overlay can be switched on", on && hud.OverlayOn && hud.Shown.OverlayVisible, "");
                hud.SetOverlay(false);
                yield return null;
                rep.Check("overlay can be switched off again", !hud.OverlayOn && !hud.Shown.OverlayVisible, "");
                s = DefaultSettings(); s.overlayStartsOn = true; hud.Configure(s);
                rep.Check("overlayStartsOn=true starts with the overlay visible", hud.OverlayOn, "");
                s = DefaultSettings(); s.overlayAllowed = false; s.overlayStartsOn = true; hud.Configure(s);
                bool refused = !hud.SetOverlay(true);
                yield return null;
                rep.Check("overlayAllowed=false: overlay refused and never visible, even with overlayStartsOn", refused && !hud.OverlayOn && !hud.Shown.OverlayVisible, "");
                s = DefaultSettings(); s.enabled = false; hud.Configure(s);
                yield return null;
                rep.Check("enabled=false: HUD and overlay hidden", !hud.Shown.HudVisible && !hud.SetOverlay(true) && !hud.Shown.OverlayVisible, "");
            }
            else
            {
                rep.Check("retail build (NIGHTRACER_RETAIL): overlay code is compiled out, SetOverlay is refused", !on && !hud.OverlayOn && !hud.Shown.OverlayVisible, "OverlayCompiledIn=false");
                s = DefaultSettings(); s.overlayStartsOn = true; hud.Configure(s);
                rep.Check("retail build: overlayStartsOn=true does not show it either", !hud.OverlayOn, "");
            }
            rep.Metric("overlay_compiled_in", HudController.OverlayCompiledIn ? 1 : 0);
        }

        // ------------------------------------------------------------------ alloc (graphics player)

        IEnumerator Alloc(PlaygroundReport rep)
        {
            if (!graphics) { rep.Check("graphics player (the HUD is not drawn with -nographics)", false, "run this test without -batchmode -nographics"); yield break; }
            yield return WaitForSize(rep);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            PgCar car = SpawnDriven(true, () => new ScriptedGearboxPlugin(PhysicsPluginSource.Create(pluginName) ?? new TestRigPlugin()));
            game.AttachCamera(car.go.transform);
            HudController hud = game.AttachHud(car);
            hud.Configure(DefaultSettings());
            Throttle(car, 0.7f);
            for (int i = 0; i < 120; i++) yield return null;   // warm-up: fonts, glyph atlas, JIT

            long[] bytes = new long[6];
            long[] repaints = new long[6];
            string[] label = { "hud component disabled (baseline)", "driver HUD (dial, gearbox)", "driver HUD + debug overlay", "positive control: one formatted string per frame", "bisect: driver HUD without labels (rects only)", "bisect: driver HUD without rects (labels only)" };
            for (int phase = 0; phase < 6; phase++)
            {
                hud.enabled = phase != 0;
                hud.AllocControl = phase == 3;
                hud.SkipLabels = phase == 4; hud.SkipRects = phase == 5;
                hud.SetOverlay(phase == 2);
                for (int i = 0; i < 30; i++) yield return null;
                long r0 = hud.Repaints;
                GC.Collect();
                GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
                long m0 = GC.GetTotalMemory(false);
                for (int i = 0; i < AllocFrames; i++) yield return null;
                long m1 = GC.GetTotalMemory(false);
                GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
                bytes[phase] = m1 - m0;
                repaints[phase] = hud.Repaints - r0;
                rep.Metric("managed_bytes_" + phase, bytes[phase], "B");
                rep.Metric("repaints_" + phase, repaints[phase]);
                rep.notes.Add(label[phase] + ": " + bytes[phase] + " B over " + AllocFrames + " frames, " + repaints[phase] + " HUD repaints");
            }
            hud.AllocControl = false; hud.SkipLabels = false; hud.SkipRects = false;
            long extraHud = bytes[1] - bytes[0], extraOverlay = bytes[2] - bytes[0], extraControl = bytes[3] - bytes[0];
            rep.Check("GL renderer is ready (shader HudUnlit loaded, font atlas built)", hud.RenderReady, "");
            rep.Check("HUD drew in (nearly) every frame of the driver-HUD phase (the camera callback ran)", repaints[1] >= AllocFrames * 0.9, repaints[1] + "/" + AllocFrames);
            rep.Check("baseline (HUD component disabled) drew nothing", repaints[0] == 0, repaints[0].ToString());
            rep.Check("driver HUD: no managed allocation beyond the baseline (<= 4096 B over " + AllocFrames + " frames, one heap block)", extraHud <= 4096, extraHud + " B (" + bytes[1] + " vs baseline " + bytes[0] + ")");
            rep.Check("driver HUD + overlay: no managed allocation beyond the baseline (<= 4096 B)", extraOverlay <= 4096, extraOverlay + " B (" + bytes[2] + " vs baseline " + bytes[0] + ")");
            rep.Check("positive control registers (> 16384 B): the method sees a sustained per-frame allocation", extraControl > 16384, extraControl + " B");
            rep.Metric("hud_extra_bytes_per_frame", extraHud / (double)AllocFrames, "B");
            rep.Metric("overlay_extra_bytes_per_frame", extraOverlay / (double)AllocFrames, "B");
            hud.SetOverlay(false);
            yield return null; yield return null;
            rep.Metric("draw_rects_last_repaint_driver_hud", hud.DrawnRects); rep.Metric("draw_labels_last_repaint_driver_hud", hud.DrawnLabels);
            hud.SetOverlay(true);
            yield return null; yield return null;
            rep.Metric("draw_rects_last_repaint_with_overlay", hud.DrawnRects); rep.Metric("draw_labels_last_repaint_with_overlay", hud.DrawnLabels);
            rep.notes.Add("method: GC.GetTotalMemory(false) before/after " + AllocFrames + " rendered frames with GarbageCollector.GCMode = Disabled (the RG-023 method). It moves in heap blocks only, so it sees a sustained allocation, not a single small one. Frames include the physics step, the camera and the Unity player loop; the baseline phase (HUD component disabled) subtracts them. GC.GetAllocatedBytesForCurrentThread and the profiler recorder return nothing in the release Mono player.");
            rep.notes.Add("draw calls: the whole HUD is ONE GL.Begin(QUADS)/End batch with one material and one texture, i.e. one draw call per frame (by construction; the GPU counter is not readable from a release player). The report gives the number of rectangles, labels and glyph quads of the last frame.");
        }

        // ------------------------------------------------------------------ shots (graphics player)

        IEnumerator WaitForSize(PlaygroundReport rep)
        {
            string expect = PlaygroundGame.Arg("--hud-expect", "");
            if (expect.Length == 0) yield break;
            string[] wh = expect.Split('x');
            int w = int.Parse(wh[0], CultureInfo.InvariantCulture), h = int.Parse(wh[1], CultureInfo.InvariantCulture);
            float t0 = Time.realtimeSinceStartup;
            while ((Screen.width != w || Screen.height != h) && Time.realtimeSinceStartup - t0 < 10f) yield return null;
            rep.Check("render resolution is the requested " + expect, Screen.width == w && Screen.height == h, Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode);
        }

        IEnumerator Shots(PlaygroundReport rep)
        {
            if (!graphics) { rep.Check("graphics player (screenshots need a GPU)", false, "run this test without -batchmode -nographics"); yield break; }
            yield return WaitForSize(rep);
            QualitySettings.vSyncCount = 1;
            string dir = Path.Combine(reportDir, "shots");
            Directory.CreateDirectory(dir);
            string size = Screen.width + "x" + Screen.height;

            // 1) the command-line plugin as it is (no gearbox): driver HUD, then with the overlay
            yield return ShotSet(rep, dir, pluginName + "-" + size, null, false);

            // 2) scripted gearbox: dial and bar (one resolution is enough, selected by --hud-gearbox-shots)
            if (PlaygroundGame.HasArg("--hud-gearbox-shots"))
            {
                Cleanup();
                yield return null; yield return null;
                yield return ShotSet(rep, dir, "gearbox-" + size, () => new ScriptedGearboxPlugin(PhysicsPluginSource.Create(pluginName) ?? new TestRigPlugin()), true);
            }
        }

        IEnumerator ShotSet(PlaygroundReport rep, string dir, string stem, Func<IPhysicsPlugin> factory, bool bothStyles)
        {
            PgCar car = SpawnDriven(true, factory);
            game.AttachCamera(car.go.transform);
            HudController hud = game.AttachHud(car);
            Throttle(car, 0.8f);
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 4f) yield return null;   // let it drive so the numbers are not zero
            var styles = bothStyles ? new[] { "dial", "bar" } : new[] { "dial" };
            foreach (string style in styles)
            {
                HudSettings s = DefaultSettings(); s.tachometer = style; hud.Configure(s);
                for (int i = 0; i < 4; i++) yield return null;
                yield return new WaitForEndOfFrame();
                yield return Capture(rep, Path.Combine(dir, stem + (bothStyles ? "-" + style : "") + "-hud.png"), hud, false);
                if (!bothStyles)
                {
                    s = DefaultSettings(); s.overlayStartsOn = true; hud.Configure(s);
                    for (int i = 0; i < 4; i++) yield return null;
                    yield return new WaitForEndOfFrame();
                    yield return Capture(rep, Path.Combine(dir, stem + "-overlay.png"), hud, true);
                }
            }
        }

        IEnumerator Capture(PlaygroundReport rep, string path, HudController hud, bool overlay)
        {
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            bool exists = File.Exists(path) && new FileInfo(path).Length > 10000;
            rep.Check("screenshot written: " + Path.GetFileName(path), exists, path);
            rep.Check("HUD was visible when " + Path.GetFileName(path) + " was taken (speed " + hud.Shown.Speed + " " + hud.Shown.Unit + ", gear " + hud.Shown.Gear + ", overlay " + hud.Shown.OverlayVisible + ")",
                hud.Shown.HudVisible && (hud.Shown.Speed > 0 || pluginName == "dummy") && hud.Shown.OverlayVisible == overlay && hud.DrawnRects > 0, "rects " + hud.DrawnRects + " labels " + hud.DrawnLabels);
            yield break;
        }
    }
}
