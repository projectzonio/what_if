using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace NightRacer.Game
{
    /// <summary>
    /// Protocol 1.2 S1 on the playground (RG-036, rollback trigger R2 of engine-decision.md):
    ///   NightRacer.exe --playground-bench --quality Low --resolution 1280x720 --warmup 30 --duration 120 --out &lt;frames.csv&gt;
    /// Same measurement code as the RG-030 BenchmarkRunner (frame time = interval between consecutive Update calls, Stopwatch; CSV + run.json). The scene is the
    /// real playground with the PathBot driving the car through the real input pipeline (fake device backends), so physics, adapter and input cost are in the frames.
    /// The camera follows a deterministic route generated in code (fixed parameters below, no randomness, nothing stored as data): a fly-through along the whole
    /// circuit with a slow lateral and vertical sway, independent of the car.
    /// </summary>
    public sealed class PlaygroundBench : MonoBehaviour
    {
        // route parameters (the "seed"): change one and the scene_hash-independent route changes, so they are recorded in run.json
        public const float RouteSpeedMps = 14f, RouteLead = 15f, RouteHeight = 3.2f, SwayLateralM = 3f, SwayLateralPeriodS = 37f, SwayHeightM = 1.2f, SwayHeightPeriodS = 23f, RouteFovDeg = 60f;
        public const int Seed = 0;

        PlaygroundGame game;
        PlaygroundSpec spec;
        Camera cam;
        string quality = "Low", outCsv;
        int resW = 1280, resH = 720;
        double warmup = 30, duration = 120;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct PMC { public uint cb, PageFaultCount; public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(IntPtr h, out PMC c, uint cb);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        // DXGI refuses SetFullscreenState (0x887a0022) for a window that is not the foreground window, e.g. when the series was started from a hidden background shell.
        // An ALT tap lifts the foreground lock; then the player asks Windows to make its own window the foreground window. Logged, not hidden.
        static void TakeForeground()
        {
            try
            {
                IntPtr h = Process.GetCurrentProcess().MainWindowHandle;
                keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero);
                bool ok = SetForegroundWindow(h);
                Debug.Log("FOREGROUND hwnd=" + h + " SetForegroundWindow=" + ok + " isForeground=" + (GetForegroundWindow() == h));
            }
            catch (Exception e) { Debug.Log("FOREGROUND failed: " + e.Message); }
        }

        static PMC Mem() { PMC c; K32GetProcessMemoryInfo(GetCurrentProcess(), out c, (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(PMC))); return c; }

        public void Run(PlaygroundGame g)
        {
            game = g;
            spec = g.Spec;
            StartCoroutine(Bench());
        }

        void PoseCamera(double t)
        {
            PgTrack tr = spec.Track;
            float s = Mathf.Repeat(RouteSpeedMps * (float)t, tr.Length);
            tr.Sample(s, out Vector2 p, out float psi);
            Vector2 right = new Vector2(Mathf.Cos(psi), -Mathf.Sin(psi));
            float sway = SwayLateralM * Mathf.Sin(2f * Mathf.PI * (float)t / SwayLateralPeriodS);
            float bob = SwayHeightM * Mathf.Sin(2f * Mathf.PI * (float)t / SwayHeightPeriodS);
            Vector2 pp = p + right * sway;
            Vector3 pos = new Vector3(pp.x, spec.Elevation.HeightAt(s) + RouteHeight + bob, pp.y);
            tr.Sample(s + RouteLead, out Vector2 q, out _);
            Vector3 look = new Vector3(q.x, spec.Elevation.HeightAt(s + RouteLead) + 0.8f, q.y);
            cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
        }

        IEnumerator WaitForResolution()
        {
            var want = FullScreenMode.ExclusiveFullScreen;
            float t0 = Time.realtimeSinceStartup, retry = t0 + 6f; int tries = 1, stable = 0; string last = "";
            while (stable < 60 && Time.realtimeSinceStartup - t0 < 20f)
            {
                bool ok = Screen.width == resW && Screen.height == resH && Screen.fullScreenMode == want;
                stable = ok ? stable + 1 : 0;
                string cur = Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode;
                if (cur != last) { Debug.Log("MODE t=" + (Time.realtimeSinceStartup - t0).ToString("F2") + " " + cur); last = cur; }
                if (!ok && Time.realtimeSinceStartup > retry) { TakeForeground(); Screen.SetResolution(resW, resH, want); retry += 6f; tries++; }
                yield return null;
            }
            Debug.Log("RESOLUTION " + Screen.width + "x" + Screen.height + " mode=" + Screen.fullScreenMode + " waited=" + (Time.realtimeSinceStartup - t0) + " setResolutionCalls=" + tries);
        }

        IEnumerator Bench()
        {
            string[] a = Environment.GetCommandLineArgs();
            outCsv = PlaygroundGame.Arg("--out", "playground-frames.csv");
            quality = PlaygroundGame.Arg("--quality", "Low");
            string[] res = PlaygroundGame.Arg("--resolution", "1280x720").Split('x');
            resW = int.Parse(res[0]); resH = int.Parse(res[1]);
            warmup = double.Parse(PlaygroundGame.Arg("--warmup", "30"), CultureInfo.InvariantCulture);
            duration = double.Parse(PlaygroundGame.Arg("--duration", "120"), CultureInfo.InvariantCulture);
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
            Application.targetFrameRate = -1;
            cam = Camera.main;
            cam.fieldOfView = RouteFovDeg; cam.nearClipPlane = 0.1f; cam.farClipPlane = 800f;
            yield return null;
            TakeForeground();
            Screen.SetResolution(resW, resH, FullScreenMode.ExclusiveFullScreen);
            PoseCamera(0);

            // the car, driven by the PathBot through the real pipeline (fake keyboard backend)
            InputSettings settings = InputSettingsLoader.Load(InputSettingsLoader.DefaultsPath, null).Settings.Clone();
            PlaygroundSpec.Pose(spec.Marker("Marker_Spawn"), game.StaticY, out Vector3 pos, out Quaternion rot);
            PgCar car = game.SpawnCar(pos, rot, Vector3.zero, false, settings, true);
            car.pipe.SetMode(InputDeviceMode.Keyboard);
            TestCircuit circuit = spec.ToCircuit();
            var bot = new PathBot(circuit);
            IBotDevice dev = new KeyboardBotDevice(car.kb, KeyboardMap.From(settings.keyboard));
            car.ad.StepObserver = s => { BotCommand cmd = bot.Decide(s); dev.Apply(in cmd, car.pipe); };

            var proc = Process.GetCurrentProcess();
            double coldStart = (DateTime.Now - proc.StartTime).TotalSeconds;
            yield return StartCoroutine(WaitForResolution());
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < warmup) { PoseCamera(sw.Elapsed.TotalSeconds); yield return null; }
            var frames = new List<double>(60000);
            double peakPrivate = 0, nextSample = 0;
            yield return null;
            var m = Stopwatch.StartNew();
            double prev = 0;
            while (true)
            {
                double now = m.Elapsed.TotalSeconds;
                if (now >= duration) break;
                frames.Add((now - prev) * 1000.0); prev = now;
                PoseCamera(now);
                if (now >= nextSample) { nextSample = now + 1; peakPrivate = Math.Max(peakPrivate, (double)Mem().PrivateUsage); }
                yield return null;
            }
            peakPrivate = Math.Max(peakPrivate, (double)Mem().PrivateUsage);
            int code = 0;
            try
            {
                var sb = new StringBuilder("index,t_s,frame_time_ms\n"); double t = 0;
                for (int i = 0; i < frames.Count; i++) { t += frames[i] / 1000.0; sb.Append(i).Append(',').Append(t.ToString("F6", CultureInfo.InvariantCulture)).Append(',').Append(frames[i].ToString("F4", CultureInfo.InvariantCulture)).Append('\n'); }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outCsv)));
                File.WriteAllText(outCsv, sb.ToString());
                File.WriteAllText(outCsv + ".run.json", RunJson(proc, coldStart, peakPrivate, frames.Count, car, bot));
            }
            catch (Exception e) { Debug.LogError(e); code = 2; }
            Application.Quit(code);
        }

        string RunJson(Process proc, double coldStart, double peakPrivate, int n, PgCar car, PathBot bot)
        {
            var urp = (UniversalRenderPipelineAsset)QualitySettings.renderPipeline;
            var o = new RunInfo
            {
                engine = "Unity " + Application.unityVersion, scene_id = "nr-playground-v1", scene_hash = spec.LayoutHash, quality = quality, vsync = QualitySettings.vSyncCount == 0 ? "off" : "on",
                fps_cap = 0, render_scale = urp.renderScale, msaa = urp.msaaSampleCount,
                render_resolution = new[] { Screen.width, Screen.height }, window_size = new[] { Screen.currentResolution.width, Screen.currentResolution.height },
                fullscreen_mode = Screen.fullScreenMode.ToString(), graphics_api = SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceVersion,
                adapter = SystemInfo.graphicsDeviceName, build_kind = Debug.isDebugBuild ? "dev" : "player",
                scripting_backend = Type.GetType("Mono.Runtime") != null ? "Mono" : "IL2CPP",
                warmup_s = warmup, duration_s = duration, cold_start_s = coldStart,
                peak_working_set_mib = (double)Mem().PeakWorkingSetSize / 1048576.0, peak_private_mib = peakPrivate / 1048576.0, peak_paged_mib = (double)Mem().PeakPagefileUsage / 1048576.0,
                frames = n, unity_gpu_memory_mb = SystemInfo.graphicsMemorySize,
                route = string.Format(CultureInfo.InvariantCulture, "fly-through along the circuit: speed {0} m/s, lead {1} m, height {2} m, lateral sway {3} m / {4} s, vertical sway {5} m / {6} s, fov {7}, seed {8}",
                    RouteSpeedMps, RouteLead, RouteHeight, SwayLateralM, SwayLateralPeriodS, SwayHeightM, SwayHeightPeriodS, RouteFovDeg, Seed),
                bot_progress_m = bot.Progress, bot_laps = car.session.Laps, bot_teleports = car.ad.Stats.Teleports, bot_auto_resets = car.session.FallResets + car.session.RollResets,
                adapter_rejected_steps = car.ad.Stats.RejectedSteps, bot_wall_contacts = car.walls.Enter,
                triangles_generated = game.World.TriangleCount, renderers = game.World.RendererCount, colliders = game.World.ColliderCount,
            };
            return JsonUtility.ToJson(o, true);
        }

        [Serializable]
        class RunInfo
        {
            public string engine, scene_id, scene_hash, quality, vsync, fullscreen_mode, graphics_api, adapter, build_kind, scripting_backend, route;
            public int fps_cap, msaa, frames, unity_gpu_memory_mb; public float render_scale; public int[] render_resolution, window_size;
            public double warmup_s, duration_s, cold_start_s, peak_working_set_mib, peak_private_mib, peak_paged_mib;
            public float bot_progress_m; public int bot_laps, bot_teleports, bot_auto_resets, bot_wall_contacts, triangles_generated, renderers, colliders; public long adapter_rejected_steps;
        }
    }
}
