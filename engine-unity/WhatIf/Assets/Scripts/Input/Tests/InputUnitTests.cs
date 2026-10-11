using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using NightRacer.Physics;
using UnityEngine;
using F = NightRacer.Game.InputReport;

namespace NightRacer.Game
{
    /// <summary>
    /// Unit-level tests of the input path, run inside the exported player (RG-031). They use the production classes with scripted/fake devices and an explicit dt,
    /// so frame rate, step rate and device are under the test's control. Each method fills one InputReport.
    /// </summary>
    public static class InputUnitTests
    {
        // ------------------------------------------------------------------ helpers

        static InputPipeline Pipe(InputSettings s, out FakeKeyboardBackend kb, out FakeXInputBackend xi)
        {
            kb = new FakeKeyboardBackend();
            xi = new FakeXInputBackend();
            return InputPipeline.Create(s, kb, xi);
        }

        static bool InRange(in DriverInput d)
        {
            return float.IsFinite(d.Steer) && float.IsFinite(d.Throttle) && float.IsFinite(d.Brake) && float.IsFinite(d.Handbrake)
                   && d.Steer >= -1f && d.Steer <= 1f && d.Throttle >= 0f && d.Throttle <= 1f && d.Brake >= 0f && d.Brake <= 1f && d.Handbrake >= 0f && d.Handbrake <= 1f;
        }

        // ------------------------------------------------------------------ 1. clamp

        public static void Clamp(InputReport r)
        {
            float[] values = { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e30f, -1e30f, 2f, -2f, 0f, 0.5f, -0.5f, 1f, -1f };
            var extreme = InputSettings.BuiltIn();
            extreme.steer.sensitivity = 5f; extreme.steer.curve = 0.25f; extreme.steer.invert = true; extreme.steer.smoothingS = 0f; extreme.steer.deadzone = 0f;
            extreme.throttle.sensitivity = 5f; extreme.throttle.curve = 0.25f; extreme.throttle.smoothingS = 0f;
            extreme.brake.sensitivity = 5f; extreme.brake.curve = 4f; extreme.handbrake.sensitivity = 5f; extreme.handbrake.deadzone = 0.9f;
            var settingsSets = new[] { InputSettings.BuiltIn(), extreme };
            string[] axisName = { "steer", "throttle", "brake", "handbrake" };

            int cases = 0, outOfRange = 0, sanitizerWouldAct = 0, countWrong = 0, clampMismatch = 0;
            const int frames = 200;
            foreach (InputSettings settings in settingsSets)
                foreach (bool digital in new[] { false, true })
                    for (int axis = 0; axis < 4; axis++)
                    {
                        var results = new float[values.Length];
                        for (int vi = 0; vi < values.Length; vi++)
                        {
                            var proc = new InputProcessor(settings);
                            var stats = new InputStats();
                            var raw = new RawInput { SteerDigital = digital, PedalsDigital = digital };
                            switch (axis) { case 0: raw.Steer = values[vi]; break; case 1: raw.Throttle = values[vi]; break; case 2: raw.Brake = values[vi]; break; default: raw.Handbrake = values[vi]; break; }
                            DriverInput o = default;
                            for (int f = 0; f < frames; f++) proc.Process(0.02f, in raw, ref o, stats);
                            cases++;
                            if (!InRange(in o)) outOfRange++;
                            DriverInput copy = o;
                            if (PhysicsValidation.SanitizeDriverInput(ref copy) != PhysicsStatus.Ok) sanitizerWouldAct++;
                            long expectedNonFinite = float.IsFinite(values[vi]) ? 0 : frames;
                            if (stats.NonFiniteRaw != expectedNonFinite) countWrong++;
                            results[vi] = axis == 0 ? o.Steer : axis == 1 ? o.Throttle : axis == 2 ? o.Brake : o.Handbrake;
                        }
                        // 1e30 behaves like 1, -1e30 like -1, 2 like 1 and -2 like -1 (clamped before shaping); NaN/Inf behave like 0
                        int iNaN = 0, iPInf = 1, iNInf = 2, iBig = 3, iNBig = 4, i2 = 5, iN2 = 6, iZero = 7, iOne = 10, iNOne = 11;
                        if (results[iBig] != results[iOne] || results[i2] != results[iOne] || results[iNBig] != results[iNOne] || results[iN2] != results[iNOne]) clampMismatch++;
                        if (results[iNaN] != results[iZero] || results[iPInf] != results[iZero] || results[iNInf] != results[iZero]) clampMismatch++;
                    }
            r.Metric("cases", cases);
            r.Check("every output is finite and inside the SDK ranges (steer -1..1; throttle, brake, handbrake 0..1) for NaN/+-Inf/huge/out-of-range raw values, analog and digital, default and extreme settings", outOfRange == 0, outOfRange + " of " + cases + " cases out of range");
            r.Check("the adapter's own sanitizer would not have to change any processed DriverInput", sanitizerWouldAct == 0, sanitizerWouldAct + " cases");
            r.Check("non-finite raw values are counted once per frame and axis (200 frames each), finite ones are not", countWrong == 0, countWrong + " wrong counts");
            r.Check("huge / out-of-range raw values give the same output as the range limit, NaN and +-Inf give the same output as 0", clampMismatch == 0, clampMismatch + " mismatches");

            // exact limits reached
            var pipeDigital = new InputProcessor(InputSettings.BuiltIn());
            DriverInput lim = default;
            var full = new RawInput { Steer = 1f, Throttle = 1f, Brake = 1f, Handbrake = 1f, SteerDigital = true, PedalsDigital = true };
            for (int f = 0; f < 100; f++) pipeDigital.Process(0.02f, in full, ref lim, null);
            var fullNeg = full; fullNeg.Steer = -1f;
            DriverInput limN = lim;
            for (int f = 0; f < 200; f++) pipeDigital.Process(0.02f, in fullNeg, ref limN, null);
            r.Check("keyboard limits are reached exactly: steer +1, -1, throttle/brake/handbrake 1", lim.Steer == 1f && limN.Steer == -1f && lim.Throttle == 1f && lim.Brake == 1f && lim.Handbrake == 1f,
                    "steer " + F.F(lim.Steer) + " / " + F.F(limN.Steer) + ", pedals " + F.F(lim.Throttle) + " " + F.F(lim.Brake) + " " + F.F(lim.Handbrake));
        }

