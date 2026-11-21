using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using NightRacer.Physics;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>
    /// RG-032 test and manual-drive scene logic (CameraTest scene, NightRacerCamera.exe).
    ///   NightRacerCamera.exe --camera-test &lt;name[,name]|all&gt; --camera-report &lt;dir&gt;    automated tests, one JSON report per test, exit 0 pass / 1 fail / 2 refused data
    ///   NightRacerCamera.exe --camera-manual [--camera-report &lt;dir&gt;]                    drive the test circuit by hand with the real devices and the real camera settings
    /// The circuit is the RG-031 TestCircuit (read-only reuse) plus extras made of primitives: a row of ridges, a barrier, a wall behind the start, a wall along the road.
    /// The automated tests read only camera.default.json and input.default.json (never the user's UserData files), so a run is reproducible.
    /// Frame rate: Time.captureDeltaTime = 1/fps gives exactly that render rate against the 50 Hz physics, deterministic and independent of the notebook's speed.
    /// </summary>
    public sealed class CameraTestRunner : MonoBehaviour
    {
        public GameObject carPrefab;
        public Material groundMat, roadMat, wallMatA, wallMatB, lineMat, extraMat;
        public Camera cam;

        public static readonly string[] AllTests =
        {
            "unit-spring", "unit-fov", "unit-settings", "unit-input", "unit-profiles", "unit-collision",
            "jitter-30", "jitter-60", "jitter-144", "jitter-30-bumper", "jitter-30-freelook",
            "control-fixed-30", "control-update-30", "control-nointerp-30",
            "barrier-30", "barrier-30-bumper", "wall-30", "profile-switch", "alloc",
        };

        // ---- frozen thresholds (benchmarks/game-unity/camera/README.md); changing them after the measured run must be stated in the report
        public const float T1CarInCameraRmsMm = 15f;          // car in camera space, RMS of the second difference (mm)
        public const float T2CameraYawRmsDeg = 0.10f;         // camera heading, RMS of the second difference (deg)
        public const float T3CameraWorldRmsMm = 12f;          // camera world position, RMS of the second difference (mm); straight and turning
        public const float T3BumpsRmsMm = 25f;                // same on the ridges (the car's own vertical motion is real)
        public const float ControlFactor = 3f;                // a negative control must exceed a threshold by at least this factor
        public const float WarmUpS = 1.0f;                    // frames in the first second (spawn settling, camera snap) are not analysed
        public const float TurningYawRateRadS = 0.15f;
        public const int MinTriplesTurning = 200, MinTriplesBumps = 30, MinTriplesStraight = 200;
        public const float BumpsZMin = 34f, BumpsZMax = 50f;   // frozen at 56; corrected to 50 after the first run: 56 reached into the barrier approach (the bumper camera is legitimately pulled in by the barrier from z about 52 m)
        public const float LapTimeLimitS = 150f;

        sealed class Car
        {
            public GameObject go;
            public Rigidbody rb;
            public VehiclePhysicsAdapter ad;
            public IPhysicsPlugin plugin;
            public WallContactCounter walls;
            public InputController ctl;
            public InputPipeline pipe;
            public FakeKeyboardBackend kb;
            public FakeXInputBackend xi;
        }

        sealed class DriveSpec
        {
            public string name;
            public float fps = 30f;
            public CameraProfileKind profile = CameraProfileKind.Chase;
            public CameraRig.TimingMode timing = CameraRig.TimingMode.LateUpdate;
            public CameraRig.PoseSource source = CameraRig.PoseSource.Transform;
            public bool interpolationOff;
            public bool lap, bumps, barrier, wallBehind, corridor, forceThrottle;
            public float seconds;                          // stop after this much simulated time (0 = no limit besides the lap / impact rules)
            public float[] switchTimes = new float[0];     // camera-next key presses (through the input pipeline)
            public float[] profileAtT = new float[0];      // direct profile changes through the rig API
            public CameraProfileKind[] profileAtK = new CameraProfileKind[0];
            public float sweepStart = -1f, sweepDur, sweepX; // scripted free-look stick
            public bool thresholds, control, measureAlloc;
        }

        sealed class DriveResult
        {
            public readonly List<Vector3> StepPositions = new List<Vector3>(4096);
            public bool LapCompleted, Aborted;
            public float LapTimeS, SimTimeS, ImpactAtS = -1f;
            public int Steps, WallEnters, Teleports, AutoResets, RejectedSteps, Switches;
            public bool Faulted;
            public long CollisionPullFrames, GuardFrames, RigTicks, InputSwitches;
            public long AllocBytes, MaxAllocInTick;
            public string IdentityStart, IdentityEnd;
            public readonly List<string> Identities = new List<string>();
            public readonly List<CameraProfileKind> ProfileTrail = new List<CameraProfileKind>();
            public float MaxCarStepJump;
            public CameraProbe Probe;
            public int Frames;
        }

        VehicleProfile profile;
        InputSettingsResult inputSettings;
        CameraSettingsResult cameraSettings;
        string reportDir;
        float dt, g;
        TestCircuit circuit;
        readonly List<GameObject> scenery = new List<GameObject>();
        readonly List<Car> cars = new List<Car>();
        CameraRig rig;
        CameraProbe probe;

        static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }

        static bool HasArg(string name) { return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0; }

        void Start()
        {
            if (HasArg("--camera-test")) StartCoroutine(RunAll());
            else StartCoroutine(Manual());
        }

        // ------------------------------------------------------------------ driver

        IEnumerator RunAll()
        {
            reportDir = Path.GetFullPath(Arg("--camera-report", "camera-reports"));
            Directory.CreateDirectory(reportDir);
            dt = Time.fixedDeltaTime;
            g = -UPhysics.gravity.y;
            Time.captureDeltaTime = dt;

            VehicleLoadResult load = VehicleLoader.Load(Arg("--camera-data", VehicleLoader.DefaultDir));
            string cameraDefaults = Arg("--camera-defaults", CameraSettingsLoader.DefaultsPath);
            string inputDefaults = Arg("--input-defaults", InputSettingsLoader.DefaultsPath);
            inputSettings = InputSettingsLoader.Load(inputDefaults, null);       // defaults only: reproducible, independent of the user's files
            cameraSettings = CameraSettingsLoader.Load(cameraDefaults, null);
            if (!load.Ok)
            {
                CameraReport refused = NewReport("data");
                refused.status = "refused"; refused.exitCode = 2; refused.error = load.Error;
                refused.Check("vehicle data accepted", false, load.Error);
                WriteReport(refused, "data");
                Application.Quit(2);
                yield break;
            }
            profile = load.Profile;
            SetupCamera();

            string arg = Arg("--camera-test", "all");
            var names = new List<string>(arg == "all" ? AllTests : arg.Split(','));
            int worst = 0;
            var summary = new List<string>();
            foreach (string name in names)
            {
                CameraReport rep = NewReport(name);
                IEnumerator it = Test(name, rep, cameraDefaults, inputDefaults);
                while (true)
                {
                    bool more;
                    try { more = it != null && it.MoveNext(); }
                    catch (Exception e)
                    {
                        rep.error = e.GetType().Name + ": " + e.Message;
                        rep.Check("test ran without exception", false, e.ToString());
                        break;
                    }
                    if (!more) break;
                    yield return it.Current;
                }
                Cleanup();
                yield return null;
                yield return null;
                bool all = rep.checks.Count > 0;
                foreach (CamCheck c in rep.checks) all &= c.pass;
                rep.status = all ? "pass" : "fail";
                rep.exitCode = all ? 0 : 1;
                WriteReport(rep, name);
                worst = Mathf.Max(worst, rep.exitCode);
                summary.Add(name + " " + rep.status);
                Debug.Log("[NightRacer] camera test " + name + ": " + rep.status + " (" + rep.checks.Count + " checks)");
            }
            Debug.Log("[NightRacer] camera tests: " + string.Join(", ", summary) + " -> exit " + worst);
            Application.Quit(worst);
        }

        IEnumerator Test(string name, CameraReport rep, string cameraDefaults, string inputDefaults)
        {
            switch (name)
            {
                case "unit-spring": CameraUnitTests.Spring(rep); return null;
                case "unit-fov": CameraUnitTests.Fov(rep); return null;
                case "unit-settings": CameraUnitTests.Settings(rep, reportDir, cameraDefaults, inputDefaults); return null;
                case "unit-input": CameraUnitTests.InputBindings(rep, inputDefaults); return null;
                case "unit-profiles": CameraUnitTests.Profiles(rep); return null;
                case "unit-collision": CameraUnitTests.Collision(rep); return null;
                case "jitter-30": return JitterTest(rep, Lap("jitter-30", 30f, CameraProfileKind.Chase));
                case "jitter-60": return JitterTest(rep, Lap("jitter-60", 60f, CameraProfileKind.Chase));
                case "jitter-144": return JitterTest(rep, Lap("jitter-144", 144f, CameraProfileKind.Chase));
                case "jitter-30-bumper": return JitterTest(rep, Lap("jitter-30-bumper", 30f, CameraProfileKind.Bumper));
                case "jitter-30-freelook": return JitterTest(rep, Lap("jitter-30-freelook", 30f, CameraProfileKind.FreeLook));
                case "control-fixed-30": return ControlTest(rep, Control("control-fixed-30", CameraRig.TimingMode.FixedUpdate, CameraRig.PoseSource.RigidbodyPose, false), "camera in FixedUpdate reading Rigidbody.position / rotation");
                case "control-update-30": return ControlTest(rep, Control("control-update-30", CameraRig.TimingMode.Update, CameraRig.PoseSource.RigidbodyPose, false), "camera in Update reading Rigidbody.position / rotation");
                case "control-nointerp-30": return ControlTest(rep, Control("control-nointerp-30", CameraRig.TimingMode.LateUpdate, CameraRig.PoseSource.Transform, true), "correct order but Rigidbody interpolation off");
                case "barrier-30": return BarrierTest(rep, CameraProfileKind.Chase);
                case "barrier-30-bumper": return BarrierTest(rep, CameraProfileKind.Bumper);
                case "wall-30": return WallTest(rep);
                case "profile-switch": return ProfileSwitchTest(rep);
                case "alloc": return AllocTest(rep);
                default:
                    rep.Check("known test", false, name);
                    return null;
            }
        }

        CameraReport NewReport(string name)
        {
            var r = new CameraReport
            {
                scenario = name, fixedHz = Mathf.Round(1f / Time.fixedDeltaTime), fixedDt = Time.fixedDeltaTime,
                unityVersion = Application.unityVersion, platform = Application.platform.ToString(),
                sdkAssembly = typeof(VehicleSpec).Assembly.GetName().ToString(),
                settingsSource = (cameraSettings != null ? "camera " + cameraSettings.Source : "") + (inputSettings != null ? ", input " + inputSettings.Source : ""),
                plugin = "testrig", frameRateMethod = "Time.captureDeltaTime = 1/fps (exact render rate against the fixed 50 Hz physics step)",
            };
#if ENABLE_MONO
            r.scriptingBackend = "Mono";
#elif ENABLE_IL2CPP
            r.scriptingBackend = "IL2CPP";
#else
            r.scriptingBackend = "unknown";
#endif
            return r;
        }

        void WriteReport(CameraReport rep, string name)
        {
            string path = Path.Combine(reportDir, name + ".json");
            try { File.WriteAllText(path, JsonUtility.ToJson(rep, true)); }
            catch (Exception e) { Debug.LogError("[NightRacer] cannot write camera report: " + e.Message); rep.exitCode = 3; }
        }

        void Cleanup()
        {
            if (rig != null) { rig.Timing = CameraRig.TimingMode.LateUpdate; rig.Source = CameraRig.PoseSource.Transform; rig.UseLookOverride = false; rig.MeasureAllocations = false; }
            if (probe != null) { probe.Recording = false; probe.Samples.Clear(); probe.Marker = 0; }
            foreach (Car c in cars) if (c.go != null) Destroy(c.go);
            foreach (GameObject s in scenery) if (s != null) Destroy(s);
            cars.Clear();
            scenery.Clear();
            Time.captureDeltaTime = dt;
            UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Enabled;
        }

        // ------------------------------------------------------------------ scene

        void SetupCamera()
        {
            if (cam == null) cam = Camera.main;
            cam.nearClipPlane = 0.1f; cam.farClipPlane = 600f; cam.aspect = 16f / 9f;
            rig = cam.GetComponent<CameraRig>() ?? cam.gameObject.AddComponent<CameraRig>();
            rig.Cam = cam;
            probe = cam.GetComponent<CameraProbe>() ?? cam.gameObject.AddComponent<CameraProbe>();
            probe.Rig = rig; probe.Cam = cam;
        }

        GameObject Box(string name, Vector3 center, Vector3 size, bool wall)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetPositionAndRotation(center, Quaternion.identity);
            go.transform.localScale = size;
            if (extraMat != null) go.GetComponent<MeshRenderer>().sharedMaterial = extraMat;
            if (wall) go.AddComponent<WallMarker>();
            scenery.Add(go);
            return go;
        }

        void BuildScenery(DriveSpec sp)
        {
            if (circuit == null) circuit = TestCircuit.Build();
            circuit.CreateScenery(scenery, groundMat, roadMat, wallMatA, wallMatB, lineMat);
            if (sp.bumps)
            {
                float[] h = { 0.05f, 0.07f, 0.10f, 0.06f, 0.08f };   // ridges across the road on the first straight, z = 38 .. 48 m
                for (int i = 0; i < h.Length; i++) Box("Ridge" + i, new Vector3(0f, h[i] * 0.5f, 38f + 2.5f * i), new Vector3(13f, h[i], 0.35f), false);
            }
            if (sp.barrier) Box("Barrier", new Vector3(0f, 0.5f, 56f), new Vector3(14f, 1f, 0.6f), true);
            if (sp.wallBehind) Box("WallBehindStart", new Vector3(0f, 2f, -3.5f), new Vector3(16f, 4f, 0.5f), true);   // 4 m high: the chase ray rises, a 1.5 m wall would be passed over
            if (sp.corridor) Box("CorridorWall", new Vector3(-3.5f, 2f, 30f), new Vector3(0.4f, 4f, 40f), true);
            UPhysics.SyncTransforms();
        }

        float StaticY() { return -FixturePlugins.TestRigStaticCompressionM(g); }

        Car SpawnCar(InputSettings settings, bool realBackends)
        {
            circuit.StartPose(0f, out Vector2 p0, out Quaternion rot0);
            Vector3 pos = new Vector3(p0.x, StaticY(), p0.y);
            var c = new Car();
            c.go = Instantiate(carPrefab, pos, rot0);
            c.go.name = "car-camera-test";
            c.rb = c.go.GetComponent<Rigidbody>();
            c.go.transform.Find(profile.Dto.model.colliderNode).GetComponent<MeshCollider>().convex = true;
            c.walls = c.go.AddComponent<WallContactCounter>();
            c.ad = c.go.AddComponent<VehiclePhysicsAdapter>();
            c.plugin = FixturePlugins.FromCommandLine();   // RG-022: loaded from Plugins/Physics; missing = reported error, no silent substitute
            c.ad.Configure(profile.Spec, c.plugin);
            if (realBackends) c.pipe = InputPipeline.Create(settings);
            else
            {
                c.kb = new FakeKeyboardBackend();
                c.xi = new FakeXInputBackend();
                c.pipe = InputPipeline.Create(settings, c.kb, c.xi);
            }
            c.ctl = c.go.AddComponent<InputController>();
            c.ctl.Init(c.ad, c.pipe);
            c.ctl.SetResetPose(pos, rot0);
            cars.Add(c);
            return c;
        }

        static string Identity(IPhysicsPlugin p)
        {
            Type t = p.GetType();
            return t.Assembly.GetName().Name + " " + t.Assembly.GetName().Version + " MVID " + t.Module.ModuleVersionId + " instance " + RuntimeHelpers.GetHashCode(p) + " info " + p.Info.Name + " " + p.Info.Version;
        }

        IEnumerator WaitUntil(Func<bool> done, float realSeconds)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!done())
            {
                if (Time.realtimeSinceStartup - t0 > realSeconds) yield break;
                yield return null;
            }
        }

        // ------------------------------------------------------------------ specs

        static DriveSpec Lap(string name, float fps, CameraProfileKind kind)
        {
            return new DriveSpec { name = name, fps = fps, profile = kind, lap = true, bumps = true, thresholds = true };
        }

        static DriveSpec Control(string name, CameraRig.TimingMode timing, CameraRig.PoseSource source, bool noInterp)
        {
            return new DriveSpec { name = name, fps = 30f, bumps = true, seconds = 40f, timing = timing, source = source, interpolationOff = noInterp, control = true };
        }

        // ------------------------------------------------------------------ the drive

        // One bot drive against the camera. Fills 'res'; the probe holds the per-frame samples until the next Cleanup.
        IEnumerator Drive(DriveSpec sp, DriveResult res)
        {
            dt = Time.fixedDeltaTime;
            BuildScenery(sp);
            Time.captureDeltaTime = 1f / sp.fps;
            if (sp.measureAlloc) UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Disabled;

            InputSettings inSettings = inputSettings.Settings.Clone();
            Car car = SpawnCar(inSettings, false);
            car.pipe.SetMode(InputDeviceMode.Keyboard);
            if (sp.interpolationOff) car.rb.interpolation = RigidbodyInterpolation.None;
            KeyboardMap map = KeyboardMap.From(inSettings.keyboard);

            CameraSettings cs = cameraSettings.Settings.Clone();
            cs.startProfile = sp.profile == CameraProfileKind.Chase ? "chase"
                : sp.profile == CameraProfileKind.Bumper ? "bumper"
                : sp.profile == CameraProfileKind.FreeLook ? "freeLook"
                : "cockpit";
            rig.Configure(cs);
            rig.Timing = sp.timing; rig.Source = sp.source; rig.UseLookOverride = false; rig.MeasureAllocations = false;
            rig.Attach(car.go.transform);
            probe.Car = car.go.transform; probe.Body = car.rb; probe.Samples.Clear(); probe.Marker = 0; probe.Recording = true;
            res.Probe = probe;

            var bot = new PathBot(circuit);
            IBotDevice dev = new KeyboardBotDevice(car.kb, map);
            res.IdentityStart = Identity(car.plugin);
            res.Identities.Add(res.IdentityStart);
            res.ProfileTrail.Add(rig.Solver.Kind);

            bool done = false, started = false;
            double t0 = 0.0, simT = 0.0;
            int steps = 0, nextSwitch = 0, nextProfileAt = 0, releaseAtStep = -1;
            float impactAt = -1f;
            Vector3 prevPos = car.go.transform.position;
            KeyCode camKey = map.CameraNext[0];
            long ticks0 = rig.Ticks, pulls0 = rig.CollisionPullFrames, guard0 = rig.GuardFrames, input0 = rig.ProfileSwitchesFromInput, alloc0 = rig.AllocatedBytes;

            car.ad.StepObserver = s =>
            {
                if (done) return;
                steps++;
                simT = steps * (double)dt;
                BotCommand cmd = bot.Decide(s);
                if (sp.forceThrottle) cmd.SpeedError = Mathf.Max(cmd.SpeedError, 3f);
                dev.Apply(in cmd, car.pipe);

                if (releaseAtStep == steps) { car.kb.Release(camKey); releaseAtStep = -1; }
                while (nextSwitch < sp.switchTimes.Length && simT >= sp.switchTimes[nextSwitch])
                {
                    car.kb.Press(camKey); releaseAtStep = steps + 2; nextSwitch++;
                }
                while (nextProfileAt < sp.profileAtT.Length && simT >= sp.profileAtT[nextProfileAt])
                {
                    rig.SetProfile(sp.profileAtK[nextProfileAt]); nextProfileAt++;
                }
                if (rig.Solver.Kind != res.ProfileTrail[res.ProfileTrail.Count - 1])
                {
                    res.ProfileTrail.Add(rig.Solver.Kind);
                    res.Identities.Add(Identity(car.plugin));
                }

                res.StepPositions.Add(s.Position);
                res.MaxCarStepJump = Mathf.Max(res.MaxCarStepJump, (s.Position - prevPos).magnitude);
                prevPos = s.Position;

                if (!float.IsFinite(s.Position.x) || !float.IsFinite(s.Position.y) || !float.IsFinite(s.Position.z) || s.Faulted) { res.Aborted = true; done = true; return; }
                if (sp.lap)
                {
                    if (!started && bot.Progress >= TestCircuit.StartLineS) { started = true; t0 = simT; }
                    if (started && (bot.Progress - TestCircuit.StartLineS) / circuit.Length >= 1f) { res.LapCompleted = true; res.LapTimeS = (float)(simT - t0); done = true; }
                }
                if (sp.barrier && impactAt < 0f && car.walls.WallEnter > 0)
                {
                    impactAt = (float)simT; res.ImpactAtS = impactAt; probe.Marker = 1;
                }
                if (impactAt >= 0f)
                {
                    if (simT > impactAt + 1.5f && probe.Marker == 1) probe.Marker = 2;
                    if (simT > impactAt + 3.5f) done = true;
                }
                if (sp.seconds > 0f && simT >= sp.seconds) done = true;
                if (simT > LapTimeLimitS) done = true;
            };

            float tStart = Time.realtimeSinceStartup;
            while (!done && Time.realtimeSinceStartup - tStart < 900f)
            {
                if (sp.sweepStart >= 0f)
                {
                    float t = (float)simT - sp.sweepStart;
                    bool on = t >= 0f && t < sp.sweepDur;
                    rig.UseLookOverride = on; rig.LookOverrideX = on ? sp.sweepX : 0f; rig.LookOverrideY = 0f;
                }
                if (sp.measureAlloc && !rig.MeasureAllocations && rig.Ticks - ticks0 >= 120) rig.MeasureAllocations = true;
                yield return null;
            }
            rig.UseLookOverride = false;
            probe.Recording = false;

            AdapterStats a = car.ad.Stats;
            res.SimTimeS = (float)simT; res.Steps = steps;
            res.WallEnters = car.walls.WallEnter; res.Teleports = a.Teleports; res.AutoResets = a.AutoResets; res.RejectedSteps = (int)a.RejectedSteps; res.Faulted = a.Faulted;
            res.CollisionPullFrames = rig.CollisionPullFrames - pulls0; res.GuardFrames = rig.GuardFrames - guard0; res.RigTicks = rig.Ticks - ticks0; res.InputSwitches = rig.ProfileSwitchesFromInput - input0;
            res.AllocBytes = rig.AllocatedBytes - alloc0; res.MaxAllocInTick = rig.MaxAllocatedBytesInTick;
            res.IdentityEnd = Identity(car.plugin);
            res.Identities.Add(res.IdentityEnd);
            res.Frames = probe.Samples.Count;
        }

        // ------------------------------------------------------------------ analysis

        void AddSegments(CameraReport rep, CameraProbe p, float tFirst, bool barrierRun)
        {
            float tFrom = tFirst + WarmUpS;
            Func<ProbeSample, bool> moving = s => s.T >= tFrom && s.SpeedMps > 0.5f;
            Func<ProbeSample, bool> inBumps = s => s.Car.z >= BumpsZMin && s.Car.z <= BumpsZMax && Mathf.Abs(s.Car.x) < 8f && s.Marker == 0 && (s.CarRot * Vector3.forward).z > 0.8f;
            rep.segments.Add(p.Analyze("all-moving", s => moving(s) && s.Marker != 1));
            rep.segments.Add(p.Analyze("turning", s => moving(s) && Mathf.Abs(s.YawRateRadS) > TurningYawRateRadS && s.Marker == 0));
            rep.segments.Add(p.Analyze("straight", s => moving(s) && Mathf.Abs(s.YawRateRadS) <= TurningYawRateRadS && !inBumps(s) && s.Marker == 0));
            rep.segments.Add(p.Analyze("bumps", s => moving(s) && inBumps(s)));
            if (barrierRun) rep.segments.Add(p.Analyze("impact-window", s => s.T >= tFrom && s.Marker == 1));
        }

        static SegmentStats Seg(CameraReport rep, string name)
        {
            foreach (SegmentStats s in rep.segments) if (s.segment == name) return s;
            return new SegmentStats { segment = name };
        }

        void ReportSegments(CameraReport rep)
        {
            foreach (SegmentStats s in rep.segments)
            {
                rep.Metric(s.segment + ".triples", s.triples);
                rep.Metric(s.segment + ".car_in_camera_rms", s.carInCameraRmsMm, "mm"); rep.Metric(s.segment + ".car_in_camera_max", s.carInCameraMaxMm, "mm");
                rep.Metric(s.segment + ".camera_yaw_rms", s.cameraYawRmsDeg, "deg"); rep.Metric(s.segment + ".camera_yaw_max", s.cameraYawMaxDeg, "deg");
                rep.Metric(s.segment + ".camera_world_rms", s.cameraWorldRmsMm, "mm"); rep.Metric(s.segment + ".camera_world_max", s.cameraWorldMaxMm, "mm");
                rep.Metric(s.segment + ".car_world_rms", s.carWorldRmsMm, "mm");
            }
        }

        void CheckThresholds(CameraReport rep, string label)
        {
            foreach (string seg in new[] { "straight", "turning", "bumps" })
            {
                SegmentStats s = Seg(rep, seg);
                int min = seg == "turning" ? MinTriplesTurning : (seg == "bumps" ? MinTriplesBumps : MinTriplesStraight);
                float t3 = seg == "bumps" ? T3BumpsRmsMm : T3CameraWorldRmsMm;
                rep.Check(label + seg + ": enough frames to mean something (" + s.triples + " >= " + min + ")", s.triples >= min, s.triples + " frame triples");
                rep.Check(label + seg + ": car in camera space second difference RMS " + CameraReport.F(s.carInCameraRmsMm) + " mm <= " + T1CarInCameraRmsMm + " mm", s.carInCameraRmsMm <= T1CarInCameraRmsMm, "max " + CameraReport.F(s.carInCameraMaxMm) + " mm");
                rep.Check(label + seg + ": camera yaw second difference RMS " + CameraReport.F(s.cameraYawRmsDeg) + " deg <= " + T2CameraYawRmsDeg + " deg", s.cameraYawRmsDeg <= T2CameraYawRmsDeg, "max " + CameraReport.F(s.cameraYawMaxDeg) + " deg");
                rep.Check(label + seg + ": camera world position second difference RMS " + CameraReport.F(s.cameraWorldRmsMm) + " mm <= " + t3 + " mm", s.cameraWorldRmsMm <= t3, "max " + CameraReport.F(s.cameraWorldMaxMm) + " mm, car itself " + CameraReport.F(s.carWorldRmsMm) + " mm RMS");
            }
        }

        void CheckClipping(CameraReport rep, CameraProbe p, CameraRig r, DriveResult res)
        {
            float minCar = float.MaxValue, minWorld = float.MaxValue;
            int behind = 0, inside = 0, nearBelow = 0, exteriorFrames = 0;
            float clearance = r.Solver.Settings.carClearanceM;
            foreach (ProbeSample s in p.Samples)
            {
                minWorld = Mathf.Min(minWorld, s.WorldMargin);
                if (s.BehindWall) behind++;
                if (s.InsideWorld) inside++;
                if (s.Profile != CameraProfileKind.Cockpit)
                {
                    exteriorFrames++;
                    minCar = Mathf.Min(minCar, s.CarMargin);
                    if (s.CarMargin < clearance - 1e-3f) nearBelow++;
                }
            }
            if (exteriorFrames == 0) minCar = 0f;
            rep.Metric("frames_recorded", p.Samples.Count);
            rep.Metric("min_near_sphere_to_car_bounds", minCar, "m"); rep.Metric("min_near_sphere_to_world", minWorld, "m");
            rep.Metric("frames_camera_behind_a_wall", behind); rep.Metric("frames_near_sphere_inside_world", inside);
            rep.Metric("collision_pull_frames", res.CollisionPullFrames); rep.Metric("car_guard_frames", res.GuardFrames);
            rep.Check("no clipping into the car: the near-plane sphere stays >= " + clearance + " m outside the car's renderer bounds in every exterior frame (minimum " + CameraReport.F(minCar) + " m over " + exteriorFrames + " exterior frames)", exteriorFrames > 0 && nearBelow == 0, nearBelow + " frames below");
            rep.Check("the camera is never behind a wall (line from the pivot to the camera crosses no world collider) and the near-plane sphere is never inside the world (minimum distance " + CameraReport.F(minWorld) + " m)", behind == 0 && inside == 0 && minWorld >= 0f, behind + " frames behind a wall, " + inside + " frames inside the world");
        }

        void CheckCarUntouched(CameraReport rep, DriveResult res)
        {
            rep.Check("the car and the plugin were not touched by the camera: no teleport, no automatic plugin reset, no rejected step, no fault; same plugin identity throughout", res.Teleports == 0 && res.AutoResets == 0 && res.RejectedSteps == 0 && !res.Faulted && AllEqual(res.Identities),
                      "teleports " + res.Teleports + ", auto resets " + res.AutoResets + ", rejected " + res.RejectedSteps + ", identity " + res.IdentityStart);
        }

        static bool AllEqual(List<string> l)
        {
            foreach (string s in l) if (s != l[0]) return false;
            return true;
        }

        void Describe(CameraReport rep, DriveSpec sp, DriveResult res)
        {
            rep.renderFps = sp.fps;
            rep.profile = sp.profile.ToString();
            rep.Metric("sim_time", res.SimTimeS, "s"); rep.Metric("fixed_steps", res.Steps); rep.Metric("rig_ticks", res.RigTicks);
            rep.Metric("lap_time", res.LapTimeS, "s");
            rep.notes.Add("frame rate: Time.captureDeltaTime = 1/" + sp.fps + "; physics fixed step " + dt + " s (50 Hz); rig timing " + sp.timing + ", pose source " + sp.source + ", Rigidbody interpolation " + (sp.interpolationOff ? "OFF (negative control)" : "Interpolate"));
            rep.notes.Add("frames in the first " + WarmUpS + " s are not analysed (spawn settling and the camera's first placement)");
        }

        // ------------------------------------------------------------------ jitter tests

        IEnumerator JitterTest(CameraReport rep, DriveSpec sp)
        {
            var res = new DriveResult();
            yield return Drive(sp, res);
            Describe(rep, sp, res);
            if (sp.lap) rep.Check("the lap is completed within " + LapTimeLimitS + " s of simulated time (a full lap with corners, the ridges and the chicane)", res.LapCompleted && !res.Aborted, "completed " + res.LapCompleted + ", lap time " + CameraReport.F(res.LapTimeS) + " s, simulated " + CameraReport.F(res.SimTimeS) + " s");
            AddSegments(rep, res.Probe, res.Probe.Samples.Count > 0 ? res.Probe.Samples[0].T : 0f, false);
            ReportSegments(rep);
            CheckThresholds(rep, sp.profile + " @ " + sp.fps + " fps, ");
            CheckClipping(rep, res.Probe, rig, res);
            CheckCarUntouched(rep, res);
            rep.Check("the camera rig ticked once per rendered frame in LateUpdate (" + res.RigTicks + " ticks for " + res.Frames + " frames)", res.RigTicks == res.Frames || res.RigTicks == res.Frames + 1 || res.RigTicks == res.Frames - 1, res.RigTicks + " vs " + res.Frames);
            rep.Check("the car-guard (camera lifted out of the car box) was not needed in normal driving", res.GuardFrames == 0, res.GuardFrames + " frames");
        }

        IEnumerator ControlTest(CameraReport rep, DriveSpec sp, string what)
        {
            var res = new DriveResult();
            yield return Drive(sp, res);
            Describe(rep, sp, res);
            rep.notes.Add("NEGATIVE CONTROL: " + what + ". The check below passes only if the metric exceeds its threshold by at least a factor " + ControlFactor + ", i.e. the metric would have caught this mistake.");
            AddSegments(rep, res.Probe, res.Probe.Samples.Count > 0 ? res.Probe.Samples[0].T : 0f, false);
            ReportSegments(rep);
            SegmentStats all = Seg(rep, "all-moving");
            bool m1 = all.carInCameraRmsMm > ControlFactor * T1CarInCameraRmsMm, m2 = all.cameraYawRmsDeg > ControlFactor * T2CameraYawRmsDeg, m3 = all.cameraWorldRmsMm > ControlFactor * T3CameraWorldRmsMm;
            rep.Check("the control is at least " + ControlFactor + " x over a threshold in some metric (car in camera " + CameraReport.F(all.carInCameraRmsMm) + " mm vs " + T1CarInCameraRmsMm + ", camera yaw " + CameraReport.F(all.cameraYawRmsDeg) + " deg vs " + T2CameraYawRmsDeg + ", camera world " + CameraReport.F(all.cameraWorldRmsMm) + " mm vs " + T3CameraWorldRmsMm + ")",
                      all.triples >= 200 && (m1 || m2 || m3), "M1 " + m1 + ", M2 " + m2 + ", M3 " + m3 + ", " + all.triples + " triples");
            SegmentStats turning = Seg(rep, "turning");
            rep.Check("the control also fails the TURNING segment (the user is most sensitive to judder in corners): at least one metric above its threshold",
                      turning.triples >= MinTriplesTurning && (turning.carInCameraRmsMm > T1CarInCameraRmsMm || turning.cameraYawRmsDeg > T2CameraYawRmsDeg || turning.cameraWorldRmsMm > T3CameraWorldRmsMm),
                      "turning: M1 " + CameraReport.F(turning.carInCameraRmsMm) + " mm, M2 " + CameraReport.F(turning.cameraYawRmsDeg) + " deg, M3 " + CameraReport.F(turning.cameraWorldRmsMm) + " mm, " + turning.triples + " triples");
            CheckCarUntouched(rep, res);
        }

        // ------------------------------------------------------------------ barrier

        IEnumerator BarrierTest(CameraReport rep, CameraProfileKind kind)
        {
            var sp = new DriveSpec { name = "barrier-30", fps = 30f, profile = kind, bumps = true, barrier = true, forceThrottle = true, thresholds = true };
            var res = new DriveResult();
            yield return Drive(sp, res);
            Describe(rep, sp, res);
            rep.Metric("impact_at", res.ImpactAtS, "s");
            rep.Check("the car hit the barrier (hull contact with a marked wall)", res.ImpactAtS > 0f && res.WallEnters > 0, "impact at " + CameraReport.F(res.ImpactAtS) + " s, contacts " + res.WallEnters);
            AddSegments(rep, res.Probe, res.Probe.Samples.Count > 0 ? res.Probe.Samples[0].T : 0f, true);
            ReportSegments(rep);
            // approach (bumps) is judged like in the lap; the impact window is reported, not judged (the deceleration is real physics)
            SegmentStats bumps = Seg(rep, "bumps");
            rep.Check("ridges before the barrier: car in camera space RMS " + CameraReport.F(bumps.carInCameraRmsMm) + " mm <= " + T1CarInCameraRmsMm + ", camera yaw " + CameraReport.F(bumps.cameraYawRmsDeg) + " deg <= " + T2CameraYawRmsDeg + ", camera world " + CameraReport.F(bumps.cameraWorldRmsMm) + " mm <= " + T3BumpsRmsMm,
                      bumps.triples >= 10 && bumps.carInCameraRmsMm <= T1CarInCameraRmsMm && bumps.cameraYawRmsDeg <= T2CameraYawRmsDeg && bumps.cameraWorldRmsMm <= T3BumpsRmsMm, bumps.triples + " triples");
            SegmentStats imp = Seg(rep, "impact-window");
            rep.Check("impact window (1.5 s from the first contact): " + imp.triples + " frame triples recorded, camera stayed finite; car in camera space RMS " + CameraReport.F(imp.carInCameraRmsMm) + " mm (reported, not judged: the stop is real physics)", imp.triples > 10 && !float.IsNaN((float)imp.carInCameraRmsMm), "world RMS " + CameraReport.F(imp.cameraWorldRmsMm) + " mm");
            CheckClipping(rep, res.Probe, rig, res);
            CheckCarUntouched(rep, res);
            if (kind == CameraProfileKind.Bumper) rep.Check("the bumper camera was pulled back by the barrier (it would otherwise be inside it) in at least one frame", res.CollisionPullFrames > 0, res.CollisionPullFrames + " frames");
            rep.notes.Add("the barrier is a static box across the road at z = 56 m; the bot's brake logic is bypassed (throttle held) so the car hits it head on");
        }

        // ------------------------------------------------------------------ wall

        DriveSpec WallSpec(float fps)
        {
            return new DriveSpec
            {
                name = "wall", fps = fps, profile = CameraProfileKind.Chase, wallBehind = true, corridor = true, seconds = 10f,
                profileAtT = new[] { 3f, 7.5f }, profileAtK = new[] { CameraProfileKind.FreeLook, CameraProfileKind.Chase },
                sweepStart = 3.2f, sweepDur = 3f, sweepX = 120f / 140f,   // 120 deg/s at the default orbit rate: one full turn around the car while it drives past the corridor wall
            };
        }

        IEnumerator WallTest(CameraReport rep)
        {
            DriveSpec sp = WallSpec(30f);
            var res = new DriveResult();
            yield return Drive(sp, res);
            Describe(rep, sp, res);
            rep.notes.Add("scenario: a wall 3.5 m behind the start (chase camera wants 6.2 m), then at 3.0 s free-look with a scripted 360 degree orbit while the car passes a wall 3.5 m to its left along z = 10 .. 50 m, back to chase at 7.5 s");
            CheckClipping(rep, res.Probe, rig, res);
            CheckCarUntouched(rep, res);
            rep.Check("the sphere cast pulled the camera in (collision avoidance did something): " + res.CollisionPullFrames + " frames", res.CollisionPullFrames >= 30, res.CollisionPullFrames + " frames");
            // the camera at the start: wall behind. First frames are in the probe: the camera must be in front of the wall (z > wall + radius)
            float minZ = float.MaxValue;
            for (int i = 0; i < res.Probe.Samples.Count && res.Probe.Samples[i].T < res.Probe.Samples[0].T + 1.5f; i++) minZ = Mathf.Min(minZ, res.Probe.Samples[i].Cam.z);
            float wallFace = -3.5f + 0.25f + 0.30f;   // wall face (z = -3.25) + 0.30 m: the cast radius is 0.35 m
            rep.Metric("min_camera_z_first_1_5_s", minZ, "m");
            rep.Check("start with a wall behind the car: in the first 1.5 s the camera stays in front of the wall face plus 0.30 m (z >= " + CameraReport.F(wallFace) + " m, minimum " + CameraReport.F(minZ) + " m)", minZ >= wallFace, "min z " + CameraReport.F(minZ));
            int freeLookFrames = 0;
            foreach (ProbeSample s in res.Probe.Samples) if (s.T >= res.Probe.Samples[0].T + 3.2f && s.T < res.Probe.Samples[0].T + 6.2f) freeLookFrames++;
            rep.Check("the orbit sweep ran (" + freeLookFrames + " frames during the 3 s sweep)", freeLookFrames > 60, freeLookFrames + " frames");
        }

        // ------------------------------------------------------------------ profile switch

        IEnumerator ProfileSwitchTest(CameraReport rep)
        {
            float[] times = { 6f, 12f, 18f, 24f, 30f, 36f };
            var withSwitch = new DriveSpec { name = "profile-switch", fps = 60f, profile = CameraProfileKind.Chase, bumps = true, seconds = 42f, switchTimes = times, sweepStart = 12.5f, sweepDur = 3f, sweepX = 0.5f };
            var reference = new DriveSpec { name = "profile-switch-reference", fps = 60f, profile = CameraProfileKind.Chase, bumps = true, seconds = 42f };
            var a = new DriveResult();
            yield return Drive(withSwitch, a);
            Describe(rep, withSwitch, a);
            // keep what we need from the first run, then clean up and run the reference
            List<CameraProfileKind> trail = new List<CameraProfileKind>(a.ProfileTrail);
            CheckClipping(rep, a.Probe, rig, a);
            CheckCarUntouched(rep, a);
            Cleanup();
            yield return null; yield return null;
            var b = new DriveResult();
            yield return Drive(reference, b);
            Cleanup();
            yield return null; yield return null;
            var c = new DriveResult();
            yield return Drive(reference, c);

            var expected = new[] { CameraProfileKind.Chase, CameraProfileKind.Bumper, CameraProfileKind.FreeLook, CameraProfileKind.Cockpit, CameraProfileKind.Chase, CameraProfileKind.Bumper, CameraProfileKind.FreeLook };
            bool orderOk = trail.Count == expected.Length;
            for (int i = 0; orderOk && i < expected.Length; i++) orderOk = trail[i] == expected[i];
            rep.Check("six camera-next presses through the input pipeline (key C) went through every profile in order: " + string.Join(" > ", trail), orderOk && a.InputSwitches == 6, "rig counted " + a.InputSwitches + " switches from input");
            rep.Check("plugin identity (assembly, version, MVID, instance) is identical before, after each of the " + (a.Identities.Count - 2) + " switches and at the end", AllEqual(a.Identities) && a.Identities.Count == 8, a.IdentityStart);
            float maxDiff = 0f; int n = Mathf.Min(a.StepPositions.Count, b.StepPositions.Count);
            for (int i = 0; i < n; i++) maxDiff = Mathf.Max(maxDiff, (a.StepPositions[i] - b.StepPositions[i]).magnitude);
            rep.Metric("car_path_difference_max_vs_reference", maxDiff * 1000f, "mm"); rep.Metric("steps_compared", n);
            rep.Metric("car_max_step_jump_with_switches", a.MaxCarStepJump, "m"); rep.Metric("car_max_step_jump_reference", b.MaxCarStepJump, "m");
            float baseDiff = 0f; int n2 = Mathf.Min(b.StepPositions.Count, c.StepPositions.Count);
            for (int i = 0; i < n2; i++) baseDiff = Mathf.Max(baseDiff, (b.StepPositions[i] - c.StepPositions[i]).magnitude);
            rep.Metric("car_path_difference_max_reference_vs_reference", baseDiff * 1000f, "mm");
            rep.Check("the car drove the same with and without the six switches: the largest per-step position difference (" + CameraReport.F(maxDiff * 1000f) + " mm over " + n + " steps) is no larger than between two identical reference runs (" + CameraReport.F(baseDiff * 1000f) + " mm) plus 5 mm", n > 1000 && a.Steps == b.Steps && maxDiff <= baseDiff + 0.005f, "steps " + a.Steps + " vs " + b.Steps);
            rep.Check("the car pose is continuous across the switches: largest position change in one fixed step " + CameraReport.F(a.MaxCarStepJump) + " m (reference run " + CameraReport.F(b.MaxCarStepJump) + " m)", a.MaxCarStepJump <= b.MaxCarStepJump + 0.01f, "");
            rep.notes.Add("two reference runs are compared with each other to measure how reproducible the physics+bot is in one process; " + (baseDiff > 0.005f ? "they are NOT bit-identical, so the strict comparison is limited by that" : "they agree, so any difference would come from the switches"));
            rep.notes.Add("the reference run is identical (same circuit, ridges, bot, 60 fps) with the chase camera and no key presses; the camera only queries the physics world (sphere casts), it never changes it");
        }

        // ------------------------------------------------------------------ allocation

        IEnumerator AllocTest(CameraReport rep)
        {
            // Same method as RG-023 / RG-031: GC.GetTotalMemory(false) before/after each rig tick while the GC is disabled (GetAllocatedBytesForCurrentThread and the
            // ProfilerRecorder GC counter return nothing in a release Mono player). A positive control proves the counter sees allocations.
            UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Disabled;
            long c0 = GC.GetTotalMemory(false);
            byte[] probeArray = new byte[4096];
            long controlDelta = GC.GetTotalMemory(false) - c0;
            GC.KeepAlive(probeArray);
            long controlSmall = 0; object keep = null;
            for (int i = 0; i < 2000; i++) { long q0 = GC.GetTotalMemory(false); keep = new object[4]; controlSmall += GC.GetTotalMemory(false) - q0; }
            GC.KeepAlive(keep);
            rep.Metric("control_4096_byte_array_seen_by_counter", controlDelta, "B"); rep.Metric("control_2000_small_allocations_seen_by_counter", controlSmall, "B");
            rep.Check("measurement method works: the counter sees a 4096 byte array and 2000 small allocations (positive control)", controlDelta >= 4096 && controlSmall > 0, controlDelta + " B and " + controlSmall + " B");

            // all three profiles, blends, a sweep, collisions (wall behind the start, corridor wall) and a lap segment: 60 fps, 30 s
            DriveSpec sp = WallSpec(60f);
            sp.seconds = 30f; sp.measureAlloc = true; sp.name = "alloc";
            sp.switchTimes = new[] { 10f, 14f, 18f, 22f, 26f };
            sp.profileAtT = new[] { 3f, 7.5f }; sp.profileAtK = new[] { CameraProfileKind.FreeLook, CameraProfileKind.Chase };
            var res = new DriveResult();
            yield return Drive(sp, res);
            Describe(rep, sp, res);
            long measuredTicks = res.RigTicks - 120;
            rep.Metric("rig_ticks_measured_after_warmup", measuredTicks); rep.Metric("bytes_allocated_in_rig_ticks", res.AllocBytes, "B"); rep.Metric("max_bytes_in_one_tick", res.MaxAllocInTick, "B");
            rep.Check("zero managed bytes allocated by CameraRig.Tick (solver, sphere casts, profile blends, free-look, input read) over " + measuredTicks + " ticks after 120 warm-up ticks, 60 fps, all four profiles", measuredTicks > 1000 && res.AllocBytes == 0, res.AllocBytes + " B, max one tick " + res.MaxAllocInTick + " B");
            rep.Check("the run covered every profile, a collision pull and the car stayed healthy", res.ProfileTrail.Contains(CameraProfileKind.Bumper) && res.ProfileTrail.Contains(CameraProfileKind.FreeLook) && res.ProfileTrail.Contains(CameraProfileKind.Cockpit) && res.ProfileTrail.Contains(CameraProfileKind.Chase) && res.CollisionPullFrames > 0 && res.RejectedSteps == 0, string.Join(" > ", res.ProfileTrail) + ", pulls " + res.CollisionPullFrames);
            rep.notes.Add("resolution of the counter is one heap block (8 KiB seen in RG-023): a sustained allocation per frame shows in the sum, a single tiny one would not");
        }

        // ------------------------------------------------------------------ manual drive (user attended)

        string hud = "";
        Car manual;
        GUIStyle hudStyle;
        readonly float[] profileSeconds = new float[4];
        int manualSwitches;

        IEnumerator Manual()
        {
            VehicleLoadResult load = VehicleLoader.Load(Arg("--camera-data", VehicleLoader.DefaultDir));
            if (!load.Ok) { Debug.LogError("[NightRacer] manual drive: vehicle data refused: " + load.Error); Application.Quit(2); yield break; }
            profile = load.Profile;
            dt = Time.fixedDeltaTime;
            g = -UPhysics.gravity.y;
            inputSettings = InputSettingsLoader.LoadDefaultLocations();       // defaults + the user's UserData files
            cameraSettings = CameraSettingsLoader.LoadDefaultLocations();
            SetupCamera();
            cam.ResetAspect();   // the real window aspect
            var spec = new DriveSpec { bumps = true, corridor = true };
            BuildScenery(spec);
            manual = SpawnCar(inputSettings.Settings, true);
            rig.Configure(cameraSettings.Settings);
            rig.Attach(manual.go.transform);
            probe.Car = manual.go.transform; probe.Body = manual.rb; probe.Samples.Clear(); probe.Recording = true;
            CameraProfileKind last = rig.Solver.Kind;
            while (!UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                profileSeconds[(int)rig.Solver.Kind] += Time.deltaTime;
                if (rig.Solver.Kind != last) { manualSwitches++; last = rig.Solver.Kind; }
                if (probe.Samples.Count > 200000) probe.Samples.RemoveRange(0, 100000);
                UpdateHud();
                yield return null;
            }
            string dir = Arg("--camera-report", "");
            if (dir.Length > 0)
            {
                reportDir = Path.GetFullPath(dir);
                Directory.CreateDirectory(reportDir);
                CameraReport rep = NewReport("manual");
                float minCar = float.MaxValue, minWorld = float.MaxValue; int behind = 0, inside = 0;
                foreach (ProbeSample s in probe.Samples)
                {
                    minCar = Mathf.Min(minCar, s.CarMargin); minWorld = Mathf.Min(minWorld, s.WorldMargin);
                    if (s.BehindWall) behind++;
                    if (s.InsideWorld) inside++;
                }
                rep.Metric("seconds_chase", profileSeconds[0], "s"); rep.Metric("seconds_bumper", profileSeconds[1], "s"); rep.Metric("seconds_freeLook", profileSeconds[2], "s"); rep.Metric("seconds_cockpit", profileSeconds[3], "s");
                rep.Metric("profile_switches", manualSwitches); rep.Metric("frames_recorded_last", probe.Samples.Count);
                rep.Metric("min_near_sphere_to_car_bounds", minCar, "m"); rep.Metric("min_near_sphere_to_world", minWorld, "m");
                rep.Metric("frames_camera_behind_a_wall", behind); rep.Metric("frames_near_sphere_inside_world", inside);
                rep.Metric("collision_pull_frames", rig.CollisionPullFrames); rep.Metric("car_guard_frames", rig.GuardFrames);
                rep.Metric("reset_presses", manual.pipe.Stats.ResetPresses); rep.Metric("wall_contact_events", manual.walls.WallEnter);
                XInputSource xs = manual.pipe.Gamepad as XInputSource;
                rep.notes.Add("manual drive with the real devices; gamepad " + (xs != null && xs.Connected ? "was connected (XInput slot " + xs.UserIndex + ") at the end" : "was NOT connected at the end"));
                rep.notes.Add("settings: " + rep.settingsSource);
                rep.status = "manual"; rep.exitCode = 0;
                WriteReport(rep, "manual");
            }
            Application.Quit(0);
        }

        void UpdateHud()
        {
            if (manual == null || rig == null || rig.Solver == null) return;
            InputFrame f = manual.pipe.Last;
            float speed = manual.rb != null ? manual.rb.linearVelocity.magnitude : 0f;
            CameraSolverInfo info = rig.Solver.Info;
            hud = "NightRacer camera test circuit (RG-032)\n"
                + "camera: " + rig.Solver.Kind + "   (C or pad Y = next)   FOV " + rig.Pose.Fov.ToString("F0") + "   speed " + (speed * 3.6f).ToString("F0") + " km/h"
                + (info.CollisionPull ? "   [pulled in by a wall]" : "") + (info.Blending ? "   [switching]" : "") + "\n"
                + "free-look: J/L I/K or pad right stick (only in the freeLook profile)   look " + f.LookX.ToString("+0.00;-0.00") + " " + f.LookY.ToString("+0.00;-0.00") + "\n"
                + "steer " + f.Processed.Steer.ToString("+0.00;-0.00") + "   throttle " + f.Processed.Throttle.ToString("0.00") + "   brake " + f.Processed.Brake.ToString("0.00") + "   device " + manual.pipe.Active + "\n"
                + "W/S/A/D or arrows, Space handbrake, R reset | ridges at z 38..48 m on the first straight, a wall along the left of it | Esc quits";
        }

        void OnGUI()
        {
            if (string.IsNullOrEmpty(hud)) return;
            if (hudStyle == null) hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, normal = { textColor = Color.white } };
            GUI.Box(new Rect(8, 8, 980, 100), GUIContent.none);
            GUI.Label(new Rect(14, 10, 970, 96), hud, hudStyle);
        }
    }
}
