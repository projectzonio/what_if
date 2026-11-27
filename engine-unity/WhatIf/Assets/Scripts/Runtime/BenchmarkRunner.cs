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
// Phase B (RG-030): port of the RG-011 benchmark runner for the separate benchmark scene (Benchmark.unity) / benchmark player build.
// Command line (protocol 1.2 section 4): --benchmark --scene-id --quality --resolution WxH --duration --warmup --out --seed
// The import-report and loader-test modes of RG-011 are not ported (RG-011 evidence covers them; the loader belongs to RG-022).
public class BenchmarkRunner : MonoBehaviour
{
    [Serializable] class Key { public float t; public float[] position; public float[] look_at; }
    [Serializable] class Route { public float duration_s; public Key[] keyframes; public Cam camera; }
    [Serializable] class Cam { public float fov_y_deg; public float near_m; public float far_m; }

    public UniversalRenderPipelineAsset lowAsset;
    public Camera cam;
    public Light sun;
    public Transform sceneRoot;

    string[] args;
    Route route;
    string quality = "Low", sceneId = "nr-bench-playground-v1", outCsv;
    int resW = 1280, resH = 720;
    double warmup = 30, duration = 120;
    bool benchmark;

    string Arg(string name, string def = null)
    {
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
        return def;
    }
    bool Has(string name) { return Array.IndexOf(args, name) >= 0; }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct PMC { public uint cb, PageFaultCount; public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage; }
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool K32GetProcessMemoryInfo(IntPtr h, out PMC c, uint cb);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    static PMC Mem() { PMC c; K32GetProcessMemoryInfo(GetCurrentProcess(), out c, (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(PMC))); return c; }

    static string Backend() { return Type.GetType("Mono.Runtime") != null ? "Mono" : "IL2CPP"; }

    void Awake()
    {
        Application.runInBackground = true;
        args = Environment.GetCommandLineArgs();
        benchmark = Has("--benchmark");
        quality = Arg("--quality", "Low");
        sceneId = Arg("--scene-id", sceneId);
        outCsv = Arg("--out");
        var res = Arg("--resolution", quality == "Medium" ? "1920x1080" : "1280x720").Split('x');
        resW = int.Parse(res[0]); resH = int.Parse(res[1]);
        warmup = double.Parse(Arg("--warmup", "30"), CultureInfo.InvariantCulture);
        duration = double.Parse(Arg("--duration", "120"), CultureInfo.InvariantCulture);
        route = JsonUtility.FromJson<Route>(Resources.Load<TextAsset>("scene/camera-route").text);

        // quality profile (benchmarks/shared/quality-budget.json): URP asset per profile, common settings below
        QualitySettings.renderPipeline = lowAsset;
        QualitySettings.vSyncCount = 0;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
        Application.targetFrameRate = -1;
        cam.fieldOfView = route.camera.fov_y_deg; cam.nearClipPlane = route.camera.near_m; cam.farClipPlane = route.camera.far_m;
        // Window mode: exclusive fullscreen at the requested render size, render scale 1.0 (no dynamic resolution)
        Screen.SetResolution(resW, resH, FullScreenMode.ExclusiveFullScreen);
        PoseCamera(0);
    }

    static Vector3 P(float[] a) { return new Vector3(a[0], a[1], -a[2]); } // glTF -> Unity: z' = -z (manifest import_adaptation)

    void PoseCamera(double t)
    {
        t = Math.Min(Math.Max(t, 0), route.duration_s);
        int i = Math.Min((int)Math.Floor(t), route.keyframes.Length - 2);
        float f = (float)(t - route.keyframes[i].t) / (route.keyframes[i + 1].t - route.keyframes[i].t);
        Vector3 pos = Vector3.Lerp(P(route.keyframes[i].position), P(route.keyframes[i + 1].position), f);
        Vector3 look = Vector3.Lerp(P(route.keyframes[i].look_at), P(route.keyframes[i + 1].look_at), f);
        cam.transform.position = pos;
        cam.transform.rotation = Quaternion.LookRotation(look - pos, Vector3.up);
    }

    // Screen.SetResolution applies asynchronously; measurements and screenshots must run at the requested size.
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
            if (!ok && Time.realtimeSinceStartup > retry) { Screen.SetResolution(resW, resH, want); retry += 6f; tries++; }
            yield return null;
        }
        var rs = new StringBuilder(); foreach (var r in Screen.resolutions) rs.Append(r.width + "x" + r.height + "@" + r.refreshRateRatio.value.ToString("F0") + " ");
        Debug.Log("RESOLUTIONS " + rs + " desktop=" + Screen.currentResolution);
        Debug.Log("RESOLUTION " + Screen.width + "x" + Screen.height + " mode=" + Screen.fullScreenMode + " waited=" + (Time.realtimeSinceStartup - t0) + " setResolutionCalls=" + tries);
    }

    IEnumerator Start()
    {
        if (!benchmark) yield break;
        yield return StartCoroutine(Benchmark());
    }

    // ---------- benchmark ----------
    IEnumerator Benchmark()
    {
        var proc = Process.GetCurrentProcess();
        double coldStart = (DateTime.Now - proc.StartTime).TotalSeconds;
        yield return StartCoroutine(WaitForResolution());
        var sw = Stopwatch.StartNew();
        // warmup: route restarts at 0, frames not recorded
        while (sw.Elapsed.TotalSeconds < warmup) { PoseCamera(sw.Elapsed.TotalSeconds); yield return null; }
        var frames = new List<double>(40000);
        double peakPrivate = 0, nextSample = 0;
        yield return null; // measurement starts with the route at t=0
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
            File.WriteAllText(outCsv + ".run.json", RunJson(proc, coldStart, peakPrivate, frames.Count));
        }
        catch (Exception e) { Debug.LogError(e); code = 2; }
        Application.Quit(code);
    }

    string RunJson(Process proc, double coldStart, double peakPrivate, int n)
    {
        var urp = (UniversalRenderPipelineAsset)QualitySettings.renderPipeline;
        var o = new RunInfo
        {
            engine = "Unity " + Application.unityVersion, scene_id = sceneId, quality = quality, vsync = QualitySettings.vSyncCount == 0 ? "off" : "on",
            fps_cap = 0, render_scale = urp.renderScale, msaa = urp.msaaSampleCount,
            render_resolution = new[] { Screen.width, Screen.height }, window_size = new[] { Screen.currentResolution.width, Screen.currentResolution.height },
            fullscreen_mode = Screen.fullScreenMode.ToString(), graphics_api = SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceVersion,
            adapter = SystemInfo.graphicsDeviceName, build_kind = Debug.isDebugBuild ? "dev" : "player",
            scripting_backend = Backend(),
            warmup_s = warmup, duration_s = duration, cold_start_s = coldStart,
            peak_working_set_mib = (double)Mem().PeakWorkingSetSize / 1048576.0, peak_private_mib = peakPrivate / 1048576.0, peak_paged_mib = (double)Mem().PeakPagefileUsage / 1048576.0,
            frames = n, unity_gpu_memory_mb = SystemInfo.graphicsMemorySize
        };
        return JsonUtility.ToJson(o, true);
    }

    [Serializable] class RunInfo
    {
        public string engine, scene_id, quality, vsync, fullscreen_mode, graphics_api, adapter, build_kind, scripting_backend;
        public int fps_cap, msaa, frames, unity_gpu_memory_mb; public float render_scale; public int[] render_resolution, window_size;
        public double warmup_s, duration_s, cold_start_s, peak_working_set_mib, peak_private_mib, peak_paged_mib;
    }
}
}
