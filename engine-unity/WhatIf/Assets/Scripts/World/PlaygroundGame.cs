using System;
using System.Collections;
using System.IO;
using NightRacer.Physics;
using NightRacer.Physics.Plugins.TestRig;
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
        public PlaygroundSession session;
    }

    /// <summary>On-screen error of a refused start. Added only on that path, so the normal drive mode has no OnGUI callback (each one allocates every frame).</summary>
    public sealed class PgErrorBox : MonoBehaviour
    {
        public string Message = "";
        void OnGUI() { if (!string.IsNullOrEmpty(Message)) GUI.Box(new Rect(8, 8, 900, 40), Message); }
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
        /// <summary>Car origin height over flat ground when the TestRig wheels carry the car (negative: the origin sits below the design height).</summary>
        public float StaticY { get; private set; }
        public PgCar Car { get; private set; }

        /// <summary>RG-033: the HUD of the drive mode (null in the automated tests, which do not create one).</summary>
        public HudController Hud { get; private set; }
        /// <summary>RG-033: SpawnCar wraps the plugin in a <see cref="HudTelemetryTap"/> (a pure pass-through) so the HUD can read gear / rpm / slip. Off for tests and benchmarks.</summary>
        public bool UseHudTap;
        /// <summary>RG-033 test seam: when set, SpawnCar uses this plugin instead of the command-line one (the scripted gearbox plugin of the HUD tests).</summary>
        public Func<IPhysicsPlugin> PluginFactory;

        string _error = "";
        string _drivePlugin = PhysicsPluginSource.DriveDefaultName;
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
            StaticY = -TestRigPlugin.StaticCompressionM(Gravity);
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
            c.plugin = (PluginFactory != null ? PluginFactory() : null) ?? PhysicsPluginSource.Create(PhysicsPluginSource.NameFromCommandLine()) ?? new TestRigPlugin();
            if (UseHudTap) { c.tap = HudTelemetryTap.Wrap(c.plugin); c.plugin = c.tap; }
            c.ad.Configure(Profile.Spec, c.plugin);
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
            QualitySettings.vSyncCount = 1;    // interactive: no tearing, no wasted power; the S1 bench keeps vsync off
            SettingsResult = InputSettingsLoader.LoadDefaultLocations();
            PlaygroundSpec.Pose(Spec.Marker("Marker_Spawn"), StaticY, out Vector3 pos, out Quaternion rot);
            UseHudTap = true;
            // the drive mode defaults to arcade-u2 (RG-025 integration, user decision); `--plugin` still overrides it, the test runners keep testrig
            _drivePlugin = PhysicsPluginSource.NameFromCommandLine(PhysicsPluginSource.DriveDefaultName);
            PluginFactory = () => PhysicsPluginSource.Create(_drivePlugin);
            // manual HUD review only: a SCRIPTED gear / rpm on top of the chosen plugin (labelled "scripted-gearbox demo" on screen)
            if (HasArg("--hud-demo-gearbox")) PluginFactory = () => new ScriptedGearboxPlugin(PhysicsPluginSource.Create(_drivePlugin) ?? new TestRigPlugin());
            Car =SpawnCar(pos, rot, Vector3.zero, true, SettingsResult.Settings, true);
            AttachCamera(Car.go.transform);
            AttachHud(Car);
            _t0 = Time.realtimeSinceStartup;
            Debug.Log("[NightRacer] playground drive mode, layout " + Spec.LayoutHash + ", input settings: " + SettingsResult.Source);
            StartCoroutine(DriveLoop());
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
            Application.Quit(0);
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
                float wall = Time.realtimeSinceStartup - _t0;
                PlaygroundSession se = Car.session;
                rep.Metric("drive_time", wall, "s"); rep.Metric("distance", _distance, "m"); rep.Metric("max_speed", _maxSpeed, "m/s");
                rep.Metric("average_fps", _frames / Mathf.Max(0.001f, wall)); rep.Metric("laps_completed", se.Laps); rep.Metric("best_lap", se.BestLapS, "s");
                rep.Metric("gate_touches", se.GateTouches); rep.Metric("manual_resets", Car.ctl.ResetsRequested); rep.Metric("auto_resets_fall", se.FallResets); rep.Metric("auto_resets_roll", se.RollResets);
                rep.Metric("wall_contact_events", Car.walls.Enter); rep.Metric("adapter_rejected_steps", Car.ad.Stats.RejectedSteps); rep.Metric("device_switches", Car.pipe.Stats.DeviceSwitches);
                rep.notes.Add("manual drive of the playground with the real devices; settings source: " + SettingsResult.Source);
                rep.FillMarkers(Spec);
                File.WriteAllText(Path.Combine(Path.GetFullPath(dir), "manual.json"), JsonUtility.ToJson(rep, true));
            }
            catch (Exception e) { Debug.LogError("[NightRacer] cannot write manual report: " + e.Message); }
        }
    }
}
