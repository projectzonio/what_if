using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using WhatIf.PlanetViewer;

// RG-237 (ADR-042, K8) batch entry points of the planet player: WhatIfBuilder.Setup (Assets/Scenes/WhatIf.unity), WhatIfBuilder.Build (-buildOut <dir>) -> WhatIf.exe,
// a release Mono player containing ONLY that scene, and SetupAndBuild (both in one editor launch, RG-134). Light, camera and RenderSettings have the values of the
// player scene the planet ran in before. No EditorBuildSettings, GraphicsSettings or other global setting is touched and no material asset is created
// (the templates are committed under Assets/Scripts/Planet/Resources).
public static class WhatIfBuilder
{
    const string ScenePath = "Assets/Scenes/WhatIf.unity";
    const string CarPrefabPath = "Assets/Prefabs/NrPlaceholderCar.prefab";

    static bool _chained;

    public static void SetupAndBuild()
    {
        _chained = true;
        Setup();   // exits the editor with 1 on failure
        Build();
    }

    public static void Setup()
    {
        try
        {
            BuildScene();
            AssetDatabase.SaveAssets();
            Debug.Log("WHATIF SETUP OK");
            if (!_chained) EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogError("WHATIF SETUP FAILED: " + e);
            EditorApplication.Exit(1);
        }
    }

    static void BuildScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sunGo = new GameObject("Sun");
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.1f; sun.shadows = LightShadows.Hard;
        sun.color = new Color(1.0f, 0.96f, 0.88f).gamma;
        sunGo.transform.rotation = Quaternion.Euler(45f, 45f, 0f);

        RenderSettings.skybox = null;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.40f, 0.44f, 0.52f).gamma;
        RenderSettings.fog = false;
        RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
        RenderSettings.reflectionIntensity = 0f;

        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.70f, 0.90f).gamma;
        cam.nearClipPlane = 0.3f; cam.farClipPlane = 2500f; cam.fieldOfView = 60f;
        var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
        ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None; ud.renderShadows = true;
        camGo.transform.position = new Vector3(0f, 5f, -10f);

        var runner = new GameObject("WhatIf").AddComponent<WhatIfRunner>();
        runner.carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarPrefabPath);
        if (runner.carPrefab == null) throw new Exception("car prefab missing: " + CarPrefabPath + " (it is committed; run tools/whatif-viewer/build-player.ps1, which syncs the car model first)");
        runner.cam = cam; runner.sun = sun;

        Directory.CreateDirectory("Assets/Scenes");
        BuilderAssets.SaveScene(scene, ScenePath);
    }

    static string CmdArg(string name, string def)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return def;
    }

    public static void Build()
    {
        string outDir = CmdArg("-buildOut", "../../artifacts/whatif/build");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath }, locationPathName = Path.Combine(outDir, "WhatIf.exe"),
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.None   // release player: no Development flag
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD WHATIF " + report.summary.result + " size=" + report.summary.totalSize + " time=" + report.summary.totalTime + " errors=" + report.summary.totalErrors
            + " backend=" + PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone) + " api=" + PlayerSettings.GetApiCompatibilityLevel(UnityEditor.Build.NamedBuildTarget.Standalone));
        EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }
}
