using System;
using System.IO;
using NightRacer.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// RG-032 batch entry points: CameraBuilder.Setup (Assets/Scenes/CameraTest.unity) and CameraBuilder.Build (-buildOut <dir>) -> NightRacerCamera.exe, a release
// Mono player containing ONLY the CameraTest scene. Like Kn5Builder (RG-041) it does not touch EditorBuildSettings, GraphicsSettings, PlayerSettings or any other
// global setting, does not create or change any material, and does not edit GameBuilder.cs. The materials it references are the committed Bench materials.
public static class CameraBuilder
{
    const string ScenePath = "Assets/Scenes/CameraTest.unity";
    const string CarPrefabPath = "Assets/Prefabs/NrPlaceholderCar.prefab";

    static Material Mat(string name)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Bench/" + name + ".mat");
        if (m == null) throw new Exception("material missing: Assets/Materials/Bench/" + name + ".mat (it is committed; run tools/camera-unity/sync-all.ps1 and the benchmark Setup first)");
        return m;
    }

    public static void Setup()
    {
        try
        {
            BuildScene();
            AssetDatabase.SaveAssets();
            Debug.Log("CAMERA SETUP OK");
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogError("CAMERA SETUP FAILED: " + e);
            EditorApplication.Exit(1);
        }
    }

    static void BuildScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sunGo = new GameObject("Sun");
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.1f; sun.shadows = LightShadows.None;
        sunGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.35f, 0.40f, 0.50f).gamma;
        RenderSettings.skybox = null;
        RenderSettings.fog = false;

        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.70f, 0.90f).gamma;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 600f; cam.fieldOfView = 62f;
        var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
        ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None;
        camGo.transform.position = new Vector3(0f, 6f, -14f);
        camGo.transform.LookAt(new Vector3(0f, 0.5f, 0f));
        camGo.AddComponent<CameraRig>().Cam = cam;   // the whole wiring of the real game is this component + rig.Attach(car)

        var runner = new GameObject("CameraTests").AddComponent<CameraTestRunner>();
        runner.carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarPrefabPath);
        if (runner.carPrefab == null) throw new Exception("car prefab missing: " + CarPrefabPath + " (it is committed; run tools/camera-unity/sync-all.ps1 first)");
        runner.groundMat = Mat("grass"); runner.roadMat = Mat("asphalt"); runner.wallMatA = Mat("wall_a"); runner.wallMatB = Mat("wall_b"); runner.lineMat = Mat("metal"); runner.extraMat = Mat("wall_c");
        runner.cam = cam;

        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);
    }

    static string CmdArg(string name, string def)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return def;
    }

    public static void Build()
    {
        string outDir = CmdArg("-buildOut", "../../artifacts/rg032/camera-build");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath }, locationPathName = Path.Combine(outDir, "NightRacerCamera.exe"),
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.None   // release player: no Development flag
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD CAMERA " + report.summary.result + " size=" + report.summary.totalSize + " time=" + report.summary.totalTime + " errors=" + report.summary.totalErrors
            + " backend=" + PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone) + " api=" + PlayerSettings.GetApiCompatibilityLevel(UnityEditor.Build.NamedBuildTarget.Standalone));
        EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }
}