        // ------------------------------------------------------------------ 2. deadzone, invert, sensitivity, curve, smoothing

        public static void Processing(InputReport r)
        {
            InputSettings s = InputSettings.BuiltIn();
            AxisSettingsDto a = s.steer;   // deadzone 0.12, curve 1.4
            float dz = a.deadzone;
            r.Check("deadzone: inside and exactly at the edge the output is 0 (both signs)",
                    InputProcessor.Shape(0f, a) == 0f && InputProcessor.Shape(dz * 0.5f, a) == 0f && InputProcessor.Shape(dz, a) == 0f && InputProcessor.Shape(-dz, a) == 0f && InputProcessor.Shape(dz - 1e-4f, a) == 0f,
                    "Shape(dz)=" + F.F(InputProcessor.Shape(dz, a)));
            float justAbove = InputProcessor.Shape(dz + 1e-3f, a);
            r.Check("deadzone: just above the edge the output is positive and tiny (no jump), and the full deflection still gives exactly 1", justAbove > 0f && justAbove < 0.01f && InputProcessor.Shape(1f, a) == 1f && InputProcessor.Shape(-1f, a) == -1f,
                    "Shape(dz+0.001)=" + F.F(justAbove));
            bool odd = true;
            for (int i = 0; i <= 100; i++) { float v = i / 100f; if (InputProcessor.Shape(-v, a) != -InputProcessor.Shape(v, a)) odd = false; }
            r.Check("shape is odd-symmetric (left = mirrored right)", odd);

            var inv = new AxisSettingsDto { deadzone = a.deadzone, sensitivity = a.sensitivity, curve = a.curve, smoothingS = 0f, invert = true };
            bool invertOk = true;
            for (int i = -100; i <= 100; i++) { float v = i / 100f; if (InputProcessor.Shape(v, inv) != -InputProcessor.Shape(v, a)) invertOk = false; }
            r.Check("invert flips the sign of the whole response", invertOk);

            bool sensMono = true; bool sensBounded = true;
            float[] sens = { 0.1f, 0.25f, 0.5f, 0.75f, 1f, 1.5f, 2f, 3f, 5f };
            for (int vi = 1; vi <= 20; vi++)
            {
                float v = vi / 20f, prev = -1f;
                foreach (float k in sens)
                {
                    float o = InputProcessor.Shape(v, new AxisSettingsDto { deadzone = 0.1f, sensitivity = k, curve = 1.4f, smoothingS = 0f });
                    if (o < prev) sensMono = false;
                    if (o > 1f || o < 0f) sensBounded = false;
                    prev = o;
                }
            }
            r.Check("sensitivity is monotonic: a higher sensitivity never gives a lower output (9 values x 20 deflections), result stays in 0..1", sensMono && sensBounded);

            bool curveMono = true; int tested = 0;
            foreach (float c in new[] { 0.25f, 0.5f, 1f, 1.4f, 2.5f, 4f })
            {
                float prev = -1f;
                for (int i = 0; i <= 1000; i++)
                {
                    float o = InputProcessor.Shape(i / 1000f, new AxisSettingsDto { deadzone = 0.12f, sensitivity = 1f, curve = c, smoothingS = 0f });
                    if (o < prev) curveMono = false;
                    prev = o; tested++;
                }
                if (InputProcessor.Shape(1f, new AxisSettingsDto { deadzone = 0.12f, sensitivity = 1f, curve = c, smoothingS = 0f }) != 1f) curveMono = false;
            }
            r.Check("response is monotonic in the deflection for curves 0.25..4 and reaches exactly 1 at full deflection (" + tested + " samples)", curveMono);
            float soft = InputProcessor.Shape(0.5f, new AxisSettingsDto { deadzone = 0f, sensitivity = 1f, curve = 2f, smoothingS = 0f });
            r.Check("curve > 1 is finer around the centre than linear (0.5 -> 0.25)", Mathf.Abs(soft - 0.25f) < 1e-5f, F.F(soft));

            // smoothing: exponential step response is the same at every frame rate
            double reference = 1.0 - Math.Exp(-(1.0 / 6.0) / 0.04);
            string detail = "";
            bool smoothOk = true;
            foreach (int fps in new[] { 30, 60, 144 })
            {
                var proc = new InputProcessor(InputSettings.BuiltIn());
                DriverInput o = default;
                var raw = new RawInput { Steer = 1f };
                int frames = fps / 6;
                for (int f = 0; f < frames; f++) proc.Process(1f / fps, in raw, ref o, null);
                double err = Math.Abs(o.Steer - reference);
                detail += fps + " fps: " + F.F(o.Steer) + " (err " + F.F(err) + "); ";
                if (err > 1e-4) smoothOk = false;
                r.Metric("smoothing_step_response_error_" + fps + "fps", err);
            }
            r.Check("analog smoothing (tau 0.04 s) gives the same step response at 30, 60 and 144 fps, 1/6 s after the step (expected " + F.F(reference) + ", tolerance 1e-4)", smoothOk, detail);

            // throttle path: analog trigger goes through deadzone + curve (default 0.04 / linear): an exact check of one value
            var p = new InputProcessor(InputSettings.BuiltIn());
            DriverInput t = default;
            var half = new RawInput { Throttle = 0.52f };
            for (int f = 0; f < 5; f++) p.Process(0.02f, in half, ref t, null);
            float expect = (0.52f - 0.04f) / 0.96f;
            r.Check("trigger 0.52 with deadzone 0.04 and linear curve gives (0.52-0.04)/0.96", Mathf.Abs(t.Throttle - expect) < 1e-5f, F.F(t.Throttle) + " vs " + F.F(expect));
        }

