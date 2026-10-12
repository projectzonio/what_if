using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NightRacer.Physics;
using Unity.Profiling;
using UnityEngine;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Game
{
    [Serializable] public class PhysCheck { public string name; public bool pass; public string detail; }
    [Serializable] public class PhysMetric { public string name; public double value; public string unit; }

    [Serializable]
    public class PhysSample
    {
        public string label;
        public int step;
        public Vector3 position, linearVelocity, angularVelocity;
        public int wheelsInContact;
        public float meanSuspensionLengthM, sumAppliedWheelForceY;
        public string status;
    }

    [Serializable]
    public class RejectCounts
    {
        public int invalidDt, nonFiniteState, nonFiniteContact, contactCountMismatch, pluginOutputNonFinite, pluginOutputOutOfRange;
    }

    // One JSON report per scenario (schema nr-physics-test-1). Written by the exported player; the exit code of the process is 0 pass, 1 fail, 2 refused data.
    [Serializable]
    public class PhysReport
    {
        public string schema = "nr-physics-test-1";
        public string scenario, status = "running", error = "";
        public int exitCode;
        public string unityVersion, platform, scriptingBackend, sdkAssembly, plugins, interpolation;
        public float hz, fixedDt, maximumDeltaTime, timeScale;
        public int fixedSteps;
        public float simulatedSeconds, stepsPerSimSecond;
        public int maxStepsPerFrame;
        public RejectCounts rejected = new RejectCounts();
        public int rejectedTotal, autoResets, airborneWheelForcesZeroed, stepsWithoutAnyContact, teleports, driverInputSanitized, faultedSteps;
        public bool faultedAtEnd;
        public Vector3 positionMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), positionMax = new Vector3(float.MinValue, float.MinValue, float.MinValue), positionFinal;
        public Vector3 velocityMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), velocityMax = new Vector3(float.MinValue, float.MinValue, float.MinValue), velocityFinal;
        public float angularVelocityMaxAbs;
        public bool allFinite = true;
        public long allocatedBytesInAdapterSteps;
        public float dtMin = float.MaxValue, dtMax;
        public List<PhysMetric> metrics = new List<PhysMetric>();
        public List<PhysCheck> checks = new List<PhysCheck>();
        public List<PhysSample> samples = new List<PhysSample>();

        [NonSerialized] public long stepsAll;
    }

    // Scenario runner for the exported player: `NightRacer.exe --physics-test <name[,name]|all> --physics-report <dir> [--physics-hz 50|100] [--physics-data <dir>]`.
    // Loaded in the PhysicsTests scene (the Smoke scene redirects here). The scenery is procedural primitives; it is not the playground (RG-036).
    // A scenario is a state machine driven from the adapter's step observer (so every decision happens on a fixed step, independent of the render rate).
    public sealed class PhysicsTestRunner : MonoBehaviour
    {
        public GameObject carPrefab;

        public static readonly string[] AllScenarios = { "flat-dummy", "flat-testrig", "bump", "ramp", "barrier", "empty-contact", "teleport-reset", "negative", "alloc", "catchup", "plugin-settings" };
        // Not in "all" (needs the RG-022 test plugins installed, see tools/game-unity/run-plugin-tests.ps1): "plugin-exceptions".

        sealed class Run
        {
            public PhysReport rep;
            public GameObject car;
            public Rigidbody rb;
            public VehiclePhysicsAdapter ad;
            public IPhysicsPlugin plugin;
            public WrappedTestPlugin wrap;
            public HullContactCounter hull;
            public MeshCollider col;
            public bool done, timeout;
            public Action<StepInfo> logic;
            public long steps;
            public double ft0, ft1;
            public bool haveFt;
        }

        VehicleProfile profile;
        string reportDir;
        float dt;
        float g;
        readonly List<GameObject> scenery = new List<GameObject>();
        readonly List<Run> runs = new List<Run>();
        PhysicsMaterial zeroFriction;

        static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }

        static bool HasArg(string name) { return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0; }

        void Start()
        {
            if (!HasArg("--physics-test")) return;   // opened in the editor/player without arguments: nothing to run
            StartCoroutine(RunAll());
        }

        // ------------------------------------------------------------------ driver

        IEnumerator RunAll()
        {
            reportDir = Path.GetFullPath(Arg("--physics-report", "physics-reports"));
            Directory.CreateDirectory(reportDir);
            int hz = int.Parse(Arg("--physics-hz", "50"), System.Globalization.CultureInfo.InvariantCulture);
            Time.fixedDeltaTime = 1f / hz;
            dt = Time.fixedDeltaTime;
            g = -UPhysics.gravity.y;
            Time.captureDeltaTime = dt;   // exactly one fixed step per rendered frame, as fast as the machine allows (the catchup scenario turns this off)
            zeroFriction = new PhysicsMaterial("zero-friction")
            {
                staticFriction = 0f, dynamicFriction = 0f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum,
            };

            string dir = Arg("--physics-data", VehicleLoader.DefaultDir);
            VehicleLoadResult load = VehicleLoader.Load(dir);
            if (!load.Ok)
            {
                var refused = NewReport("data", hz);
                refused.status = "refused"; refused.exitCode = 2; refused.error = load.Error;
                Check(refused, "vehicle data accepted", false, load.Error);
                WriteReport(refused, "data");
                Application.Quit(2);
                yield break;
            }
            profile = load.Profile;

            string arg = Arg("--physics-test", "all");
            var names = new List<string>(arg == "all" ? AllScenarios : arg.Split(','));
            int worst = 0;
            var summary = new List<string>();
            foreach (string name in names)
            {
                PhysReport rep = NewReport(name, hz);
                IEnumerator it = Scenario(name, rep);
                while (true)
                {
                    bool more;
                    try { more = it != null && it.MoveNext(); }
                    catch (Exception e)
                    {
                        rep.error = e.GetType().Name + ": " + e.Message;
                        Check(rep, "scenario ran without exception", false, e.ToString());
                        break;
                    }
                    if (!more) break;
                    yield return it.Current;
                }
                Cleanup();
                yield return null;
                yield return null;
                Finish(rep);
                WriteReport(rep, name);
                worst = Mathf.Max(worst, rep.exitCode);
                summary.Add(name + " " + rep.status);
                Debug.Log("[NightRacer] physics test " + name + " @" + hz + " Hz: " + rep.status);
            }
            Debug.Log("[NightRacer] physics tests: " + string.Join(", ", summary) + " -> exit " + worst);
            Application.Quit(worst);
        }

        IEnumerator Scenario(string name, PhysReport rep)
        {
            switch (name)
            {
                case "flat-dummy": return FlatDummy(rep);
                case "flat-testrig": return FlatTestRig(rep);
                case "bump": return Bump(rep);
                case "ramp": return Ramp(rep);
                case "barrier": return Barrier(rep);
                case "empty-contact": return EmptyContact(rep);
                case "teleport-reset": return TeleportReset(rep);
                case "negative": return Negative(rep);
                case "alloc": return Alloc(rep);
                case "catchup": return Catchup(rep);
                case "plugin-settings": return PluginSettings(rep);
                case "plugin-exceptions": return PluginExceptions(rep);
                default:
                    Check(rep, "known scenario", false, name);
                    return null;
            }
        }

        PhysReport NewReport(string name, int hz)
        {
            var r = new PhysReport
            {
                scenario = name, hz = hz, fixedDt = Time.fixedDeltaTime, maximumDeltaTime = Time.maximumDeltaTime, timeScale = Time.timeScale,
                unityVersion = Application.unityVersion, platform = Application.platform.ToString(),
                sdkAssembly = typeof(VehicleSpec).Assembly.GetName().ToString(),
                plugins = FixturePlugins.Describe(FixturePlugins.Dummy, FixturePlugins.TestRig),   // RG-022: loaded from Plugins/Physics, not compiled in
                interpolation = RigidbodyInterpolation.Interpolate.ToString(),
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

        void Finish(PhysReport rep)
        {
            if (rep.exitCode == 2) return;
            bool all = rep.checks.Count > 0;
            foreach (PhysCheck c in rep.checks) all &= c.pass;
            rep.status = all ? "pass" : "fail";
            rep.exitCode = all ? 0 : 1;
        }

        void WriteReport(PhysReport rep, string name)
        {
            string path = Path.Combine(reportDir, name + "-" + (int)rep.hz + "hz.json");
            try { File.WriteAllText(path, JsonUtility.ToJson(rep, true)); }
            catch (Exception e) { Debug.LogError("[NightRacer] cannot write physics report: " + e.Message); rep.exitCode = 3; }
        }

        static void Check(PhysReport r, string name, bool pass, string detail)
        {
            r.checks.Add(new PhysCheck { name = name, pass = pass, detail = detail });
        }

        static void Metric(PhysReport r, string name, double value, string unit = "")
        {
            r.metrics.Add(new PhysMetric { name = name, value = value, unit = unit });
        }

        static string F(double v) { return v.ToString("G6", System.Globalization.CultureInfo.InvariantCulture); }

        int Steps(float seconds) { return Mathf.RoundToInt(seconds / dt); }

        // ------------------------------------------------------------------ scenery and cars

        GameObject Box(string name, Vector3 center, Vector3 size, Quaternion rot, PhysicsMaterial mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<MeshRenderer>());
            go.transform.SetPositionAndRotation(center, rot);
            go.transform.localScale = size;
            if (mat != null) go.GetComponent<Collider>().sharedMaterial = mat;
            scenery.Add(go);
            return go;
        }

        // flat ground, top face at y = 0, 60 m wide, z from -200 to +200
        void Ground(bool zeroFrictionMaterial)
        {
            Box("Ground", new Vector3(0f, -0.5f, 0f), new Vector3(60f, 1f, 400f), Quaternion.identity, zeroFrictionMaterial ? zeroFriction : null);
            UPhysics.SyncTransforms();
        }

        float HullRestY()
        {
            Transform t = carPrefab.transform.Find(profile.Dto.model.colliderNode);
            return -(t.localPosition.y + t.GetComponent<MeshCollider>().sharedMesh.bounds.min.y);
        }

        float HullFrontZ()
        {
            Transform t = carPrefab.transform.Find(profile.Dto.model.colliderNode);
            return t.localPosition.z + t.GetComponent<MeshCollider>().sharedMesh.bounds.max.z;
        }

        float StaticY() { return -FixturePlugins.TestRigStaticCompressionM(g); }   // body origin height when the wheels carry the car on flat ground

        Run Spawn(PhysReport rep, IPhysicsPlugin plugin, Vector3 pos, Quaternion rot, Vector3 velocity, bool zeroFrictionHull)
        {
            var r = new Run { rep = rep };
            r.car = Instantiate(carPrefab, pos, rot);
            r.car.name = "car-" + plugin.Info.Name;
            r.rb = r.car.GetComponent<Rigidbody>();
            r.col = r.car.transform.Find(profile.Dto.model.colliderNode).GetComponent<MeshCollider>();
            r.col.convex = true;
            if (zeroFrictionHull) r.col.sharedMaterial = zeroFriction;
            r.hull = r.car.AddComponent<HullContactCounter>();
            r.ad = r.car.AddComponent<VehiclePhysicsAdapter>();
            r.plugin = plugin;
            r.wrap = plugin as WrappedTestPlugin;
            r.rb.linearVelocity = velocity;
            r.ad.Configure(profile.Spec, plugin);
            r.ad.StepObserver = s => Observe(r, s);
            runs.Add(r);
            return r;
        }

        static bool IsFinite(Vector3 v) { return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z); }

        void Observe(Run r, StepInfo s)
        {
            if (r.done) { r.ad.StepObserver = null; return; }
            PhysReport p = r.rep;
            r.steps++;
            p.stepsAll++;
            double ft = Time.fixedTimeAsDouble;
            if (!r.haveFt) { r.ft0 = ft; r.haveFt = true; }
            r.ft1 = ft;
            p.dtMin = Mathf.Min(p.dtMin, s.Dt);
            p.dtMax = Mathf.Max(p.dtMax, s.Dt);
            bool fin = IsFinite(s.Position) && IsFinite(s.LinearVelocityWorld) && IsFinite(s.AngularVelocityWorld)
                       && float.IsFinite(s.Rotation.x) && float.IsFinite(s.Rotation.y) && float.IsFinite(s.Rotation.z) && float.IsFinite(s.Rotation.w);
            if (!fin) p.allFinite = false;
            else
            {
                p.positionMin = Vector3.Min(p.positionMin, s.Position); p.positionMax = Vector3.Max(p.positionMax, s.Position);
                p.velocityMin = Vector3.Min(p.velocityMin, s.LinearVelocityWorld); p.velocityMax = Vector3.Max(p.velocityMax, s.LinearVelocityWorld);
                p.angularVelocityMaxAbs = Mathf.Max(p.angularVelocityMaxAbs, s.AngularVelocityWorld.magnitude);
                p.positionFinal = s.Position; p.velocityFinal = s.LinearVelocityWorld;
            }
            r.logic?.Invoke(s);
        }

        IEnumerator WaitDone(Run r, float realSeconds = 240f)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!r.done)
            {
                if (Time.realtimeSinceStartup - t0 > realSeconds) { r.timeout = true; break; }
                yield return null;
            }
        }

        // adds the adapter counters of a finished run to the report and checks the step bookkeeping
        void EndRun(Run r, string label = "")
        {
            PhysReport p = r.rep;
            AdapterStats a = r.ad.Stats;
            p.fixedSteps += (int)a.FixedSteps;
            p.simulatedSeconds += (float)(a.FixedSteps * dt);
            p.maxStepsPerFrame = Mathf.Max(p.maxStepsPerFrame, a.MaxStepsPerFrame);
            p.rejected.invalidDt += a.RejectedByStatus[(int)PhysicsStatus.InvalidDt];
            p.rejected.nonFiniteState += a.RejectedByStatus[(int)PhysicsStatus.NonFiniteState];
            p.rejected.nonFiniteContact += a.RejectedByStatus[(int)PhysicsStatus.NonFiniteContact];
            p.rejected.contactCountMismatch += a.RejectedByStatus[(int)PhysicsStatus.ContactCountMismatch];
            p.rejected.pluginOutputNonFinite += a.RejectedByStatus[(int)PhysicsStatus.PluginOutputNonFinite];
            p.rejected.pluginOutputOutOfRange += a.RejectedByStatus[(int)PhysicsStatus.PluginOutputOutOfRange];
            p.rejectedTotal += (int)a.RejectedSteps;
            p.autoResets += a.AutoResets;
            p.airborneWheelForcesZeroed += (int)a.ZeroedAirborneWheelForces;
            p.stepsWithoutAnyContact += (int)a.StepsWithoutAnyContact;
            p.teleports += a.Teleports;
            p.driverInputSanitized += (int)a.DriverInputSanitized;
            p.faultedSteps += (int)a.FaultedSteps;
            p.faultedAtEnd = a.Faulted;
            p.allocatedBytesInAdapterSteps += a.AllocatedBytesInStep;
            p.stepsPerSimSecond = p.simulatedSeconds > 0f ? p.fixedSteps / p.simulatedSeconds : 0f;

            string prefix = label.Length > 0 ? label + ": " : "";
            double elapsed = r.ft1 - r.ft0;
            bool stepsOk = r.steps > 1 && Math.Abs((r.steps - 1) * (double)dt - elapsed) <= 0.5 * dt;
            Check(p, prefix + "fixed step count matches elapsed fixed time (steps per second = 1/dt)", stepsOk,
                r.steps + " steps, fixed time " + F(elapsed) + " s, dt " + F(dt) + " -> " + F(elapsed > 0 ? (r.steps - 1) / elapsed : 0) + " steps/s vs " + F(1.0 / dt));
            Check(p, prefix + "plugin always called with dt = fixedDeltaTime", Math.Abs(p.dtMin - dt) < 1e-7f && Math.Abs(p.dtMax - dt) < 1e-7f, "dt min " + F(p.dtMin) + " max " + F(p.dtMax));
            Check(p, prefix + "run completed (no timeout)", !r.timeout, "");
        }

        void Cleanup()
        {
            foreach (Run r in runs) if (r.car != null) Destroy(r.car);
            foreach (GameObject s in scenery) if (s != null) Destroy(s);
            runs.Clear();
            scenery.Clear();
            Time.captureDeltaTime = dt;
        }

        // ------------------------------------------------------------------ helpers for scenario maths

        static Vector3 PointVel(StepInfo s, Vector3 p) { return s.LinearVelocityWorld + Vector3.Cross(s.AngularVelocityWorld, p - s.CenterOfMassWorld); }

        // kinetic (linear + rotational) + gravitational potential energy of the body, J
        double Energy(StepInfo s)
        {
            VehicleSpec sp = profile.Spec;
            Vec3 w = s.State.AngularVelocityBody, I = sp.InertiaDiagonalKgM2;
            double ke = 0.5 * sp.MassKg * s.LinearVelocityWorld.sqrMagnitude;
            double kr = 0.5 * (I.X * w.X * w.X + I.Y * w.Y * w.Y + I.Z * w.Z * w.Z);
            return ke + kr + sp.MassKg * g * s.CenterOfMassWorld.y;
        }

        // energy stored in the TestRig springs and bump stops (unilateral springs: no energy when extended beyond the free length), J
        double SpringEnergy(StepInfo s, float k)
        {
            double e = 0;
            for (int i = 0; i < s.Contacts.Length; i++)
            {
                if (!s.Contacts[i].InContact) continue;
                double x = profile.Spec.Wheels[i].SuspensionRestLengthM - s.Contacts[i].SuspensionLengthM;
                if (x > 0) e += 0.5 * k * x * x;
                double b = FixturePlugins.TestRigBumpStopStartM - s.Contacts[i].SuspensionLengthM;
                if (b > 0) e += 0.5 * FixturePlugins.TestRigBumpStopStiffnessFactor * k * b * b;
            }
            return e;
        }

        static float ForwardSpeed(StepInfo s) { return s.State.LinearVelocityBody.Z; }

        // ------------------------------------------------------------------ 1. flat plane, Dummy: no wrong energy

        IEnumerator FlatDummy(PhysReport rep)
        {
            Ground(true);
            var plugin = FixturePlugins.Create(FixturePlugins.Dummy);
            float restY = HullRestY();
            Run r = Spawn(rep, plugin, new Vector3(0f, restY + 0.002f, 0f), Quaternion.identity, Vector3.zero, true);
            int nRest = Steps(2f), nDrive = Steps(5f), nCoast = Steps(5f), total = nRest + nDrive + nCoast, nSec = Steps(1f);
            VehicleSpec sp = profile.Spec;

            double e0 = 0, e1 = 0, work = 0, v0 = 0, v1 = 0, vc1 = 0, pitchSum = 0, armSum = 0, maxRestSpeed = 0;
            int pitchN = 0;
            Vector3 pRest0 = Vector3.zero, pRest1 = Vector3.zero;
            int n = sp.Wheels.Length;
            var prevPts = new Vector3[n]; var prevF = new Vector3[n]; var prevV = new Vector3[n];
            bool havePrev = false;

            r.logic = s =>
            {
                long k = s.Step;
                if (havePrev)   // work of the previous step: sum F . (average of the point velocity before and after the step)
                {
                    double w = 0;
                    for (int i = 0; i < n; i++) w += Vector3.Dot(prevF[i], 0.5f * (prevV[i] + PointVel(s, prevPts[i]))) * s.Dt;
                    if (k - 1 >= nRest && k - 1 < nRest + nDrive) work += w;
                }
                for (int i = 0; i < n; i++) { prevPts[i] = s.WorldPoints[i]; prevF[i] = s.WorldForces[i]; prevV[i] = PointVel(s, s.WorldPoints[i]); }
                havePrev = true;

                if (k == nRest - nSec) pRest0 = s.Position;
                if (k > nRest - nSec && k <= nRest) maxRestSpeed = Math.Max(maxRestSpeed, s.LinearVelocityWorld.magnitude);
                if (k == nRest) { pRest1 = s.Position; e0 = Energy(s); v0 = ForwardSpeed(s); }
                if (k >= nRest && k < nRest + nDrive)   // pitch moment of the forces applied below the centre of mass
                {
                    Vector3 tq = Vector3.zero, mean = Vector3.zero;
                    for (int i = 0; i < n; i++) { tq += Vector3.Cross(s.WorldPoints[i] - s.CenterOfMassWorld, s.WorldForces[i]); mean += s.WorldPoints[i]; }
                    pitchSum += (Quaternion.Inverse(s.Rotation) * tq).x;
                    armSum += s.CenterOfMassWorld.y - mean.y / n;
                    pitchN++;
                }
                if (k == nRest + nDrive) { e1 = Energy(s); v1 = ForwardSpeed(s); }
                if (k == total) { vc1 = ForwardSpeed(s); r.done = true; return; }

                long next = k + 1;   // input of the next step
                r.ad.Input = new DriverInput { Throttle = (next >= nRest && next < nRest + nDrive) ? 1f : 0f };
            };

            yield return WaitDone(r);
            EndRun(r);

            double a = (v1 - v0) / (nDrive * (double)dt), aExpected = FixturePlugins.DummyDriveForceN / sp.MassKg;
            double dE = e1 - e0, rel = Math.Abs(dE) > 0 ? Math.Abs(work - dE) / Math.Abs(dE) : double.NaN;
            double vc0 = v1;
            double pitchMean = pitchN > 0 ? pitchSum / pitchN : 0, arm = pitchN > 0 ? armSum / pitchN : 0;
            double pitchExpected = FixturePlugins.DummyDriveForceN * arm;
            Metric(rep, "acceleration_measured", a, "m/s^2"); Metric(rep, "acceleration_expected", aExpected, "m/s^2");
            Metric(rep, "speed_after_throttle", v1, "m/s"); Metric(rep, "speed_end_of_coast", vc1, "m/s");
            Metric(rep, "work_of_applied_forces", work, "J"); Metric(rep, "energy_change", dE, "J"); Metric(rep, "work_vs_energy_relative_error", rel);
            Metric(rep, "rest_drift_distance", (pRest1 - pRest0).magnitude, "m"); Metric(rep, "rest_max_speed", maxRestSpeed, "m/s");
            Metric(rep, "pitch_moment_mean", pitchMean, "N*m"); Metric(rep, "pitch_moment_expected_F_times_arm", pitchExpected, "N*m"); Metric(rep, "force_arm_below_com", arm, "m");

            Check(rep, "acceleration = 1000 N / 1200 kg within 1 %", Math.Abs(a - aExpected) <= 0.01 * aExpected, F(a) + " vs " + F(aExpected) + " m/s^2");
            Check(rep, "work of the applied forces equals the energy change within 1 % (tolerance: the 1 % of the ticket; semi-implicit Euler is exact for constant force, the margin covers contact-solver and rotation terms)",
                rel <= 0.01, "work " + F(work) + " J, dE " + F(dE) + " J, error " + F(rel * 100) + " %");
            Check(rep, "throttle 0: no speed gain (|change over 5 s| <= 0.5 % of the speed)", Math.Abs(vc1 - vc0) <= 0.005 * Math.Abs(vc0), F(vc0) + " -> " + F(vc1) + " m/s");
            Check(rep, "no input at rest: no drift (< 1 mm over the last second, speed < 5 mm/s)", (pRest1 - pRest0).magnitude < 0.001f && maxRestSpeed < 0.005, F((pRest1 - pRest0).magnitude * 1000) + " mm, max speed " + F(maxRestSpeed));
            Check(rep, "pitch moment equals the drive force times the arm below the centre of mass (2 %)", Math.Abs(pitchMean) > 0 && Math.Abs(Math.Abs(pitchMean) - Math.Abs(pitchExpected)) <= 0.02 * Math.Abs(pitchExpected),
                "mean " + F(pitchMean) + " N*m vs " + F(pitchExpected) + " (arm " + F(arm) + " m)");
            Check(rep, "all values finite", rep.allFinite, "");
            Check(rep, "no step rejected", rep.rejectedTotal == 0, rep.rejectedTotal + " rejected");
        }

        // ------------------------------------------------------------------ 2. flat plane, TestRig: wheels carry the car

        IEnumerator FlatTestRig(PhysReport rep)
        {
            Ground(false);
            var plugin = FixturePlugins.Create(FixturePlugins.TestRig);
            float eqY = StaticY();
            Run r = Spawn(rep, plugin, new Vector3(0f, eqY + 0.10f, 0f), Quaternion.identity, Vector3.zero, false);
            float k = FixturePlugins.InstanceFloat(plugin, "SpringStiffnessNPerM");
            int nSettle = Steps(5f), nDrive = Steps(4f), nBrakeMax = Steps(8f), nHold = Steps(1f);
            var ys = new List<float>(nSettle + 8);
            var energies = new List<double>(nSettle + 8);
            double driveEnd = 0, v0 = 0, vMaxDrive = 0, minV = 0, brakeStopStep = -1;
            Vector3 pStartDrive = Vector3.zero, pStartBrake = Vector3.zero, pStop = Vector3.zero;
            float yawMax = 0f, pitchMax = 0f, hullStayAtSettle = 0;
            long brakeStart = nSettle + nDrive;
            long stopHoldUntil = -1;

            r.logic = s =>
            {
                long i = s.Step;
                if (i < nSettle) { ys.Add(s.State.PositionWorld.Y); energies.Add(Energy(s) + SpringEnergy(s, k)); }
                if (i == nSettle) { hullStayAtSettle = r.hull.StayCount + r.hull.EnterCount; }
                if (i == nSettle) { pStartDrive = s.Position; }
                float yaw = Mathf.Abs(Mathf.DeltaAngle(0f, s.Rotation.eulerAngles.y)), pitch = Mathf.Abs(Mathf.DeltaAngle(0f, s.Rotation.eulerAngles.x));
                yawMax = Mathf.Max(yawMax, yaw); pitchMax = Mathf.Max(pitchMax, pitch);
                if (i >= nSettle && i < brakeStart) { vMaxDrive = Math.Max(vMaxDrive, ForwardSpeed(s)); }
                if (i == brakeStart) { driveEnd = ForwardSpeed(s); pStartBrake = s.Position; }
                if (i >= brakeStart) minV = Math.Min(minV, ForwardSpeed(s));
                if (i > brakeStart && brakeStopStep < 0 && ForwardSpeed(s) < 0.05f) { brakeStopStep = i; pStop = s.Position; stopHoldUntil = i + nHold; }
                if (i == 0) v0 = ForwardSpeed(s);
                if ((stopHoldUntil >= 0 && i >= stopHoldUntil) || i >= brakeStart + nBrakeMax) { r.done = true; return; }

                long next = i + 1;
                r.ad.Input = new DriverInput
                {
                    Throttle = (next >= nSettle && next < brakeStart) ? 0.5f : 0f,
                    Brake = (next >= brakeStart) ? 1f : 0f,
                };
            };

            yield return WaitDone(r);
            EndRun(r);

            // settle analysis: bounce extrema around the final ride height must shrink monotonically; no energy injection
            int tailN = Steps(1f);
            double yFinal = 0; for (int i = ys.Count - tailN; i < ys.Count; i++) yFinal += ys[i]; yFinal /= tailN;
            var amps = new List<double>();
            for (int i = 1; i < ys.Count - 1; i++)
                if ((ys[i] > ys[i - 1] && ys[i] >= ys[i + 1]) || (ys[i] < ys[i - 1] && ys[i] <= ys[i + 1])) amps.Add(Math.Abs(ys[i] - yFinal));
            bool monotone = amps.Count >= 2, anyAbove = false;
            for (int i = 1; i < amps.Count; i++) { if (amps[i] > amps[i - 1] + 1e-4) monotone = false; if (amps[i - 1] > 0.002) anyAbove = true; }
            double eMax = double.MinValue; for (int i = 0; i < energies.Count; i++) eMax = Math.Max(eMax, energies[i]);
            double e0 = energies[0], eEnd = energies[energies.Count - 1];
            int win = Steps(0.5f);
            double prevWinMax = double.MaxValue, worstRise = double.MinValue;
            for (int w = 0; w + win <= energies.Count; w += win)
            {
                double m = double.MinValue; for (int i = w; i < w + win; i++) m = Math.Max(m, energies[i]);
                if (prevWinMax != double.MaxValue) worstRise = Math.Max(worstRise, m - prevWinMax);
                prevWinMax = m;
            }
            double stopDistance = (pStop - pStartBrake).magnitude, expectedStop = driveEnd * driveEnd / (2.0 * g);
            Metric(rep, "ride_height_final", yFinal, "m"); Metric(rep, "ride_height_expected_g_over_omega_sq", eqY, "m"); Metric(rep, "start_height_above_equilibrium", 0.10, "m");
            Metric(rep, "bounce_extrema_count", amps.Count); Metric(rep, "bounce_first_amplitude", amps.Count > 0 ? amps[0] : 0, "m");
            Metric(rep, "energy_initial", e0, "J"); Metric(rep, "energy_max", eMax, "J"); Metric(rep, "energy_end_of_settle", eEnd, "J"); Metric(rep, "energy_worst_rise_between_0.5s_windows", worstRise, "J");
            Metric(rep, "speed_after_drive", driveEnd, "m/s"); Metric(rep, "speed_expected_after_drive", 0.5 * 0.5 * g * nDrive * dt, "m/s");
            Metric(rep, "stop_step_after_brake_start", brakeStopStep < 0 ? -1 : brakeStopStep - brakeStart); Metric(rep, "stop_distance", stopDistance, "m"); Metric(rep, "stop_distance_at_1g", expectedStop, "m");
            Metric(rep, "min_forward_speed_during_brake", minV, "m/s"); Metric(rep, "lateral_drift_max", Math.Max(Math.Abs(rep.positionMin.x), Math.Abs(rep.positionMax.x)), "m");
            Metric(rep, "yaw_max_deg", yawMax, "deg"); Metric(rep, "pitch_max_deg", pitchMax, "deg");
            Metric(rep, "hull_collisions", r.hull.EnterCount + r.hull.StayCount);

            Check(rep, "settles to the equilibrium ride height g/(2*pi*f)^2 (+-15 mm: static load shares differ by the centre-of-mass offset)", Math.Abs(yFinal - eqY) <= 0.015, F(yFinal) + " vs " + F(eqY));
            Check(rep, "bounce decays monotonically (every extremum smaller than the previous)", monotone && anyAbove, amps.Count + " extrema, first " + F(amps.Count > 0 ? amps[0] : 0));
            Check(rep, "no energy injection: total energy never exceeds its start (+5 J) and never rises between 0.5 s windows (+5 J)", eMax <= e0 + 5.0 && worstRise <= 5.0, "max " + F(eMax) + " vs start " + F(e0) + ", worst window rise " + F(worstRise));
            Check(rep, "energy decays: the end of the settle is below the start", eEnd < e0, F(e0) + " -> " + F(eEnd) + " J");
            Check(rep, "the hull never touches the ground (wheels carry the car)", r.hull.EnterCount + r.hull.StayCount == 0, "hull collisions " + (r.hull.EnterCount + r.hull.StayCount));
            Check(rep, "accelerates: speed after 4 s at half throttle is 0.25*g*4 s within 0.5 m/s", Math.Abs(driveEnd - 0.25 * g * nDrive * dt) <= 0.5, F(driveEnd) + " m/s");
            Check(rep, "brakes to a standstill (< 0.05 m/s) within the limit", brakeStopStep >= 0, "stopped after " + F(brakeStopStep < 0 ? -1 : (brakeStopStep - brakeStart) * dt) + " s");
            Check(rep, "braking never reverses the car (min forward speed > -0.1 m/s)", minV > -0.1, F(minV));
            Check(rep, "stopping distance between 0.9x and 1.8x of the 1 g distance (traction-capped brake)", stopDistance >= 0.9 * expectedStop && stopDistance <= 1.8 * expectedStop, F(stopDistance) + " m vs " + F(expectedStop));
            Check(rep, "drives straight: lateral drift < 0.1 m, yaw < 1 deg", Math.Max(Math.Abs(rep.positionMin.x), Math.Abs(rep.positionMax.x)) < 0.1 && yawMax < 1f, "yaw " + F(yawMax));
            Check(rep, "all values finite", rep.allFinite, "");
            Check(rep, "no step rejected", rep.rejectedTotal == 0, rep.rejectedTotal + " rejected");
        }

        // ------------------------------------------------------------------ 3. bump and ramp, TestRig

        class Air { public int policyViolations; public long steps, longest, cur, landingStep = -1; public double landingVy, ballisticAccDev, ballisticAngDev; public float minLen = 9f, maxForce; public int hullAtLanding; }

        void TrackWheels(StepInfo s, ref float minLen, ref float maxLen, ref float maxWheelForce)
        {
            for (int i = 0; i < s.Contacts.Length; i++)
            {
                if (s.Contacts[i].InContact) minLen = Mathf.Min(minLen, s.Contacts[i].SuspensionLengthM);
                maxLen = Mathf.Max(maxLen, s.Contacts[i].SuspensionLengthM);
                maxWheelForce = Mathf.Max(maxWheelForce, new Vector3(s.WheelForces[i].ForceBody.X, s.WheelForces[i].ForceBody.Y, s.WheelForces[i].ForceBody.Z).magnitude);
            }
        }

        IEnumerator Bump(PhysReport rep)
        {
            const float bumpHeight = 0.08f;
            Ground(false);
            var cyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);   // diameter 0.5 m, 6 m long along X; the top sticks out bumpHeight above the ground
            cyl.name = "Bump"; Destroy(cyl.GetComponent<MeshRenderer>());
            cyl.transform.SetPositionAndRotation(new Vector3(0f, bumpHeight - 0.25f, 0f), Quaternion.Euler(0f, 0f, 90f));
            cyl.transform.localScale = new Vector3(0.5f, 3f, 0.5f);
            scenery.Add(cyl);
            UPhysics.SyncTransforms();

            var plugin = FixturePlugins.Create(FixturePlugins.TestRig);
            float eqY = StaticY(), speed = 8f;
            Run r = Spawn(rep, plugin, new Vector3(0f, eqY, -12f), Quaternion.identity, new Vector3(0f, 0f, speed), false);
            int total = Steps(3.5f);
            float minLen = 9f, maxLen = 0f, maxF = 0f, comMin = float.MaxValue, comMax = float.MinValue, hullMinY = float.MaxValue;
            double lastSpeed = 0;
            r.logic = s =>
            {
                TrackWheels(s, ref minLen, ref maxLen, ref maxF);
                if (s.Position.z > -6f && s.Position.z < 7f) { comMin = Mathf.Min(comMin, s.CenterOfMassWorld.y); comMax = Mathf.Max(comMax, s.CenterOfMassWorld.y); }
                hullMinY = Mathf.Min(hullMinY, r.col.bounds.min.y);
                lastSpeed = ForwardSpeed(s);
                if (s.Step >= total) r.done = true;
            };
            yield return WaitDone(r);
            EndRun(r);

            float comStart = eqY + profile.Spec.CenterOfMassBody.Y;
            float excursion = Mathf.Max(comMax - comStart, comStart - comMin);
            float staticLen = profile.Spec.Wheels[0].SuspensionRestLengthM - FixturePlugins.TestRigStaticCompressionM(g);
            Metric(rep, "bump_height", bumpHeight, "m"); Metric(rep, "speed_start", speed, "m/s"); Metric(rep, "speed_end", lastSpeed, "m/s");
            Metric(rep, "suspension_length_min", minLen, "m"); Metric(rep, "suspension_length_max", maxLen, "m"); Metric(rep, "suspension_length_static", staticLen, "m");
            Metric(rep, "com_height_excursion_near_bump", excursion, "m"); Metric(rep, "wheel_force_max", maxF, "N");
            Metric(rep, "hull_min_world_y", hullMinY, "m"); Metric(rep, "hull_collisions", r.hull.EnterCount + r.hull.StayCount);
            Check(rep, "the bump is felt: suspension compressed at least 20 mm beyond the static length", staticLen - minLen >= 0.02f, F(staticLen - minLen) + " m beyond static");
            Check(rep, "suspension stays inside its travel (no bottoming below 0 and wheel never lost contact on a " + bumpHeight * 100 + " cm bump)", minLen > 0.001f && maxLen < profile.Spec.Wheels[0].SuspensionRestLengthM + profile.Spec.Wheels[0].SuspensionTravelM - 0.001f, F(minLen) + " .. " + F(maxLen));
            Check(rep, "body excursion is finite and below the bump height + 40 mm", excursion > 0.001f && excursion < bumpHeight + 0.04f, F(excursion) + " m");
            Check(rep, "no tunnelling: the hull stays above the ground (min world y > -0.02 m) and never collides", hullMinY > -0.02f && r.hull.EnterCount + r.hull.StayCount == 0, "min " + F(hullMinY));
            Check(rep, "the car crossed the bump (z > 10 m)", rep.positionMax.z > 10f, F(rep.positionMax.z));
            Check(rep, "all values finite", rep.allFinite, "");
            Check(rep, "no step rejected", rep.rejectedTotal == 0, rep.rejectedTotal + " rejected");
        }

        IEnumerator Ramp(PhysReport rep)
        {
            const float rise = 0.5f, angleDeg = 7f, speed = 15f;
            Ground(false);
            float theta = angleDeg * Mathf.Deg2Rad;
            float run = rise / Mathf.Tan(theta), slope = rise / Mathf.Sin(theta), thick = 0.4f;
            Quaternion rot = Quaternion.Euler(-angleDeg, 0f, 0f);   // +Z rises
            Vector3 n = rot * Vector3.up;
            Vector3 topMid = new Vector3(0f, rise * 0.5f, run * 0.5f);
            Box("Ramp", topMid - n * (thick * 0.5f), new Vector3(8f, thick, slope), rot, null);
            UPhysics.SyncTransforms();

            var plugin = FixturePlugins.Create(FixturePlugins.TestRig);
            float eqY = StaticY();
            Run r = Spawn(rep, plugin, new Vector3(0f, eqY, -20f), Quaternion.identity, new Vector3(0f, 0f, speed), false);
            int total = Steps(5f);
            var air = new Air();
            float minLen = 9f, maxLen = 0f, maxF = 0f, hullMinY = float.MaxValue, comMax = float.MinValue;
            int hullBeforeLanding = 0;
            Vector3 prevV = Vector3.zero, prevW = Vector3.zero; bool prevAir = false, havePrev = false;
            bool wasAir = false;
            r.logic = s =>
            {
                bool inAir = s.WheelsInContact == 0;
                TrackWheels(s, ref minLen, ref maxLen, ref maxF);
                hullMinY = Mathf.Min(hullMinY, r.col.bounds.min.y);
                comMax = Mathf.Max(comMax, s.CenterOfMassWorld.y);
                if (havePrev && prevAir)   // the previous step had no wheel in contact -> no plugin force: the velocity change is gravity alone
                {
                    Vector3 acc = (s.LinearVelocityWorld - prevV) / s.Dt - new Vector3(0f, -g, 0f);
                    air.ballisticAccDev = Math.Max(air.ballisticAccDev, acc.magnitude);
                    air.ballisticAngDev = Math.Max(air.ballisticAngDev, (s.AngularVelocityWorld - prevW).magnitude);
                }
                if (inAir)
                {
                    air.steps++; air.cur++; air.longest = Math.Max(air.longest, air.cur); wasAir = true;
                    hullBeforeLanding = r.hull.EnterCount + r.hull.StayCount;
                    for (int i = 0; i < s.Contacts.Length; i++) if (s.Contacts[i].InContact || s.WorldForces[i].sqrMagnitude != 0f) air.policyViolations++;
                }
                else
                {
                    if (wasAir && air.cur >= 3 && air.landingStep < 0) { air.landingStep = s.Step; air.landingVy = s.LinearVelocityWorld.y; air.hullAtLanding = r.hull.EnterCount + r.hull.StayCount; }
                    air.cur = 0;
                }
                prevV = s.LinearVelocityWorld; prevW = s.AngularVelocityWorld; prevAir = inAir; havePrev = true;
                if (s.Step >= total) r.done = true;
            };
            yield return WaitDone(r);
            EndRun(r);

            int hullTotal = r.hull.EnterCount + r.hull.StayCount;
            Metric(rep, "ramp_rise", rise, "m"); Metric(rep, "ramp_angle", angleDeg, "deg"); Metric(rep, "speed_start", speed, "m/s");
            Metric(rep, "airborne_steps_all_wheels_out_of_contact", air.steps); Metric(rep, "airborne_longest_run_steps", air.longest); Metric(rep, "airborne_seconds_total", air.steps * dt, "s");
            Metric(rep, "ballistic_acceleration_deviation_max", air.ballisticAccDev, "m/s^2"); Metric(rep, "ballistic_angular_velocity_change_max", air.ballisticAngDev, "rad/s");
            Metric(rep, "landing_step", air.landingStep); Metric(rep, "landing_vertical_speed", air.landingVy, "m/s");
            Metric(rep, "suspension_length_min", minLen, "m"); Metric(rep, "suspension_length_max", maxLen, "m"); Metric(rep, "wheel_force_max", maxF, "N");
            Metric(rep, "com_height_max", comMax, "m"); Metric(rep, "hull_min_world_y", hullMinY, "m");
            Metric(rep, "hull_collisions_before_landing", hullBeforeLanding); Metric(rep, "hull_collisions_total", hullTotal);
            Check(rep, "the car leaves the ramp: at least 5 steps with all wheels out of contact", air.steps >= 5, air.steps + " steps");
            Check(rep, "airborne: every InContact is false and every applied wheel force is zero (policy)", air.steps > 0 && air.policyViolations == 0, air.policyViolations + " violations in " + air.steps + " steps");
            Check(rep, "airborne: motion is ballistic (acceleration = gravity within 0.05 m/s^2, no angular acceleration)", air.ballisticAccDev < 0.05 && air.ballisticAngDev < 1e-3, "acc dev " + F(air.ballisticAccDev) + ", ang dev " + F(air.ballisticAngDev));
            Check(rep, "the landing is recorded (wheels touch down again after the flight)", air.landingStep > 0, "step " + air.landingStep + ", vy " + F(air.landingVy));
            Check(rep, "no tunnelling: hull stays above the ground (min world y > -0.02 m)", hullMinY > -0.02f, F(hullMinY));
            Check(rep, "the car passed the ramp and kept going (z > 40 m)", rep.positionMax.z > 40f, F(rep.positionMax.z));
            Check(rep, "ride height after landing is back at the equilibrium (+-25 mm at the end)", Math.Abs(rep.positionFinal.y - eqY) <= 0.025f, F(rep.positionFinal.y) + " vs " + F(eqY));
            Check(rep, "all values finite", rep.allFinite, "");
            Check(rep, "no step rejected", rep.rejectedTotal == 0, rep.rejectedTotal + " rejected");
        }

        // ------------------------------------------------------------------ 4. collisions independent of the model

        IEnumerator Barrier(PhysReport rep)
        {
            var results = new Dictionary<string, double[]>();   // plugin -> impact speed, speed 0.6 s after, max z of the hull front, min z velocity
            foreach (string pluginName in new[] { "dummy", "testrig" })
            {
                bool dummy = pluginName == "dummy";
                Ground(dummy);   // the dummy has no suspension: the hull slides on a zero-friction ground
                float barrierZ = 18f, barrierThick = 1f;
                Box("Barrier", new Vector3(0f, 0.75f, barrierZ), new Vector3(8f, 1.5f, barrierThick), Quaternion.identity, null);
                UPhysics.SyncTransforms();
                float frontFace = barrierZ - barrierThick * 0.5f;
                float y = dummy ? HullRestY() + 0.002f : StaticY();
                IPhysicsPlugin plugin = FixturePlugins.Create(dummy ? FixturePlugins.Dummy : FixturePlugins.TestRig);
                Run r = Spawn(rep, plugin, new Vector3(0f, y, 0f), Quaternion.identity, new Vector3(0f, 0f, 10f), dummy);
                float hullFront = HullFrontZ();
                float impactSpeed = 0f, hullFrontMax = float.MinValue, zMin = 0f;
                long impactStep = -1; double vAfter = 0;
                int after = Steps(0.6f), total = Steps(4f);
                r.logic = s =>
                {
                    hullFrontMax = Mathf.Max(hullFrontMax, s.Position.z + hullFront);
                    if (impactStep < 0 && s.Position.z + hullFront >= frontFace - 0.05f) impactStep = s.Step;   // hull front within the contact offset of the barrier face
                    if (impactStep < 0) impactSpeed = s.LinearVelocityWorld.z;                                   // speed before the contact
                    if (impactStep >= 0 && s.Step == impactStep + after) vAfter = s.LinearVelocityWorld.z;
                    zMin = Mathf.Min(zMin, s.LinearVelocityWorld.z);
                    if (s.Step >= total) r.done = true;
                };
                yield return WaitDone(r);
                EndRun(r, pluginName);
                float penetration = hullFrontMax - frontFace;
                results[pluginName] = new[] { impactSpeed, vAfter, penetration, zMin, impactStep };
                string p = pluginName + "_";
                Metric(rep, p + "speed_before_impact", impactSpeed, "m/s"); Metric(rep, p + "speed_0.6s_after_impact", vAfter, "m/s");
                Metric(rep, p + "hull_front_penetration_max", penetration, "m"); Metric(rep, p + "min_forward_speed", zMin, "m/s"); Metric(rep, p + "impact_step", impactStep);
                Check(rep, pluginName + ": the hull hit the barrier and lost more than half its speed within 0.6 s", impactStep >= 0 && vAfter < 0.5 * impactSpeed, "impact step " + impactStep + ", " + F(impactSpeed) + " -> " + F(vAfter) + " m/s");
                Check(rep, pluginName + ": no pass-through (hull front never more than 0.15 m beyond the barrier face)", penetration <= 0.15f, F(penetration) + " m");
                Check(rep, pluginName + ": the barrier stops the car (|speed 0.6 s after impact| < 1.5 m/s)", Math.Abs(vAfter) < 1.5, F(vAfter) + " m/s");
                Check(rep, pluginName + ": all values finite", rep.allFinite, "");
                Cleanup();
                yield return null; yield return null;
                runs.Clear();
            }
            double[] d = results["dummy"], t = results["testrig"];
            Check(rep, "same impact speed with both plugins (within 3 %)", Math.Abs(d[0] - t[0]) <= 0.03 * Math.Max(d[0], t[0]), F(d[0]) + " vs " + F(t[0]) + " m/s");
            Check(rep, "comparable response: speed 0.6 s after the impact differs by less than 1.5 m/s", Math.Abs(d[1] - t[1]) < 1.5, F(d[1]) + " vs " + F(t[1]) + " m/s");
            Check(rep, "comparable penetration depth (difference < 0.1 m)", Math.Abs(d[2] - t[2]) < 0.1, F(d[2]) + " vs " + F(t[2]) + " m");
        }

        // ------------------------------------------------------------------ 5a. empty contact

        IEnumerator EmptyContact(PhysReport rep)
        {
            Ground(true);
            float h = 4f;
            // A: the default policy (zero the force of a wheel without contact)
            var plugin = FixturePlugins.Create(FixturePlugins.Dummy);
            Run r = Spawn(rep, plugin, new Vector3(0f, h, 0f), Quaternion.identity, Vector3.zero, true);
            r.ad.Input = new DriverInput { Throttle = 1f };
            int nA = Steps(0.6f);
            int allOut = 0, anyContact = 0; float vzA = 0, vyA = 0; double maxAccDev = 0; Vector3 prevV = Vector3.zero; bool havePrev = false; float maxForceApplied = 0f;
            r.logic = s =>
            {
                if (s.WheelsInContact == 0) allOut++; else anyContact++;
                for (int i = 0; i < s.WorldForces.Length; i++) maxForceApplied = Mathf.Max(maxForceApplied, s.WorldForces[i].magnitude);
                if (havePrev) maxAccDev = Math.Max(maxAccDev, ((s.LinearVelocityWorld - prevV) / s.Dt - new Vector3(0f, -g, 0f)).magnitude);
                prevV = s.LinearVelocityWorld; havePrev = true;
                if (s.Step >= nA) { vzA = s.LinearVelocityWorld.z; vyA = s.LinearVelocityWorld.y; r.done = true; }
            };
            yield return WaitDone(r);
            EndRun(r, "policy zero");
            long zeroed = r.ad.Stats.ZeroedAirborneWheelForces;
            Metric(rep, "policy_zero_steps_all_out", allOut); Metric(rep, "policy_zero_forward_speed", vzA, "m/s"); Metric(rep, "policy_zero_vertical_speed", vyA, "m/s");
            Metric(rep, "policy_zero_wheel_forces_zeroed", zeroed); Metric(rep, "policy_zero_max_applied_force", maxForceApplied, "N"); Metric(rep, "policy_zero_free_fall_deviation_max", maxAccDev, "m/s^2");
            Check(rep, "spawned in the air: all wheels out of contact in every step", allOut == nA + 1 && anyContact == 0, allOut + " steps out, " + anyContact + " with contact");
            Check(rep, "policy 'zero force without contact': the throttle gives no forward speed in the air (|vz| < 1 mm/s)", Math.Abs(vzA) < 0.001f, F(vzA) + " m/s");
            Check(rep, "policy: the Dummy's air drive force was zeroed by the adapter (counted)", zeroed >= nA * 2, zeroed + " forces zeroed");
            Check(rep, "policy: no force applied at all, free fall is exact (deviation < 0.02 m/s^2)", maxForceApplied == 0f && maxAccDev < 0.02, "max force " + F(maxForceApplied) + ", dev " + F(maxAccDev));
            Cleanup(); yield return null; yield return null; runs.Clear();

            // B: policy off, trusting the plugin: the Dummy pushes the car forward in the air
            Ground(true);
            Run r2 = Spawn(rep, FixturePlugins.Create(FixturePlugins.Dummy), new Vector3(0f, h, 0f), Quaternion.identity, Vector3.zero, true);
            r2.ad.ZeroForcesWithoutContact = false;
            r2.ad.Input = new DriverInput { Throttle = 1f };
            float vzB = 0;
            r2.logic = s => { if (s.Step >= nA) { vzB = s.LinearVelocityWorld.z; r2.done = true; } };
            yield return WaitDone(r2);
            EndRun(r2, "policy trust");
            Metric(rep, "policy_trust_forward_speed", vzB, "m/s"); Metric(rep, "policy_trust_expected_if_force_applied", nA * dt * FixturePlugins.DummyDriveForceN / profile.Spec.MassKg, "m/s");
            Check(rep, "documentation of the alternative: trusting the plugin would accelerate the car in the air (Dummy drive force)", vzB > 0.3f, F(vzB) + " m/s after " + F(nA * dt) + " s");
            Check(rep, "all values finite", rep.allFinite, "");
        }

        // ------------------------------------------------------------------ 5b. teleport reset

        IEnumerator TeleportReset(PhysReport rep)
        {
            Ground(false);
            var wrap = new WrappedTestPlugin(FixturePlugins.Create(FixturePlugins.TestRig));
            float eqY = StaticY();
            Run r = Spawn(rep, wrap, new Vector3(0f, eqY, 0f), Quaternion.identity, new Vector3(0f, 0f, 9f), false);
            int nDrive = Steps(1.5f), nObs = 5, nGap = Steps(1.0f);
            Vector3 tp1 = new Vector3(10f, eqY, -30f), tp2 = new Vector3(10f, eqY + 2f, -30f);
            Quaternion q1 = Quaternion.Euler(0f, 30f, 0f);
            long t1 = -1, t2 = -1;
            float speedBefore = 0f;
            var rs = new List<PhysSample>();
            float maxSpeedAfter1 = 0f, maxDy1 = 0f, y1 = 0f;
            int contacts1 = 0, contacts2 = 0; float vy2 = 0f;
            int resetCallsAfter1 = 0; VehicleState reset1 = default;
            float transformErr = -1f;
            bool tpCheckPending = false;

            r.logic = s =>
            {
                long k = s.Step;
                if (t1 < 0 && k == nDrive)   // teleport 1: to the equilibrium pose at another place and heading, at rest
                {
                    speedBefore = s.LinearVelocityWorld.magnitude;
                    r.ad.RequestTeleport(tp1, q1, Vector3.zero, Vector3.zero);
                    t1 = k + 1;
                    return;
                }
                if (t1 >= 0 && k >= t1 && k < t1 + nObs)
                {
                    int o = (int)(k - t1);
                    if (o == 0) { y1 = s.Position.y; resetCallsAfter1 = wrap.ResetCalls; reset1 = wrap.LastReset; contacts1 = s.WheelsInContact; tpCheckPending = true; }
                    maxSpeedAfter1 = Mathf.Max(maxSpeedAfter1, s.LinearVelocityWorld.magnitude);
                    maxDy1 = Mathf.Max(maxDy1, Mathf.Abs(s.Position.y - y1));
                    float sumY = 0, meanLen = 0; for (int i = 0; i < s.WorldForces.Length; i++) { sumY += s.WorldForces[i].y; meanLen += s.Contacts[i].SuspensionLengthM; }
                    rs.Add(new PhysSample { label = "reset 1 (at rest on the ground)", step = o, position = s.Position, linearVelocity = s.LinearVelocityWorld, angularVelocity = s.AngularVelocityWorld,
                        wheelsInContact = s.WheelsInContact, meanSuspensionLengthM = meanLen / s.Contacts.Length, sumAppliedWheelForceY = sumY, status = s.Status.ToString() });
                }
                if (t1 >= 0 && t2 < 0 && k == t1 + nObs + nGap)   // teleport 2: 2 m up in the air -> the first step must see all four wheels out of contact
                {
                    r.ad.RequestTeleport(tp2, q1, Vector3.zero, Vector3.zero);
                    t2 = k + 1;
                    return;
                }
                if (t2 >= 0 && k >= t2 && k < t2 + nObs)
                {
                    int o = (int)(k - t2);
                    if (o == 0) contacts2 = s.WheelsInContact;
                    vy2 = s.LinearVelocityWorld.y;
                    float sumY = 0, meanLen = 0; for (int i = 0; i < s.WorldForces.Length; i++) { sumY += s.WorldForces[i].y; meanLen += s.Contacts[i].SuspensionLengthM; }
                    rs.Add(new PhysSample { label = "reset 2 (2 m above the ground)", step = o, position = s.Position, linearVelocity = s.LinearVelocityWorld, angularVelocity = s.AngularVelocityWorld,
                        wheelsInContact = s.WheelsInContact, meanSuspensionLengthM = meanLen / s.Contacts.Length, sumAppliedWheelForceY = sumY, status = s.Status.ToString() });
                }
                if (t2 >= 0 && k >= t2 + nObs + 2) { r.done = true; return; }
                r.ad.Input = new DriverInput { Throttle = k < nDrive ? 0.3f : 0f };
            };

            // the render transform must show the new pose at the first rendered frame after the reset (interpolation history cleared)
            while (!r.done && !r.timeout)
            {
                yield return null;
                if (tpCheckPending && transformErr < 0f && r.ad.Stats.FixedSteps > t1)
                {
                    transformErr = Vector3.Distance(r.car.transform.position, tp1);
                    tpCheckPending = false;
                }
            }
            EndRun(r);
            rep.samples.AddRange(rs);

            Metric(rep, "speed_before_reset", speedBefore, "m/s"); Metric(rep, "speed_max_first_5_steps_after_reset", maxSpeedAfter1, "m/s"); Metric(rep, "height_change_max_first_5_steps", maxDy1, "m");
            Metric(rep, "plugin_reset_calls_total", wrap.ResetCalls); Metric(rep, "render_transform_error_first_frame", transformErr, "m");
            Metric(rep, "air_reset_wheels_in_contact_first_step", contacts2); Metric(rep, "air_reset_vertical_speed_after_5_steps", vy2, "m/s");
            Check(rep, "the car was moving before the reset (> 8 m/s)", speedBefore > 8f, F(speedBefore) + " m/s");
            Check(rep, "plugin.Reset(state) called once per teleport (plus the initial reset)", wrap.ResetCalls == 3 && resetCallsAfter1 == 2, "total " + wrap.ResetCalls + ", after reset 1: " + resetCallsAfter1);
            Check(rep, "plugin.Reset got the new pose and zero velocity", Mathf.Abs(reset1.PositionWorld.X - tp1.x) < 1e-4f && Mathf.Abs(reset1.PositionWorld.Z - tp1.z) < 1e-4f && reset1.LinearVelocityBody.Length < 1e-4f && reset1.TimeS == 0.0,
                "pos " + reset1.PositionWorld.X + "," + reset1.PositionWorld.Y + "," + reset1.PositionWorld.Z);
            Check(rep, "no residual velocity after the reset (max speed in the first 5 steps < 0.05 m/s)", maxSpeedAfter1 < 0.05f, F(maxSpeedAfter1) + " m/s");
            Check(rep, "no spring kick: height changes < 3 mm in the first 5 steps", maxDy1 < 0.003f, F(maxDy1 * 1000) + " mm");
            Check(rep, "contacts re-queried at the new pose: all 4 wheels in contact in the first step after reset 1", contacts1 == 4, contacts1 + " in contact");
            Check(rep, "contacts re-queried at the new pose: no wheel in contact in the first step after the reset in the air", contacts2 == 0, contacts2 + " in contact");
            Check(rep, "free fall after the air reset (vertical speed after 5 steps = -g*5*dt within 0.02 m/s)", Mathf.Abs(vy2 + g * (nObs - 1) * dt) < 0.02f || Mathf.Abs(vy2 + g * nObs * dt) < 0.02f, F(vy2) + " m/s");
            Check(rep, "interpolation cleared: the render transform is at the teleport pose in the first rendered frame (< 5 cm)", transformErr >= 0f && transformErr < 0.05f, F(transformErr) + " m");
            Check(rep, "two teleports counted", rep.teleports == 2, rep.teleports + "");
            Check(rep, "all values finite", rep.allFinite, "");
            Check(rep, "no step rejected", rep.rejectedTotal == 0, rep.rejectedTotal + " rejected");
        }

        // ------------------------------------------------------------------ 6. negative: invalid plugin output

        // runs one car with a fault window and returns it after `seconds` of simulated time
        IEnumerator FaultRun(PhysReport rep, string label, WrappedTestPlugin.FaultMode mode, int fromCall, int calls, float seconds, Action<Run> after = null, Action<Run> during = null)
        {
            Ground(false);
            var wrap = new WrappedTestPlugin(FixturePlugins.Create(FixturePlugins.TestRig)) { Mode = mode, FaultFromCall = fromCall, FaultCalls = calls };
            Run r = Spawn(rep, wrap, new Vector3(0f, StaticY(), 0f), Quaternion.identity, Vector3.zero, false);
            int total = Steps(seconds);
            float yMin = float.MaxValue, yMax = float.MinValue;
            r.logic = s =>
            {
                yMin = Mathf.Min(yMin, s.Position.y); yMax = Mathf.Max(yMax, s.Position.y);
                during?.Invoke(r);
                if (s.Step >= total) r.done = true;
            };
            yield return WaitDone(r);
            EndRun(r, label);
            Metric(rep, label + "_height_min", yMin, "m"); Metric(rep, label + "_height_max", yMax, "m");
            after?.Invoke(r);
        }

        IEnumerator Negative(PhysReport rep)
        {
            int N = Mathf.Max(1, Mathf.CeilToInt(0.1f / dt - 1e-3f));
            float eqY = StaticY();
            Metric(rep, "consecutive_rejections_per_reset", N); Metric(rep, "max_auto_resets_before_fault", VehiclePhysicsAdapter.MaxAutoResets);

            // A: short glitches (< N consecutive): rejected and counted, no reset, no fault, the car survives
            Ground(false);
            var wrapA = new WrappedTestPlugin(FixturePlugins.Create(FixturePlugins.TestRig));
            Run a = Spawn(rep, wrapA, new Vector3(0f, eqY, 0f), Quaternion.identity, Vector3.zero, false);
            int nA = Steps(4f);
            float yMinA = float.MaxValue, yMaxA = float.MinValue;
            a.logic = s =>
            {
                yMinA = Mathf.Min(yMinA, s.Position.y); yMaxA = Mathf.Max(yMaxA, s.Position.y);
                // glitch 1: 3 NaN calls from call 50, glitch 2: 2 huge-force calls from call 120 (windows are in plugin calls)
                if (s.Step == 49) { wrapA.Mode = WrappedTestPlugin.FaultMode.NaNForce; wrapA.FaultFromCall = wrapA.StepCalls; wrapA.FaultCalls = Mathf.Min(3, N - 1); }
                if (s.Step == 120) { wrapA.Mode = WrappedTestPlugin.FaultMode.HugeForce; wrapA.FaultFromCall = wrapA.StepCalls; wrapA.FaultCalls = Mathf.Min(2, N - 1); }
                if (s.Step >= nA) a.done = true;
            };
            yield return WaitDone(a);
            EndRun(a, "A short glitches");
            int nanA = a.ad.Stats.RejectedByStatus[(int)PhysicsStatus.PluginOutputNonFinite], bigA = a.ad.Stats.RejectedByStatus[(int)PhysicsStatus.PluginOutputOutOfRange];
            Metric(rep, "A_rejected_non_finite", nanA); Metric(rep, "A_rejected_out_of_range", bigA); Metric(rep, "A_height_min", yMinA, "m"); Metric(rep, "A_height_max", yMaxA, "m");
            Check(rep, "A: NaN output rejected and counted as PluginOutputNonFinite", nanA == Mathf.Min(3, N - 1), nanA + " counted");
            Check(rep, "A: 1e9 N output rejected and counted as PluginOutputOutOfRange", bigA == Mathf.Min(2, N - 1), bigA + " counted");
            Check(rep, "A: fewer than N consecutive rejections -> no reset and no fault", a.ad.Stats.AutoResets == 0 && !a.ad.Faulted && wrapA.ResetCalls == 1, "autoResets " + a.ad.Stats.AutoResets + ", plugin resets " + wrapA.ResetCalls);
            Check(rep, "A: the car survives (finite, drops at most 10 cm, hull never touches the ground)", rep.allFinite && yMinA > eqY - 0.10f && a.hull.EnterCount + a.hull.StayCount == 0, "min height " + F(yMinA) + " vs " + F(eqY));
            Check(rep, "A: after the glitches the car is back at the ride height (+-15 mm)", Math.Abs(a.rb.position.y - eqY) < 0.015f, F(a.rb.position.y));
            Cleanup(); yield return null; yield return null; runs.Clear();

            // B: N + 2 consecutive rejections -> exactly one plugin reset, no fault, recovery
            Ground(false);
            var wrapB = new WrappedTestPlugin(FixturePlugins.Create(FixturePlugins.TestRig));
            Run b = Spawn(rep, wrapB, new Vector3(0f, eqY, 0f), Quaternion.identity, Vector3.zero, false);
            int nB = Steps(4f);
            b.logic = s =>
            {
                if (s.Step == 49) { wrapB.Mode = WrappedTestPlugin.FaultMode.NaNForce; wrapB.FaultFromCall = wrapB.StepCalls; wrapB.FaultCalls = N; }
                if (s.Step >= nB) b.done = true;
            };
            yield return WaitDone(b);
            EndRun(b, "B one reset");
            Metric(rep, "B_auto_resets", b.ad.Stats.AutoResets); Metric(rep, "B_rejected_total", b.ad.Stats.RejectedSteps);
            Check(rep, "B: N consecutive rejections -> exactly one automatic plugin reset", b.ad.Stats.AutoResets == 1 && wrapB.ResetCalls == 2 && b.ad.Stats.RejectedSteps == N, "autoResets " + b.ad.Stats.AutoResets + ", plugin resets " + wrapB.ResetCalls + ", rejected " + b.ad.Stats.RejectedSteps);
            Check(rep, "B: not faulted, plugin forces resume and the car settles again", !b.ad.Faulted && Math.Abs(b.rb.position.y - eqY) < 0.015f && b.ad.Stats.FaultedSteps == 0, "faulted " + b.ad.Faulted + ", y " + F(b.rb.position.y));
            Check(rep, "B: the car survives (hull never touches the ground)", b.hull.EnterCount + b.hull.StayCount == 0, "");
            Cleanup(); yield return null; yield return null; runs.Clear();

            // C: permanent invalid output -> reset, reset, then fault latch; the plugin is no longer called; teleport reset clears it
            Ground(false);
            var wrapC = new WrappedTestPlugin(FixturePlugins.Create(FixturePlugins.TestRig));
            Run c = Spawn(rep, wrapC, new Vector3(0f, eqY, 0f), Quaternion.identity, Vector3.zero, false);
            int fromCall = 50, nFault = Steps(3f), nRecover = Steps(3f);
            long tpStep = -1; float yAtFaultEnd = 0f; bool facesGround = true; int callsAtFault = -1;
            c.logic = s =>
            {
                if (s.Step == 49) { wrapC.Mode = WrappedTestPlugin.FaultMode.NaNForce; wrapC.FaultFromCall = wrapC.StepCalls; wrapC.FaultCalls = -1; }
                if (tpStep < 0 && s.Step == 49 + nFault)
                {
                    yAtFaultEnd = s.Position.y; callsAtFault = wrapC.StepCalls;
                    facesGround = Vector3.Dot(s.Rotation * Vector3.up, Vector3.up) > 0.9f;
                    wrapC.Mode = WrappedTestPlugin.FaultMode.None;
                    c.ad.RequestTeleport(new Vector3(0f, eqY, 0f), Quaternion.identity, Vector3.zero, Vector3.zero);
                    tpStep = s.Step + 1;
                }
                if (tpStep >= 0 && s.Step >= tpStep + nRecover) c.done = true;
            };
            yield return WaitDone(c);
            EndRun(c, "C permanent");
            Metric(rep, "C_auto_resets", c.ad.Stats.AutoResets); Metric(rep, "C_faulted_steps", c.ad.Stats.FaultedSteps); Metric(rep, "C_plugin_step_calls", callsAtFault);
            Metric(rep, "C_height_when_faulted", yAtFaultEnd, "m");
            Check(rep, "C: after 3*N consecutive rejections exactly 2 automatic resets happened and the fault latched", c.ad.Stats.AutoResets == VehiclePhysicsAdapter.MaxAutoResets && c.ad.Stats.FaultedSteps > 0, "autoResets " + c.ad.Stats.AutoResets + ", faulted steps " + c.ad.Stats.FaultedSteps);
            Check(rep, "C: a faulted plugin is not called any more (step calls = start window + 3*N)", callsAtFault == fromCall + 3 * N, "calls " + callsAtFault + " vs " + (fromCall + 3 * N));
            Check(rep, "C: faulted car without plugin forces rests on its hull above the ground (finite, upright)", rep.allFinite && Math.Abs(yAtFaultEnd - HullRestY()) < 0.05f && facesGround, "y " + F(yAtFaultEnd) + ", hull rest y " + F(-HullRestY()));
            Check(rep, "C: teleport reset clears the fault latch and the car is driven by the plugin again, back at the ride height", !c.ad.Faulted && Math.Abs(c.rb.position.y - eqY) < 0.015f, "faulted " + c.ad.Faulted + ", y " + F(c.rb.position.y));
            Check(rep, "no process crash, all values finite", rep.allFinite, "");
        }

        // ------------------------------------------------------------------ 7. allocation per fixed step

        IEnumerator Alloc(PhysReport rep)
        {
            // positive control: the counter must see a known allocation, otherwise the zero result below would mean nothing
            // Method: GC.GetTotalMemory(false) before/after each adapter step while the GC is disabled (GarbageCollector.GCMode = Disabled), so no
            // collection can hide an allocation. GC.GetAllocatedBytesForCurrentThread and the ProfilerRecorder GC counter return nothing in the release Mono player.
            UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Disabled;
            long c0 = GC.GetTotalMemory(false);
            byte[] probe = new byte[4096];
            long controlDelta = GC.GetTotalMemory(false) - c0;
            GC.KeepAlive(probe);
            // the counter grows in heap blocks (8 KiB seen here), so one small object is invisible; a sustained small allocation per step must show up in the sum
            long controlSmall = 0; object keep = null;
            for (int i = 0; i < 2000; i++) { long q0 = GC.GetTotalMemory(false); keep = new object[4]; controlSmall += GC.GetTotalMemory(false) - q0; }
            GC.KeepAlive(keep);
            Metric(rep, "control_4096_byte_array_seen_by_counter", controlDelta, "B"); Metric(rep, "control_2000_small_allocations_seen_by_counter", controlSmall, "B");
            Check(rep, "measurement method works: the counter sees a 4096 byte array and 2000 small per-step allocations (positive control)", controlDelta >= 4096 && controlSmall > 0, controlDelta + " B and " + controlSmall + " B");

            ProfilerRecorder frameGc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            Metric(rep, "profiler_recorder_gc_allocated_in_frame_valid", frameGc.Valid ? 1 : 0);

            // RG-022: every plugin here is loaded from Plugins/Physics; the drive plugins are measured too when they are installed
            var allocPlugins = new List<string> { "testrig", "dummy" };
            foreach (string extra in new[] { "arcade-u2", "sim-lite" }) if (PhysicsPluginSource.Catalog.Find(extra) != null) allocPlugins.Add(extra);
            Metric(rep, "alloc_plugins_measured", allocPlugins.Count);
            foreach (string pluginName in allocPlugins)
            {
                Ground(pluginName == "dummy");
                IPhysicsPlugin plugin = FixturePlugins.Create(pluginName);
                float y = pluginName == "dummy" ? HullRestY() + 0.002f : StaticY();
                Run r = Spawn(rep, plugin, new Vector3(0f, y, 0f), Quaternion.identity, Vector3.zero, pluginName == "dummy");
                r.ad.MeasureAllocations = true;
                int warm = 50, total = Mathf.Max(2000, Steps(40f)), measured = 0;
                long bytes = 0, bytesWarm = 0, maxStep = 0; long frameMax = 0;
                r.logic = s =>
                {
                    long step = s.Step;
                    if (step < warm) bytesWarm += s.AllocatedBytes; else { bytes += s.AllocatedBytes; maxStep = Math.Max(maxStep, s.AllocatedBytes); measured++; }
                    if (frameGc.Valid) frameMax = Math.Max(frameMax, frameGc.LastValue);
                    // exercise every path: throttle, brake, steering sweep, handbrake input, contacts on and off (a few teleports to the air)
                    float ph = step * (float)dt;
                    r.ad.Input = new DriverInput { Throttle = Mathf.Clamp01(Mathf.Sin(ph * 0.9f)), Brake = Mathf.Clamp01(-Mathf.Sin(ph * 0.9f)), Steer = Mathf.Sin(ph * 1.7f), Handbrake = ph % 7f > 6f ? 1f : 0f };
                    if (step > 0 && step % 700 == 0) r.ad.RequestTeleport(new Vector3(0f, y + 1.5f, 0f), Quaternion.Euler(0f, ph * 20f, 0f), new Vector3(0f, 0f, 6f), Vector3.zero);
                    if (step >= total) r.done = true;
                };
                yield return WaitDone(r, 300f);
                EndRun(r, pluginName);
                Metric(rep, pluginName + "_steps_measured_after_warmup", measured); Metric(rep, pluginName + "_bytes_allocated_in_adapter_steps", bytes, "B");
                Metric(rep, pluginName + "_bytes_allocated_in_first_50_steps", bytesWarm, "B"); Metric(rep, pluginName + "_max_bytes_in_one_step", maxStep, "B");
                Metric(rep, pluginName + "_profiler_gc_allocated_in_frame_max", frameMax, "B");
                Check(rep, pluginName + ": at least 1000 fixed steps measured", measured >= 1000, measured + " steps");
                Check(rep, pluginName + ": zero managed bytes allocated by adapter + plugin over all measured fixed steps (after 50 warm-up steps)", bytes == 0, bytes + " B over " + measured + " steps (first 50 steps: " + bytesWarm + " B)");
                Check(rep, pluginName + ": no step rejected, all finite", rep.rejectedTotal == 0 && rep.allFinite, rep.rejectedTotal + " rejected");
                Cleanup(); yield return null; yield return null; runs.Clear();
            }
            frameGc.Dispose();
            UnityEngine.Scripting.GarbageCollector.GCMode = UnityEngine.Scripting.GarbageCollector.Mode.Enabled;
        }

        // ------------------------------------------------------------------ RG-022: physics settings (pure) and plugin exceptions

        IEnumerator PluginSettings(PhysReport rep)
        {
            string shipped = null;
            try { shipped = File.ReadAllText(PhysicsSettingsLoader.DefaultsPath); } catch (Exception e) { Check(rep, "shipped physics.default.json readable", false, e.Message); }
            PhysicsSettingsResult d = PhysicsSettingsLoader.Parse(shipped, null);
            Check(rep, "shipped defaults file is accepted and equals the built-in defaults", d.DefaultsFileUsed && JsonUtility.ToJson(d.Settings) == JsonUtility.ToJson(PhysicsSettings.BuiltIn()), JsonUtility.ToJson(d.Settings));
            Check(rep, "shipped default plugin is arcade-u2 (RG-025 user decision)", d.Settings.plugin == "arcade-u2" && d.DefaultPlugin == "arcade-u2", d.Settings.plugin);
            PhysicsSettingsResult u = PhysicsSettingsLoader.Parse(shipped, "{ \"version\": 1, \"plugin\": \"sim-lite\" }");
            Check(rep, "a user file selects another plugin; the fallback default stays the shipped one", u.UserFileUsed && u.Settings.plugin == "sim-lite" && u.DefaultPlugin == "arcade-u2" && u.Source == "defaults-file+user", u.Source + " " + u.Settings.plugin);
            PhysicsSettingsResult bad = PhysicsSettingsLoader.Parse(shipped, "{ \"version\": 1, \"plugin\": \"Sim Lite\" }");
            Check(rep, "an invalid plugin id rejects the user layer as a whole", !bad.UserFileUsed && bad.Settings.plugin == "arcade-u2" && bad.Messages.Count == 1, string.Join("; ", bad.Messages));
            PhysicsSettingsResult junk = PhysicsSettingsLoader.Parse(shipped, "{ not json");
            Check(rep, "broken JSON in the user file is ignored with a message", !junk.UserFileUsed && junk.Settings.plugin == "arcade-u2" && junk.Messages.Count == 1, string.Join("; ", junk.Messages));
            PhysicsSettingsResult ver = PhysicsSettingsLoader.Parse(shipped, "{ \"version\": 2, \"plugin\": \"sim-lite\" }");
            Check(rep, "a wrong version rejects the user layer", !ver.UserFileUsed && ver.Settings.plugin == "arcade-u2", string.Join("; ", ver.Messages));
            PhysicsSettingsResult h = PhysicsSettingsLoader.Parse(shipped, "{ \"version\": 1, \"plugin\": \"sim-lite\", \"handling\": [ { \"plugin\": \"sim-lite\", \"file\": \"my-sim.json\" } ] }");
            string hf = h.Settings.HandlingFileFor("sim-lite", PhysicsSettingsLoader.UserDir);
            Check(rep, "a handling override resolves relative to UserData", h.UserFileUsed && hf != null && hf.Replace('\\', '/').EndsWith("/UserData/my-sim.json") && h.Settings.HandlingFileFor("arcade-u2", PhysicsSettingsLoader.UserDir) == null, hf ?? "null");
            PhysicsSettingsResult dup = PhysicsSettingsLoader.Parse(shipped, "{ \"version\": 1, \"handling\": [ { \"plugin\": \"a-b\", \"file\": \"x.json\" }, { \"plugin\": \"a-b\", \"file\": \"y.json\" } ] }");
            Check(rep, "a duplicate handling entry rejects the user layer", !dup.UserFileUsed, string.Join("; ", dup.Messages));
            PhysicsSettingsResult none = PhysicsSettingsLoader.Parse(null, null);
            Check(rep, "no defaults file -> built-in arcade-u2 with a message", none.Source == "built-in" && none.Settings.plugin == "arcade-u2" && none.Messages.Count == 1, none.Source + " " + none.Settings.plugin);
            Check(rep, "the plugins root is <player folder>/Plugins/Physics unless --plugin-root", PhysicsPluginSource.Root.Replace('\\', '/').EndsWith("/Plugins/Physics") || Environment.CommandLine.Contains(PhysicsPluginSource.RootArgument), PhysicsPluginSource.Root);
            Metric(rep, "plugins_offered", PhysicsPluginSource.Catalog.Offered.Count);
            Metric(rep, "plugin_failures", PhysicsPluginSource.Catalog.Failures.Count);
            yield break;
        }

        // Needs the RG-022 test plugins (fault-step, fault-init) next to the player. The process must survive both and keep stepping.
        IEnumerator PluginExceptions(PhysReport rep)
        {
            Ground(false);
            float y = HullRestY() + 0.002f;
            IPhysicsPlugin plugin = FixturePlugins.Create("fault-step");
            Run r = Spawn(rep, plugin, new Vector3(0f, y, 0f), Quaternion.identity, Vector3.zero, false);
            int n = r.ad.ConsecutiveRejectionsPerReset, total = Steps(2f), teleportAt = Steps(1f);
            long exBeforeTeleport = -1;
            bool faultedBeforeTeleport = false;
            r.logic = s =>
            {
                r.ad.Input = new DriverInput { Throttle = 1f };
                if (s.Step == teleportAt) { exBeforeTeleport = r.ad.Stats.StepExceptions; faultedBeforeTeleport = r.ad.Faulted; r.ad.RequestTeleport(new Vector3(0f, y, 0f), Quaternion.identity, Vector3.zero, Vector3.zero); }
                if (s.Step >= total) r.done = true;
            };
            yield return WaitDone(r);
            AdapterStats st = r.ad.Stats;
            int perLatch = n * (VehiclePhysicsAdapter.MaxAutoResets + 1);
            Metric(rep, "step_exceptions", st.StepExceptions); Metric(rep, "auto_resets", st.AutoResets); Metric(rep, "faulted_steps", st.FaultedSteps); Metric(rep, "fixed_steps", st.FixedSteps);
            Check(rep, "fault-step: every throwing Step was caught and counted as a rejected step until the fault latch", exBeforeTeleport == perLatch && faultedBeforeTeleport, exBeforeTeleport + " exceptions before the teleport, expected " + perLatch + ", faulted " + faultedBeforeTeleport);
            Check(rep, "fault-step: auto-resets happened between (existing reset policy)", st.AutoResets >= VehiclePhysicsAdapter.MaxAutoResets, st.AutoResets + " auto-resets");
            Check(rep, "fault-step: the teleport cleared the latch and the plugin was called again", st.StepExceptions == 2 * perLatch && st.Teleports == 1, st.StepExceptions + " exceptions in total, " + st.Teleports + " teleports");
            Check(rep, "fault-step: the game kept stepping (no crash, finite state)", st.FixedSteps >= total && rep.allFinite, st.FixedSteps + " steps");
            Check(rep, "fault-step: last exception recorded", st.LastPluginException.Contains("InvalidOperationException"), st.LastPluginException);
            EndRun(r, "fault-step");
            Cleanup(); yield return null; runs.Clear();

            // Initialize throws: Configure passes the exception to the caller and leaves the adapter idle (the drive mode then withdraws the plugin and falls back).
            Ground(false);
            GameObject car = Instantiate(carPrefab, new Vector3(0f, y, 0f), Quaternion.identity);
            car.transform.Find(profile.Dto.model.colliderNode).GetComponent<MeshCollider>().convex = true;
            var ad = car.AddComponent<VehiclePhysicsAdapter>();
            string thrown = "";
            try { ad.Configure(profile.Spec, FixturePlugins.Create("fault-init")); }
            catch (Exception e) { thrown = e.GetType().Name + ": " + e.Message; }
            for (int i = 0; i < 10; i++) yield return null;
            Check(rep, "fault-init: Configure reports the Initialize exception to the caller", thrown.Contains("Initialize fails on purpose"), thrown);
            Check(rep, "fault-init: the adapter stays idle (no step, no plugin call)", ad.Stats.FixedSteps == 0, ad.Stats.FixedSteps + " steps");
            Destroy(car);
        }

        // ------------------------------------------------------------------ 8. catch-up policy (real time, a deliberate main-thread stall)

        IEnumerator Catchup(PhysReport rep)
        {
            Time.captureDeltaTime = 0f;   // real time: the stall below must reach the fixed-step catch-up logic
            Ground(false);
            var plugin = FixturePlugins.Create(FixturePlugins.TestRig);
            float eqY = StaticY();
            Run r = Spawn(rep, plugin, new Vector3(0f, eqY, 0f), Quaternion.identity, Vector3.zero, false);
            int total = Steps(3f);
            double fixedBefore = 0, fixedAfter = 0; bool stalled = false;
            double realStart = Time.realtimeSinceStartupAsDouble;
            r.logic = s =>
            {
                if (!stalled && s.Step == Steps(1f))
                {
                    fixedBefore = Time.fixedTimeAsDouble;
                    stalled = true;
                    Thread.Sleep(400);   // a 0.4 s hitch inside the frame; the next frame's delta is clamped by Time.maximumDeltaTime
                }
                if (s.Step >= total) { fixedAfter = Time.fixedTimeAsDouble; r.done = true; }
            };
            yield return WaitDone(r);
            double real = Time.realtimeSinceStartupAsDouble - realStart;
            EndRun(r);
            int allowed = Mathf.CeilToInt(Time.maximumDeltaTime / dt) + 1;
            Metric(rep, "maximum_delta_time", Time.maximumDeltaTime, "s"); Metric(rep, "max_steps_in_one_frame", r.ad.Stats.MaxStepsPerFrame);
            Metric(rep, "allowed_steps_in_one_frame", allowed); Metric(rep, "simulated_seconds", r.steps * dt, "s"); Metric(rep, "real_seconds", real, "s");
            Check(rep, "a 0.4 s stall does not trigger a catch-up spiral: at most ceil(maximumDeltaTime/dt)+1 steps in one frame", r.ad.Stats.MaxStepsPerFrame <= allowed && r.ad.Stats.MaxStepsPerFrame >= 2, r.ad.Stats.MaxStepsPerFrame + " <= " + allowed);
            Check(rep, "catch-up steps use the fixed dt (plugin dt never varies)", Math.Abs(rep.dtMin - dt) < 1e-7f && Math.Abs(rep.dtMax - dt) < 1e-7f, "dt " + F(rep.dtMin) + ".." + F(rep.dtMax));
            Check(rep, "the simulation stays healthy after the stall (finite, ride height +-15 mm)", rep.allFinite && Math.Abs(rep.positionFinal.y - eqY) < 0.015f, F(rep.positionFinal.y));
            Check(rep, "no step rejected", rep.rejectedTotal == 0, rep.rejectedTotal + " rejected");
        }
    }

}
