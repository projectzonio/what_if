using System;
using System.Collections;
using System.IO;
using System.Collections.Generic;
using NightRacer.Physics;
using NightRacer.Physics.PluginHost;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>A car with everything the playground needs around it.</summary>
    public sealed class PgCar
    {
        public GameObject go;
        public Rigidbody rb;
        public VehiclePhysicsAdapter ad;
        public IPhysicsPlugin plugin;
        /// <summary>RG-033: read-only telemetry tap around the plugin; set only when the HUD is in use (PlaygroundGame.UseHudTap).</summary>
        public HudTelemetryTap tap;
        public InputController ctl;
        public InputPipeline pipe;
        public FakeKeyboardBackend kb;
        public FakeXInputBackend xi;
        public PgWallCounter walls;
        /// <summary>RG-027: call-order audit between the adapter and the plugin; set only with `--reset-after`.</summary>
        public ResetAuditPlugin audit;
        public PlaygroundSession session;
    }

    /// <summary>On-screen error of a refused start. Added only on that path, so the normal drive mode has no OnGUI callback (each one allocates every frame).</summary>
    public sealed class PgErrorBox : MonoBehaviour
    {
        public string Message = "";
        void OnGUI() { if (!string.IsNullOrEmpty(Message)) GUI.Box(new Rect(8, 8, 900, 40), Message); }
    }

    /// <summary>
    /// RG-022 scripted run of the drive mode (`--playground-autodrive &lt;s&gt;`): full throttle, straight, for the given seconds, then full brake. Replaces the
    /// input controller's output (runs after it, before the adapter), so the selected plugin can be compared on identical input. Test aid only.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class PgAutoThrottle : MonoBehaviour
    {
        public VehiclePhysicsAdapter Adapter;
        public float Seconds;
        public float SpeedAtEnd = -1f;
        public float DistanceAtEnd;
        float _t;
        Vector3 _start;
        void Start() { _start = Adapter.Body.position; }
        void FixedUpdate()
        {
            _t += Time.fixedDeltaTime;
            bool drive = _t <= Seconds;
            if (!drive && SpeedAtEnd < 0f) { SpeedAtEnd = Adapter.Body.linearVelocity.magnitude; DistanceAtEnd = Vector3.Distance(_start, Adapter.Body.position); }
            Adapter.Input = new DriverInput { Throttle = drive ? 1f : 0f, Brake = drive ? 0f : 1f };
        }
    }

    /// <summary>RG-022: on-screen notice of a physics plugin fallback. Added only then and removed after <see cref="Seconds"/> (no OnGUI cost otherwise).</summary>
    public sealed class PgNoticeBox : MonoBehaviour
    {
        public string Message = "";
        public float Seconds = 12f;
        float _t0;
        void Start() { _t0 = Time.realtimeSinceStartup; }
        void Update() { if (Time.realtimeSinceStartup - _t0 > Seconds) Destroy(this); }
        void OnGUI() { if (!string.IsNullOrEmpty(Message)) GUI.Box(new Rect(8, 52, 900, 40), Message); }
    }

    /// <summary>
    /// Entry of the Playground scene (RG-036). Started without arguments (the exe double-clicked) it is the drive mode: the car is spawned at Marker_Spawn,
    /// the keyboard / pad drive it through the real input pipeline, R resets to the last checkpoint, Esc quits.
    ///   NightRacer.exe --playground-test &lt;name[,name]|all&gt; --playground-report &lt;dir&gt;   automated tests, one JSON report per test (exit 0 / 1 / 2)
    ///   NightRacer.exe --playground-bench --out &lt;frames.csv&gt; [--duration s --warmup s --resolution WxH]   protocol 1.2 S1 on the playground
    ///   NightRacer.exe [--playground-report &lt;dir&gt;]   drive mode; writes manual.json on Esc
    /// </summary>
    public sealed class PlaygroundGame : MonoBehaviour
    {
        public GameObject carPrefab;
        public Material dry, wet, gravel, grass, wallA, wallB, bump, line;

        public VehicleProfile Profile { get; private set; }
        public PlaygroundSpec Spec { get; private set; }
        public PlaygroundWorld World { get; private set; }
        public InputSettingsResult SettingsResult { get; private set; }
        public float Dt { get; private set; }
        public float Gravity { get; private set; }
        /// <summary>Spawn / reset height of the car origin over flat ground: as if a <see cref="SpawnSuspensionHz"/> suspension carried it (negative: below the design height).</summary>
        public float StaticY { get; private set; }
        /// <summary>
        /// RG-022: the game no longer references the TestRig plugin; this is its former StaticCompressionM rule g / (2 pi f)^2 with f = 1.5 Hz, kept as a
        /// game constant so spawn heights are unchanged. Every plugin settles the car from there within a few steps.
        /// </summary>
        public const float SpawnSuspensionHz = 1.5f;
        /// <summary>RG-022: the drive mode's plugin choice (null outside the drive mode).</summary>
        public DrivePluginChoice DriveChoice { get; private set; }
        public PgCar Car { get; private set; }

        /// <summary>RG-033: the HUD of the drive mode (null in the automated tests, which do not create one).</summary>
        public HudController Hud { get; private set; }
        /// <summary>RG-033: SpawnCar wraps the plugin in a <see cref="HudTelemetryTap"/> (a pure pass-through) so the HUD can read gear / rpm / slip. Off for tests and benchmarks.</summary>
        public bool UseHudTap;
        /// <summary>RG-033 test seam: when set, SpawnCar uses this plugin instead of the command-line one (the scripted gearbox plugin of the HUD tests).</summary>
        public Func<IPhysicsPlugin> PluginFactory;
        /// <summary>RG-022: the drive mode's SpawnCar resolves the plugin from the settings with fallback (<see cref="PhysicsPluginSource.ConfigureDrive"/>); this wraps it.</summary>
        Func<IPhysicsPlugin, IPhysicsPlugin> _driveWrap;
        bool _driveSelection;

        string _error = "";
        string _drivePlugin = "";
        PgAutoThrottle _auto;
        ScriptedReset _scriptedReset;   // RG-027 `--reset-after`
        float _distance, _maxSpeed;
        int _frames;
        float _t0;

        public static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }

        public static bool HasArg(string name) { return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0; }

        void Start() { StartCoroutine(Boot()); }

        IEnumerator Boot()
        {
            Dt = Time.fixedDeltaTime;
            Gravity = -UPhysics.gravity.y;
            float w = 2f * Mathf.PI * SpawnSuspensionHz;
            StaticY = -Gravity / (w * w);
            bool test = HasArg("--playground-test"), bench = HasArg("--playground-bench");
            VehicleLoadResult load = VehicleLoader.Load(Arg("--playground-data", VehicleLoader.DefaultDir));
            if (!load.Ok)
            {
                ShowError("vehicle data refused: " + load.Error);
                if (test) { gameObject.AddComponent<PlaygroundTestRunner>().Refused(this, load.Error); yield break; }
                Debug.LogError("[NightRacer] " + _error);
                if (bench || HasArg("-batchmode")) { Application.Quit(2); yield break; }
                yield break;   // interactive: the error stays on screen
            }
            Profile = load.Profile;
            var mats = new PgMaterials { dry = dry, wet = wet, gravel = gravel, grass = grass, wallA = wallA, wallB = wallB, bump = bump, line = line };
            if (!mats.Complete || carPrefab == null)
            {
                ShowError("scene references are missing (materials / car prefab): run GameBuilder.Setup");
                Debug.LogError("[NightRacer] " + _error);
                Application.Quit(2);
                yield break;
            }
            Spec = PlaygroundSpec.Create();
            World = PlaygroundWorld.Build(Spec, mats);
            yield return null;

            if (test) { gameObject.AddComponent<PlaygroundTestRunner>().Run(this); yield break; }
            if (bench) { gameObject.AddComponent<PlaygroundBench>().Run(this); yield break; }
            if (HasArg("--hud-test")) { gameObject.AddComponent<HudTestRunner>().Run(this); yield break; }   // RG-033, Hud/Tests
            if (HasArg("--playground-shots")) { StartCoroutine(ShotTour()); yield break; }
            StartDrive();
        }

        // The ScreenCapture module is not enabled in this project (no new modules), so read the back buffer instead. Call at the end of a frame.
        static void SaveShot(string path)
        {
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
        }

        // Documentation shots (graphics player, windowed): `--playground-shots <dir>` writes one PNG per feature from fixed camera positions and quits.
        IEnumerator ShotTour()
        {
            string dir = Path.GetFullPath(Arg("--playground-shots", "shots"));
            Directory.CreateDirectory(dir);
            Camera cam = Camera.main;
            cam.farClipPlane = 900f;
            string[][] views =
            {
                new[] { "pad", "Marker_Spawn" }, new[] { "hill", "Marker_Hill_Crest" }, new[] { "roundabout", "Marker_Roundabout_Center" }, new[] { "bumps", "Marker_Bumps_Start" },
                new[] { "hairpin", "Marker_Hairpin_Apex" }, new[] { "wet", "Marker_Surface_RoadWet" }, new[] { "gravel", "Marker_Surface_RoadGravel" }, new[] { "lab", "Marker_Surface_Straddle" },
                new[] { "barrier", "Marker_Barrier_Main" },
            };
            for (int i = -1; i < views.Length; i++)
            {
                if (i < 0)
                {
                    Vector3 c = new Vector3(53f, 430f, -67f);
                    cam.transform.SetPositionAndRotation(c, Quaternion.Euler(90f, 0f, 0f));
                }
                else
                {
                    PgMarker m = Spec.Marker(views[i][1]);
                    Vector3 fwd = m.Rotation * Vector3.forward;
                    bool wide = views[i][0] == "roundabout" || views[i][0] == "hairpin" || views[i][0] == "lab";
                    Vector3 pos = m.Position - fwd * (wide ? 38f : 22f) + Vector3.up * (wide ? 26f : 9f);
                    cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(m.Position + fwd * 4f + Vector3.up * 1.5f - pos, Vector3.up));
                }
                for (int f = 0; f < 4; f++) yield return null;
                yield return new WaitForEndOfFrame();
                SaveShot(Path.Combine(dir, (i < 0 ? "overview" : views[i][0]) + ".png"));
                for (int f = 0; f < 3; f++) yield return null;
            }
            Application.Quit(0);
        }

        // ------------------------------------------------------------ car creation (shared by drive mode, tests and the bench)

        public PgCar SpawnCar(Vector3 pos, Quaternion rot, Vector3 velocity, bool realInput, InputSettings settings, bool withSession)
        {
            var c = new PgCar();
            c.go = Instantiate(carPrefab, pos, rot);
            c.go.name = Profile.Spec.Id;
            c.rb = c.go.GetComponent<Rigidbody>();
            c.go.transform.Find(Profile.Dto.model.colliderNode).GetComponent<MeshCollider>().convex = true;
            c.walls = c.go.AddComponent<PgWallCounter>();
            c.ad = c.go.AddComponent<VehiclePhysicsAdapter>();
            if (_driveSelection)
            {
                // drive mode: settings / --plugin with fallback; a plugin whose Initialize/Reset throws is withdrawn and the next one tried (RG-022)
                c.plugin = PhysicsPluginSource.ConfigureDrive(c.ad, Profile.Spec, p =>
                {
                    IPhysicsPlugin q = _driveWrap != null ? _driveWrap(p) : p;
                    q = ScriptedReset.WrapIfRequested(q, out c.audit);   // RG-027: inside the tap, so the HUD still sees the tap as the adapter's plugin
                    if (UseHudTap) { c.tap = HudTelemetryTap.Wrap(q); q = c.tap; }
                    return q;
                }, out DrivePluginChoice choice);
                DriveChoice = choice;
                if (c.plugin == null) { Destroy(c.go); return null; }
            }
            else
            {
                // tests / bench: the test seam, else `--plugin <id>` or the testrig fixture; a missing plugin is an error the runner reports (no substitute)
                c.plugin = PluginFactory != null ? PluginFactory() : null;
                if (c.plugin == null)
                {
                    string id = PhysicsPluginSource.NameFromCommandLine();
                    c.plugin = PhysicsPluginSource.Create(id);
                    if (c.plugin == null) { Destroy(c.go); throw new InvalidOperationException("physics plugin '" + id + "' is not available: " + PhysicsPluginSource.WhyNotOffered(id)); }
                }
                if (UseHudTap) { c.tap = HudTelemetryTap.Wrap(c.plugin); c.plugin = c.tap; }
                c.ad.Configure(Profile.Spec, c.plugin);
            }
            if (settings != null)
            {
                if (realInput) c.pipe = InputPipeline.Create(settings);
                else
                {
                    c.kb = new FakeKeyboardBackend();
                    c.xi = new FakeXInputBackend();
                    c.pipe = InputPipeline.Create(settings, c.kb, c.xi);
                }
                c.ctl = c.go.AddComponent<InputController>();
                c.ctl.Init(c.ad, c.pipe);
                c.ctl.SetResetPose(pos, rot);
                // RG-034 begin: nitro for the real drive and the scripted input runs (Boost stays 0 for a plugin without the capability)
                c.ctl.Nitro = NitroDrive.For(c.plugin);
                // RG-034 end
            }
            if (withSession)
            {
                c.session = c.go.AddComponent<PlaygroundSession>();
                c.session.Init(c.ad, c.ctl, Spec, StaticY);
            }
            if (velocity != Vector3.zero) c.ad.RequestTeleport(pos, rot, velocity, Vector3.zero);
            return c;
        }

        /// <summary>The ONE place where the camera is hooked up: the RG-032 CameraRig (chase / bumper / free-look, C cycles) replaced TestFollowCamera at integration.</summary>
        public void AttachCamera(Transform target)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            cam.farClipPlane = 800f;
            CameraRig rig = cam.gameObject.GetComponent<CameraRig>();
            if (rig == null) rig = cam.gameObject.AddComponent<CameraRig>();
            rig.Attach(target);
        }

        /// <summary>The ONE place where the HUD is hooked up (RG-033): one component, one Attach. It replaced the IMGUI text HUD of RG-036.</summary>
        public HudController AttachHud(PgCar car)
        {
            if (Hud == null) Hud = gameObject.AddComponent<HudController>();
            Camera cam = Camera.main;
            Hud.Attach(car.ad, car.tap, car.ctl, car.session, cam != null ? cam.GetComponent<CameraRig>() : null);
            return Hud;
        }

        // ------------------------------------------------------------ drive mode (the first useful deliverable)

        void StartDrive()
        {
            string capWhy = FrameCap.Validate(Environment.GetCommandLineArgs());   // RG-097
            if (capWhy != null)
            {
                ShowError(capWhy);
                WriteManualReport();
                if (HasArg("-batchmode") || float.Parse(Arg("--playground-seconds", "0"), System.Globalization.CultureInfo.InvariantCulture) > 0f) Application.Quit(2);
                return;
            }
            QualitySettings.vSyncCount = 1;    // interactive: no tearing, no wasted power; the S1 bench keeps vsync off
            SettingsResult = InputSettingsLoader.LoadDefaultLocations();
            PlaygroundSpec.Pose(Spec.Marker("Marker_Spawn"), StaticY, out Vector3 pos, out Quaternion rot);
            UseHudTap = true;
            // RG-022: the plugin comes from Settings/physics.default.json (arcade-u2, the user's RG-025 choice) + UserData/physics.json, `--plugin` overrides
            // both; unavailable -> the shipped default -> the first offered plugin, with a notice; none -> the drive refuses to start (no hidden physics)
            _driveSelection = true;
            // manual HUD review only: a SCRIPTED gear / rpm on top of the chosen plugin (labelled "scripted-gearbox demo" on screen)
            if (HasArg("--hud-demo-gearbox")) _driveWrap = p => new ScriptedGearboxPlugin(p);
            Car = SpawnCar(pos, rot, Vector3.zero, true, SettingsResult.Settings, true);
            _drivePlugin = DriveChoice != null && DriveChoice.Id != null ? DriveChoice.Id : "";
            if (Car == null)
            {
                string why = DriveChoice != null ? DriveChoice.Selection.Notice : "no physics plugin";
                ShowError("the drive cannot start: " + why + " (plugins folder " + PhysicsPluginSource.Catalog.Root + ")");
                WriteManualReport();
                if (HasArg("-batchmode") || float.Parse(Arg("--playground-seconds", "0"), System.Globalization.CultureInfo.InvariantCulture) > 0f) Application.Quit(3);
                return;
            }
            if (DriveChoice.Selection.Notice.Length > 0)
            {
                Debug.LogWarning("[NightRacer] " + DriveChoice.Selection.Notice);
                PgNoticeBox notice = gameObject.AddComponent<PgNoticeBox>();
                notice.Message = DriveChoice.Selection.Notice;
            }
            AttachCamera(Car.go.transform);
            AttachHud(Car);
            // RG-035 begin: car audio on the player car (reads the HUD tap and the nitro state; the placeholder car has no bank, so this is the procedural voice)
            CarAudio.Attach(Car.go, Car.tap, Car.rb, _drivePlugin, Profile, Car.ctl != null ? Car.ctl.Nitro : null);
            // RG-035 end
            float auto = float.Parse(Arg("--playground-autodrive", "0"), System.Globalization.CultureInfo.InvariantCulture);
            if (auto > 0f) { _auto = Car.go.AddComponent<PgAutoThrottle>(); _auto.Adapter = Car.ad; _auto.Seconds = auto; }
            // RG-027: scripted reset to the spawn pose through the same adapter call as the R key (test aid)
            ResetDiagnostics.Attach(Car.go, Car.ad);   // RG-027: [reset-diag] lines in the player log
            _scriptedReset = ScriptedReset.Attach(Car.go, Car.ad, Car.audit, () => new KeyValuePair<Vector3, Quaternion>(pos, rot));
            // RG-037: F4 picks the next physics plugin, the next reset (R) restarts the drive with it
            gameObject.AddComponent<PgPluginSwitch>().Init(_drivePlugin, () => Car.ctl != null ? Car.ctl.ResetsRequested : 0, RestartWithPlugin);
            FrameCap.ApplyForDrive(gameObject, "playground-drive");   // RG-097
            _t0 = Time.realtimeSinceStartup;
            Debug.Log("[NightRacer] playground drive mode, layout " + Spec.LayoutHash + ", input settings: " + SettingsResult.Source + ", physics plugin: " + _drivePlugin);
            StartCoroutine(DriveLoop());
        }

        /// <summary>RG-037: the drive restarts from the spawn pad with <paramref name="id"/> (scene reload; the plugin catalog is per process and stays).</summary>
        void RestartWithPlugin(string id)
        {
            Debug.Log("[NightRacer] physics plugin switch: " + _drivePlugin + " -> " + id + " (reset, drive restarts at the spawn pad)");
            PhysicsPluginSource.SessionPlugin = id;
            PhysicsPluginSource.ReloadSettings();
            UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }

        IEnumerator DriveLoop()
        {
            Vector3 last = Car.rb.position;
            float limitS = float.Parse(Arg("--playground-seconds", "0"), System.Globalization.CultureInfo.InvariantCulture);   // CI smoke: leave by itself after N seconds
            string shot = Arg("--playground-shot", "");
            bool shotDone = false;
            while (!UnityEngine.Input.GetKeyDown(KeyCode.Escape) && !(limitS > 0f && Time.realtimeSinceStartup - _t0 > limitS))
            {
                if (shot.Length > 0 && !shotDone && Time.realtimeSinceStartup - _t0 > 4f)
                {
                    shotDone = true;
                    yield return new WaitForEndOfFrame();
                    SaveShot(Path.GetFullPath(shot));
                }
                if (UnityEngine.Input.GetKeyDown(KeyCode.Tab))
                {
                    InputDeviceMode next = Car.pipe.Mode == InputDeviceMode.Auto ? InputDeviceMode.Keyboard : Car.pipe.Mode == InputDeviceMode.Keyboard ? InputDeviceMode.Gamepad : InputDeviceMode.Auto;
                    Car.pipe.SetMode(next);
                }
                Vector3 p = Car.rb.position;
                float step = Vector3.Distance(p, last);
                if (step < 20f) _distance += step;   // a teleport is not driving
                last = p;
                _maxSpeed = Mathf.Max(_maxSpeed, Car.rb.linearVelocity.magnitude);
                _frames++;
                yield return null;
            }
            WriteManualReport();
            Application.Quit(_scriptedReset != null && !_scriptedReset.AllPassed ? 1 : 0);   // RG-027: a failed scripted reset check is a failed run
        }

        // The driver HUD moved to Hud/HudController (RG-033). The error box of a refused start is a separate component added only then:
        // an OnGUI method on this always-present component would cost about 390 B per frame even when it draws nothing (RG-033 measurement).
        void ShowError(string message)
        {
            _error = message;
            PgErrorBox box = gameObject.GetComponent<PgErrorBox>();
            if (box == null) box = gameObject.AddComponent<PgErrorBox>();
            box.Message = message;
        }

        void WriteManualReport()
        {
            string dir = Arg("--playground-report", "");
            if (dir.Length == 0) return;
            try
            {
                Directory.CreateDirectory(Path.GetFullPath(dir));
                var rep = new PlaygroundReport
                {
                    scenario = "manual", status = "manual", exitCode = 0, unityVersion = Application.unityVersion, platform = Application.platform.ToString(),
                    sdkAssembly = typeof(VehicleSpec).Assembly.GetName().ToString(), plugin = _drivePlugin, layoutHash = Spec.LayoutHash,
                    hz = Mathf.Round(1f / Dt), fixedDt = Dt,
                };
#if ENABLE_MONO
                rep.scriptingBackend = "Mono";
#else
                rep.scriptingBackend = "other";
#endif
                if (DriveChoice != null && DriveChoice.Selection != null)
                {
                    rep.notes.Add("physics plugin '" + _drivePlugin + "' requested '" + DriveChoice.Selection.Requested + "' from " + DriveChoice.Selection.RequestSource
                                  + "; physics settings " + DriveChoice.Settings.Source + "; offered: " + string.Join(", ", PhysicsPluginSource.Catalog.OfferedIds()));
                    if (DriveChoice.Selection.Notice.Length > 0) rep.notes.Add("notice: " + DriveChoice.Selection.Notice);
                    foreach (string f in DriveChoice.Failed) rep.notes.Add("failed: " + f);
                }
                if (Car == null)
                {
                    rep.status = "refused"; rep.exitCode = 3;
                    rep.notes.Add("the drive refused to start: no usable physics plugin in " + PhysicsPluginSource.Catalog.Root);
                    foreach (string line in PhysicsPluginSource.Catalog.DescribeLines()) rep.notes.Add(line);
                    File.WriteAllText(Path.Combine(Path.GetFullPath(dir), "manual.json"), JsonUtility.ToJson(rep, true));
                    return;
                }
                float wall = Time.realtimeSinceStartup - _t0;
                PlaygroundSession se = Car.session;
                rep.Metric("drive_time", wall, "s"); rep.Metric("distance", _distance, "m"); rep.Metric("max_speed", _maxSpeed, "m/s");
                rep.Metric("average_fps", _frames / Mathf.Max(0.001f, wall)); rep.Metric("laps_completed", se.Laps); rep.Metric("best_lap", se.BestLapS, "s");
                rep.Metric("gate_touches", se.GateTouches); rep.Metric("manual_resets", Car.ctl.ResetsRequested); rep.Metric("auto_resets_fall", se.FallResets); rep.Metric("auto_resets_roll", se.RollResets);
                rep.Metric("wall_contact_events", Car.walls.Enter); rep.Metric("adapter_rejected_steps", Car.ad.Stats.RejectedSteps); rep.Metric("device_switches", Car.pipe.Stats.DeviceSwitches);
                rep.Metric("adapter_step_exceptions", Car.ad.Stats.StepExceptions); rep.Metric("adapter_reset_exceptions", Car.ad.Stats.ResetExceptions); rep.Metric("adapter_faulted_at_end", Car.ad.Faulted ? 1 : 0);
                // RG-028: in-engine plugin cost in the real drive scene (Stopwatch around plugin.Step and the whole adapter FixedUpdate)
                if (Car.ad.Stats.PluginStepCalls > 0)
                {
                    double[] pc = Car.ad.Stats.PluginStepMicroseconds(50, 95, 99);
                    rep.Metric("plugin_step_mean_us", Car.ad.Stats.TicksToMicroseconds(Car.ad.Stats.PluginStepTicks) / Car.ad.Stats.PluginStepCalls); rep.Metric("plugin_step_p50_us", pc[0]); rep.Metric("plugin_step_p95_us", pc[1]); rep.Metric("plugin_step_p99_us", pc[2]);
                    rep.Metric("plugin_step_max_us", Car.ad.Stats.TicksToMicroseconds(Car.ad.Stats.PluginStepMaxTicks)); rep.Metric("adapter_step_mean_us", Car.ad.Stats.TicksToMicroseconds(Car.ad.Stats.AdapterStepTicks) / Math.Max(1L, Car.ad.Stats.FixedSteps));
                }
                if (_auto != null) { rep.Metric("autodrive_seconds", _auto.Seconds, "s"); rep.Metric("autodrive_speed_at_end", _auto.SpeedAtEnd, "m/s"); rep.Metric("autodrive_distance_at_end", _auto.DistanceAtEnd, "m"); }
                // RG-027 begin: scripted reset checks (`--reset-after`)
                if (_scriptedReset != null)
                {
                    rep.Check("scripted reset was requested and evaluated", _scriptedReset.Requested && _scriptedReset.Done, "requested " + _scriptedReset.Requested + ", evaluated " + _scriptedReset.Done);
                    foreach (ResetCheck c in _scriptedReset.Checks) rep.Check(c.Name, c.Pass, c.Detail);
                    rep.Metric("scripted_reset_at", _scriptedReset.RequestedAtSimS, "s");
                    if (!_scriptedReset.AllPassed) { rep.status = "fail"; rep.exitCode = 1; }
                }
                // RG-027 end
                rep.notes.Add("manual drive of the playground with the real devices; settings source: " + SettingsResult.Source);
                rep.FillMarkers(Spec);
                File.WriteAllText(Path.Combine(Path.GetFullPath(dir), "manual.json"), JsonUtility.ToJson(rep, true));
            }
            catch (Exception e) { Debug.LogError("[NightRacer] cannot write manual report: " + e.Message); }
        }
    }
}