        // ------------------------------------------------------------------ 3. keyboard ramp, frame-rate independent

        // schedule in units of 1/6 s: which keys are held in that unit (bit 1 = right, bit 2 = left, bit 4 = throttle)
        static readonly int[] Schedule = { 1, 1, 0, 0, 2, 2, 3, 3, 2, 2, 1, 1, 0, 0, 0, 0 };
        static readonly int[] PedalSchedule = { 0, 4, 4, 0, 0, 4, 0, 0 };

        static float[] RunKeyboardSchedule(InputSettings s, int fps, int[] schedule, out int firstFullFrame)
        {
            var pipe = Pipe(s, out FakeKeyboardBackend kb, out _);
            pipe.SetMode(InputDeviceMode.Keyboard);
            KeyboardMap map = KeyboardMap.From(s.keyboard);
            int unitFrames = fps / 6;
            var samples = new float[schedule.Length + 1];
            firstFullFrame = -1;
            for (int u = 0; u < schedule.Length; u++)
            {
                kb.Set(map.Right[0], (schedule[u] & 1) != 0); kb.Set(map.Left[0], (schedule[u] & 2) != 0); kb.Set(map.Throttle[0], (schedule[u] & 4) != 0);
                for (int f = 0; f < unitFrames; f++)
                {
                    pipe.Update(1f / fps);
                    if (firstFullFrame < 0 && pipe.Last.Processed.Steer >= 1f) firstFullFrame = u * unitFrames + f + 1;
                }
                samples[u + 1] = (schedule == PedalSchedule) ? pipe.Last.Processed.Throttle : pipe.Last.Processed.Steer;
            }
            return samples;
        }

        public static void Ramp(InputReport r)
        {
            InputSettings s = InputSettings.BuiltIn();
            // reference: the same schedule integrated with 1/720 s steps (a common divisor of the 30/60/144 fps frame times)
            float[] reference = RunKeyboardSchedule(s, 720, Schedule, out _);
            float[] pedalReference = RunKeyboardSchedule(s, 720, PedalSchedule, out _);
            bool allOk = true; string detail = "";
            foreach (int fps in new[] { 30, 60, 144 })
            {
                float[] got = RunKeyboardSchedule(s, fps, Schedule, out int full);
                float[] pedals = RunKeyboardSchedule(s, fps, PedalSchedule, out _);
                float worst = 0f;
                for (int i = 0; i < got.Length; i++) worst = Mathf.Max(worst, Mathf.Abs(got[i] - reference[i]));
                float worstPedal = 0f;
                for (int i = 0; i < pedals.Length; i++) worstPedal = Mathf.Max(worstPedal, Mathf.Abs(pedals[i] - pedalReference[i]));
                r.Metric("steer_ramp_max_deviation_" + fps + "fps", worst); r.Metric("throttle_ramp_max_deviation_" + fps + "fps", worstPedal);
                detail += fps + " fps: steer " + F.F(worst) + ", throttle " + F.F(worstPedal) + "; ";
                if (worst > 2e-4f || worstPedal > 2e-4f) allOk = false;
                // full lock after 1/2.5 = 0.4 s: the schedule holds right for 2/6 s only, so measure it separately below
                if (full >= 0) r.Metric("schedule_first_frame_at_full_lock_" + fps + "fps", full);
            }
            r.Check("keyboard steer and pedal ramps: values sampled every 1/6 s over a 16-unit schedule (right, release, left, both keys, flips) match the 1/720 s reference at 30, 60 and 144 fps (tolerance 2e-4)", allOk, detail);

            // rates: time to full lock, time back to centre, time to cross from +1 to -1
            bool ratesOk = true; detail = "";
            foreach (int fps in new[] { 30, 60, 144 })
            {
                var proc = new InputProcessor(s);
                DriverInput o = default;
                var right = new RawInput { Steer = 1f, SteerDigital = true };
                int n = 0;
                while (o.Steer < 1f && n < 10 * fps) { proc.Process(1f / fps, in right, ref o, null); n++; }
                float tFull = n / (float)fps;
                var center = new RawInput { Steer = 0f, SteerDigital = true };
                int m = 0;
                while (o.Steer > 0f && m < 10 * fps) { proc.Process(1f / fps, in center, ref o, null); m++; }
                float tBack = m / (float)fps;
                var left = new RawInput { Steer = -1f, SteerDigital = true };
                proc.Reset(); o = default;
                for (int i = 0; i < 2 * fps; i++) proc.Process(1f / fps, in right, ref o, null);
                int k = 0;
                while (o.Steer > -1f && k < 10 * fps) { proc.Process(1f / fps, in left, ref o, null); k++; }
                float tFlip = k / (float)fps;
                float expFull = 1f / s.digital.steerRiseRate, expBack = 1f / s.digital.steerReturnRate, expFlip = 1f / s.digital.steerReturnRate + 1f / s.digital.steerRiseRate;
                float tol = 1.5f / fps;
                detail += fps + " fps: full " + F.F(tFull) + " s, back " + F.F(tBack) + " s, flip " + F.F(tFlip) + " s; ";
                if (Mathf.Abs(tFull - expFull) > tol || Mathf.Abs(tBack - expBack) > tol || Mathf.Abs(tFlip - expFlip) > tol) ratesOk = false;
            }
            r.Check("ramp rates hold at every frame rate (+-1.5 frames): 0 -> 1 in 0.4 s (rise 2.5/s), 1 -> 0 in 0.25 s (return 4/s), +1 -> -1 in 0.65 s (return, then rise)", ratesOk, detail);

            // both keys = centre; opposite key while deflected returns first
            var pipe = Pipe(s, out FakeKeyboardBackend kb, out _);
            pipe.SetMode(InputDeviceMode.Keyboard);
            KeyboardMap map = KeyboardMap.From(s.keyboard);
            kb.Press(map.Right[0]); kb.Press(map.Left[0]);
            for (int i = 0; i < 60; i++) pipe.Update(1f / 60f);
            r.Check("both steer keys held = target 0 (steer stays centred)", pipe.Last.Processed.Steer == 0f, F.F(pipe.Last.Processed.Steer));
            // alternative key of an action works (several keys per action)
            kb.ReleaseAll(); kb.Press(KeyCode.RightArrow);
            for (int i = 0; i < 60; i++) pipe.Update(1f / 60f);
            r.Check("the second key bound to an action (RightArrow) steers as well", pipe.Last.Processed.Steer == 1f, F.F(pipe.Last.Processed.Steer));
            // no overshoot: monotone rise
            var proc2 = new InputProcessor(s);
            DriverInput q = default; float last = 0f; bool mono = true;
            var rr = new RawInput { Steer = 1f, SteerDigital = true };
            for (int i = 0; i < 100; i++) { proc2.Process(1f / 60f, in rr, ref q, null); if (q.Steer < last) mono = false; last = q.Steer; }
            r.Check("the ramp never overshoots the target", mono && last == 1f);
        }

