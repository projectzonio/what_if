using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.Physics.PluginHost;
using NightRacer.StreamingRuntime;
using UnityEngine;
using UnityEngine.Profiling;
using Debug = UnityEngine.Debug;

namespace WhatIf.PlanetViewer
{
    /// <summary>
    /// Host MonoBehaviour for What If planet / flight / veg-lab runs (--stream-map planet), decoupled from Kn5TestRunner.
    /// </summary>
    public sealed partial class WhatIfRunner : MonoBehaviour
    {
        public static Action<GameObject, VehiclePhysicsAdapter> CarSpawned;
        public delegate GameObject CarBodySpawner(GameObject prefab, Vector3 pos, Quaternion rot, ref VehicleProfile profile, System.Collections.Generic.List<string> notes);
        /// <summary>Optional body source of another host (car packages, a car model that changes the spec and the collider). Null: the placeholder prefab with moving wheels.</summary>
        public static CarBodySpawner SpawnBody;

        public GameObject carPrefab;
        public Camera cam;
        public Light sun;

        readonly WhatIfReport rep = new WhatIfReport();
        readonly StreamReport srep = new StreamReport();
        string reportDir, mode, series;
        Process proc;
        DateTime procStart;
        Stopwatch loadWatch;
        GameObject car;
        Rigidbody rb;
        VehiclePhysicsAdapter adapter;
        VehicleProfile profile;
        string[] args;
        bool finished;

        public StepInfo LastStep;
        string drivePlugin = "";
        ResetAuditPlugin resetAudit;
        string pluginNotice = "";

