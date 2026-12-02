using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NightRacer.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using WhatIf.Workshop.Client;
using WhatIf.Workshop.Kart;
using Debug = UnityEngine.Debug;

// WI-015 batch entry points: WorkshopBuilder.Setup (Assets/Scenes/Workshop.unity), WorkshopBuilder.Build (-buildOut <dir>) -> WhatIfWorkshop.exe, a release Mono
// player containing ONLY the Workshop scene, and SetupAndBuild (both in one editor launch). Pattern of CameraBuilder (RG-032): no EditorBuildSettings,
// GraphicsSettings, PlayerSettings or other global setting is touched and no material asset is created (the floor materials are made at run time from the
// shader reference serialized in WorkshopBootstrap).
public static class WorkshopBuilder
{
    const string ScenePath = "Assets/Scenes/Workshop.unity";
    const string KartGlb = "Assets/Models/whatif-kart/whatif-kart.glb";
    const string KartPrefabPath = "Assets/Prefabs/WhatIfKart.prefab";

    public static void Setup()
    {
        try
        {
            EnsureKartStreamingAssets();
            EnsureTrackStreamingAssets();
            EnsureTrackMaterials();
            BuildKartPrefab();
            BuildScene();
            AssetDatabase.SaveAssets();
            Debug.Log("WORKSHOP SETUP OK");
            EditorApplication.Exit(0);
        }
        catch (Exception e) { Debug.LogError("WORKSHOP SETUP FAILED: " + e); EditorApplication.Exit(1); }
    }

    static void EnsureKartStreamingAssets()
    {
        string srcDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../assets/original/whatif-kart"));
        string dstDir = Path.Combine(Application.streamingAssetsPath, "Cars/whatif-kart");
        Directory.CreateDirectory(dstDir);
        foreach (string f in new[] { "vehicle.json", "handling.default.json" })
        {
            string src = Path.Combine(srcDir, f);
            if (!File.Exists(src)) throw new FileNotFoundException("Missing kart asset file: " + src, src);
            File.Copy(src, Path.Combine(dstDir, f), true);
        }
    }

    static void EnsureTrackStreamingAssets()
    {
        string src = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../data/workshop/kart-track.v2.json"));
        if (!File.Exists(src)) throw new FileNotFoundException("Missing kart track v2 layout: " + src, src);
        string dstDir = Path.Combine(Application.streamingAssetsPath, "Track");
        Directory.CreateDirectory(dstDir);
        File.Copy(src, Path.Combine(dstDir, "kart-track.v2.json"), true);
    }

    static void EnsureTrackMaterials()
    {
        const string dir = "Assets/Materials/Track";
        Directory.CreateDirectory(dir);
        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit == null) throw new Exception("shader 'Universal Render Pipeline/Lit' not found");