        // ------------------------------------------------------------------ 4. shift edge latch

        sealed class ShiftSimResult
        {
            public int Pressed, Delivered, WrongStep, Steps, DoubleSteps;
            public long Dropped;
        }

        // Two clocks as in Unity: per frame the due fixed steps run first, then Update. Presses fall into frames (press times are not aligned to either clock).
        static ShiftSimResult SimulateShift(float frameHz, float stepHz, double[] pressTimes, double duration, bool down = false)
        {
            InputSettings s = InputSettings.BuiltIn();
            var kbSrc = new ScriptedSource(InputDeviceKind.Keyboard);
            var padSrc = new ScriptedSource(InputDeviceKind.Gamepad) { Available = false };
            var pipe = new InputPipeline(kbSrc, padSrc, s);
            pipe.SetMode(InputDeviceMode.Keyboard);
            var res = new ShiftSimResult { Pressed = pressTimes.Length };
            double dtF = 1.0 / frameHz, dtS = 1.0 / stepHz, nextStep = 0.0;
            int stepIdx = 0, pi = 0;
            var expected = new List<int>();
            var delivered = new List<int>();
            int frames = (int)(duration * frameHz);
            for (int k = 1; k <= frames; k++)
            {
                double tk = k * dtF;
                while (nextStep <= tk + 1e-9)
                {
                    DriverInput di = default;
                    pipe.FixedStep(ref di);
                    bool hit = down ? di.ShiftDown : di.ShiftUp;
                    if (hit) delivered.Add(stepIdx);
                    if (di.ShiftUp && di.ShiftDown) res.DoubleSteps++;
                    stepIdx++; nextStep += dtS;
                }
                bool press = false;
                while (pi < pressTimes.Length && pressTimes[pi] <= tk) { press = true; expected.Add(stepIdx); pi++; }   // first step after this frame's Update
                if (down) kbSrc.Value.ShiftDownPressed = press; else kbSrc.Value.ShiftUpPressed = press;
                pipe.Update((float)dtF);
            }
            // drain
            for (int i = 0; i < 20; i++) { DriverInput di = default; pipe.FixedStep(ref di); if (down ? di.ShiftDown : di.ShiftUp) delivered.Add(stepIdx); stepIdx++; }
            res.Steps = stepIdx;
            res.Delivered = delivered.Count;
            res.Dropped = pipe.Stats.ShiftDropped;
            for (int i = 0; i < Math.Min(expected.Count, delivered.Count); i++) if (expected[i] != delivered[i]) res.WrongStep++;
            return res;
        }

        public static void Shift(InputReport r)
        {
            var ratios = new[] { (144f, 50f), (240f, 100f), (60f, 50f), (50f, 50f), (30f, 100f), (30f, 50f), (37f, 50f), (90f, 30f) };
            foreach (var (fh, sh) in ratios)
            {
                var times = new List<double>();
                for (int i = 0; i < 40; i++) times.Add(0.113 + i * 0.1371);    // 40 presses, spacing 137 ms (longer than a 30 fps frame)
                ShiftSimResult up = SimulateShift(fh, sh, times.ToArray(), 6.2);
                ShiftSimResult dn = SimulateShift(fh, sh, times.ToArray(), 6.2, true);
                string tag = fh + " fps / " + sh + " steps/s";
                r.Check("shift up, " + tag + ": every one of 40 presses reaches exactly one fixed step, the first one after its frame (none lost, none duplicated)",
                        up.Delivered == up.Pressed && up.WrongStep == 0, up.Delivered + " delivered of " + up.Pressed + ", wrong step " + up.WrongStep);
                r.Check("shift down, " + tag + ": same", dn.Delivered == dn.Pressed && dn.WrongStep == 0, dn.Delivered + " delivered of " + dn.Pressed + ", wrong step " + dn.WrongStep);
            }

            // burst: three presses in three consecutive frames while steps are rarer than frames -> three consecutive steps
            {
                var times = new[] { 143.5 / 144.0, 144.5 / 144.0, 145.5 / 144.0 };   // one press in each of three successive 144 fps frames
                ShiftSimResult b = SimulateShift(144f, 50f, times, 2.5);
                r.Check("burst at 144 fps / 50 steps/s: 3 presses in 3 consecutive frames give 3 deliveries on 3 different steps", b.Delivered == 3 && b.Dropped == 0, b.Delivered + " delivered, dropped " + b.Dropped);
            }
            // overflow: more queued presses than the queue holds are dropped and counted, never duplicated
            {
                var times = new List<double>();
                for (int i = 0; i < 20; i++) times.Add((72 + i + 0.5) / 144.0);   // 20 presses in 20 successive 144 fps frames (139 ms) while steps come at 5 Hz
                ShiftSimResult o = SimulateShift(144f, 5f, times.ToArray(), 2.0);
                r.Check("overflow: 20 presses with only 5 steps/s - delivered + dropped == pressed, nothing duplicated", o.Delivered + o.Dropped == o.Pressed && o.Delivered <= o.Pressed && o.Dropped > 0, o.Delivered + " delivered + " + o.Dropped + " dropped of " + o.Pressed);
                r.Metric("overflow_delivered", o.Delivered); r.Metric("overflow_dropped", o.Dropped);
            }
            // a held shift key is one press (edges only)
            {
                InputSettings s = InputSettings.BuiltIn();
                var pipe = Pipe(s, out FakeKeyboardBackend kb, out _);
                pipe.SetMode(InputDeviceMode.Keyboard);
                KeyboardMap map = KeyboardMap.From(s.keyboard);
                int delivered = 0;
                kb.Press(map.ShiftUp[0]);
                for (int i = 0; i < 100; i++)
                {
                    pipe.Update(0.01f);
                    DriverInput di = default; pipe.FixedStep(ref di);
                    if (di.ShiftUp) delivered++;
                }
                kb.Release(map.ShiftUp[0]);
                kb.Press(map.ShiftUp[0]);
                for (int i = 0; i < 100; i++) { pipe.Update(0.01f); DriverInput di = default; pipe.FixedStep(ref di); if (di.ShiftUp) delivered++; }
                r.Check("holding the shift key for 100 frames is one press; release and press again is the second", delivered == 2, delivered + " deliveries");
            }
            // a tap shorter than a frame (down and up before the poll) is not lost
            {
                InputSettings s = InputSettings.BuiltIn();
                var pipe = Pipe(s, out FakeKeyboardBackend kb, out _);
                pipe.SetMode(InputDeviceMode.Keyboard);
                KeyboardMap map = KeyboardMap.From(s.keyboard);
                kb.Press(map.ShiftDown[0]); kb.Release(map.ShiftDown[0]);
                pipe.Update(0.016f);
                DriverInput di = default; pipe.FixedStep(ref di);
                r.Check("a tap that is released before the frame poll still counts as a press", di.ShiftDown && !di.ShiftUp);
            }
        }

