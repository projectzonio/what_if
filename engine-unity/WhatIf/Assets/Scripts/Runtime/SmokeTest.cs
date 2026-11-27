using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NightRacer.Physics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightRacer.Game
{
    [Serializable] public class SmokeCheck { public string name; public bool pass; public string detail; }

    [Serializable]
    public class SmokeReport
    {
        public string schema = "nr-smoke-1";
        public string status = "running";           // pass | fail | refused
        public int exitCode;
        public string unityVersion, platform, scriptingBackend, sdkAssembly, dataDir, error = "";
        public float simulatedSeconds, fixedDeltaTime;
        public int fixedSteps;
        public Vector3 orientationFrontMarker, orientationRearMarker, wheelFL, wheelFR, wheelRL, wheelRR;
        public float measuredWheelbaseM, measuredTrackM, statedWheelbaseM, statedTrackM;
        public Vector3 colliderLocalMin, colliderLocalMax, colliderWorldMin, colliderWorldMax;
        public bool colliderConvex;
        public int colliderTriangles;
        public float expectedMassKg, appliedMassKg;
        public Vector3 expectedCom, appliedCom, expectedInertia, appliedInertia, appliedInertiaRotationEuler;
        public float settledY, expectedSettledY, minYSeen, maxSpeedLastHalfSecond;
        public string plugin, interpolation;
        public int adapterSteps, adapterRejected;
        /// <summary>RG-028 in-engine CPU cost of the plugin (Stopwatch, release Mono player): plugin Step alone and the whole adapter FixedUpdate, microseconds.</summary>
        public long pluginStepCalls;
        public double pluginStepMeanUs, pluginStepP50Us, pluginStepP95Us, pluginStepP99Us, pluginStepMaxUs, adapterStepMeanUs, adapterStepMaxUs;
        public float hullClearanceM;
        public bool allFinite;
        public int lodCount;
        public string[] lodVisibleNear, lodVisibleMid, lodVisibleFar;
        public float lodNearM, lodMidM, lodFarM;
        public List<SmokeCheck> checks = new List<SmokeCheck>();
    }

    // Spawn smoke test: `NightRacer.exe --smoke <report.json> [--smoke-data <dir>] [--smoke-seconds <s>]`.
    // Loads the car profile from data, spawns the prefab on a flat plane, applies mass/COM/inertia from VehicleSpec and the convex
    // COL_body collider, simulates about 5 s, checks orientation/wheel geometry/LOD switching and writes a JSON report.
    // Since RG-023 the car carries VehiclePhysicsAdapter with the plugin from `--plugin <dummy|testrig>` (default testrig), so the wheels (ray casts +
    // plugin suspension) carry the car; with the dummy plugin the hull rests on the plane as before. The process exit code is 0 only if every check passed.
    public sealed class SmokeTest : MonoBehaviour
    {
        public GameObject carPrefab;
        public Camera cam;

        SmokeReport report = new SmokeReport();
        string reportPath;
        VehicleProfile profile;
        GameObject car;
        Rigidbody rb;
        VehiclePhysicsAdapter adapter;
        string pluginName;

        static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }

        static bool HasArg(string name) { return Array.IndexOf(Environment.GetCommandLineArgs(), name) >= 0; }

        void Check(string name, bool pass, string detail)
        {
            report.checks.Add(new SmokeCheck { name = name, pass = pass, detail = detail });
        }

        void Start()
        {
            if (HasArg("--physics-test")) { SceneManager.LoadScene("PhysicsTests"); return; }   // RG-023 scenario runner lives in its own scene
            if (HasArg("--input-test") || HasArg("--input-manual")) { SceneManager.LoadScene("InputTest"); return; }   // RG-031 input tests and the manual circuit
            if (!HasArg("--smoke")) { SceneManager.LoadScene("Playground"); return; }   // RG-036: no arguments = the playground in drive mode (also --playground-test / --playground-bench)
            reportPath = Arg("--smoke", "smoke-report.json");
            StartCoroutine(Run());
        }

        bool Spawn(string dir)
        {
            VehicleLoadResult load = VehicleLoader.Load(dir);
            report.dataDir = dir;
            if (!load.Ok) { report.error = load.Error; return false; }
            profile = load.Profile;
            pluginName = PhysicsPluginSource.NameFromCommandLine();
            IPhysicsPlugin plugin = PhysicsPluginSource.Create(pluginName);   // RG-022: loaded from Plugins/Physics next to the player
            if (plugin == null) { report.error = "physics plugin '" + pluginName + "' is not available: " + PhysicsPluginSource.WhyNotOffered(pluginName); Debug.LogError("[NightRacer] " + report.error); return false; }
            Transform colT = carPrefab.transform.Find(profile.Dto.model.colliderNode);
            float hullRestY = -(colT.localPosition.y + colT.GetComponent<MeshCollider>().sharedMesh.bounds.min.y);   // origin height when the hull belly rests on the plane
            // the wheels carry the car: start 2 cm below the design height (a gentle bounce); the dummy has no suspension and starts on its hull
            float spawnY = pluginName == "testrig" ? -0.02f : hullRestY + 0.002f;
            car = Instantiate(carPrefab, new Vector3(0f, spawnY, 0f), Quaternion.identity);
            car.name = profile.Spec.Id;
            rb = car.GetComponent<Rigidbody>();
            VehicleSpec s = profile.Spec;
            var col = car.transform.Find(profile.Dto.model.colliderNode).GetComponent<MeshCollider>();
            col.convex = true;
            // the adapter applies mass, centre of mass and inertia from the spec; it runs after the collider exists (assigning these overrides the automatic values)
            adapter = car.AddComponent<VehiclePhysicsAdapter>();
            try { adapter.Configure(s, plugin); }
            catch (Exception e) { report.error = "plugin '" + pluginName + "' rejected the vehicle: " + e.Message; Debug.LogError("[NightRacer] " + report.error); return false; }
            return true;
        }

        IEnumerator Run()
        {
            report.unityVersion = Application.unityVersion;
            report.platform = Application.platform.ToString();
#if ENABLE_MONO
            report.scriptingBackend = "Mono";
#elif ENABLE_IL2CPP
            report.scriptingBackend = "IL2CPP";
#else
            report.scriptingBackend = "unknown";
#endif
            report.sdkAssembly = typeof(VehicleSpec).Assembly.GetName().ToString();
            report.fixedDeltaTime = Time.fixedDeltaTime;
            string dir = Arg("--smoke-data", VehicleLoader.DefaultDir);
            float seconds = float.Parse(Arg("--smoke-seconds", "5"), System.Globalization.CultureInfo.InvariantCulture);

            if (!Spawn(dir))
            {
                report.status = "refused";
                report.exitCode = 2;
                Check("vehicle data accepted", false, report.error);
                Finish();
                yield break;
            }
            Check("vehicle data accepted", true, "profile " + profile.Spec.Id + ", " + profile.Handling.transmission.gearRatios.Length + " gears from the handling draft");

            VehicleSpec spec = profile.Spec;
            Transform t = car.transform;
            Transform fl = t.Find(profile.Dto.model.wheelNodes.FL), fr = t.Find(profile.Dto.model.wheelNodes.FR);
            Transform rl = t.Find(profile.Dto.model.wheelNodes.RL), rr = t.Find(profile.Dto.model.wheelNodes.RR);
            bool nodesFound = fl && fr && rl && rr;
            Check("wheel nodes found", nodesFound, "FL/FR/RL/RR");
            if (!nodesFound) { report.status = "fail"; report.exitCode = 1; Finish(); yield break; }

            // --- static checks before the simulation (car at spawn pose, identity rotation)
            report.wheelFL = fl.localPosition; report.wheelFR = fr.localPosition; report.wheelRL = rl.localPosition; report.wheelRR = rr.localPosition;
            report.measuredWheelbaseM = (fl.localPosition.z - rl.localPosition.z + fr.localPosition.z - rr.localPosition.z) / 2f;
            report.measuredTrackM = (fr.localPosition.x - fl.localPosition.x + rr.localPosition.x - rl.localPosition.x) / 2f;
            report.statedWheelbaseM = profile.Dto.wheelbaseM; report.statedTrackM = profile.Dto.trackWidthM;
            Check("wheelbase matches vehicle.json (1 mm)", Mathf.Abs(report.measuredWheelbaseM - report.statedWheelbaseM) <= 0.001f, report.measuredWheelbaseM + " vs " + report.statedWheelbaseM);
            Check("track matches vehicle.json (1 mm)", Mathf.Abs(report.measuredTrackM - report.statedTrackM) <= 0.001f, report.measuredTrackM + " vs " + report.statedTrackM);
            Check("FL wheel has x < 0 and z > 0", fl.localPosition.x < 0f && fl.localPosition.z > 0f, fl.localPosition.ToString("F3"));
            Check("FR wheel has x > 0 and RL has z < 0", fr.localPosition.x > 0f && rl.localPosition.z < 0f, fr.localPosition.ToString("F3") + " " + rl.localPosition.ToString("F3"));
            for (int i = 0; i < 4; i++)
            {
                Transform w = new[] { fl, fr, rl, rr }[i];
                var a = spec.Wheels[i].AttachmentBody;
                bool ok = Mathf.Abs(w.localPosition.x - a.X) < 0.001f && Mathf.Abs(w.localPosition.z - a.Z) < 0.001f
                    && Mathf.Abs(w.localPosition.y + spec.Wheels[i].SuspensionRestLengthM - a.Y) < 0.001f;
                Check("wheel node " + profile.Dto.wheelOrder[i] + " matches spec attachment (x,z; y = pivot + rest length)", ok, w.localPosition.ToString("F4") + " vs " + a.X + "," + a.Y + "," + a.Z);
            }

            // front/rear markers: centre of the headlight / taillight submesh in car space
            report.orientationFrontMarker = MarkerCentre(t, profile.Dto.model.frontMarkerMaterial);
            report.orientationRearMarker = MarkerCentre(t, profile.Dto.model.rearMarkerMaterial);
            Check("front marker has a larger z than the rear marker", report.orientationFrontMarker.z > report.orientationRearMarker.z + 1f,
                profile.Dto.model.frontMarkerMaterial + " z=" + report.orientationFrontMarker.z.ToString("F3") + ", " + profile.Dto.model.rearMarkerMaterial + " z=" + report.orientationRearMarker.z.ToString("F3"));

            var col = t.Find(profile.Dto.model.colliderNode).GetComponent<MeshCollider>();
            var cr = col.GetComponent<MeshRenderer>();
            report.colliderConvex = col.convex;
            report.colliderTriangles = col.sharedMesh.triangles.Length / 3;
            report.colliderLocalMin = col.sharedMesh.bounds.min; report.colliderLocalMax = col.sharedMesh.bounds.max;
            Check("COL_body is a convex MeshCollider and not rendered", col.convex && cr == null, "convex=" + col.convex + " renderer=" + (cr != null));
            Check("collider within Unity's convex limit (<= 255 triangles)", report.colliderTriangles > 0 && report.colliderTriangles <= 255, report.colliderTriangles + " triangles");

            report.expectedMassKg = spec.MassKg;
            report.expectedCom = new Vector3(spec.CenterOfMassBody.X, spec.CenterOfMassBody.Y, spec.CenterOfMassBody.Z);
            report.expectedInertia = new Vector3(spec.InertiaDiagonalKgM2.X, spec.InertiaDiagonalKgM2.Y, spec.InertiaDiagonalKgM2.Z);

            // --- simulation
            var lod = car.GetComponent<LODGroup>();
            report.lodCount = lod != null ? lod.lodCount : 0;
            if (cam != null) { cam.transform.position = new Vector3(0f, 1.5f, -40f); cam.transform.LookAt(new Vector3(0f, 0.5f, 0f)); }
            int steps = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
            int startStep = report_fixedSteps;
            float lastHalfStart = seconds - 0.5f;
            bool finite = true;
            float minY = float.MaxValue, maxSpeedTail = 0f;
            while (report_fixedSteps - startStep < steps)
            {
                yield return new WaitForFixedUpdate();
                report_fixedSteps++;
                Vector3 p = rb.position, v = rb.linearVelocity, w = rb.angularVelocity;
                finite &= IsFinite(p) && IsFinite(v) && IsFinite(w) && IsFinite(rb.rotation);
                minY = Mathf.Min(minY, p.y);
                if ((report_fixedSteps - startStep) * Time.fixedDeltaTime >= lastHalfStart) maxSpeedTail = Mathf.Max(maxSpeedTail, v.magnitude);
            }
            report.fixedSteps = report_fixedSteps - startStep;
            report.simulatedSeconds = report.fixedSteps * Time.fixedDeltaTime;
            report.allFinite = finite;
            report.settledY = rb.position.y;
            report.minYSeen = minY;
            report.maxSpeedLastHalfSecond = maxSpeedTail;
            report.appliedMassKg = rb.mass; report.appliedCom = rb.centerOfMass; report.appliedInertia = rb.inertiaTensor;
            report.appliedInertiaRotationEuler = rb.inertiaTensorRotation.eulerAngles;
            report.colliderWorldMin = col.bounds.min; report.colliderWorldMax = col.bounds.max;
            report.plugin = pluginName;
            report.interpolation = rb.interpolation.ToString();
            report.adapterSteps = (int)adapter.Stats.FixedSteps;
            report.adapterRejected = (int)adapter.Stats.RejectedSteps;
            AdapterStats st = adapter.Stats;
            if (st.PluginStepCalls > 0)
            {
                double[] pc = st.PluginStepMicroseconds(50, 95, 99);
                report.pluginStepCalls = st.PluginStepCalls;
                report.pluginStepMeanUs = st.TicksToMicroseconds(st.PluginStepTicks) / st.PluginStepCalls;
                report.pluginStepP50Us = pc[0]; report.pluginStepP95Us = pc[1]; report.pluginStepP99Us = pc[2];
                report.pluginStepMaxUs = st.TicksToMicroseconds(st.PluginStepMaxTicks);
                report.adapterStepMeanUs = st.TicksToMicroseconds(st.AdapterStepTicks) / Math.Max(1L, st.FixedSteps);
                report.adapterStepMaxUs = st.TicksToMicroseconds(st.AdapterStepMaxTicks);
            }
            report.hullClearanceM = report.colliderWorldMin.y;   // lowest point of the hull collider above the plane (y = 0)
            // testrig: the wheels carry the car at the static spring compression g / (2 pi f)^2 below the design height; dummy: the hull belly rests on the plane
            report.expectedSettledY = pluginName == "testrig" ? -FixturePlugins.TestRigStaticCompressionM(-Physics_Gravity()) : -report.colliderLocalMin.y;

            Check("simulated about 5 s at 50 Hz", report.simulatedSeconds >= seconds - 0.05f && Mathf.Abs(Time.fixedDeltaTime - 0.02f) < 1e-6f, report.simulatedSeconds + " s, dt " + Time.fixedDeltaTime);
            Check("all position/velocity values finite", finite, "");
            Check("no fall-through (min y above the expected rest height - 0.15 m)", minY > report.expectedSettledY - 0.15f, "min y " + minY.ToString("F4"));
            // RG-028: dummy / dummy-3 have no vertical force (the hull rests on the plane), testrig has a known spring, every other plugin (arcade-u2, sim-lite) is a real
            // suspension model whose ride height is its own business: there the car must stand on its wheels (clear of the hull rest height, below a sane ceiling) and be at rest.
            bool hullRest = pluginName == "dummy" || pluginName == "dummy-3";
            bool ownSuspension = pluginName != "testrig" && !hullRest;
            if (ownSuspension)
                Check("settled on its wheels (hull rest height + 0.02 m < y < + 0.6 m; tail speed < 0.05 m/s)",
                    report.settledY > report.expectedSettledY + 0.02f && report.settledY < report.expectedSettledY + 0.6f && maxSpeedTail < 0.05f,
                    "y " + report.settledY.ToString("F4") + " hull rest " + report.expectedSettledY.ToString("F4") + ", tail speed " + maxSpeedTail.ToString("F4"));
            else
                Check("settled on the plane (|y - expected| < 0.02 m with wheels, 0.05 m on the hull; tail speed < 0.05 m/s)",
                    Mathf.Abs(report.settledY - report.expectedSettledY) < (pluginName == "testrig" ? 0.02f : 0.05f) && maxSpeedTail < 0.05f,
                    "y " + report.settledY.ToString("F4") + " expected " + report.expectedSettledY.ToString("F4") + ", tail speed " + maxSpeedTail.ToString("F4"));
            if (pluginName == "testrig" || ownSuspension)
                Check("wheels carry the car: the hull collider stays above the plane (clearance > 0.05 m at the end)", report.hullClearanceM > 0.05f, "lowest hull point y " + report.hullClearanceM.ToString("F4"));
            Check("adapter ran one plugin step per fixed step and rejected none", report.adapterSteps >= report.fixedSteps && report.adapterRejected == 0, report.adapterSteps + " steps, " + report.adapterRejected + " rejected");
            Check("rigidbody interpolation is Interpolate and the car is on the Car layer", rb.interpolation == RigidbodyInterpolation.Interpolate && car.layer == VehiclePhysicsAdapter.CarLayer, rb.interpolation + ", layer " + LayerMask.LayerToName(car.layer));
            Check("rigidbody mass equals VehicleSpec", Mathf.Approximately(rb.mass, spec.MassKg), rb.mass + " vs " + spec.MassKg);
            Check("rigidbody centre of mass equals VehicleSpec", (rb.centerOfMass - report.expectedCom).magnitude < 1e-5f, rb.centerOfMass.ToString("F4"));
            Check("rigidbody inertia tensor equals VehicleSpec, identity principal axes", (rb.inertiaTensor - report.expectedInertia).magnitude < 1e-3f && Quaternion.Angle(rb.inertiaTensorRotation, Quaternion.identity) < 1e-3f,
                rb.inertiaTensor.ToString("F2"));
            Check("collider bounds plausible (length > 4 m, width 1.5-1.9 m)", (report.colliderWorldMax.z - report.colliderWorldMin.z) > 4f
                && (report.colliderWorldMax.x - report.colliderWorldMin.x) > 1.5f && (report.colliderWorldMax.x - report.colliderWorldMin.x) < 1.9f,
                report.colliderWorldMin.ToString("F3") + " " + report.colliderWorldMax.ToString("F3"));

            // --- LOD switching: a camera at three distances, visible body renderers per distance
            Check("LODGroup with 3 levels present", report.lodCount == 3, "lodCount " + report.lodCount);
            if (cam != null && report.lodCount == 3)
            {
                Vector3 target = car.transform.position + new Vector3(0f, 0.6f, 0f);
                report.lodNearM = 5f; report.lodMidM = 16f; report.lodFarM = 50f;
                yield return LodProbe(target, report.lodNearM, v => report.lodVisibleNear = v);
                yield return LodProbe(target, report.lodMidM, v => report.lodVisibleMid = v);
                yield return LodProbe(target, report.lodFarM, v => report.lodVisibleFar = v);
                Check("LOD switching: LOD0 near, LOD1 mid, LOD2 far",
                    Same(report.lodVisibleNear, "body_LOD0") && Same(report.lodVisibleMid, "body_LOD1") && Same(report.lodVisibleFar, "body_LOD2"),
                    "near " + string.Join(",", report.lodVisibleNear) + " | mid " + string.Join(",", report.lodVisibleMid) + " | far " + string.Join(",", report.lodVisibleFar));
            }

            bool all = true;
            foreach (var c in report.checks) all &= c.pass;
            report.status = all ? "pass" : "fail";
            report.exitCode = all ? 0 : 1;
            Finish();
        }

        int report_fixedSteps;

        static float Physics_Gravity() { return UnityEngine.Physics.gravity.y; }

        static bool IsFinite(Vector3 v) { return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z); }
        static bool IsFinite(Quaternion q) { return float.IsFinite(q.x) && float.IsFinite(q.y) && float.IsFinite(q.z) && float.IsFinite(q.w); }
        static bool Same(string[] a, string expected) { return a != null && a.Length == 1 && a[0] == expected; }

        // centre of all triangles using the named material, in car-local space (from the submesh bounds, so the mesh need not be readable)
        Vector3 MarkerCentre(Transform root, string materialName)
        {
            Vector3 lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
            foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!mr.name.StartsWith("body_LOD0")) continue;
                var mf = mr.GetComponent<MeshFilter>();
                Material[] mats = mr.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || mats[i].name != materialName) continue;
                    Bounds b = mf.sharedMesh.GetSubMesh(i).bounds;
                    foreach (Vector3 corner in new[] { b.min, b.max })
                    {
                        Vector3 p = root.InverseTransformPoint(mr.transform.TransformPoint(corner));
                        lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                    }
                }
            }
            return (lo + hi) * 0.5f;
        }

        IEnumerator LodProbe(Vector3 target, float distance, Action<string[]> store)
        {
            cam.transform.position = target + new Vector3(0f, 0.8f, -distance);
            cam.transform.LookAt(target);
            for (int i = 0; i < 6; i++) yield return null;
            yield return new WaitForEndOfFrame();
            var names = new List<string>();
            foreach (var mr in car.GetComponentsInChildren<MeshRenderer>())
                if (mr.name.StartsWith("body_LOD") && mr.isVisible) names.Add(mr.name);
            names.Sort();
            store(names.ToArray());
        }

        void Finish()
        {
            string json = JsonUtility.ToJson(report, true);
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(reportPath, json);
            }
            catch (Exception e) { Debug.LogError("[NightRacer] cannot write smoke report: " + e.Message); report.exitCode = 3; }
            Debug.Log("[NightRacer] smoke " + report.status + " exit " + report.exitCode);
            Application.Quit(report.exitCode);
        }
    }
}
