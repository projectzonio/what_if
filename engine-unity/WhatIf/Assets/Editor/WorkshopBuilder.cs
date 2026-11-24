using System;
using System.IO;
using NightRacer.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using WhatIf.Workshop.Client;

// WI-015 batch entry points: WorkshopBuilder.Setup (Assets/Scenes/Workshop.unity), WorkshopBuilder.Build (-buildOut <dir>) -> WhatIfWorkshop.exe, a release Mono
// player containing ONLY the Workshop scene, and SetupAndBuild (both in one editor launch). Pattern of CameraBuilder (RG-032): no EditorBuildSettings,
// GraphicsSettings, PlayerSettings or other global setting is touched and no material asset is created (the floor materials are made at run time from the
// shader reference serialized in WorkshopBootstrap).
public static class WorkshopBuilder
{
    const string ScenePath = "Assets/Scenes/Workshop.unity";

    public static void Setup()
    {
        try { BuildScene(); AssetDatabase.SaveAssets(); Debug.Log("WORKSHOP SETUP OK"); EditorApplication.Exit(0); }
        catch (Exception e) { Debug.LogError("WORKSHOP SETUP FAILED: " + e); EditorApplication.Exit(1); }
    }

    static void BuildScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sunGo = new GameObject("Sun");
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.2f; sun.shadows = LightShadows.None;
        sunGo.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.45f, 0.48f, 0.55f).gamma;
        RenderSettings.skybox = null;
        RenderSettings.fog = false;

        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.70f, 0.90f).gamma;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 8000f; cam.fieldOfView = 70f;
        var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
        ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None;
        camGo.transform.position = new Vector3(66f, 1.7f, 49.5f);
        camGo.AddComponent<AudioListener>();

        var boot = new GameObject("WorkshopBootstrap").AddComponent<WorkshopBootstrap>();
        boot.LitShader = Shader.Find("Universal Render Pipeline/Lit");
        if (boot.LitShader == null) throw new Exception("shader 'Universal Render Pipeline/Lit' not found");

        Directory.CreateDirectory("Assets/Scenes");
        BuilderAssets.SaveScene(scene, ScenePath);
    }

    static string CmdArg(string name, string def)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return def;
    }

    static bool BuildPlayer()
    {
        string outDir = CmdArg("-buildOut", "../../artifacts/wi015/build");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath }, locationPathName = Path.Combine(outDir, "WhatIfWorkshop.exe"),
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.None   // release player: no Development flag
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD WORKSHOP " + report.summary.result + " size=" + report.summary.totalSize + " time=" + report.summary.totalTime + " errors=" + report.summary.totalErrors
            + " backend=" + PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone));
        return report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded;
    }

    public static void Build() { EditorApplication.Exit(BuildPlayer() ? 0 : 1); }

    public static void SetupAndBuild()
    {
        try { BuildScene(); AssetDatabase.SaveAssets(); Debug.Log("WORKSHOP SETUP OK"); EditorApplication.Exit(BuildPlayer() ? 0 : 1); }
        catch (Exception e) { Debug.LogError("WORKSHOP SETUP/BUILD FAILED: " + e); EditorApplication.Exit(1); }
    }
}