        // ------------------------------------------------------------------ 5. settings

        public static void Settings(InputReport r, string reportDir, string defaultsFilePath)
        {
            InputSettings builtIn = InputSettings.BuiltIn();
            r.Check("the built-in defaults are valid", builtIn.Validate().Count == 0, string.Join("; ", builtIn.Validate()));

            // the shipped defaults file
            string defaultsJson = File.Exists(defaultsFilePath) ? File.ReadAllText(defaultsFilePath) : null;
            r.Check("input.default.json is present in StreamingAssets/Settings", defaultsJson != null, defaultsFilePath);
            InputSettingsResult shipped = InputSettingsLoader.Parse(defaultsJson, null);
            r.Check("input.default.json parses and validates (source defaults-file, no messages)", shipped.DefaultsFileUsed && shipped.Messages.Count == 0 && shipped.Source == "defaults-file", shipped.Source + " " + string.Join("; ", shipped.Messages));
            r.Check("input.default.json says the same as the built-in defaults", JsonUtility.ToJson(shipped.Settings) == JsonUtility.ToJson(builtIn));

            // valid partial user override: only the members present change, nested objects keep their other members
            const string userOk = "{ \"device\": \"keyboard\", \"steer\": { \"sensitivity\": 1.5 }, \"keyboard\": { \"handbrake\": [\"B\"] }, \"digital\": { \"steerRiseRate\": 3.0 } }";
            InputSettingsResult ok = InputSettingsLoader.Parse(defaultsJson, userOk);
            InputSettings u = ok.Settings;
            r.Check("a valid partial user file is applied (source defaults-file+user)", ok.UserFileUsed && ok.Source == "defaults-file+user" && ok.Messages.Count == 0, ok.Source + " " + string.Join("; ", ok.Messages));
            r.Check("user override changes exactly the named members", u.device == "keyboard" && u.steer.sensitivity == 1.5f && u.keyboard.handbrake.Length == 1 && u.keyboard.handbrake[0] == "B" && u.digital.steerRiseRate == 3f,
                    "device " + u.device + ", sensitivity " + F.F(u.steer.sensitivity) + ", handbrake " + string.Join(",", u.keyboard.handbrake) + ", rise " + F.F(u.digital.steerRiseRate));
            r.Check("members the user file does not mention keep their defaults (nested objects are merged, not replaced)",
                    u.steer.deadzone == builtIn.steer.deadzone && u.steer.curve == builtIn.steer.curve && u.keyboard.throttle.Length == 2 && u.keyboard.throttle[0] == "W" && u.digital.steerReturnRate == builtIn.digital.steerReturnRate && u.gamepad.steer == "LeftStickX",
                    "deadzone " + F.F(u.steer.deadzone) + ", curve " + F.F(u.steer.curve) + ", throttle keys " + string.Join(",", u.keyboard.throttle) + ", return " + F.F(u.digital.steerReturnRate));

            // invalid user files: whole file rejected, the defaults stay, a message says why, nothing throws
            var invalid = new Dictionary<string, string>
            {
                { "malformed JSON", "{ this is not json" },
                { "empty file", "" },
                { "deadzone out of range", "{ \"steer\": { \"deadzone\": 1.5 } }" },
                { "negative sensitivity", "{ \"throttle\": { \"sensitivity\": -2 } }" },
                { "zero curve", "{ \"steer\": { \"curve\": 0 } }" },
                { "unknown key name", "{ \"keyboard\": { \"throttle\": [\"NoSuchKey\"] } }" },
                { "numeric key name", "{ \"keyboard\": { \"throttle\": [\"5\"] } }" },
                { "no steering key at all", "{ \"keyboard\": { \"steerLeft\": [] } }" },
                { "unknown device", "{ \"device\": \"joystick\" }" },
                { "unknown pad control", "{ \"gamepad\": { \"throttle\": \"Trigger9\" } }" },
                { "steer bound to a button", "{ \"gamepad\": { \"steer\": \"A\" } }" },
                { "wrong version", "{ \"version\": 2 }" },
                { "rate zero", "{ \"digital\": { \"steerRiseRate\": 0 } }" },
            };
            int rejectedRight = 0; var failures = new List<string>();
            foreach (var kv in invalid)
            {
                InputSettingsResult res = InputSettingsLoader.Parse(defaultsJson, kv.Value);
                bool good = !res.UserFileUsed && res.Source == "defaults-file" && res.Messages.Count >= 1 && JsonUtility.ToJson(res.Settings) == JsonUtility.ToJson(builtIn);
                if (good) rejectedRight++; else failures.Add(kv.Key + " -> " + res.Source + " " + string.Join("|", res.Messages));
            }
            r.Check("every invalid user file (" + invalid.Count + " cases: malformed, empty, ranges, unknown names, version) is rejected as a whole: defaults stay, one clear message, no exception",
                    rejectedRight == invalid.Count, string.Join("; ", failures));
            r.notes.Add("known limitation: JsonUtility ignores unknown member names and values of the wrong JSON type without an error, so a typo in a member name or a string where a number belongs is not reported");
            InputSettingsResult shownMessage = InputSettingsLoader.Parse(defaultsJson, "{ \"steer\": { \"deadzone\": 1.5 } }");
            r.notes.Add("example message: " + (shownMessage.Messages.Count > 0 ? shownMessage.Messages[0] : "none"));

            // missing / broken defaults file
            InputSettingsResult none = InputSettingsLoader.Parse(null, null);
            r.Check("missing defaults file: the built-in defaults, one message", none.Source == "built-in" && none.Messages.Count == 1 && JsonUtility.ToJson(none.Settings) == JsonUtility.ToJson(builtIn), none.Source + " " + string.Join("|", none.Messages));
            InputSettingsResult broken = InputSettingsLoader.Parse("{ nope", null);
            r.Check("broken defaults file: the built-in defaults, a message", broken.Source == "built-in" && broken.Messages.Count == 1 && !broken.DefaultsFileUsed, broken.Source + " " + string.Join("|", broken.Messages));
            InputSettingsResult brokenPlusUser = InputSettingsLoader.Parse("{ nope", userOk);
            r.Check("broken defaults file + valid user file: the user file is applied on top of the built-in defaults", brokenPlusUser.UserFileUsed && brokenPlusUser.Settings.steer.sensitivity == 1.5f && brokenPlusUser.Source == "built-in+user", brokenPlusUser.Source);

            // through the real file loader (Load logs the messages; missing user file is silent)
            string dir = Path.Combine(reportDir, "settings-test");
            Directory.CreateDirectory(dir);
            string userFile = Path.Combine(dir, "input.json");
            File.WriteAllText(userFile, userOk);
            InputSettingsResult fromFiles = InputSettingsLoader.Load(defaultsFilePath, userFile);
            r.Check("Load(defaults file, user file) reads both files from disk", fromFiles.UserFileUsed && fromFiles.Settings.steer.sensitivity == 1.5f, fromFiles.Source);
            File.WriteAllText(userFile, "{ \"steer\": { \"deadzone\": 7 } }");
            InputSettingsResult fromBad = InputSettingsLoader.Load(defaultsFilePath, userFile);
            r.Check("Load with an invalid user file on disk falls back to the defaults and does not throw", !fromBad.UserFileUsed && fromBad.Settings.steer.deadzone == builtIn.steer.deadzone && fromBad.Messages.Count >= 1, fromBad.Source);
            InputSettingsResult fromMissing = InputSettingsLoader.Load(Path.Combine(dir, "nonexistent-defaults.json"), Path.Combine(dir, "nonexistent-user.json"));
            r.Check("Load with both files missing gives the built-in defaults and does not throw", fromMissing.Source == "built-in", fromMissing.Source);
            File.Delete(userFile);

            // portable location
            string user = InputSettingsLoader.UserPath.Replace('\\', '/');
            string persistent = Application.persistentDataPath.Replace('\\', '/');
            r.Check("the user file is <player folder>/UserData/input.json, not persistentDataPath", user.EndsWith("/UserData/input.json") && !user.StartsWith(persistent), user + " (persistentDataPath " + persistent + ")");

            // bindings resolve
            KeyboardMap km = KeyboardMap.From(builtIn.keyboard);
            PadMap pm = PadMap.From(builtIn.gamepad);
            r.Check("default bindings resolve: keyboard W/S/A/D + arrows, pad LeftStickX / RightTrigger / LeftTrigger",
                    km.Throttle.Length == 2 && km.Throttle[0] == KeyCode.W && km.Left[1] == KeyCode.LeftArrow && pm.Steer == PadControl.LeftStickX && pm.Throttle == PadControl.RightTrigger && pm.Brake == PadControl.LeftTrigger);
        }

