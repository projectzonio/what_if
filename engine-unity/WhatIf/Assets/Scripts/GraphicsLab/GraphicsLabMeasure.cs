using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NightRacer.Game;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace NightRacer.GraphicsLab
{
    // Scripted, repeatable "drive" for measurements: the car is placed on the route every physics step at a fixed speed (the RG-045 route
    // walk principle: the car is moved, not driven). Physics plugin, car visual, HUD, minimap and the chase camera all keep running as in the manual drive.
    public sealed class GraphicsLabWalk : MonoBehaviour
    {
        public VehiclePhysicsAdapter Adapter;
        public ILabWorld World;
        public float S, Speed = 25f;
        public bool Hold;
        public const float LiftM = 0.35f;

        void FixedUpdate()
        {
            if (Adapter == null || World == null || !World.HasRoute) return;
            if (!Hold) S += Speed * Time.fixedDeltaTime;
            Vector3 p, d;
            World.SampleRoute(S, out p, out d);
            Adapter.RequestTeleport(p + Vector3.up * LiftM, Quaternion.LookRotation(d, Vector3.up), Hold ? Vector3.zero : d * Speed, Vector3.zero);
        }
    }

    public sealed partial class GraphicsLabSession
    {
        const double MiB = 1048576.0;

        // ------------------------------------------------------------------------------------------------ measure (scripted route walk)
        IEnumerator Measure()
        {
            string[] p = (Arg("--graphics-lab-measure") ?? "").Split(',');
            double warmup, duration;
            if (p.Length != 2 || !double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out warmup) || !double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out duration)
                || warmup < 0 || warmup > 900 || duration < 5 || duration > 1800) { Refuse("--graphics-lab-measure <warmupS>,<durationS> (0..900, 5..1800), got '" + Arg("--graphics-lab-measure") + "'"); yield break; }
            if (ctx.World == null || !ctx.World.HasRoute || ctx.World.RouteLengthM < 500f) { Refuse("graphics lab: no usable route for the walk (" + (ctx.World != null && ctx.World.HasRoute ? ctx.World.RouteLengthM.ToString("F0", CultureInfo.InvariantCulture) + " m" : "none") + ")"); yield break; }

            var m = new MeasureReport { kind = "route-walk", warmupS = warmup, durationS = duration, walkSpeedMs = ctx.World.WalkSpeedMs, routeLengthM = ctx.World.RouteLengthM, routeClosed = ctx.World.RouteClosed };
            report.measure = m;
            var walk = ctx.Car.AddComponent<GraphicsLabWalk>();
            walk.Adapter = ctx.Adapter; walk.World = ctx.World; walk.Speed = ctx.World.WalkSpeedMs;
            bool diag = PauseResetDiagnostics(true);

            ProfilerRecorder cpuRec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "CPU Main Thread Frame Time");
            ProfilerRecorder gpuRec = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time");
            m.frameTimingManagerEnabled = FrameTimingManager.IsFeatureEnabled();
            ctx.World.StartCounters(ctx.TrackRoot != null ? ctx.TrackRoot.transform : null, (int)(duration * 300));   // RG-090
            int rendererSamples = 0;

            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < warmup) yield return null;
            Verify("end of warmup");

            var frames = new List<double>((int)(duration * 300));
            var cpu = new List<double>((int)(duration * 300));
            var gpu = new List<double>((int)(duration * 300));
            Process proc = Process.GetCurrentProcess();
            FullScreenMode wantMode = Screen.fullScreenMode; int wantW = Screen.width, wantH = Screen.height;
            yield return null;
            m.firstMeasuredFrame = Time.frameCount;
            var sw = Stopwatch.StartNew();
            double prev = 0, nextSample = 0; bool mid = false;
            while (true)
            {
                double now = sw.Elapsed.TotalSeconds;
                if (now >= duration) break;
                frames.Add((now - prev) * 1000.0); prev = now;
                cpu.Add(cpuRec.Valid ? cpuRec.LastValue / 1e6 : -1); gpu.Add(gpuRec.Valid ? gpuRec.LastValue / 1e6 : -1);
                ctx.World.SampleCounters();
                if (rendererSamples < 4 && now >= duration * (rendererSamples + 1) / 5.0) { ctx.World.SampleCounterRenderers((float)now); rendererSamples++; }   // RG-090
                if (now >= nextSample)
                {
                    nextSample = now + 1;
                    m.samples++;
                    if (!Application.isFocused) m.samplesUnfocused++;
                    if (Screen.fullScreenMode != wantMode || Screen.width != wantW || Screen.height != wantH) m.samplesWrongScreen++;
                    proc.Refresh();
                    m.peakPrivateMiB = Math.Max(m.peakPrivateMiB, proc.PrivateMemorySize64 / MiB); m.peakWorkingSetMiB = Math.Max(m.peakWorkingSetMiB, proc.WorkingSet64 / MiB);
                }
                if (!mid && now >= duration / 2) { mid = true; Verify("middle of the measurement"); }
                yield return null;
            }
            Verify("end of the measurement");
            proc.Refresh();
            m.peakPrivateMiB = Math.Max(m.peakPrivateMiB, proc.PeakPagedMemorySize64 / MiB); m.peakWorkingSetMiB = Math.Max(m.peakWorkingSetMiB, proc.PeakWorkingSet64 / MiB);
            m.unityReservedMiBEnd = Profiler.GetTotalReservedMemoryLong() / MiB; m.graphicsDriverMiBEnd = Profiler.GetAllocatedMemoryForGraphicsDriver() / MiB;
            m.cpuMainThread = RecorderVerdict(cpuRec, cpu, out m.cpuMainP50Ms, out m.cpuMainP95Ms);
            m.gpuFrameTime = RecorderVerdict(gpuRec, gpu, out m.gpuP50Ms, out m.gpuP95Ms);
            cpuRec.Dispose(); gpuRec.Dispose();
            m.counters = ctx.World.FinishCounters();   // RG-090
            Destroy(walk);
            if (diag) PauseResetDiagnostics(false);
            m.instrumentation = "Stopwatch between coroutine resumes (same as the KN5 bench), one List<double> append per frame, 1 Hz process memory sample; external 2 s perf-counter sampler of run-lab.ps1";
            m.stats = FrameStats.Of(frames);
            m.framesCsv = "graphics-lab-" + ctx.Series + "-frames.csv";
            WriteFrames(Path.Combine(outDir, m.framesCsv), frames, cpu, gpu);

            // protocol 1.2 validity: a run that lost exclusive fullscreen / focus is not a measurement (rerun once, keep the record)
            var why = new List<string>();
            if (m.samplesWrongScreen > 0) why.Add(m.samplesWrongScreen + " of " + m.samples + " samples not at " + wantW + "x" + wantH + " " + FsName(wantMode));
            if (m.samplesUnfocused > 0) why.Add(m.samplesUnfocused + " of " + m.samples + " samples without focus");
            m.valid = why.Count == 0; m.invalidReason = string.Join("; ", why);
            bool verified = AllVerified();
            report.status = verified && m.valid ? "pass" : "fail";
            ctx.AddCheck("graphics lab: requested values stayed in effect (end of warmup, middle, end)", verified, verified ? report.verifications.Count + " verifications" : FirstMismatch());
            ctx.AddCheck("graphics lab: valid measurement (screen mode + focus held)", m.valid, m.valid ? m.samples + " samples" : m.invalidReason);
            ctx.AddCheck("graphics lab: measurement written", true, m.stats.frames + " frames, P95 " + F(m.stats.p95Ms) + " ms, P99 " + F(m.stats.p99Ms) + " ms, max " + F(m.stats.maxMs) + " ms -> " + m.framesCsv);
        }

        // the walk teleports every physics step; ResetDiagnostics (RG-027) would write a [reset-diag] log line per teleport, i.e. almost every frame,
        // which the manual drive only does on a reset. It is paused during the walk / shots so the log I/O does not land in the measured frame times.
        bool PauseResetDiagnostics(bool pause)
        {
            var d = ctx.Car.GetComponent<ResetDiagnostics>();
            if (d == null) return false;
            if (pause && !d.enabled) return false;
            d.enabled = !pause;
            if (pause) report.notes.Add("ResetDiagnostics paused during the route walk (it logs every teleport; the manual drive teleports only on resets)");
            return true;
        }

        static string RecorderVerdict(ProfilerRecorder r, List<double> values, out double p50, out double p95)
        {
            p50 = 0; p95 = 0;
            var v = new List<double>();
            foreach (double x in values) if (x > 0) v.Add(x);
            if (!r.Valid) return "unavailable: recorder not valid in this player";
            if (v.Count == 0) return "unavailable: recorder valid but reported no value (frame timing stats are off in this build)";
            v.Sort();
            p50 = FrameStats.NearestRank(v, 50); p95 = FrameStats.NearestRank(v, 95);
            return "available (" + v.Count + " of " + values.Count + " frames)";
        }

        static void WriteFrames(string path, List<double> frames, List<double> cpu, List<double> gpu)
        {
            var sb = new StringBuilder("index,t_s,frame_time_ms,cpu_main_ms,gpu_ms\n");
            double t = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                t += frames[i] / 1000.0;
                sb.Append(i).Append(',').Append(t.ToString("F6", CultureInfo.InvariantCulture)).Append(',').Append(frames[i].ToString("F4", CultureInfo.InvariantCulture)).Append(',');
                if (cpu != null && i < cpu.Count && cpu[i] > 0) sb.Append(cpu[i].ToString("F4", CultureInfo.InvariantCulture));
                sb.Append(',');
                if (gpu != null && i < gpu.Count && gpu[i] > 0) sb.Append(gpu[i].ToString("F4", CultureInfo.InvariantCulture));
                sb.Append('\n');
            }
            File.WriteAllText(path, sb.ToString());
        }

        void Verify(string label)
        {
            List<string> mm = cfg.Mismatches(ReadState());
            Snapshot(label, mm);
            if (mm.Count > 0) Debug.LogError("[graphics-lab] " + label + ": " + string.Join(" | ", mm));
        }

        bool AllVerified() { foreach (Verification v in report.verifications) if (v.mismatches.Length > 0) return false; return true; }
        string FirstMismatch() { foreach (Verification v in report.verifications) if (v.mismatches.Length > 0) return v.label + ": " + string.Join(" | ", v.mismatches); return ""; }
        static string F(double v) { return v.ToString("F2", CultureInfo.InvariantCulture); }

        // ------------------------------------------------------------------------------------------------ shots (same camera, same route metres)
        IEnumerator Shots()
        {
            var metres = new List<float>();
            foreach (string s in (Arg("--graphics-lab-shots") ?? "").Split(','))
            {
                float v;
                if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v < 0 || v > 20000) { Refuse("--graphics-lab-shots <m>[,<m>...] (0..20000), got '" + Arg("--graphics-lab-shots") + "'"); yield break; }
                metres.Add(v);
            }
            if (metres.Count == 0 || metres.Count > 12) { Refuse("--graphics-lab-shots takes 1..12 positions"); yield break; }
            if (ctx.World == null || !ctx.World.HasRoute) { Refuse("graphics lab: no route for the shots"); yield break; }
            var walk = ctx.Car.AddComponent<GraphicsLabWalk>();
            walk.Adapter = ctx.Adapter; walk.World = ctx.World; walk.Speed = ctx.World.WalkSpeedMs; walk.Hold = true;
            bool diag = PauseResetDiagnostics(true);
            foreach (float s in metres)
            {
                walk.S = s;
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 2.0f) yield return null;   // camera rig settles behind the held car, shadows / culling update
                string name = "shot-" + ctx.Series + "-s" + s.ToString("F0", CultureInfo.InvariantCulture) + ".png";
                string path = Path.Combine(outDir, name);
                if (File.Exists(path)) File.Delete(path);
                yield return new WaitForEndOfFrame();   // the ScreenCapture module is not enabled in this project: read the back buffer
                var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                try { image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); image.Apply(); File.WriteAllBytes(path, image.EncodeToPNG()); }
                catch (Exception e) { Debug.LogWarning("graphics lab: screenshot failed: " + e.Message); }
                finally { Destroy(image); }
                bool ok = File.Exists(path);
                report.shots.Add(name);
                ctx.AddCheck("graphics lab: screenshot at " + s.ToString("F0", CultureInfo.InvariantCulture) + " m", ok, ok ? name : "not written");
            }
            Verify("after the shots");
            Destroy(walk);
            if (diag) PauseResetDiagnostics(false);
            bool verified = AllVerified();
            ctx.AddCheck("graphics lab: requested values stayed in effect during the shots", verified, verified ? "" : FirstMismatch());
            report.status = verified ? "pass" : "fail";
        }

        // ------------------------------------------------------------------------------------------------ manual drive: record while the user drives
        List<double> manualFrames;
        Stopwatch manualClock;
        double manualPrev, nextManualVerify;

        void StartManualRecording()
        {
            manualFrames = new List<double>(200000);
            manualClock = Stopwatch.StartNew();
            nextManualVerify = 10;
            report.status = "running";
            report.measure = new MeasureReport { kind = "manual-drive", walkSpeedMs = 0, instrumentation = "Stopwatch between Update calls, from apply until quit (includes menus, resets, pauses)" };
            WriteReport();
        }

        void Update()
        {
            if (manualFrames == null) return;
            double now = manualClock.Elapsed.TotalSeconds;
            manualFrames.Add((now - manualPrev) * 1000.0); manualPrev = now;
            if (now >= nextManualVerify) { nextManualVerify = now + 10; Verify("manual drive t=" + now.ToString("F0", CultureInfo.InvariantCulture) + " s"); }
        }

        void OnApplicationQuit()
        {
            if (manualFrames == null) return;
            MeasureReport m = report.measure;
            m.durationS = manualClock.Elapsed.TotalSeconds;
            if (manualFrames.Count > 0) manualFrames.RemoveAt(0);   // the first delta spans the apply frame
            m.stats = FrameStats.Of(manualFrames);
            m.framesCsv = "graphics-lab-" + ctx.Series + "-frames.csv";
            try { WriteFrames(Path.Combine(outDir, m.framesCsv), manualFrames, null, null); } catch (Exception e) { report.notes.Add("frames: " + e.Message); }
            Process proc = Process.GetCurrentProcess();
            m.peakPrivateMiB = proc.PeakPagedMemorySize64 / MiB; m.peakWorkingSetMiB = proc.PeakWorkingSet64 / MiB;
            m.unityReservedMiBEnd = Profiler.GetTotalReservedMemoryLong() / MiB; m.graphicsDriverMiBEnd = Profiler.GetAllocatedMemoryForGraphicsDriver() / MiB;
            m.valid = AllVerified(); m.invalidReason = m.valid ? "" : FirstMismatch();
            report.status = m.valid ? "pass" : "fail";
            manualFrames = null;
            WriteReport();
        }
    }
}