        string Arg(string name, string def = null)
        {
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return def;
        }
        bool Has(string name) { return Array.IndexOf(args, name) >= 0; }
        float SF(string name, float def) { return float.Parse(Arg(name, def.ToString("R", CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture); }
        int SI(string name, int def) { return int.Parse(Arg(name, def.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture); }

        void Check(string name, bool pass, string detail) { rep.checks.Add(new Check { name = name, pass = pass, detail = detail }); }
        public void AddCheck(string name, bool pass, string detail) { Check(name, pass, detail); }
        public void AddNote(string note) { rep.notes.Add(note); }

        [StructLayout(LayoutKind.Sequential)]
        struct PMC { public uint cb, PageFaultCount; public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage; }
        [DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(IntPtr h, out PMC c, uint cb);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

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

        static PMC Mem() { PMC c; K32GetProcessMemoryInfo(GetCurrentProcess(), out c, (uint)Marshal.SizeOf(typeof(PMC))); return c; }
        const double MiB = 1048576.0;

        static MemorySnapshot Snapshot()
        {
            PMC c = Mem();
            return new MemorySnapshot
            {
                privateMiB = (double)c.PrivateUsage / MiB, workingSetMiB = (double)c.WorkingSetSize / MiB, peakWorkingSetMiB = (double)c.PeakWorkingSetSize / MiB,
                peakPrivateMiB = (double)c.PeakPagefileUsage / MiB,
                unityAllocatedMiB = Profiler.GetTotalAllocatedMemoryLong() / MiB, unityReservedMiB = Profiler.GetTotalReservedMemoryLong() / MiB,
                graphicsDriverMiB = Profiler.GetAllocatedMemoryForGraphicsDriver() / MiB, graphicsMemorySizeMiB = SystemInfo.graphicsMemorySize
            };
        }

        void Phase(string name)
        {
            rep.phases.Add(new PhaseTime { phase = name, seconds = loadWatch != null ? loadWatch.Elapsed.TotalSeconds : 0.0, privateMiB = (double)Mem().PrivateUsage / MiB });
        }

        static string F2(double v) { return v.ToString("F2", CultureInfo.InvariantCulture); }

        IEnumerator Start()
        {
            args = Environment.GetCommandLineArgs();
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            proc = Process.GetCurrentProcess();
            procStart = proc.StartTime;
            rep.processStartToProcessCodeS = (DateTime.Now - procStart).TotalSeconds;
            rep.unityVersion = Application.unityVersion;
#if ENABLE_MONO
            rep.backend = "Mono";
#elif ENABLE_IL2CPP
            rep.backend = "IL2CPP";
#else
            rep.backend = "unknown";
#endif
            rep.buildKind = Debug.isDebugBuild ? "dev" : "player";
            rep.graphicsApi = SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceVersion;
            rep.adapter = SystemInfo.graphicsDeviceName; rep.processorName = SystemInfo.processorType; rep.osVersion = SystemInfo.operatingSystem;
            rep.qualityLevel = QualitySettings.GetQualityLevel();
            mode = Arg("--kn5-mode", "stream"); series = Arg("--kn5-series", "run");
            rep.mode = mode; rep.series = series;

            Application.logMessageReceived += OnLogMessage;

            if (!Has("--kn5-test")) { Debug.LogError("[whatif] started without --kn5-test; nothing to do"); Application.Quit(2); yield break; }
            reportDir = Arg("--kn5-report");
            if (string.IsNullOrEmpty(reportDir)) { Debug.LogError("[whatif] --kn5-report <dir> is required"); Application.Quit(2); yield break; }
            try { Directory.CreateDirectory(reportDir); } catch (Exception e) { Debug.LogError("[whatif] cannot create the report directory: " + e.Message); Application.Quit(2); yield break; }

            yield return null;
            loadWatch = Stopwatch.StartNew();
            yield return RunStreamPlanet();
        }

        void OnLogMessage(string cond, string stack, LogType type)
        {
            if (type != LogType.Exception || finished) return;
            rep.error = "unhandled exception: " + cond + " | " + (stack.Length > 400 ? stack.Substring(0, 400) : stack);
            Check("no unhandled exception", false, cond);
            rep.status = "fail"; rep.exitCode = 1;
            Finish();
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= OnLogMessage;
        }

        void Refuse(string why)
        {
            rep.status = "refused"; rep.exitCode = 2; rep.error = why;
            Check("started with valid arguments", false, why);
            Finish();
        }

        IEnumerator WaitForResolution(int resW, int resH)
        {
            var want = FullScreenMode.ExclusiveFullScreen;
            float t0 = Time.realtimeSinceStartup, retry = t0 + 6f; int tries = 1, stable = 0;
            while (stable < 60 && Time.realtimeSinceStartup - t0 < 20f)
            {
                bool ok = Screen.width == resW && Screen.height == resH && Screen.fullScreenMode == want;
                stable = ok ? stable + 1 : 0;
                if (!ok && Time.realtimeSinceStartup > retry) { TakeForeground(); Screen.SetResolution(resW, resH, want); retry += 6f; tries++; }
                yield return null;
            }
            rep.renderWidth = Screen.width; rep.renderHeight = Screen.height;
            rep.notes.Add("resolution " + Screen.width + "x" + Screen.height + " mode " + Screen.fullScreenMode + " after " + (Time.realtimeSinceStartup - t0).ToString("F1", CultureInfo.InvariantCulture) + " s, SetResolution calls " + tries);
        }

        bool SpawnCar(Vector3 pos, Quaternion rot)
        {
            VehicleLoadResult load = VehicleLoader.Load(VehicleLoader.DefaultDir);
            if (!load.Ok) { rep.error = "vehicle data: " + load.Error; Check("vehicle data accepted", false, load.Error); return false; }
            profile = load.Profile;
            IPhysicsPlugin plugin = null;
            bool interactive = pRun == "manual" || pRun == "agent";
            if (!interactive)
            {
                plugin = PhysicsPluginSource.Create(PhysicsPluginSource.NameFromCommandLine());
                if (plugin == null) { rep.error = "physics plugin not available"; Check("physics plugin created", false, PhysicsPluginSource.NameFromCommandLine() + ": " + PhysicsPluginSource.WhyNotOffered(PhysicsPluginSource.NameFromCommandLine())); return false; }
            }
            if (carPrefab == null) { rep.error = "carPrefab is not assigned"; Check("car prefab assigned", false, rep.error); return false; }
            if (SpawnBody != null) car = SpawnBody(carPrefab, pos, rot, ref profile, rep.notes);
            else { car = Instantiate(carPrefab, pos, rot); PlanetCarWheels.Attach(car, profile); }
            car.name = profile.Spec.Id;
            rb = car.GetComponent<Rigidbody>();
            Transform colT = car.transform.Find(profile.Dto.model.colliderNode);
            if (colT != null)
            {
                var mc = colT.GetComponent<MeshCollider>();
                if (mc != null) mc.convex = true;
            }
            adapter = car.AddComponent<VehiclePhysicsAdapter>();
            if (interactive)
            {
                plugin = PhysicsPluginSource.ConfigureDrive(adapter, profile.Spec, p => HudTelemetryTap.Wrap(ScriptedReset.WrapIfRequested(p, out resetAudit)), out DrivePluginChoice choice);
                drivePlugin = choice.Id ?? "";
                pluginNotice = choice.Selection.Notice;
                if (PhysicsPluginSource.LastHandlingNote.Length > 0) rep.notes.Add(PhysicsPluginSource.LastHandlingNote);
                if (plugin == null) { rep.error = "no usable physics plugin: " + choice.Selection.Notice; Check("physics plugin created", false, choice.Selection.Notice); return false; }
                if (choice.Selection.Notice.Length > 0) Debug.LogWarning("[WhatIf] " + choice.Selection.Notice);
                CarSpawned?.Invoke(car, adapter);   // interactive drives only, like the car visual of the previous host: a measured drive keeps the placeholder body
            }
            else
            {
                try { adapter.Configure(profile.Spec, plugin); }
                catch (Exception e) { rep.error = "plugin rejected the vehicle: " + e.Message; Check("plugin accepted the vehicle", false, e.Message); return false; }
            }
            adapter.StepObserver = s => { LastStep = s; };
            return true;
        }

        IEnumerator AttachStreamGraphicsLab()
        {
            if (!Has("--graphics-lab")) yield break;
            if (Has("--graphics-lab-measure") || Has("--graphics-lab-shots") || Has("--graphics-lab-selftest"))
            {
                Refuse("--graphics-lab-measure / -shots / -selftest are KN5 drive modes; the stream run only applies the preset");
                yield break;
            }
            var lab = NightRacer.GraphicsLab.GraphicsLabSession.Attach(gameObject, new NightRacer.GraphicsLab.GraphicsLabContext
            {
                Args = args, Cam = cam, Sun = sun, TrackRoot = null,   // null on the planet: the lab must not walk the planet renderers (it changes texture anisotropy)
                Car = car, Adapter = adapter, World = new PlanetLabWorld(),
                ReportDir = reportDir, Series = series, TrackTextureProfile = "baseline", CarTextureProfile = "", AddCheck = AddCheck
            });
            yield return lab.Run();
            if (lab.Refused != null) { Refuse(lab.Refused); yield break; }
            rep.notes.Add("RG-119 graphics lab applied in the stream run: " + Arg("--graphics-lab"));
        }

        public void Finish()
        {
            if (finished) return;
            finished = true;
            Application.logMessageReceived -= OnLogMessage;
            bool all = true;
            foreach (Check c in rep.checks) all &= c.pass;
            if (rep.status == "running") { rep.status = all ? "pass" : "fail"; rep.exitCode = all ? 0 : 1; }
            else if (rep.exitCode == 0 && !all) { rep.status = "fail"; rep.exitCode = 1; }
            rep.memoryAtEnd = rep.memoryAtEnd ?? Snapshot();
            int code = rep.exitCode;
            try { File.WriteAllText(Path.Combine(reportDir ?? ".", "kn5-" + mode + "-" + series + ".json"), JsonUtility.ToJson(rep, true)); }
            catch (Exception e) { Debug.LogError("[whatif] cannot write the report: " + e.Message); code = 3; }
            Debug.Log("[whatif] " + mode + " " + rep.status + " exit " + code);
            Application.Quit(code);
        }
    }
}