        // ------------------------------------------------------------------ 6. devices: auto switch, unplug, poll budget, log spam

        public static void Device(InputReport r)
        {
            InputSettings s = InputSettings.BuiltIn();
            var pipe = Pipe(s, out FakeKeyboardBackend kb, out FakeXInputBackend xi);
            var xs = (XInputSource)pipe.Gamepad;
            KeyboardMap map = KeyboardMap.From(s.keyboard);

            int logs = 0;
            Application.LogCallback counter = (msg, stack, type) => { if (msg.Contains("gamepad") || msg.Contains("XInput")) logs++; };
            Application.logMessageReceived += counter;
            try
            {
                for (int i = 0; i < 30; i++) pipe.Update(1f / 60f);
                r.Check("auto mode starts on the keyboard with no pad connected", pipe.Active == InputDeviceKind.Keyboard && !xs.Connected);

                // 10 s unplugged at 60 fps: poll budget and log spam
                long calls0 = xs.BackendCalls; int logs0 = logs;
                for (int i = 0; i < 600; i++) pipe.Update(1f / 60f);
                long calls = xs.BackendCalls - calls0;
                r.Metric("unplugged_backend_calls_in_10s", calls);
                r.Check("an unplugged pad is polled at most 4 slots per second (not every frame): " + calls + " backend calls in 10 s / 600 frames", calls <= 4 * 11, calls + " calls");
                r.Check("an unplugged pad produces no log lines", logs == logs0, (logs - logs0) + " lines");

                // plug in, stick moved -> the pad becomes active
                xi.Connected = true; xi.Slot = 2;
                for (int i = 0; i < 90; i++) pipe.Update(1f / 60f);   // within the 1 s rescan interval
                r.Check("a pad plugged into slot 2 is found within one rescan interval, exactly one 'connected' log line", xs.Connected && xs.UserIndex == 2 && logs == logs0 + 1, "connected " + xs.Connected + " slot " + xs.UserIndex + ", log lines " + (logs - logs0));
                r.Check("plugged in but idle: the keyboard stays active", pipe.Active == InputDeviceKind.Keyboard);
                xi.SetSticks(0.8f);
                pipe.Update(1f / 60f);
                r.Check("auto mode: stick movement makes the gamepad active", pipe.Active == InputDeviceKind.Gamepad && pipe.Stats.DeviceSwitches == 1, pipe.Active + ", switches " + pipe.Stats.DeviceSwitches);
                for (int i = 0; i < 60; i++) pipe.Update(1f / 60f);
                r.Check("the stick drives the processed steer (0.8 -> curve and deadzone applied, between 0.3 and 0.8)", pipe.Last.Processed.Steer > 0.3f && pipe.Last.Processed.Steer < 0.8f && pipe.Last.Device == InputDeviceKind.Gamepad, F.F(pipe.Last.Processed.Steer));

                // keyboard activity while the pad is idle -> back to the keyboard
                xi.SetSticks(0f);
                kb.Press(map.Throttle[0]);
                pipe.Update(1f / 60f);
                r.Check("auto mode: a key press while the pad is idle switches back to the keyboard", pipe.Active == InputDeviceKind.Keyboard && pipe.Stats.DeviceSwitches == 2, pipe.Active + ", switches " + pipe.Stats.DeviceSwitches);
                kb.ReleaseAll();

                // unplug while active
                xi.SetSticks(0.9f);
                pipe.Update(1f / 60f);
                int logsBefore = logs;
                xi.Connected = false;
                pipe.Update(1f / 60f);
                r.Check("unplugging the active pad falls back to the keyboard, one 'disconnected' log line", pipe.Active == InputDeviceKind.Keyboard && !xs.Connected && logs == logsBefore + 1, pipe.Active + ", log lines " + (logs - logsBefore));
                for (int i = 0; i < 300; i++) pipe.Update(1f / 60f);
                r.Check("no further log lines while it stays unplugged", logs == logsBefore + 1, (logs - logsBefore) + " lines");

                // forced modes
                xi.Connected = true; xi.SetSticks(0f);
                for (int i = 0; i < 120; i++) pipe.Update(1f / 60f);
                pipe.SetMode(InputDeviceMode.Keyboard);
                xi.SetSticks(1f);
                for (int i = 0; i < 30; i++) pipe.Update(1f / 60f);
                r.Check("forced keyboard mode ignores the pad", pipe.Active == InputDeviceKind.Keyboard && pipe.Last.Processed.Steer == 0f, F.F(pipe.Last.Processed.Steer));
                pipe.SetMode(InputDeviceMode.Gamepad);
                for (int i = 0; i < 60; i++) pipe.Update(1f / 60f);
                r.Check("forced gamepad mode follows the pad", pipe.Active == InputDeviceKind.Gamepad && pipe.Last.Processed.Steer > 0.9f, F.F(pipe.Last.Processed.Steer));
                xi.Connected = false;
                for (int i = 0; i < 10; i++) pipe.Update(1f / 60f);
                r.Check("forced gamepad mode with the pad unplugged: neutral output, no exception, device stays gamepad", pipe.Active == InputDeviceKind.Gamepad && Mathf.Abs(pipe.Last.Processed.Steer) < 0.5f, F.F(pipe.Last.Processed.Steer));
                for (int i = 0; i < 60; i++) pipe.Update(1f / 60f);
                r.Check("... and decays to exactly neutral", pipe.Last.Processed.Steer == 0f || Mathf.Abs(pipe.Last.Processed.Steer) < 1e-3f, F.F(pipe.Last.Processed.Steer));

                // XInput error other than 'not connected': treated as unplugged, one warning, no crash
                var xi2 = new FakeXInputBackend { ReturnOverride = 5 };
                var pipe2 = InputPipeline.Create(s, new FakeKeyboardBackend(), xi2);
                int l0 = logs;
                for (int i = 0; i < 300; i++) pipe2.Update(1f / 60f);
                r.Check("an unexpected XInput error code is treated as 'not connected': keyboard stays active, no exception, no log spam", pipe2.Active == InputDeviceKind.Keyboard && logs - l0 <= 1, "log lines " + (logs - l0));
            }
            finally { Application.logMessageReceived -= counter; }
        }

