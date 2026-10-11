using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using NightRacer.Physics;
using NightRacer.Physics.Plugins.TestRig;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>
    /// RG-031 test and manual-drive scene logic.
    ///   NightRacer.exe --input-test &lt;name[,name]|all&gt; --input-report &lt;dir&gt;     automated tests, one JSON report per test, exit 0 pass / 1 fail / 2 refused data
    ///   NightRacer.exe --input-manual [--input-report &lt;dir&gt;] [--input-device auto|keyboard|gamepad]   drive the test circuit by hand with the real devices
    /// Lives in the InputTest scene (the Smoke scene redirects here). The circuit is made of primitives; it is not the playground (RG-036).
    /// The automated tests read only input.default.json (never the user's UserData/input.json), so a run is reproducible.
    /// </summary>
    public sealed class InputTestRunner : MonoBehaviour
    {
        public GameObject carPrefab;
        public Material groundMat, roadMat, wallMatA, wallMatB, lineMat;

        public static readonly string[] AllTests =
        {
            "unit-clamp", "unit-processing", "unit-ramp", "unit-shift", "unit-settings", "unit-device", "xinput-backend", "alloc",
            "shift-physics", "reset", "lap-keyboard", "lap-xinput", "device-switch",
        };

        public const float LapTimeLimitS = 150f;
        public const int MaxWallEntersAllowed = 0;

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

        VehicleProfile profile;
        InputSettingsResult settingsResult;
        string reportDir;
        float dt, g;
        TestCircuit circuit;
        readonly List<GameObject> scenery = new List<GameObject>();
        readonly List<Car> cars = new List<Car>();

        static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }

        static bool HasArg(string name) { return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0; }

        void Start()
        {
            if (HasArg("--input-test")) StartCoroutine(RunAll());
            else StartCoroutine(Manual());
        }

        // ------------------------------------------------------------------ driver

        IEnumerator RunAll()
        {
            reportDir = Path.GetFullPath(Arg("--input-report", "input-reports"));
            Directory.CreateDirectory(reportDir);
            dt = Time.fixedDeltaTime;
            g = -UPhysics.gravity.y;
            Time.captureDeltaTime = dt;   // exactly one fixed step per rendered frame (the shift-physics test turns it off)

            VehicleLoadResult load = VehicleLoader.Load(Arg("--input-data", VehicleLoader.DefaultDir));
            string defaultsPath = Arg("--input-defaults", InputSettingsLoader.DefaultsPath);
            settingsResult = InputSettingsLoader.Load(defaultsPath, null);   // defaults only: reproducible, independent of the user's file
            if (!load.Ok)
            {
                InputReport refused = NewReport("data");
                refused.status = "refused"; refused.exitCode = 2; refused.error = load.Error;
                refused.Check("vehicle data accepted", false, load.Error);
                WriteReport(refused, "data");
                Application.Quit(2);
                yield break;
            }
            profile = load.Profile;

            string arg = Arg("--input-test", "all");
            var names = new List<string>(arg == "all" ? AllTests : arg.Split(','));
            int worst = 0;
            var summary = new List<string>();
            foreach (string name in names)
            {
                InputReport rep = NewReport(name);
                IEnumerator it = Test(name, rep, defaultsPath);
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
                foreach (PhysCheck c in rep.checks) all &= c.pass;
                rep.status = all ? "pass" : "fail";
                rep.exitCode = all ? 0 : 1;
                WriteReport(rep, name);
                worst = Mathf.Max(worst, rep.exitCode);
                summary.Add(name + " " + rep.status);
                Debug.Log("[NightRacer] input test " + name + ": " + rep.status + " (" + rep.checks.Count + " checks)");
            }
            Debug.Log("[NightRacer] input tests: " + string.Join(", ", summary) + " -> exit " + worst);
            Application.Quit(worst);
        }

        IEnumerator Test(string name, InputReport rep, string defaultsPath)
        {
            switch (name)
            {
                case "unit-clamp": InputUnitTests.Clamp(rep); return null;
                case "unit-processing": InputUnitTests.Processing(rep); return null;
                case "unit-ramp": InputUnitTests.Ramp(rep); return null;
                case "unit-shift": InputUnitTests.Shift(rep); return null;
                case "unit-settings": InputUnitTests.Settings(rep, reportDir, defaultsPath); return null;
                case "unit-device": InputUnitTests.Device(rep); return null;
                case "xinput-backend": InputUnitTests.XInputBackend(rep); return null;
                case "alloc": return Alloc(rep);
                case "shift-physics": return ShiftPhysics(rep);
                case "reset": return ResetAction(rep);
                case "lap-keyboard": return Lap(rep, "keyboard", InputDeviceKind.Keyboard, new float[0]);
                case "lap-xinput": return Lap(rep, "xinput", InputDeviceKind.Gamepad, new float[0]);
                case "device-switch": return Lap(rep, "keyboard -> xinput -> keyboard", InputDeviceKind.Keyboard, new[] { 0.35f, 0.70f });
                default:
                    rep.Check("known test", false, name);
                    return null;
            }
        }

        InputReport NewReport(string name)
        {
            var r = new InputReport
            {
                scenario = name, hz = Mathf.Round(1f / Time.fixedDeltaTime), fixedDt = Time.fixedDeltaTime,
                unityVersion = Application.unityVersion, platform = Application.platform.ToString(),
                sdkAssembly = typeof(VehicleSpec).Assembly.GetName().ToString(),
                settingsSource = settingsResult != null ? settingsResult.Source : "",
                plugin = "testrig",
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

        void WriteReport(InputReport rep, string name)
        {
            string path = Path.Combine(reportDir, name + ".json");
            try { File.WriteAllText(path, JsonUtility.ToJson(rep, true)); }
            catch (Exception e) { Debug.LogError("[NightRacer] cannot write input report: " + e.Message); rep.exitCode = 3; }
        }

        void Cleanup()
        {
            foreach (Car c in cars) if (c.go != null) Destroy(c.go);
            foreach (GameObject s in scenery) if (s != null) Destroy(s);
            cars.Clear();
            scenery.Clear();
            Time.captureDeltaTime = dt;
        }

        // ------------------------------------------------------------------ scenery and cars

        void BuildCircuit()
        {
            if (circuit == null) circuit = TestCircuit.Build();
            circuit.CreateScenery(scenery, groundMat, roadMat, wallMatA, wallMatB, lineMat);
        }

        float StaticY() { return -TestRigPlugin.StaticCompressionM(g); }   // body origin height when the wheels carry the car on flat ground

        Car SpawnCar(InputSettings settings, bool realBackends)
        {
            circuit.StartPose(0f, out Vector2 p0, out Quaternion rot0);
            Vector3 pos = new Vector3(p0.x, StaticY(), p0.y);
            var c = new Car();
            c.go = Instantiate(carPrefab, pos, rot0);
            c.go.name = "car-input-test";
            c.rb = c.go.GetComponent<Rigidbody>();
            c.go.transform.Find(profile.Dto.model.colliderNode).GetComponent<MeshCollider>().convex = true;
            c.walls = c.go.AddComponent<WallContactCounter>();
            c.ad = c.go.AddComponent<VehiclePhysicsAdapter>();
            c.plugin = PhysicsPluginSource.Create(PhysicsPluginSource.NameFromCommandLine());
            if (c.plugin == null) c.plugin = new TestRigPlugin();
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

        // name + version + MVID of the plugin assembly, plus the instance id: any physics-side change would show here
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

        // ------------------------------------------------------------------ laps (keyboard, XInput, switch mid-lap)

        IEnumerator Lap(InputReport rep, string label, InputDeviceKind startDevice, float[] switchAtFractions)
        {
            BuildCircuit();
            InputSettings settings = settingsResult.Settings.Clone();
            Car car = SpawnCar(settings, false);
            car.pipe.SetMode(startDevice == InputDeviceKind.Keyboard ? InputDeviceMode.Keyboard : InputDeviceMode.Gamepad);
            car.pipe.Stats.DeviceSwitches = 0;
            var bot = new PathBot(circuit);
            IBotDevice kbDev = new KeyboardBotDevice(car.kb, KeyboardMap.From(settings.keyboard));
            IBotDevice padDev = new XInputBotDevice(car.xi, settings);
            IBotDevice dev = startDevice == InputDeviceKind.Keyboard ? kbDev : padDev;

            var lap = new LapRecord { label = label, deviceAtStart = startDevice.ToString(), allFinite = true, pluginIdentityStart = Identity(car.plugin) };
            var identities = new List<string> { lap.pluginIdentityStart };
            bool done = false, started = false, aborted = false;
            double t0 = 0.0;
            int steps = 0, nextSwitch = 0;
            float maxSpeed = 0f;

            car.ad.StepObserver = s =>
            {
                if (done) return;
                steps++;
                double simT = steps * (double)dt;
                BotCommand cmd = bot.Decide(s);
                dev.Apply(in cmd, car.pipe);
                maxSpeed = Mathf.Max(maxSpeed, s.State.LinearVelocityBody.Z);
                if (!float.IsFinite(s.Position.x) || !float.IsFinite(s.Position.y) || !float.IsFinite(s.Position.z)) { lap.allFinite = false; aborted = true; done = true; return; }
                if (s.Faulted) { aborted = true; done = true; return; }
                if (!started && bot.Progress >= TestCircuit.StartLineS) { started = true; t0 = simT; }
                if (started)
                {
                    float frac = (bot.Progress - TestCircuit.StartLineS) / circuit.Length;
                    while (nextSwitch < switchAtFractions.Length && frac >= switchAtFractions[nextSwitch])
                    {
                        dev.Release();
                        dev = dev == kbDev ? padDev : kbDev;
                        car.pipe.SetMode(dev.Kind == InputDeviceKind.Keyboard ? InputDeviceMode.Keyboard : InputDeviceMode.Gamepad);
                        identities.Add(Identity(car.plugin));
                        nextSwitch++;
                    }
                    if (frac >= 1f) { lap.completed = true; lap.lapTimeS = (float)(simT - t0); done = true; }
                }
                if (simT > LapTimeLimitS) done = true;
            };
            yield return WaitUntil(() => done, 600f);

            AdapterStats a = car.ad.Stats;
            lap.deviceAtEnd = dev.Kind.ToString();
            lap.totalSimTimeS = (float)(steps * (double)dt);
            lap.progressM = bot.Progress;
            lap.maxOffsetM = bot.MaxOffsetM;
            lap.maxSpeedMps = maxSpeed;
            lap.steps = steps;
            lap.wallEnters = car.walls.WallEnter; lap.wallStaySteps = car.walls.WallStay; lap.otherHullEnters = car.walls.OtherEnter;
            lap.teleports = a.Teleports; lap.autoResets = a.AutoResets; lap.rejectedSteps = (int)a.RejectedSteps;
            lap.deviceSwitches = (int)car.pipe.Stats.DeviceSwitches;
            lap.shiftUpDelivered = car.pipe.Stats.ShiftUpDelivered; lap.shiftDownDelivered = car.pipe.Stats.ShiftDownDelivered;
            lap.faulted = a.Faulted;
            lap.pluginIdentityEnd = Identity(car.plugin);
            identities.Add(lap.pluginIdentityEnd);
            rep.laps.Add(lap);

            rep.Metric("lap_time", lap.lapTimeS, "s"); rep.Metric("wall_contact_events", lap.wallEnters); rep.Metric("wall_contact_steps", lap.wallStaySteps);
            rep.Metric("max_offset_from_centre_line", lap.maxOffsetM, "m"); rep.Metric("max_speed", lap.maxSpeedMps, "m/s"); rep.Metric("circuit_length", circuit.Length, "m");
            rep.Metric("input_frames", car.pipe.Stats.Frames); rep.Metric("fixed_steps", a.FixedSteps);
            rep.Check("the lap is completed (a full cumulative arc length along the centre line, no shortcut) within " + LapTimeLimitS + " s of simulated time", lap.completed && !aborted, "completed " + lap.completed + ", lap time " + InputReport.F(lap.lapTimeS) + " s, progress " + InputReport.F(bot.Progress) + " of " + InputReport.F(TestCircuit.StartLineS + circuit.Length) + " m, simulated " + InputReport.F(lap.totalSimTimeS) + " s");
            rep.Check("no reset was needed: no teleport, no automatic plugin reset, no rejected step, no fault latch", lap.teleports == 0 && lap.autoResets == 0 && lap.rejectedSteps == 0 && !lap.faulted, "teleports " + lap.teleports + ", auto resets " + lap.autoResets + ", rejected " + lap.rejectedSteps + ", faulted " + lap.faulted);
            rep.Check("wall contacts: at most " + MaxWallEntersAllowed + " contact events with the circuit walls (reported: " + lap.wallEnters + " events, " + lap.wallStaySteps + " contact steps)", lap.wallEnters <= MaxWallEntersAllowed, lap.wallEnters + " events, " + lap.wallStaySteps + " steps, " + lap.otherHullEnters + " other hull contacts");
            rep.Check("the whole lap stayed finite and the car stayed on the road (max " + InputReport.F(lap.maxOffsetM) + " m from the centre line, road half width " + TestCircuit.RoadHalfWidth + " m)", lap.allFinite && lap.maxOffsetM < TestCircuit.RoadHalfWidth + 0.5f, "max offset " + InputReport.F(lap.maxOffsetM));
            rep.Check("input values reached physics only through the pipeline: every fixed step got a DriverInput from the controller (frames " + car.pipe.Stats.Frames + ", pipeline fixed steps " + car.pipe.Stats.FixedSteps + ", adapter steps " + a.FixedSteps + ")", car.pipe.Stats.FixedSteps >= a.FixedSteps - 1 && car.pipe.Stats.FixedSteps <= a.FixedSteps + 1 && car.pipe.Stats.NonFiniteRaw == 0);
            rep.Check("the adapter had to sanitize no DriverInput (the pipeline output was already inside the SDK ranges)", a.DriverInputSanitized == 0, a.DriverInputSanitized + " sanitized steps");
            int expectedSwitches = switchAtFractions.Length;
            rep.Check("device switches during the lap: " + expectedSwitches + " expected", lap.deviceSwitches == expectedSwitches, lap.deviceSwitches + " (device at end " + lap.deviceAtEnd + ")");
            bool identical = true;
            foreach (string id in identities) if (id != identities[0]) identical = false;
            rep.Check("the physics plugin is untouched by the device choice: same assembly name, version, MVID and instance before, at each switch and after (" + identities.Count + " samples)", identical, identities[0]);
            rep.Check("the plugin was not re-initialised or reset by a device switch (teleports 0, auto resets 0)", a.Teleports == 0 && a.AutoResets == 0);
            if (switchAtFractions.Length > 0) rep.Check("both devices were used in the lap (final device " + lap.deviceAtEnd + ")", lap.deviceAtEnd == InputDeviceKind.Keyboard.ToString() && car.pipe.Stats.DeviceSwitches == switchAtFractions.Length);
            rep.notes.Add("keyboard bot: closed-loop key presses (D/A, W, S) through KeyboardSource + ramp processing; xinput bot: stick and trigger values through FakeXInputBackend -> XInputSource -> deadzone/curve; both through the same InputPipeline and InputController");
            rep.notes.Add("the fake XInput backend replaces xinput1_4.dll only; real controller hardware is not part of the automated laps");
        }

        // ------------------------------------------------------------------ allocation

        IEnumerator Alloc(InputReport rep)
        {
            // Same method as RG-023: GC.GetTotalMemory(false) before/after each iteration while the GC is disabled (GetAllocatedBytesForCurrentThread and the
            // ProfilerRecorder GC counter return nothing in a release Mono player). A positive control proves the counter sees allocations.
            UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Disabled;
            long c0 = GC.GetTotalMemory(false);
            byte[] probe = new byte[4096];
            long controlDelta = GC.GetTotalMemory(false) - c0;
            GC.KeepAlive(probe);
            long controlSmall = 0; object keep = null;
            for (int i = 0; i < 2000; i++) { long q0 = GC.GetTotalMemory(false); keep = new object[4]; controlSmall += GC.GetTotalMemory(false) - q0; }
            GC.KeepAlive(keep);
            rep.Metric("control_4096_byte_array_seen_by_counter", controlDelta, "B"); rep.Metric("control_2000_small_allocations_seen_by_counter", controlSmall, "B");
            rep.Check("measurement method works: the counter sees a 4096 byte array and 2000 small allocations (positive control)", controlDelta >= 4096 && controlSmall > 0, controlDelta + " B and " + controlSmall + " B");

            InputSettings settings = settingsResult.Settings.Clone();
            for (int variant = 0; variant < 2; variant++)
            {
                string label = variant == 0 ? "fake keyboard + fake XInput (all paths: keys, stick, triggers, buttons, edges, device switches)" : "production backends (Unity keyboard + native xinput1_4.dll)";
                FakeKeyboardBackend kb = null; FakeXInputBackend xi = null;
                InputPipeline pipe = variant == 0 ? InputPipeline.Create(settings, kb = new FakeKeyboardBackend(), xi = new FakeXInputBackend { Connected = true }) : InputPipeline.Create(settings);
                KeyboardMap map = KeyboardMap.From(settings.keyboard);
                const int warm = 300, total = 6000;
                long bytes = 0, bytesWarm = 0, maxOne = 0;
                DriverInput di = default;
                int measured = 0;
                for (int f = 0; f < warm + total; f++)
                {
                    if (variant == 0)
                    {
                        float ph = f * 0.016f;
                        kb.Set(map.Right[0], Mathf.Sin(ph * 1.3f) > 0.3f); kb.Set(map.Left[0], Mathf.Sin(ph * 1.3f) < -0.3f);
                        kb.Set(map.Throttle[0], Mathf.Sin(ph * 0.7f) > 0f); kb.Set(map.Brake[0], Mathf.Sin(ph * 0.7f) < -0.5f);
                        kb.Set(map.ShiftUp[0], f % 17 == 0); kb.Set(map.ShiftDown[0], f % 23 == 0); kb.Set(map.Nitro[0], f % 50 < 5);
                        xi.SetSticks(Mathf.Sin(ph * 1.1f)); xi.SetTriggers(Mathf.Clamp01(Mathf.Sin(ph * 0.6f)), Mathf.Clamp01(-Mathf.Sin(ph * 0.6f)));
                        xi.SetButton(PadControl.RightShoulder, f % 19 == 0); xi.SetButton(PadControl.B, f % 41 < 3);
                        if (f % 400 == 399) pipe.SetMode(pipe.Active == InputDeviceKind.Keyboard ? InputDeviceMode.Gamepad : InputDeviceMode.Keyboard);
                    }
                    long a0 = GC.GetTotalMemory(false);
                    pipe.Update(0.016f);
                    pipe.FixedStep(ref di);
                    if (f % 3 == 0) pipe.FixedStep(ref di);
                    long used = GC.GetTotalMemory(false) - a0;
                    if (f < warm) bytesWarm += used; else { bytes += used; maxOne = Math.Max(maxOne, used); measured++; }
                    if (f % 500 == 499) yield return null;   // let the engine breathe; nothing of ours is allocated between iterations
                }
                string key = variant == 0 ? "fake" : "production";
                rep.Metric(key + "_frames_measured_after_warmup", measured); rep.Metric(key + "_bytes_allocated_in_input_path", bytes, "B");
                rep.Metric(key + "_bytes_allocated_in_first_300_frames", bytesWarm, "B"); rep.Metric(key + "_max_bytes_in_one_frame", maxOne, "B");
                rep.Check(label + ": zero managed bytes allocated by Update + FixedStep (poll, binding, processing, edge queue) over " + measured + " frames after " + warm + " warm-up frames", bytes == 0, bytes + " B (first " + warm + " frames: " + bytesWarm + " B)");
                rep.Check(label + ": the output stayed finite and inside the SDK ranges", pipe.Last.Processed.Steer >= -1f && pipe.Last.Processed.Steer <= 1f && pipe.Stats.NonFiniteRaw == 0);
            }
            UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Enabled;
            rep.notes.Add("resolution of the counter is one heap block (8 KiB seen in RG-023): a sustained allocation per frame shows in the sum, a single tiny one would not");
        }

        // ------------------------------------------------------------------ shift edge latch against the real frame/step clocks

        IEnumerator ShiftPhysics(InputReport rep)
        {
            Time.captureDeltaTime = 0f;   // real time: frames are much more frequent than 50 Hz steps, and one deliberate stall gives several steps in one frame
            BuildCircuit();
            InputSettings settings = settingsResult.Settings.Clone();
            Car car = SpawnCar(settings, false);
            car.pipe.SetMode(InputDeviceMode.Keyboard);
            KeyboardMap map = KeyboardMap.From(settings.keyboard);
            int stepsWithUp = 0, stepsWithDown = 0, steps = 0, stepsWithBoth = 0;
            car.ad.StepObserver = s => { steps++; if (s.Input.ShiftUp) stepsWithUp++; if (s.Input.ShiftDown) stepsWithDown++; if (s.Input.ShiftUp && s.Input.ShiftDown) stepsWithBoth++; };
            int pressedUp = 0, pressedDown = 0;
            bool upHeld = false, downHeld = false, burstDone = false, stallDone = false;
            int burstLeft = 0;
            float t0 = Time.realtimeSinceStartup, lastUp = -1f, lastDown = -1f;
            while (Time.realtimeSinceStartup - t0 < 3f)
            {
                float now = Time.realtimeSinceStartup - t0;
                if (upHeld) { car.kb.Release(map.ShiftUp[0]); upHeld = false; }      // a press needs a release before the next one is an edge
                if (downHeld) { car.kb.Release(map.ShiftDown[0]); downHeld = false; }
                bool pressUp = now - lastUp >= 0.047f, pressDown = now - lastDown >= 0.113f;   // not aligned to the 20 ms step
                if (!burstDone && now > 1.0f) { burstLeft = 4; burstDone = true; }              // 4 presses in 4 successive frames: more frames than steps
                if (burstLeft > 0) { pressUp = true; burstLeft--; }
                if (pressUp) { car.kb.Press(map.ShiftUp[0]); upHeld = true; pressedUp++; lastUp = now; }
                if (pressDown) { car.kb.Press(map.ShiftDown[0]); downHeld = true; pressedDown++; lastDown = now; }
                if (!stallDone && now > 2.0f)
                {
                    stallDone = true;
                    Thread.Sleep(150);   // one 150 ms hitch: the next frame runs several fixed steps (Time.maximumDeltaTime caps the catch-up)
                }
                yield return null;
            }
            if (upHeld) car.kb.Release(map.ShiftUp[0]);
            if (downHeld) car.kb.Release(map.ShiftDown[0]);
            yield return WaitUntil(() => false, 0.6f);   // drain the queue
            InputStats st = car.pipe.Stats;
            rep.Metric("frames", st.Frames); rep.Metric("fixed_steps", steps); rep.Metric("frames_per_step", steps > 0 ? st.Frames / (double)steps : 0);
            rep.Metric("max_steps_in_one_frame", car.ad.Stats.MaxStepsPerFrame);
            rep.Metric("shift_up_presses", pressedUp); rep.Metric("shift_down_presses", pressedDown);
            rep.Metric("shift_up_steps", stepsWithUp); rep.Metric("shift_down_steps", stepsWithDown); rep.Metric("dropped", st.ShiftDropped);
            rep.Check("more frames than steps happened (frames per step " + InputReport.F(steps > 0 ? st.Frames / (double)steps : 0) + ")", st.Frames > steps * 1.5, st.Frames + " frames, " + steps + " steps");
            rep.Check("at least one frame ran several fixed steps (the 150 ms stall: max " + car.ad.Stats.MaxStepsPerFrame + " steps in one frame)", car.ad.Stats.MaxStepsPerFrame >= 2, car.ad.Stats.MaxStepsPerFrame + "");
            rep.Check("shift up: every press (" + pressedUp + ") was seen as an edge, and reached exactly one fixed step each (steps with ShiftUp = " + stepsWithUp + ")", st.ShiftUpPressed == pressedUp && st.ShiftUpDelivered == pressedUp && stepsWithUp == pressedUp && st.ShiftDropped == 0, "pressed " + pressedUp + ", edges " + st.ShiftUpPressed + ", delivered " + st.ShiftUpDelivered + ", steps seen by the adapter " + stepsWithUp + ", dropped " + st.ShiftDropped);
            rep.Check("shift down: same (" + pressedDown + " presses, steps with ShiftDown = " + stepsWithDown + ")", st.ShiftDownPressed == pressedDown && st.ShiftDownDelivered == pressedDown && stepsWithDown == pressedDown, "pressed " + pressedDown + ", edges " + st.ShiftDownPressed + ", delivered " + st.ShiftDownDelivered + ", steps seen " + stepsWithDown);
            rep.Check("the adapter received no step without a controller DriverInput and stayed healthy", car.ad.Stats.RejectedSteps == 0 && !car.ad.Faulted && car.ad.Stats.DriverInputSanitized == 0, "rejected " + car.ad.Stats.RejectedSteps + ", sanitized " + car.ad.Stats.DriverInputSanitized);
            rep.notes.Add("shifts have no effect on the TestRig fixture (it has no gearbox); the test counts the DriverInput flags the adapter hands to the plugin");
        }

        // ------------------------------------------------------------------ reset action

        IEnumerator ResetAction(InputReport rep)
        {
            BuildCircuit();
            InputSettings settings = settingsResult.Settings.Clone();
            Car car = SpawnCar(settings, false);
            car.pipe.SetMode(InputDeviceMode.Keyboard);
            KeyboardMap map = KeyboardMap.From(settings.keyboard);
            Vector3 startPos = car.go.transform.position;
            Quaternion startRot = car.go.transform.rotation;
            int steps = 0;
            bool done = false;
            float distBeforeFirst = 0f, distAfterFirst = -1f, speedAfterFirst = -1f, yawErr = -1f, distAfterSecond = -1f;
            int teleportsAtFirst = -1, teleportsAtEnd = -1;
            car.ad.StepObserver = s =>
            {
                steps++;
                if (steps == 1) car.kb.Press(map.Throttle[0]);
                if (steps == 150) { distBeforeFirst = Vector3.Distance(s.Position, startPos); car.kb.Press(map.Reset[0]); }
                if (steps > 150 && steps < 180) car.kb.Press(map.Reset[0]);   // the key stays down for 30 steps: still one reset (edge, not level)
                if (steps == 180) car.kb.Release(map.Reset[0]);
                if (steps == 154)
                {
                    distAfterFirst = Vector3.Distance(s.Position, startPos); speedAfterFirst = s.State.LinearVelocityBody.Z;
                    yawErr = Quaternion.Angle(s.Rotation, startRot); teleportsAtFirst = car.ad.Stats.Teleports;
                }
                if (steps == 330) car.kb.Press(map.Reset[0]);
                if (steps == 331) car.kb.Release(map.Reset[0]);
                if (steps == 336) { distAfterSecond = Vector3.Distance(s.Position, startPos); teleportsAtEnd = car.ad.Stats.Teleports; done = true; }
            };
            yield return WaitUntil(() => done, 120f);
            rep.Metric("distance_from_start_before_first_reset", distBeforeFirst, "m"); rep.Metric("distance_from_start_after_first_reset", distAfterFirst, "m");
            rep.Metric("speed_after_first_reset", speedAfterFirst, "m/s"); rep.Metric("yaw_error_after_first_reset", yawErr, "deg");
            rep.Check("the car had driven away from the start before the reset (" + InputReport.F(distBeforeFirst) + " m)", distBeforeFirst > 5f);
            rep.Check("one reset press (held for 30 frames) = one teleport request, executed at the start pose", teleportsAtFirst == 1 && distAfterFirst < 0.6f && yawErr < 2f, "teleports " + teleportsAtFirst + ", " + InputReport.F(distAfterFirst) + " m from the start pose, yaw error " + InputReport.F(yawErr) + " deg");
            rep.Check("velocity is reset (speed 3 steps after the reset with the throttle still held is below 1.5 m/s)", speedAfterFirst >= 0f && speedAfterFirst < 1.5f, InputReport.F(speedAfterFirst) + " m/s");
            rep.Check("a second press gives a second teleport (total 2) and the controller counted 2 requests", teleportsAtEnd == 2 && car.ctl.ResetsRequested == 2 && distAfterSecond < 0.8f, "teleports " + teleportsAtEnd + ", requests " + car.ctl.ResetsRequested + ", " + InputReport.F(distAfterSecond) + " m from start");
            rep.Check("no step was rejected and no fault latched across the resets", car.ad.Stats.RejectedSteps == 0 && !car.ad.Faulted);
        }

        // ------------------------------------------------------------------ manual drive (user attended)

        string hud = "";
        Car manual;
        PathBot manualTracker;
        readonly List<LapRecord> manualLaps = new List<LapRecord>();
        bool manualStarted;
        double manualLapT0, manualSimT;
        int manualLapsSinceReset, manualWallBase, manualSwitchBase, manualTeleports;
        string manualLapDevice = "";
        float manualLast = -1f, manualBest = -1f;
        GUIStyle hudStyle;

        IEnumerator Manual()
        {
            VehicleLoadResult load = VehicleLoader.Load(Arg("--input-data", VehicleLoader.DefaultDir));
            if (!load.Ok) { Debug.LogError("[NightRacer] manual drive: vehicle data refused: " + load.Error); Application.Quit(2); yield break; }
            profile = load.Profile;
            dt = Time.fixedDeltaTime;
            g = -UPhysics.gravity.y;
            settingsResult = InputSettingsLoader.LoadDefaultLocations();   // defaults + the user's UserData/input.json
            InputSettings settings = settingsResult.Settings;
            string forced = Arg("--input-device", "");
            if (forced == "keyboard" || forced == "gamepad" || forced == "auto") { settings = settings.Clone(); settings.device = forced; }
            BuildCircuit();
            manual = SpawnCar(settings, true);
            manualTracker = new PathBot(circuit);
            manualLapDevice = manual.pipe.Active.ToString();
            manual.ad.StepObserver = s =>
            {
                manualSimT += s.Dt;
                if (manual.ad.Stats.Teleports != manualTeleports)
                {
                    manualTeleports = manual.ad.Stats.Teleports;
                    manualTracker = new PathBot(circuit); manualStarted = false; manualLapsSinceReset = 0;
                }
                manualTracker.Decide(s);
                float baseS = TestCircuit.StartLineS + circuit.Length * manualLapsSinceReset;
                if (!manualStarted && manualTracker.Progress >= TestCircuit.StartLineS)
                {
                    manualStarted = true; manualLapT0 = manualSimT; manualLapDevice = manual.pipe.Active.ToString();
                    manualWallBase = manual.walls.WallEnter; manualSwitchBase = (int)manual.pipe.Stats.DeviceSwitches;
                }
                else if (manualStarted && manualTracker.Progress >= baseS + circuit.Length)
                {
                    float t = (float)(manualSimT - manualLapT0);
                    manualLast = t; if (manualBest < 0f || t < manualBest) manualBest = t;
                    manualLaps.Add(new LapRecord
                    {
                        label = "manual lap " + (manualLaps.Count + 1), deviceAtStart = manualLapDevice, deviceAtEnd = manual.pipe.Active.ToString(), completed = true, lapTimeS = t,
                        wallEnters = manual.walls.WallEnter - manualWallBase, deviceSwitches = (int)manual.pipe.Stats.DeviceSwitches - manualSwitchBase, maxOffsetM = manualTracker.MaxOffsetM,
                        teleports = manual.ad.Stats.Teleports, allFinite = true,
                    });
                    manualLapsSinceReset++; manualLapT0 = manualSimT; manualLapDevice = manual.pipe.Active.ToString();
                    manualWallBase = manual.walls.WallEnter; manualSwitchBase = (int)manual.pipe.Stats.DeviceSwitches;
                }
            };
            var cam = Camera.main;
            if (cam != null)
            {
                var follow = cam.gameObject.GetComponent<TestFollowCamera>() ?? cam.gameObject.AddComponent<TestFollowCamera>();
                follow.Target = manual.go.transform;
            }
            while (!UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            {
                if (UnityEngine.Input.GetKeyDown(KeyCode.Tab))
                {
                    InputDeviceMode next = manual.pipe.Mode == InputDeviceMode.Auto ? InputDeviceMode.Keyboard : manual.pipe.Mode == InputDeviceMode.Keyboard ? InputDeviceMode.Gamepad : InputDeviceMode.Auto;
                    manual.pipe.SetMode(next);
                }
                UpdateHud();
                yield return null;
            }
            string dir = Arg("--input-report", "");
            if (dir.Length > 0)
            {
                reportDir = Path.GetFullPath(dir);
                Directory.CreateDirectory(reportDir);
                InputReport rep = NewReport("manual");
                rep.laps.AddRange(manualLaps);
                rep.Metric("manual_laps_completed", manualLaps.Count);
                rep.Metric("wall_contact_events_total", manual.walls.WallEnter); rep.Metric("device_switches_total", manual.pipe.Stats.DeviceSwitches);
                rep.Metric("reset_presses", manual.pipe.Stats.ResetPresses); rep.Metric("non_finite_raw", manual.pipe.Stats.NonFiniteRaw);
                XInputSource xs = manual.pipe.Gamepad as XInputSource;
                rep.notes.Add("manual drive with the real devices; gamepad " + (xs != null && xs.Connected ? "was connected (XInput slot " + xs.UserIndex + ") at the end" : "was NOT connected at the end"));
                rep.notes.Add("settings source: " + settingsResult.Source);
                rep.status = "manual"; rep.exitCode = 0;
                WriteReport(rep, "manual");
            }
            Application.Quit(0);
        }

        void UpdateHud()
        {
            if (manual == null) return;
            InputFrame f = manual.pipe.Last;
            var xs = manual.pipe.Gamepad as XInputSource;
            float speed = manual.rb != null ? manual.rb.linearVelocity.magnitude : 0f;
            string lapNow = manualStarted ? ((float)(manualSimT - manualLapT0)).ToString("F1") + " s" : "-";
            hud = "NightRacer input test circuit (RG-031)\n"
                + "device: " + manual.pipe.Active + "  (mode " + manual.pipe.Mode + ", Tab changes)   gamepad: " + (xs != null && xs.Connected ? "connected, slot " + xs.UserIndex : "not connected") + "\n"
                + "speed " + (speed * 3.6f).ToString("F0") + " km/h   steer " + f.Processed.Steer.ToString("+0.00;-0.00") + "   throttle " + f.Processed.Throttle.ToString("0.00")
                + "   brake " + f.Processed.Brake.ToString("0.00") + "   handbrake " + f.Processed.Handbrake.ToString("0.00") + "   nitro " + (f.Nitro ? "ON" : "off") + "\n"
                + "raw: steer " + f.Raw.Steer.ToString("+0.00;-0.00") + "  throttle " + f.Raw.Throttle.ToString("0.00") + "  brake " + f.Raw.Brake.ToString("0.00") + "\n"
                + "lap " + lapNow + "   last " + (manualLast < 0f ? "-" : manualLast.ToString("F1") + " s") + "   best " + (manualBest < 0f ? "-" : manualBest.ToString("F1") + " s") + "   laps " + manualLaps.Count
                + "   wall hits " + manual.walls.WallEnter + "\n"
                + "shifts up/down delivered " + manual.pipe.Stats.ShiftUpDelivered + "/" + manual.pipe.Stats.ShiftDownDelivered + "   resets " + manual.pipe.Stats.ResetPresses + "\n"
                + "W/S/A/D or arrows, Space handbrake, LShift nitro, E/Q shift, R reset | pad: left stick, RT/LT, X, B, shoulders, Back | Tab device, Esc quit";
        }

        void OnGUI()
        {
            if (string.IsNullOrEmpty(hud)) return;
            if (hudStyle == null) hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, normal = { textColor = Color.white } };
            GUI.Box(new Rect(8, 8, 900, 132), GUIContent.none);
            GUI.Label(new Rect(14, 10, 890, 130), hud, hudStyle);
        }
    }
}
