using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>Test obstacles: nothing in the way.</summary>
    public sealed class FreeSpaceObstacles : ICameraObstacles
    {
        public float FreeDistance(Vector3 origin, Vector3 direction, float maxDistance, float radius) { return maxDistance; }
    }

    /// <summary>Test obstacles: one infinite wall, the plane z = Z (solid for z &lt; Z), switched on and off. A sphere of 'radius' may come as close as 'radius' to the plane.</summary>
    public sealed class PlaneWallObstacles : ICameraObstacles
    {
        public bool Enabled = true;
        public float Z;

        public float FreeDistance(Vector3 origin, Vector3 direction, float maxDistance, float radius)
        {
            if (!Enabled || direction.z >= -1e-6f) return maxDistance;
            float t = (origin.z - Z - radius) / -direction.z;
            return Mathf.Clamp(t, 0f, maxDistance);
        }
    }

    /// <summary>A car on a circle (R 30 m, 15 m/s, heading follows the tangent): an analytic path for the frame-rate tests.</summary>
    public static class CircleCar
    {
        public const float R = 30f, V = 15f;
        public static readonly Vector3 BoundsCenter = new Vector3(0f, 0.65f, 0f), BoundsExtents = new Vector3(0.86f, 0.65f, 2.13f);

        public static CameraTarget At(double t, float yawRateScale = 1f)
        {
            double psi = V / R * t * yawRateScale;
            return new CameraTarget
            {
                Position = new Vector3((float)(R * (1.0 - Math.Cos(psi))), 0f, (float)(R * Math.Sin(psi))),
                Rotation = Quaternion.Euler(0f, (float)(psi * Mathf.Rad2Deg), 0f),
                Speed = V, BoundsCenter = BoundsCenter, BoundsExtents = BoundsExtents, HasBounds = true,
            };
        }

        /// <summary>The same circle but the yaw rate swings sinusoidally (steering inputs): psi(t) = w t + A sin(2 pi f t).</summary>
        public static CameraTarget Swinging(double t)
        {
            double w = V / R, a = 0.25, f = 0.4;
            double psi = w * t + a * Math.Sin(2.0 * Math.PI * f * t);
            double dpsi = w + a * 2.0 * Math.PI * f * Math.Cos(2.0 * Math.PI * f * t);
            // position by integrating numerically with a fine fixed step (analytic for the test, independent of the frame rate)
            return new CameraTarget
            {
                Position = IntegratePosition(t, w, a, f),
                Rotation = Quaternion.Euler(0f, (float)(psi * Mathf.Rad2Deg), 0f),
                Speed = V, BoundsCenter = BoundsCenter, BoundsExtents = BoundsExtents, HasBounds = true,
            };
        }

        static Vector3 IntegratePosition(double t, double w, double a, double f)
        {
            double x = 0, z = 0; const double h = 1e-3;
            int n = (int)Math.Round(t / h);
            for (int i = 0; i < n; i++)
            {
                double tm = (i + 0.5) * h;
                double psi = w * tm + a * Math.Sin(2.0 * Math.PI * f * tm);
                x += V * Math.Sin(psi) * h; z += V * Math.Cos(psi) * h;
            }
            return new Vector3((float)x, 0f, (float)z);
        }
    }

    /// <summary>Unit-level camera tests (RG-032): spring and FOV maths, settings, input bindings, profile logic. No scene objects are needed.</summary>
    public static class CameraUnitTests
    {
        public static readonly float[] Fps = { 30f, 60f, 144f };

        // tolerances, frozen in benchmarks/game-unity/camera/README.md before the measured run
        public const float TolStepResponse = 1e-5f;        // |smoothed - analytic| for a held target, relative to the step
        public const float TolRampLag = 1e-4f;             // |lag - speed / k| for a target moving at constant speed, absolute (in the unit of the value)
        public const float TolSplit = 1e-5f;               // one step of dt vs two of dt/2
        public const float TolPoseMm = 2f, TolPoseDeg = 0.02f, TolFovDeg = 0.01f;           // solver on the circle at 30 / 60 / 144 fps, constant yaw rate
        public const float TolSwingMm = 5f, TolSwingDeg = 0.05f;                              // same with a swinging yaw rate

        static readonly Quaternion Id = Quaternion.identity;

        // ------------------------------------------------------------------ spring maths

        public static void Spring(CameraReport r)
        {
            // 1) step response of a held target: 1 s at each frame rate against the analytic 1 - exp(-k t)
            const float k = 3.5f;
            var worst = new List<string>();
            float worstErr = 0f;
            foreach (float fps in Fps)
            {
                float dt = 1f / fps, x = 0f;
                int n = Mathf.RoundToInt(fps);
                for (int i = 0; i < n; i++) x = CameraMath.Smooth(x, 1f, k, dt);
                float err = Mathf.Abs(x - (1f - Mathf.Exp(-k)));
                worstErr = Mathf.Max(worstErr, err);
                if (err > TolStepResponse) worst.Add(fps + " fps " + CameraReport.F(err));
            }
            r.Metric("step_response_worst_error", worstErr);
            r.Check("held target: Smooth after 1 s equals 1 - exp(-k t) at 30 / 60 / 144 fps (tolerance " + TolStepResponse + ")", worst.Count == 0, "worst error " + CameraReport.F(worstErr) + " " + string.Join("; ", worst));

            // 2) splitting a frame in two gives the same value
            float one = CameraMath.Smooth(0.2f, 1f, k, 0.033f), two = CameraMath.Smooth(CameraMath.Smooth(0.2f, 1f, k, 0.0165f), 1f, k, 0.0165f);
            r.Check("Smooth composes: one step of dt equals two steps of dt/2 (tolerance " + TolSplit + ")", Mathf.Abs(one - two) < TolSplit, CameraReport.F(one) + " vs " + CameraReport.F(two));

            // 3) first-order hold: a target moving at constant speed leaves a lag of exactly speed / k at ANY frame rate
            const float speed = 29f;   // deg/s, about a 90 degree corner of R 30 m at 15 m/s
            var lagText = new List<string>();
            bool lagOk = true;
            foreach (float fps in Fps)
            {
                float dt = 1f / fps, x = 0f, tPrev = 0f;
                int n = Mathf.RoundToInt(fps * 4f);
                for (int i = 1; i <= n; i++)
                {
                    float tNew = speed * i * dt;
                    x = CameraMath.Follow(x, tPrev, tNew, k, dt);
                    tPrev = tNew;
                }
                float lag = tPrev - x, expected = speed / k, err = Mathf.Abs(lag - expected);
                lagText.Add(fps + " fps lag " + CameraReport.F(lag) + " (expected " + CameraReport.F(expected) + ")");
                if (err > TolRampLag * 10f) lagOk = false;   // the start transient has decayed to exp(-14) by 4 s
            }
            r.Check("ramp target: the lag of Follow settles at speed / k at 30 / 60 / 144 fps (tolerance " + (TolRampLag * 10f) + " deg)", lagOk, string.Join("; ", lagText));
            // plain sample-and-hold smoothing for comparison: the lag depends on dt (this is why Follow is used)
            var plain = new List<string>();
            foreach (float fps in Fps)
            {
                float dt = 1f / fps, x = 0f;
                int n = Mathf.RoundToInt(fps * 4f);
                float t = 0f;
                for (int i = 1; i <= n; i++) { t = speed * i * dt; x = CameraMath.Smooth(x, t, k, dt); }
                plain.Add(fps + " fps lag " + CameraReport.F(t - x));
            }
            r.notes.Add("for comparison, sample-and-hold smoothing of the same ramp settles at a lag that depends on dt: " + string.Join("; ", plain));

            // 4) angles across the +-180 wrap
            float a = 170f;
            for (int i = 0; i < 400; i++) a = CameraMath.SmoothAngle(a, -170f, 6f, 0.016f);
            float d = Mathf.Abs(Mathf.DeltaAngle(a, -170f));
            r.Check("SmoothAngle takes the short way across the +-180 degree wrap and converges", d < 0.01f, "final " + CameraReport.F(a) + " deg");

            // 5) the whole solver on a circle at 30 / 60 / 144 fps: same pose at the same times
            CameraSettings s = CameraSettings.BuiltIn();
            SolverAgreement(r, s, "constant yaw rate (R 30 m, 15 m/s)", t => CircleCar.At(t), TolPoseMm, TolPoseDeg, TolFovDeg);
            SolverAgreement(r, s, "swinging yaw rate (steering inputs, 0.4 Hz)", t => CircleCar.Swinging(t), TolSwingMm, TolSwingDeg, TolFovDeg);
        }

        static void SolverAgreement(CameraReport r, CameraSettings s, string label, Func<double, CameraTarget> car, float tolMm, float tolDeg, float tolFov)
        {
            float[] times = { 2f, 5f, 8f };
            var poses = new CameraPose[Fps.Length, times.Length];
            for (int f = 0; f < Fps.Length; f++)
            {
                var solver = new CameraSolver(s);
                var free = new FreeSpaceObstacles();
                float dt = 1f / Fps[f];
                int total = Mathf.RoundToInt(Fps[f] * times[times.Length - 1]);
                int next = 0;
                CameraPose pose = default;
                for (int i = 0; i <= total; i++)
                {
                    double t = i * (double)dt;
                    CameraTarget tg = car(t);
                    if (i == 0) solver.Update(dt, in tg, 0f, 0f, free, ref pose); else solver.Update(dt, in tg, 0f, 0f, free, ref pose);
                    if (next < times.Length && i == Mathf.RoundToInt(Fps[f] * times[next])) { poses[f, next] = pose; next++; }
                }
            }
            float maxMm = 0f, maxDeg = 0f, maxFov = 0f;
            for (int ti = 0; ti < times.Length; ti++)
                for (int f = 1; f < Fps.Length; f++)
                {
                    maxMm = Mathf.Max(maxMm, (poses[f, ti].Position - poses[0, ti].Position).magnitude * 1000f);
                    maxDeg = Mathf.Max(maxDeg, Quaternion.Angle(poses[f, ti].Rotation, poses[0, ti].Rotation));
                    maxFov = Mathf.Max(maxFov, Mathf.Abs(poses[f, ti].Fov - poses[0, ti].Fov));
                }
            r.Metric("solver_agreement_" + label.Substring(0, Mathf.Min(8, label.Length)).Trim().Replace(' ', '_') + "_position", maxMm, "mm");
            r.Metric("solver_agreement_" + label.Substring(0, Mathf.Min(8, label.Length)).Trim().Replace(' ', '_') + "_rotation", maxDeg, "deg");
            r.Check("solver on a circle, " + label + ": poses at t = 2, 5, 8 s agree between 30, 60 and 144 fps within " + tolMm + " mm / " + tolDeg + " deg / FOV " + tolFov + " deg",
                    maxMm <= tolMm && maxDeg <= tolDeg && maxFov <= tolFov, "max position difference " + CameraReport.F(maxMm) + " mm, rotation " + CameraReport.F(maxDeg) + " deg, FOV " + CameraReport.F(maxFov) + " deg");
        }

        // ------------------------------------------------------------------ FOV

        public static void Fov(CameraReport r)
        {
            CameraSettings s = CameraSettings.BuiltIn();
            foreach (CameraProfileKind kind in new[] { CameraProfileKind.Chase, CameraProfileKind.Bumper, CameraProfileKind.FreeLook, CameraProfileKind.Cockpit })
            {
                CameraProfileDto p = s.Profile(kind);
                bool mono = true, inRange = true;
                float prev = CameraMath.FovForSpeed(0f, p.fovRest, p.fovMax, p.fovSpeedMps);
                for (float v = 0f; v <= 200f; v += 0.05f)
                {
                    float f = CameraMath.FovForSpeed(v, p.fovRest, p.fovMax, p.fovSpeedMps);
                    if (f < prev - 1e-5f) mono = false;
                    if (f < p.fovRest - 1e-4f || f > p.fovMax + 1e-4f) inRange = false;
                    prev = f;
                }
                r.Check(kind + ": FOV is monotonic in speed (0..200 m/s in 0.05 steps) and stays between fovRest " + p.fovRest + " and fovMax " + p.fovMax, mono && inRange, "monotonic " + mono + ", in range " + inRange);
                float f0 = CameraMath.FovForSpeed(0f, p.fovRest, p.fovMax, p.fovSpeedMps), fAt = CameraMath.FovForSpeed(p.fovSpeedMps, p.fovRest, p.fovMax, p.fovSpeedMps), fOver = CameraMath.FovForSpeed(500f, p.fovRest, p.fovMax, p.fovSpeedMps);
                float fNeg = CameraMath.FovForSpeed(-12f, p.fovRest, p.fovMax, p.fovSpeedMps), fNan = CameraMath.FovForSpeed(float.NaN, p.fovRest, p.fovMax, p.fovSpeedMps), fInf = CameraMath.FovForSpeed(float.PositiveInfinity, p.fovRest, p.fovMax, p.fovSpeedMps);
                r.Check(kind + ": clamped ends (rest at 0 / negative / NaN, max at fovSpeedMps / above / +Inf)",
                        Mathf.Approximately(f0, p.fovRest) && Mathf.Approximately(fNeg, p.fovRest) && Mathf.Approximately(fNan, p.fovRest) && Mathf.Approximately(fAt, p.fovMax) && Mathf.Approximately(fOver, p.fovMax) && Mathf.Approximately(fInf, p.fovMax),
                        "0:" + f0 + " -12:" + fNeg + " NaN:" + fNan + " at:" + fAt + " 500:" + fOver + " Inf:" + fInf);
            }
            // the solver follows the speed without overshoot, at every frame rate, up and down
            foreach (float fps in Fps)
            {
                var solver = new CameraSolver(s);
                var free = new FreeSpaceObstacles();
                CameraProfileDto p = solver.Profile;
                float dt = 1f / fps, lo = float.MaxValue, hi = float.MinValue, last = 0f;
                CameraPose pose = default;
                int n = Mathf.RoundToInt(fps * 24f);
                for (int i = 0; i < n; i++)
                {
                    double t = i * (double)dt;
                    CameraTarget tg = CircleCar.At(t);
                    tg.Speed = t < 8.0 ? 0f : (t < 16.0 ? 80f : 0f);   // standstill, flat out, standstill
                    solver.Update(dt, in tg, 0f, 0f, free, ref pose);
                    lo = Mathf.Min(lo, pose.Fov); hi = Mathf.Max(hi, pose.Fov); last = pose.Fov;
                }
                r.Check(fps + " fps: FOV follows 0 -> 80 -> 0 m/s inside [rest, max] with no overshoot and returns to rest", lo >= p.fovRest - 1e-3f && hi <= p.fovMax + 1e-3f && Mathf.Abs(hi - p.fovMax) < 0.5f && Mathf.Abs(last - p.fovRest) < 0.5f,
                        "min " + CameraReport.F(lo) + " max " + CameraReport.F(hi) + " final " + CameraReport.F(last));
            }
        }

        // ------------------------------------------------------------------ settings

        sealed class WarningCounter : IDisposable
        {
            public int Warnings, Errors;
            public WarningCounter() { Application.logMessageReceived += Handler; }
            void Handler(string cond, string stack, LogType t) { if (t == LogType.Warning) Warnings++; else if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert) Errors++; }
            public void Dispose() { Application.logMessageReceived -= Handler; }
        }

        public static void Settings(CameraReport r, string reportDir, string cameraDefaultsPath, string inputDefaultsPath)
        {
            CameraSettings builtIn = CameraSettings.BuiltIn();
            r.Check("the built-in camera defaults are valid", builtIn.Validate().Count == 0, string.Join("; ", builtIn.Validate()));
            string json = File.Exists(cameraDefaultsPath) ? File.ReadAllText(cameraDefaultsPath) : null;
            r.Check("camera.default.json is present in StreamingAssets/Settings", json != null, cameraDefaultsPath);
            CameraSettingsResult shipped = CameraSettingsLoader.Parse(json, null);
            r.Check("camera.default.json parses and validates (source defaults-file, no messages)", shipped.DefaultsFileUsed && shipped.Messages.Count == 0 && shipped.Source == "defaults-file", shipped.Source + " " + string.Join("; ", shipped.Messages));
            r.Check("camera.default.json says the same as the built-in defaults", JsonUtility.ToJson(shipped.Settings) == JsonUtility.ToJson(builtIn));

            const string userOk = "{ \"startProfile\": \"bumper\", \"chase\": { \"offset\": { \"z\": -8.0 }, \"fovMax\": 90.0 }, \"freeLook\": { \"orbitYawRateDegS\": 200.0 } }";
            CameraSettingsResult ok = CameraSettingsLoader.Parse(json, userOk);
            CameraSettings u = ok.Settings;
            r.Check("a valid partial user file is applied (source defaults-file+user)", ok.UserFileUsed && ok.Source == "defaults-file+user" && ok.Messages.Count == 0, ok.Source + " " + string.Join("; ", ok.Messages));
            r.Check("the user file changes exactly the named members (nested objects, including the offset vector, are merged)",
                    u.startProfile == "bumper" && Mathf.Approximately(u.chase.offset.z, -8f) && Mathf.Approximately(u.chase.offset.y, builtIn.chase.offset.y) && Mathf.Approximately(u.chase.fovMax, 90f)
                    && Mathf.Approximately(u.chase.fovRest, builtIn.chase.fovRest) && Mathf.Approximately(u.freeLook.orbitYawRateDegS, 200f) && Mathf.Approximately(u.bumper.offset.z, builtIn.bumper.offset.z),
                    "start " + u.startProfile + ", chase offset " + u.chase.offset + ", fovMax " + u.chase.fovMax + ", fovRest " + u.chase.fovRest + ", orbit rate " + u.freeLook.orbitYawRateDegS);

            var invalid = new Dictionary<string, string>
            {
                { "malformed JSON", "{ this is not json" },
                { "empty file", "" },
                { "unknown start profile", "{ \"startProfile\": \"orbit\" }" },
                { "wrong version", "{ \"version\": 2 }" },
                { "fov above 120", "{ \"chase\": { \"fovMax\": 150 } }" },
                { "fovMax below fovRest", "{ \"chase\": { \"fovRest\": 80, \"fovMax\": 70 } }" },
                { "negative stiffness", "{ \"chase\": { \"positionStiffness\": -1 } }" },
                { "zero chase rotation stiffness", "{ \"chase\": { \"rotationStiffness\": 0 } }" },
                { "collision radius zero", "{ \"freeLook\": { \"collisionRadius\": 0 } }" },
                { "offset far away", "{ \"chase\": { \"offset\": { \"z\": -500 } } }" },
                { "pitch limits reversed", "{ \"freeLook\": { \"orbitPitchMinDeg\": 40, \"orbitPitchMaxDeg\": 10 } }" },
                { "switch blend too long", "{ \"switchBlendS\": 30 }" },
            };
            int rejectedRight = 0; var failures = new List<string>();
            foreach (var kv in invalid)
            {
                CameraSettingsResult res = CameraSettingsLoader.Parse(json, kv.Value);
                bool good = !res.UserFileUsed && res.Source == "defaults-file" && res.Messages.Count == 1 && JsonUtility.ToJson(res.Settings) == JsonUtility.ToJson(builtIn);
                if (good) rejectedRight++; else failures.Add(kv.Key + " -> " + res.Source + " " + string.Join("|", res.Messages));
            }
            r.Check("every invalid user file (" + invalid.Count + " cases) is rejected as a whole: defaults stay, exactly one message, no exception", rejectedRight == invalid.Count, string.Join("; ", failures));
            CameraSettingsResult shown = CameraSettingsLoader.Parse(json, "{ \"chase\": { \"fovMax\": 150 } }");
            r.notes.Add("example message: " + (shown.Messages.Count > 0 ? shown.Messages[0] : "none"));
            r.notes.Add("known limitation (as for the input settings): JsonUtility ignores unknown member names and wrong-typed values without an error");

            CameraSettingsResult none = CameraSettingsLoader.Parse(null, null);
            r.Check("missing defaults file: the built-in defaults, one message", none.Source == "built-in" && none.Messages.Count == 1 && JsonUtility.ToJson(none.Settings) == JsonUtility.ToJson(builtIn), none.Source + " " + string.Join("|", none.Messages));
            CameraSettingsResult broken = CameraSettingsLoader.Parse("{ nope", userOk);
            r.Check("broken defaults file + valid user file: the user file is applied on top of the built-in defaults", broken.UserFileUsed && broken.Source == "built-in+user" && broken.Messages.Count == 1, broken.Source + " " + string.Join("|", broken.Messages));

            // through the real file loader: ONE log line per rejected layer, no crash
            string dir = Path.Combine(reportDir, "settings-test");
            Directory.CreateDirectory(dir);
            string userFile = Path.Combine(dir, "camera.json");
            File.WriteAllText(userFile, "{ \"chase\": { \"fovMax\": 150 } }");
            using (var counter = new WarningCounter())
            {
                CameraSettingsResult bad = CameraSettingsLoader.Load(cameraDefaultsPath, userFile);
                r.Check("Load with an invalid user file on disk logs exactly one warning line, falls back to the defaults and does not throw", !bad.UserFileUsed && counter.Warnings == 1 && counter.Errors == 0 && JsonUtility.ToJson(bad.Settings) == JsonUtility.ToJson(builtIn), "warnings " + counter.Warnings + ", errors " + counter.Errors + ", source " + bad.Source);
            }
            File.WriteAllText(userFile, userOk);
            CameraSettingsResult good2 = CameraSettingsLoader.Load(cameraDefaultsPath, userFile);
            r.Check("Load(defaults file, user file) reads both files from disk", good2.UserFileUsed && good2.Settings.startProfile == "bumper", good2.Source);
            using (var counter = new WarningCounter())
            {
                CameraSettingsResult miss = CameraSettingsLoader.Load(Path.Combine(dir, "nonexistent-defaults.json"), Path.Combine(dir, "nonexistent-user.json"));
                r.Check("Load with both files missing gives the built-in defaults, one warning (the defaults file), no crash", miss.Source == "built-in" && counter.Warnings == 1, miss.Source + ", warnings " + counter.Warnings);
            }
            File.Delete(userFile);
            string user = CameraSettingsLoader.UserPath.Replace('\\', '/');
            string persistent = Application.persistentDataPath.Replace('\\', '/');
            r.Check("the user file is <player folder>/UserData/camera.json, not persistentDataPath", user.EndsWith("/UserData/camera.json") && !user.StartsWith(persistent), user + " (persistentDataPath " + persistent + ")");

            // the input settings that carry the camera bindings
            string inputJson = File.Exists(inputDefaultsPath) ? File.ReadAllText(inputDefaultsPath) : null;
            InputSettingsResult inShipped = InputSettingsLoader.Parse(inputJson, null);
            InputSettings inBuiltIn = InputSettings.BuiltIn();
            r.Check("input.default.json (with the camera bindings) parses and equals InputSettings.BuiltIn()", inShipped.DefaultsFileUsed && inShipped.Messages.Count == 0 && JsonUtility.ToJson(inShipped.Settings) == JsonUtility.ToJson(inBuiltIn), inShipped.Source + " " + string.Join("; ", inShipped.Messages));
            var inInvalid = new Dictionary<string, string>
            {
                { "unknown camera key", "{ \"keyboard\": { \"cameraNext\": [\"NoSuchKey\"] } }" },
                { "unknown look key", "{ \"keyboard\": { \"lookLeft\": [\"Zzz\"] } }" },
                { "lookX bound to a button", "{ \"gamepad\": { \"lookX\": \"A\" } }" },
                { "lookY bound to an X axis", "{ \"gamepad\": { \"lookY\": \"RightStickX\" } }" },
                { "unknown pad control for cameraNext", "{ \"gamepad\": { \"cameraNext\": \"Button9\" } }" },
                { "look deadzone out of range", "{ \"look\": { \"deadzone\": 2 } }" },
            };
            int inRejected = 0; var inFail = new List<string>();
            foreach (var kv in inInvalid)
            {
                InputSettingsResult res = InputSettingsLoader.Parse(inputJson, kv.Value);
                if (!res.UserFileUsed && res.Messages.Count >= 1 && JsonUtility.ToJson(res.Settings) == JsonUtility.ToJson(inBuiltIn)) inRejected++; else inFail.Add(kv.Key);
            }
            r.Check("invalid camera bindings in the user input file (" + inInvalid.Count + " cases) are rejected as a whole", inRejected == inInvalid.Count, string.Join("; ", inFail));
            InputSettingsResult inOk = InputSettingsLoader.Parse(inputJson, "{ \"keyboard\": { \"cameraNext\": [\"V\"], \"lookLeft\": [] }, \"gamepad\": { \"lookX\": \"LeftStickX\" } }");
            r.Check("valid camera bindings can be rebound or left unbound (empty list)", inOk.UserFileUsed && inOk.Settings.keyboard.cameraNext[0] == "V" && inOk.Settings.keyboard.lookLeft.Length == 0 && inOk.Settings.gamepad.lookX == "LeftStickX", inOk.Source + " " + string.Join("; ", inOk.Messages));
        }

        // ------------------------------------------------------------------ input bindings of the camera

        public static void InputBindings(CameraReport r, string inputDefaultsPath)
        {
            InputSettings s = InputSettingsLoader.Load(inputDefaultsPath, null).Settings.Clone();
            var kb = new FakeKeyboardBackend();
            var xi = new FakeXInputBackend { Connected = true };
            InputPipeline pipe = InputPipeline.Create(s, kb, xi);
            KeyboardMap map = KeyboardMap.From(s.keyboard);
            pipe.SetMode(InputDeviceMode.Keyboard);

            r.Check("default bindings resolve: keyboard C = camera next, J/L/I/K = look; pad Y = camera next, right stick = look",
                    map.CameraNext.Length == 1 && map.CameraNext[0] == KeyCode.C && map.LookLeft[0] == KeyCode.J && map.LookRight[0] == KeyCode.L && map.LookUp[0] == KeyCode.I && map.LookDown[0] == KeyCode.K
                    && PadMap.From(s.gamepad).CameraNext == PadControl.Y && PadMap.From(s.gamepad).LookX == PadControl.RightStickX && PadMap.From(s.gamepad).LookY == PadControl.RightStickY);

            kb.Press(KeyCode.C);
            pipe.Update(0.016f);
            bool first = pipe.Last.CameraNextPressed;
            pipe.Update(0.016f);
            bool heldSecond = pipe.Last.CameraNextPressed;
            kb.Release(KeyCode.C); pipe.Update(0.016f); kb.Press(KeyCode.C); pipe.Update(0.016f);
            bool again = pipe.Last.CameraNextPressed;
            kb.Release(KeyCode.C);
            r.Check("keyboard C: one edge per press (not repeated while held), a second press gives a second edge", first && !heldSecond && again && pipe.Stats.CameraNextPresses == 2, "first " + first + ", held " + heldSecond + ", again " + again + ", counted " + pipe.Stats.CameraNextPresses);

            kb.Press(KeyCode.J); pipe.Update(0.016f); float left = pipe.Last.LookX; kb.Release(KeyCode.J);
            kb.Press(KeyCode.L); pipe.Update(0.016f); float right = pipe.Last.LookX; kb.Release(KeyCode.L);
            kb.Press(KeyCode.I); pipe.Update(0.016f); float up = pipe.Last.LookY; kb.Release(KeyCode.I);
            kb.Press(KeyCode.K); pipe.Update(0.016f); float down = pipe.Last.LookY; kb.Release(KeyCode.K);
            pipe.Update(0.016f);
            r.Check("keyboard look keys give -1 / +1 on X and +1 / -1 on Y, and 0 when released", left == -1f && right == 1f && up == 1f && down == -1f && pipe.Last.LookX == 0f && pipe.Last.LookY == 0f, "J " + left + ", L " + right + ", I " + up + ", K " + down);

            // gamepad
            pipe.SetMode(InputDeviceMode.Gamepad);
            xi.SetButton(PadControl.Y, true); pipe.Update(0.016f);
            bool padFirst = pipe.Last.CameraNextPressed;
            pipe.Update(0.016f);
            bool padHeld = pipe.Last.CameraNextPressed;
            xi.SetButton(PadControl.Y, false); pipe.Update(0.016f);
            r.Check("pad Y: one edge per press", padFirst && !padHeld, "first " + padFirst + ", held " + padHeld);
            xi.SetRightStick(0.5f, -0.8f); pipe.Update(0.016f);
            float expectX = InputProcessor.Shape(0.5f, s.look), expectY = InputProcessor.Shape(-0.8f, s.look);
            r.Check("pad right stick goes through the look shaping, tolerance 1e-3 for the 16-bit stick quantisation (deadzone " + s.look.deadzone + ", curve " + s.look.curve + "): X " + CameraReport.F(expectX) + ", Y " + CameraReport.F(expectY),
                    Mathf.Abs(pipe.Last.LookX - expectX) < 1e-3f && Mathf.Abs(pipe.Last.LookY - expectY) < 1e-3f && expectX > 0f && expectY < 0f, "X " + CameraReport.F(pipe.Last.LookX) + ", Y " + CameraReport.F(pipe.Last.LookY));
            xi.SetRightStick(0.1f, -0.1f); pipe.Update(0.016f);
            r.Check("a stick inside the deadzone gives 0", pipe.Last.LookX == 0f && pipe.Last.LookY == 0f);
            xi.SetRightStick(0f, 0f); xi.SetSticks(1f, 1f); pipe.Update(0.016f);
            r.Check("the LEFT stick does not move the look axes", pipe.Last.LookX == 0f && pipe.Last.LookY == 0f);
            // no device-choice side effect: look/camera input alone must not switch the device in auto mode (activity is steering / pedals / buttons only)
            var pipeAuto = InputPipeline.Create(s, kb, xi);
            xi.SetSticks(0f, 0f); xi.SetRightStick(1f, 1f); xi.SetButton(PadControl.Y, true);
            pipeAuto.Update(0.016f);
            r.Check("in auto mode the right stick and Y alone do not steal the active device from the keyboard", pipeAuto.Active == InputDeviceKind.Keyboard, pipeAuto.Active.ToString());
            xi.SetRightStick(0f, 0f); xi.SetButton(PadControl.Y, false);

            // non-finite look values are neutralised and counted
            var scripted = new ScriptedSource(InputDeviceKind.Keyboard);
            var pipeS = new InputPipeline(scripted, new ScriptedSource(InputDeviceKind.Gamepad) { Available = false }, s);
            scripted.Value.LookX = float.NaN; scripted.Value.LookY = float.PositiveInfinity;
            pipeS.Update(0.016f);
            r.Check("NaN / Inf look values become 0 and are counted", pipeS.Last.LookX == 0f && pipeS.Last.LookY == 0f && pipeS.Stats.NonFiniteRaw >= 2, "counted " + pipeS.Stats.NonFiniteRaw);
        }

        // ------------------------------------------------------------------ profile logic

        static CameraPose Run(CameraSolver solver, ICameraObstacles obstacles, float fps, double t0, double t1, Func<double, CameraTarget> car, float lookX = 0f, float lookY = 0f, Action<double, CameraPose> each = null)
        {
            float dt = 1f / fps;
            CameraPose pose = solver.Last;
            int n = Mathf.RoundToInt((float)(t1 - t0) * fps);
            for (int i = 1; i <= n; i++)
            {
                double t = t0 + i * (double)dt;
                CameraTarget tg = car(t);
                solver.Update(dt, in tg, lookX, lookY, obstacles, ref pose);
                each?.Invoke(t, pose);
            }
            return pose;
        }

        public static void Profiles(CameraReport r)
        {
            CameraSettings s = CameraSettings.BuiltIn();
            var free = new FreeSpaceObstacles();

            // order of the cycle
            var solver = new CameraSolver(s);
            var order = new List<CameraProfileKind> { solver.Kind };
            for (int i = 0; i < 4; i++) { solver.SetProfile(solver.Next()); order.Add(solver.Kind); }
            r.Check("camera-next cycles chase -> bumper -> freeLook -> cockpit -> chase",
                    order[0] == CameraProfileKind.Chase && order[1] == CameraProfileKind.Bumper && order[2] == CameraProfileKind.FreeLook && order[3] == CameraProfileKind.Cockpit && order[4] == CameraProfileKind.Chase && solver.Switches == 4,
                    string.Join(" -> ", order));
            solver.SetProfile(solver.Kind);
            r.Check("setting the active profile again is not a switch", solver.Switches == 4);

            // bumper is fixed to the car: constant pose in the car frame while the car moves
            var bump = new CameraSolver(s);
            bump.SetProfile(CameraProfileKind.Bumper);
            float maxDev = 0f;
            Vector3 expectLocal = s.bumper.offset;
            Run(bump, free, 60f, 0.0, 6.0, t => CircleCar.At(t), 0f, 0f, (t, pose) =>
            {
                if (t < 0.5) return;
                CameraTarget tg = CircleCar.At(t);
                Vector3 local = Quaternion.Inverse(tg.Rotation) * (pose.Position - tg.Position);
                maxDev = Mathf.Max(maxDev, (local - expectLocal).magnitude);
            });
            r.Check("bumper camera is rigid in the car frame: position error against the profile offset " + CameraReport.F(maxDev * 1000f) + " mm (tolerance 0.1 mm)", maxDev < 1e-4f, CameraReport.F(maxDev * 1000f) + " mm");

            // continuity of the pose across switches (every profile) and the blend ends on the target pose
            var sw = new CameraSolver(s);
            float prevStepMax = 0f, maxStepOutsideBlend = 0f;
            Vector3 prevPos = Vector3.zero; bool havePrev = false;
            double tNow = 0.0;
            int blendFrames = 0;
            string worstWhere = "";
            var kinds = new[] { CameraProfileKind.Bumper, CameraProfileKind.FreeLook, CameraProfileKind.Chase };
            bool endsOnTarget = true;
            Run(sw, free, 60f, 0.0, 3.0, t => CircleCar.At(t), 0f, 0f, (t, pose) => { prevPos = pose.Position; havePrev = true; tNow = t; });
            foreach (CameraProfileKind k in kinds)
            {
                sw.SetProfile(k);
                double tEnd = tNow + 3.0;
                Run(sw, free, 60f, tNow, tEnd, t => CircleCar.At(t), 0f, 0f, (t, pose) =>
                {
                    float step = (pose.Position - prevPos).magnitude;
                    if (sw.BlendActive) { blendFrames++; prevStepMax = Mathf.Max(prevStepMax, step); } else if (step > maxStepOutsideBlend) { maxStepOutsideBlend = step; worstWhere = "t=" + CameraReport.F(t) + " kind " + sw.Kind; }
                    prevPos = pose.Position; tNow = t;
                });
                // compare with a solver that has run on this profile alone
                var alone = new CameraSolver(s); alone.SetProfile(k);
                CameraPose a = Run(alone, free, 60f, 0.0, tNow, t => CircleCar.At(t));
                CameraPose b = sw.Last;
                float d = (a.Position - b.Position).magnitude * 1000f;
                if (d > 5f) endsOnTarget = false;
                r.Metric("blend_end_difference_" + k, d, "mm");
            }
            r.Metric("blend_max_camera_step_per_frame_60fps", prevStepMax, "m");
            r.Metric("max_camera_step_per_frame_outside_blend_60fps", maxStepOutsideBlend, "m");
            r.Check("after each switch (chase -> bumper -> freeLook -> chase) the blend ends within 5 mm of the profile's own pose", endsOnTarget && blendFrames > 0, blendFrames + " blend frames");
            r.Check("the camera never jumps: the largest per-frame step during blends (" + CameraReport.F(prevStepMax) + " m at 60 fps) and outside them (" + CameraReport.F(maxStepOutsideBlend) + " m, at " + worstWhere + ") stay below 1.5 m (the car itself moves 0.25 m per frame)",
                    prevStepMax < 1.5f && maxStepOutsideBlend < 1.5f && !float.IsNaN(prevStepMax), "blend max " + CameraReport.F(prevStepMax) + " m/frame, outside " + CameraReport.F(maxStepOutsideBlend) + " m/frame at " + worstWhere);
            r.notes.Add("largest per-frame camera step outside a blend: " + CameraReport.F(maxStepOutsideBlend) + " m at " + worstWhere);

            // the blend path never enters the car box: every transition of the cycle, both directions, and the guard never has to act
            var arc = new CameraSolver(s);
            float minMargin = float.MaxValue;
            double tArc = 2.0;
            Run(arc, free, 60f, 0.0, tArc, t => CircleCar.At(t));
            arc.SetProfile(CameraProfileKind.Chase);   // already chase: nothing happens
            var cycle = new[] { CameraProfileKind.Bumper, CameraProfileKind.FreeLook, CameraProfileKind.Chase, CameraProfileKind.Bumper, CameraProfileKind.Chase, CameraProfileKind.FreeLook, CameraProfileKind.Bumper, CameraProfileKind.FreeLook };
            foreach (CameraProfileKind k in cycle)
            {
                arc.SetProfile(k);
                Run(arc, free, 60f, tArc, tArc + 1.5, t => CircleCar.At(t), 0f, 0f, (t, pose) =>
                {
                    CameraTarget tg = CircleCar.At(t);
                    Vector3 q = Quaternion.Inverse(tg.Rotation) * (pose.Position - tg.Position) - tg.BoundsCenter;
                    minMargin = Mathf.Min(minMargin, CameraProbe.BoxDistance(q, tg.BoundsExtents) - 0.227f);
                });
                tArc += 1.5;
            }
            r.Check("all " + cycle.Length + " profile transitions: the near-plane sphere stays at least " + s.carClearanceM + " m outside the car box in every frame of every blend", minMargin >= s.carClearanceM - 1e-3f, "minimum " + CameraReport.F(minMargin) + " m");
            r.Check("the blends go around the car: the last-resort guard never had to lift the camera (" + arc.SafetyPushes + " times)", arc.SafetyPushes == 0, arc.SafetyPushes + "");

            // cockpit: cuts without blending through the car body, and matches either CockpitEye or cockpit.offset
            var ck = new CameraSolver(s);
            CameraTarget ckDefault = CircleCar.At(0.0);
            CameraPose ckPose = default;
            ck.Update(1f / 60f, in ckDefault, 0f, 0f, free, ref ckPose);
            bool cockpitCutOk = true;
            foreach (CameraProfileKind targetKind in new[] { CameraProfileKind.Cockpit, CameraProfileKind.FreeLook, CameraProfileKind.Cockpit, CameraProfileKind.Bumper, CameraProfileKind.Cockpit, CameraProfileKind.Chase })
            {
                ck.SetProfile(targetKind);
                if (ck.BlendActive) cockpitCutOk = false;
                ck.Update(1f / 60f, in ckDefault, 0f, 0f, free, ref ckPose);
                if (ck.Info.Blending) cockpitCutOk = false;
            }
            r.Check("transitions crossing cockpit cut without blending through the car body", cockpitCutOk && ck.SafetyPushes == 0, "blending cut ok " + cockpitCutOk + ", pushes " + ck.SafetyPushes);

            ck.SetProfile(CameraProfileKind.Cockpit);
            ck.Update(1f / 60f, in ckDefault, 0f, 0f, free, ref ckPose);
            Vector3 expectDefaultEye = ckDefault.Position + ckDefault.Rotation * s.cockpit.offset;
            Quaternion expectDefaultRot = ckDefault.Rotation * Quaternion.Euler(s.cockpit.pitchDeg, 0f, 0f);
            CameraTarget ckCustom = CircleCar.At(1.0);
            ckCustom.CockpitEye = new Vector3(0.32f, 1.08f, -0.10f);
            ckCustom.CockpitRotation = Quaternion.Euler(2.5f, 0f, 0f);
            ckCustom.HasCockpitPose = true;
            ck.Update(1f / 60f, in ckCustom, 0f, 0f, free, ref ckPose);
            Vector3 expectCustomEye = ckCustom.Position + ckCustom.Rotation * ckCustom.CockpitEye;
            Quaternion expectCustomRot = ckCustom.Rotation * ckCustom.CockpitRotation;
            ck.SetProfile(CameraProfileKind.Cockpit);
            ck.Update(1f / 60f, in ckDefault, 0f, 0f, free, ref ckPose);
            float defaultPosErr = (ckPose.Position - expectDefaultEye).magnitude;
            float defaultRotErr = Quaternion.Angle(ckPose.Rotation, expectDefaultRot);
            ck.Update(1f / 60f, in ckCustom, 0f, 0f, free, ref ckPose);
            float customPosErr = (ckPose.Position - expectCustomEye).magnitude;
            float customRotErr = Quaternion.Angle(ckPose.Rotation, expectCustomRot);
            r.Check("cockpit pose matches cockpit.offset (placeholder) and CockpitEye (custom)",
                    defaultPosErr < 1e-4f && defaultRotErr < 0.01f && customPosErr < 1e-4f && customRotErr < 0.01f,
                    "default err " + CameraReport.F(defaultPosErr) + " m / " + CameraReport.F(defaultRotErr) + " deg, custom err " + CameraReport.F(customPosErr) + " m / " + CameraReport.F(customRotErr) + " deg");

            // downhill grade compensation & Reset()
            var dh = new CameraSolver(s);
            CameraTarget flatTarget = CircleCar.At(0.0);
            CameraTarget downTarget = flatTarget;
            downTarget.Rotation = Quaternion.Euler(14f, 0f, 0f);
            CameraPose flatPose = default, downPose = default, resetFlatPose = default;
            var dhFlat = new CameraSolver(s);
            dhFlat.Update(1f / 60f, in flatTarget, 0f, 0f, free, ref flatPose);
            for (int i = 0; i < 60; i++) dh.Update(1f / 60f, in downTarget, 0f, 0f, free, ref downPose);
            float downLift = downPose.Position.y - flatPose.Position.y;
            float downPitch = Mathf.DeltaAngle(0f, downPose.Rotation.eulerAngles.x);
            float flatPitch = Mathf.DeltaAngle(0f, flatPose.Rotation.eulerAngles.x);
            dh.Reset();
            dh.Update(1f / 60f, in flatTarget, 0f, 0f, free, ref resetFlatPose);
            float resetErr = (resetFlatPose.Position - flatPose.Position).magnitude;
            r.Check("downhill chase lifts camera above uphill road and pitches down, and Reset() clears downhill grade",
                    downLift > 0.8f && downPitch > flatPitch + 4f && resetErr < 1e-4f,
                    "lift " + CameraReport.F(downLift) + " m, pitch " + CameraReport.F(flatPitch) + " -> " + CameraReport.F(downPitch) + " deg, reset err " + CameraReport.F(resetErr) + " m");

            // uphill grade compensation, deadband & Reset()
            var uh = new CameraSolver(s);
            CameraTarget upTarget = flatTarget;
            upTarget.Rotation = Quaternion.Euler(-14f, 0f, 0f);
            CameraPose upPose = default, upResetFlatPose = default, deadbandPose = default;
            for (int i = 0; i < 60; i++) uh.Update(1f / 60f, in upTarget, 0f, 0f, free, ref upPose);
            float upDrop = flatPose.Position.y - upPose.Position.y;
            float upPitch = Mathf.DeltaAngle(0f, upPose.Rotation.eulerAngles.x);
            float upHeight = upPose.Position.y - upTarget.Position.y;
            uh.Reset();
            uh.Update(1f / 60f, in flatTarget, 0f, 0f, free, ref upResetFlatPose);
            float upResetPosErr = (upResetFlatPose.Position - flatPose.Position).magnitude;
            float upResetRotErr = Quaternion.Angle(upResetFlatPose.Rotation, flatPose.Rotation);
            CameraTarget mildUpTarget = flatTarget;
            mildUpTarget.Rotation = Quaternion.Euler(-1.5f, 0f, 0f);
            var uhDeadband = new CameraSolver(s);
            uhDeadband.Update(1f / 60f, in mildUpTarget, 0f, 0f, free, ref deadbandPose);
            float deadbandPosErr = (deadbandPose.Position - flatPose.Position).magnitude;
            float deadbandRotErr = Quaternion.Angle(deadbandPose.Rotation, flatPose.Rotation);
            r.Check("uphill chase lowers camera above roof and pitches up along climb, deadband & Reset() preserve flat baseline",
                    upDrop > 0.4f && upHeight >= 1.80f - 1e-3f && upPitch < flatPitch - 6f && uh.SafetyPushes == 0
                    && upResetPosErr < 1e-4f && upResetRotErr < 0.01f && deadbandPosErr < 1e-4f && deadbandRotErr < 0.01f,
                    "height " + CameraReport.F(upHeight) + " m, drop " + CameraReport.F(upDrop) + " m, pitch " + CameraReport.F(flatPitch) + " -> " + CameraReport.F(upPitch) + " deg, pushes " + uh.SafetyPushes + ", reset " + CameraReport.F(upResetPosErr) + " m / " + CameraReport.F(upResetRotErr) + " deg, deadband " + CameraReport.F(deadbandPosErr) + " m");

            // free-look orbit: rate, limits, recentring
            var fl = new CameraSolver(s);
            fl.SetProfile(CameraProfileKind.FreeLook);
            Run(fl, free, 60f, 0.0, 1.0, t => CircleCar.At(t));
            float yaw0 = fl.OrbitYawDeg;
            Run(fl, free, 60f, 1.0, 2.0, t => CircleCar.At(t), 0.5f, 0f);
            float yawDelta = Mathf.DeltaAngle(yaw0, fl.OrbitYawDeg);
            float expectDelta = 0.5f * s.freeLook.orbitYawRateDegS;
            Run(fl, free, 60f, 2.0, 5.0, t => CircleCar.At(t), 0f, 1f);
            float pitchMax = fl.OrbitPitchDeg;
            Run(fl, free, 60f, 5.0, 12.0, t => CircleCar.At(t));
            float yawBack = Mathf.Abs(fl.OrbitYawDeg), pitchBack = Mathf.Abs(fl.OrbitPitchDeg);
            r.Check("free-look: stick 0.5 for 1 s turns the orbit by " + CameraReport.F(expectDelta) + " deg (rate " + s.freeLook.orbitYawRateDegS + " deg/s)", Mathf.Abs(yawDelta - expectDelta) < 0.5f, CameraReport.F(yawDelta) + " deg");
            r.Check("free-look: pitch is clamped to orbitPitchMaxDeg " + s.freeLook.orbitPitchMaxDeg, Mathf.Approximately(pitchMax, s.freeLook.orbitPitchMaxDeg), CameraReport.F(pitchMax) + " deg");
            r.Check("free-look: releasing the stick eases the orbit back behind the car (within 1 deg after 7 s)", yawBack < 1f && pitchBack < 1f, "yaw " + CameraReport.F(yawBack) + ", pitch " + CameraReport.F(pitchBack));
            // chase ignores look input
            var ch = new CameraSolver(s);
            Run(ch, free, 60f, 0.0, 2.0, t => CircleCar.At(t), 1f, 1f);
            r.Check("the chase profile ignores the look axes", Mathf.Approximately(ch.OrbitYawDeg, 0f) && Mathf.Approximately(ch.OrbitPitchDeg, 0f));

            // teleport / reset: a jump of the car snaps the camera
            var tp = new CameraSolver(s);
            Run(tp, free, 60f, 0.0, 2.0, t => CircleCar.At(t));
            CameraTarget far = CircleCar.At(0.0); far.Position += new Vector3(200f, 0f, 300f);
            CameraPose pAfter = default;
            tp.Update(1f / 60f, in far, 0f, 0f, free, ref pAfter);
            var fresh = new CameraSolver(s);
            CameraPose pFresh = default;
            fresh.Update(1f / 60f, in far, 0f, 0f, free, ref pFresh);
            r.Check("a teleport of the car (200 m) snaps the camera to the pose a fresh camera would have (no flight across the map)", (pAfter.Position - pFresh.Position).magnitude < 1e-3f && Quaternion.Angle(pAfter.Rotation, pFresh.Rotation) < 0.01f, CameraReport.F((pAfter.Position - pFresh.Position).magnitude) + " m");
        }

        // ------------------------------------------------------------------ collision avoidance (fake wall)

        public static void Collision(CameraReport r)
        {
            CameraSettings s = CameraSettings.BuiltIn();
            float k = s.collisionEaseOutStiffness;
            foreach (float fps in Fps)
            {
                // the car stands still facing +Z; a wall plane at z = -3 (the chase camera wants to be 6.2 m behind)
                var wall = new PlaneWallObstacles { Z = -3f, Enabled = true };
                var solver = new CameraSolver(s);
                Func<double, CameraTarget> still = t => { CameraTarget tg = CircleCar.At(0.0); tg.Speed = 0f; return tg; };
                float dt = 1f / fps;
                CameraPose pose = default;
                CameraTarget tgt = still(0);
                bool neverBehind = true;
                float minZ = float.MaxValue;
                for (int i = 0; i < Mathf.RoundToInt(fps * 2f); i++)
                {
                    solver.Update(dt, in tgt, 0f, 0f, wall, ref pose);
                    minZ = Mathf.Min(minZ, pose.Position.z);
                    if (pose.Position.z < wall.Z + s.chase.collisionRadius - 1e-3f) neverBehind = false;
                }
                bool pulledAtOnce = solver.Info.CollisionPull && solver.Info.UsedRatio < 0.7f;
                r.Check(fps + " fps: with a wall 3 m behind the car the camera sphere never gets closer than its radius " + s.chase.collisionRadius + " m to the wall (min z " + CameraReport.F(minZ) + " vs wall " + wall.Z + ")", neverBehind && pulledAtOnce, "used ratio " + CameraReport.F(solver.Info.UsedRatio));

                // pull-in is immediate: move the wall in after a free period, the very next frame is already clear of it
                var solver2 = new CameraSolver(s);
                wall.Enabled = false;
                for (int i = 0; i < Mathf.RoundToInt(fps * 3f); i++) solver2.Update(dt, in tgt, 0f, 0f, wall, ref pose);
                wall.Enabled = true; wall.Z = -2f;
                solver2.Update(dt, in tgt, 0f, 0f, wall, ref pose);
                r.Check(fps + " fps: pull-in is immediate: the first frame after the wall appears is already outside it", pose.Position.z >= wall.Z + s.chase.collisionRadius - 1e-3f, "camera z " + CameraReport.F(pose.Position.z) + " (wall " + wall.Z + ")");

                // ease-out: remove the wall, 63 % of the way back after 1/k seconds, independent of the frame rate
                wall.Enabled = false;
                float rStart = solver2.Info.UsedRatio;
                float tEase = 1f / k;
                int n = Mathf.RoundToInt(fps * tEase);
                float prev = rStart; bool monotonic = true;
                for (int i = 0; i < n; i++)
                {
                    solver2.Update(dt, in tgt, 0f, 0f, wall, ref pose);
                    if (solver2.Info.UsedRatio < prev - 1e-6f) monotonic = false;
                    prev = solver2.Info.UsedRatio;
                }
                float expected = rStart + (1f - rStart) * (1f - Mathf.Exp(-k * n * dt));
                r.Check(fps + " fps: after the wall is gone the camera eases back out slowly (monotonic; ratio " + CameraReport.F(rStart) + " -> " + CameraReport.F(prev) + " after " + CameraReport.F(n * dt) + " s, expected " + CameraReport.F(expected) + ")", monotonic && Mathf.Abs(prev - expected) < 0.01f && prev < 0.9f, "ratio " + CameraReport.F(prev));
            }

            // the guard: a wall right behind the pivot pulls the camera into the car; it must be lifted out and stay outside the box
            var wall2 = new PlaneWallObstacles { Z = -0.4f, Enabled = true };
            var sg = new CameraSolver(s);
            CameraTarget g = CircleCar.At(0.0);
            CameraPose pg = default;
            float minM = float.MaxValue;
            for (int i = 0; i < 60; i++)
            {
                sg.Update(1f / 60f, in g, 0f, 0f, wall2, ref pg);
                Vector3 q = Quaternion.Inverse(g.Rotation) * (pg.Position - g.Position) - g.BoundsCenter;
                minM = Mathf.Min(minM, CameraProbe.BoxDistance(q, g.BoundsExtents) - 0.227f);
            }
            r.Check("a wall almost touching the car's rear: the camera is lifted out of the car box (margin >= " + s.carClearanceM + " m in every frame, guard fired " + sg.SafetyPushes + " times)", minM >= s.carClearanceM - 1e-3f && sg.SafetyPushes > 0, "min margin " + CameraReport.F(minM) + " m");
            r.notes.Add("the guard case is an extreme (wall 0.4 m behind the pivot); in the drive tests the guard count is reported separately and is expected to be 0 in normal driving");
        }
    }
}