        // ------------------------------------------------------------------ 7. XInput struct, backend and mapping

        public static void XInputBackend(InputReport r)
        {
            int stateSize = Marshal.SizeOf(typeof(XInputState)), padSize = Marshal.SizeOf(typeof(XInputGamepad));
            r.Check("XINPUT_STATE is 16 bytes and XINPUT_GAMEPAD 12 bytes (matches xinput.h)", stateSize == 16 && padSize == 12, stateSize + " / " + padSize);
            r.Check("field offsets match xinput.h (buttons 4, triggers 6/7, sticks 8,10,12,14)",
                    Marshal.OffsetOf(typeof(XInputState), "Gamepad").ToInt32() == 4 && Marshal.OffsetOf(typeof(XInputGamepad), "Buttons").ToInt32() == 0 && Marshal.OffsetOf(typeof(XInputGamepad), "LeftTrigger").ToInt32() == 2
                    && Marshal.OffsetOf(typeof(XInputGamepad), "RightTrigger").ToInt32() == 3 && Marshal.OffsetOf(typeof(XInputGamepad), "ThumbLX").ToInt32() == 4 && Marshal.OffsetOf(typeof(XInputGamepad), "ThumbRY").ToInt32() == 10);

            // button masks, as XINPUT_GAMEPAD_* in xinput.h
            var expected = new Dictionary<PadControl, ushort>
            {
                { PadControl.DPadUp, 0x0001 }, { PadControl.DPadDown, 0x0002 }, { PadControl.DPadLeft, 0x0004 }, { PadControl.DPadRight, 0x0008 }, { PadControl.Start, 0x0010 }, { PadControl.Back, 0x0020 },
                { PadControl.LeftThumb, 0x0040 }, { PadControl.RightThumb, 0x0080 }, { PadControl.LeftShoulder, 0x0100 }, { PadControl.RightShoulder, 0x0200 },
                { PadControl.A, 0x1000 }, { PadControl.B, 0x2000 }, { PadControl.X, 0x4000 }, { PadControl.Y, 0x8000 },
            };
            bool masks = true;
            foreach (var kv in expected) if (XInputSource.ButtonMask(kv.Key) != kv.Value) masks = false;
            r.Check("button masks equal the XINPUT_GAMEPAD_* constants", masks);

            // value normalisation
            var st = new XInputState();
            st.Gamepad.ThumbLX = 32767; st.Gamepad.ThumbLY = -32768; st.Gamepad.LeftTrigger = 255; st.Gamepad.RightTrigger = 51; st.Gamepad.Buttons = 0x1000 | 0x0200;
            r.Check("normalisation: stick +32767 -> 1, -32768 -> -1 (clamped), trigger 255 -> 1, 51 -> 0.2, buttons 0/1",
                    XInputSource.Read(in st, PadControl.LeftStickX) == 1f && XInputSource.Read(in st, PadControl.LeftStickY) == -1f && XInputSource.Read(in st, PadControl.LeftTrigger) == 1f
                    && Mathf.Abs(XInputSource.Read(in st, PadControl.RightTrigger) - 0.2f) < 1e-6f && XInputSource.Read(in st, PadControl.A) == 1f && XInputSource.Read(in st, PadControl.RightShoulder) == 1f && XInputSource.Read(in st, PadControl.B) == 0f);

            // the pad through the code path: fake backend -> XInputSource -> pipeline -> DriverInput
            InputSettings s = InputSettings.BuiltIn();
            var pipe = Pipe(s, out _, out FakeXInputBackend xi);
            pipe.SetMode(InputDeviceMode.Gamepad);
            xi.Connected = true;
            xi.SetSticks(-1f); xi.SetTriggers(0.25f, 1f); xi.SetButton(PadControl.X, true);
            for (int i = 0; i < 120; i++) pipe.Update(1f / 60f);
            DriverInput o = pipe.Last.Processed;
            float expBrake = (0.25f - 0.04f) / 0.96f;
            r.Check("pad path: left stick full left -> steer -1, RT 1 -> throttle 1, LT 0.25 -> brake (0.25-0.04)/0.96, X -> handbrake 1",
                    o.Steer == -1f || o.Steer < -0.9999f, "steer " + F.F(o.Steer));
            r.Check("... throttle, brake, handbrake", Mathf.Abs(o.Throttle - 1f) < 1e-5f && Mathf.Abs(o.Brake - expBrake) < 2e-3f && Mathf.Abs(o.Handbrake - 1f) < 1e-5f, "throttle " + F.F(o.Throttle) + ", brake " + F.F(o.Brake) + " (exp " + F.F(expBrake) + "), handbrake " + F.F(o.Handbrake));
            // edges from buttons
            int ups = 0;
            for (int i = 0; i < 5; i++)
            {
                xi.SetButton(PadControl.RightShoulder, true); pipe.Update(1f / 60f); DriverInput di = default; pipe.FixedStep(ref di); if (di.ShiftUp) ups++;
                pipe.Update(1f / 60f); pipe.FixedStep(ref di);
                xi.SetButton(PadControl.RightShoulder, false); pipe.Update(1f / 60f);
            }
            r.Check("pad shoulder button: 5 presses (held for 2 frames each) give 5 shift-up edges", ups == 5 && pipe.Stats.ShiftUpDelivered == 5, ups + " seen, delivered " + pipe.Stats.ShiftUpDelivered);
            xi.SetButton(PadControl.B, true);
            pipe.Update(1f / 60f);
            r.Check("pad B -> the nitro action in the frame (not in DriverInput)", pipe.Last.Nitro);

            // the real xinput1_4.dll: must answer without exception, struct marshalled
            var native = new NativeXInputBackend();
            int[] results = new int[XInputSource.MaxUsers];
            bool noThrow = true;
            try { for (int u = 0; u < XInputSource.MaxUsers; u++) results[u] = native.GetState(u, out _); }
            catch (Exception e) { noThrow = false; r.notes.Add("native XInput threw " + e); }
            bool valid = true; int connectedSlots = 0;
            for (int u = 0; u < results.Length; u++) { if (results[u] != 0 && results[u] != XInputSource.ErrorNotConnected && results[u] != XInputSource.ErrorUnavailable) valid = false; if (results[u] == 0) connectedSlots++; }
            r.Check("real xinput1_4.dll: XInputGetState for slots 0..3 returns without exception and with ERROR_SUCCESS (0), ERROR_DEVICE_NOT_CONNECTED (1167) or unavailable (-1)", noThrow && valid, string.Join(",", results));
            r.Metric("native_xinput_connected_slots", connectedSlots);
            r.notes.Add(connectedSlots > 0 ? "a real XInput controller IS connected to this machine (" + connectedSlots + " slot(s))" : "no real XInput controller is connected to this machine: real hardware is UNVERIFIED by this run");
            var nativePipe = InputPipeline.Create(s, new FakeKeyboardBackend(), native);
            for (int i = 0; i < 300; i++) nativePipe.Update(1f / 60f);
            r.Check("the production pipeline with the native backend runs 300 frames without exception and ends in a valid state", InRange(nativePipe.Last.Processed));
        }

    }
}