        EnsureTrackMat(dir + "/guardrail_metal.mat", lit, new Color(0.72f, 0.74f, 0.77f), 0.75f, 0.55f);
        EnsureTrackMat(dir + "/tyre_stripe_red.mat", lit, new Color(0.82f, 0.16f, 0.14f), 0f, 0.15f);
        EnsureTrackMat(dir + "/tyre_stripe_white.mat", lit, new Color(0.90f, 0.90f, 0.90f), 0f, 0.15f);
        EnsureTrackMat(dir + "/bridge_deck.mat", lit, new Color(0.46f, 0.48f, 0.52f), 0f, 0.05f);
    }

    static Material EnsureTrackMat(string path, Shader lit, Color color, float metallic, float smoothness)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(lit);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.SetColor("_Color", color);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Transform FindDeep(Transform root, string name)
    {
        if (root.name == name) return root;
        foreach (Transform c in root)
        {
            var f = FindDeep(c, name);
            if (f != null) return f;
        }
        return null;
    }

    static Material LoadCarMaterial(string slotName, Dictionary<string, Material> cache)
    {
        if (cache.TryGetValue(slotName, out var cached)) return cached;
        string matName;
        switch (slotName)
        {
            case "body_paint": matName = "body_paint.mat"; break;
            case "trim_dark":
            case "seat": matName = "trim_dark.mat"; break;
            case "tire": matName = "tire.mat"; break;
            case "rim":
            case "chrome": matName = "rim.mat"; break;
            case "number_plate":
            default: matName = "glTF-Default-Material.mat"; break;
        }
        string path = "Assets/Materials/Car/" + matName;
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) throw new Exception("Car material not found: " + path + " (for slot '" + slotName + "')");
        cache[slotName] = mat;
        return mat;
    }

    static void BuildKartPrefab()
    {
        AssetDatabase.ImportAsset(KartGlb, ImportAssetOptions.ForceUpdate);
        var glb = AssetDatabase.LoadAssetAtPath<GameObject>(KartGlb);
        if (glb == null) throw new Exception("GLB not imported: " + KartGlb);
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(glb);
        PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

        var root = new GameObject("whatif-kart");
        string[] parts = { "body_LOD0", "body_LOD1", "body_LOD2", "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "steering_wheel", "COL_body" };
        foreach (string n in parts)
        {
            var t = FindDeep(inst.transform, n);
            if (t == null) throw new Exception("node missing in kart GLB: " + n);
            t.SetParent(root.transform, false);
        }
        UnityEngine.Object.DestroyImmediate(inst);

        var matCache = new Dictionary<string, Material>(StringComparer.Ordinal);
        foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var src = mr.sharedMaterials;
            var dst = new Material[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                string slot = src[i] != null ? src[i].name : "";
                dst[i] = LoadCarMaterial(slot, matCache);
            }
            mr.sharedMaterials = dst;
        }

        var colT = root.transform.Find("COL_body");
        var colMesh = colT.GetComponent<MeshFilter>().sharedMesh;
        UnityEngine.Object.DestroyImmediate(colT.GetComponent<MeshRenderer>());
        UnityEngine.Object.DestroyImmediate(colT.GetComponent<MeshFilter>());
        var mc = colT.gameObject.AddComponent<MeshCollider>();
        mc.sharedMesh = colMesh;
        mc.convex = true;

        var shared = new List<Renderer>();
        foreach (string w in new[] { "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "steering_wheel" })
        {
            var r = root.transform.Find(w).GetComponent<MeshRenderer>();
            if (r != null) shared.Add(r);
        }
        var lods = new LOD[3];
        float[] heights = { 0.40f, 0.15f, 0.04f };
        for (int i = 0; i < 3; i++)
        {
            var rs = new List<Renderer> { root.transform.Find("body_LOD" + i).GetComponent<MeshRenderer>() };
            rs.AddRange(shared);
            lods[i] = new LOD(heights[i], rs.ToArray());
        }
        var group = root.AddComponent<LODGroup>();
        group.SetLODs(lods);
        group.fadeMode = LODFadeMode.None;
        group.RecalculateBounds();

        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 160f;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        Directory.CreateDirectory("Assets/Prefabs");
        PrefabUtility.SaveAsPrefabAsset(root, KartPrefabPath);
        UnityEngine.Object.DestroyImmediate(root);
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

        var bootGo = new GameObject("WorkshopBootstrap");
        var boot = bootGo.AddComponent<WorkshopBootstrap>();
        boot.LitShader = Shader.Find("Universal Render Pipeline/Lit");
        if (boot.LitShader == null) throw new Exception("shader 'Universal Render Pipeline/Lit' not found");
        boot.TireMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Car/tire.mat");
        if (boot.TireMaterial == null) throw new Exception("Read-only car tire material not found: Assets/Materials/Car/tire.mat");
        boot.GuardrailMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Track/guardrail_metal.mat");
        boot.TyreStripeRedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Track/tyre_stripe_red.mat");
        boot.TyreStripeWhiteMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Track/tyre_stripe_white.mat");
        boot.BridgeDeckMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Track/bridge_deck.mat");

        var kartBridge = bootGo.AddComponent<WorkshopKartBridge>();
        kartBridge.Boot = boot;
        kartBridge.KartPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(KartPrefabPath);
        if (kartBridge.KartPrefab == null) throw new Exception("Kart prefab not found: " + KartPrefabPath);

        Directory.CreateDirectory("Assets/Scenes");
        BuilderAssets.SaveScene(scene, ScenePath);
    }

    static string CmdArg(string name, string def)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return def;
    }

    static bool PackageArcadePlugin(string outDir)
    {
        string script = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../tools/game-unity/package-plugins.ps1"));
        string fullOut = Path.GetFullPath(outDir);
        var psi = new ProcessStartInfo("powershell", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -BuildOut \"" + fullOut + "\" -Ids arcade-u2")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using (var p = Process.Start(psi))
        {
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            Debug.Log("WORKSHOP PACKAGE PLUGINS exit=" + p.ExitCode + "\n" + stdout + (string.IsNullOrEmpty(stderr) ? "" : "\nERR: " + stderr));
            return p.ExitCode == 0;
        }
    }

    static bool BuildPlayer()
    {
        EnsureKartStreamingAssets();
        EnsureTrackStreamingAssets();
        string outDir = CmdArg("-buildOut", "../../artifacts/wi015/build");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath }, locationPathName = Path.Combine(outDir, "WhatIfWorkshop.exe"),
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.None   // release player: no Development flag
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD WORKSHOP " + report.summary.result + " size=" + report.summary.totalSize + " time=" + report.summary.totalTime + " errors=" + report.summary.totalErrors
            + " backend=" + PlayerSettings.GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone));
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) return false;
        return PackageArcadePlugin(outDir);
    }

    public static void Build() { EditorApplication.Exit(BuildPlayer() ? 0 : 1); }

    public static void SetupAndBuild()
    {
        try
        {
            EnsureKartStreamingAssets();
            EnsureTrackStreamingAssets();
            EnsureTrackMaterials();
            BuildKartPrefab();
            BuildScene();
            AssetDatabase.SaveAssets();
            Debug.Log("WORKSHOP SETUP OK");
            EditorApplication.Exit(BuildPlayer() ? 0 : 1);
        }
        catch (Exception e) { Debug.LogError("WORKSHOP SETUP/BUILD FAILED: " + e); EditorApplication.Exit(1); }
    }
}
