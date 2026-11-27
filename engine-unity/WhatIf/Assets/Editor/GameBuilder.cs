using System;
using System.Collections.Generic;
using System.IO;
using NightRacer.Game;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Batch entry points (RG-030): GameBuilder.Setup (player settings, URP, car prefab, smoke scene) and GameBuilder.Build (-buildOut <dir>).
// Single owner of the project's global settings and main scene until the orchestrator hands ownership on (RG-023 owns them since 2026-10-11:
// Car layer, TimeManager, interpolation on the prefab, the PhysicsTests scene and the scenes in the player build).
public static class GameBuilder
{
    const string CarGlb = "Assets/Models/nr-placeholder-car/nr-placeholder-car.glb";
    const string CarPrefabPath = "Assets/Prefabs/NrPlaceholderCar.prefab";
    const string ScenePath = "Assets/Scenes/Smoke.unity";
    const string PhysicsTestsScenePath = "Assets/Scenes/PhysicsTests.unity";
    const string InputTestScenePath = "Assets/Scenes/InputTest.unity";
    const string PlaygroundScenePath = "Assets/Scenes/Playground.unity";   // RG-036: the first gameplay scene; opened by a player started without arguments
    const string CarId = "nr-placeholder-car";

    static UniversalRenderPipelineAsset MakeUrpLow()
    {
        Directory.CreateDirectory("Assets/Settings");
        // reuse the committed assets: recreating them resets the shader prefiltering data the player build stores in URP_Low.asset (git status after Setup)
        var a = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/URP_Low.asset");
        if (a == null)
        {
            var rd = ScriptableObject.CreateInstance<UniversalRendererData>();
            AssetDatabase.CreateAsset(rd, "Assets/Settings/URP_Low_Renderer.asset");
            a = UniversalRenderPipelineAsset.Create(rd);
            AssetDatabase.CreateAsset(a, "Assets/Settings/URP_Low.asset");
        }
        a.renderScale = 1.0f;
        a.supportsHDR = false;
        a.msaaSampleCount = 1;                      // off
        a.shadowDistance = 60f;
        a.shadowCascadeCount = 1;
        a.mainLightShadowmapResolution = 1024;
        a.supportsCameraDepthTexture = false;
        a.supportsCameraOpaqueTexture = false;
        var so = new SerializedObject(a);
        so.FindProperty("m_SoftShadowsSupported").boolValue = false;
        so.FindProperty("m_AdditionalLightsRenderingMode").intValue = 0;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(a);
        return a;
    }

    static bool _chained;

    // RG-134: Setup + Build in ONE editor launch (saves a second startup and project load); Setup and Build stay callable on their own.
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
            var low = MakeUrpLow();
            GraphicsSettings.defaultRenderPipeline = low;
            int original = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)   // every quality level uses the URP asset; lodBias 1
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = low;
                QualitySettings.vSyncCount = 0;
                QualitySettings.lodBias = 1f;
                QualitySettings.maximumLODLevel = 0;
                QualitySettings.anisotropicFiltering = AnisotropicFiltering.Disable;
            }
            QualitySettings.SetQualityLevel(original, false);

            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
            PlayerSettings.useFlipModelSwapchain = false;   // RG-011: the flip model silently turns exclusive fullscreen into a desktop-size window
            PlayerSettings.SplashScreen.show = false;
            PlayerSettings.runInBackground = true;
            PlayerSettings.defaultScreenWidth = 1280; PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.companyName = "NightRacer"; PlayerSettings.productName = "NightRacer";
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);   // no IL2CPP while external DLL plugins exist (ADR-020)
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Standalone, ApiCompatibilityLevel.NET_Standard);   // .NET Standard 2.1
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Standalone, ManagedStrippingLevel.Disabled);
            PlayerSettings.gcIncremental = true;

            BuildCarPrefab();
            BuildSmokeScene(low);
            BuildPhysicsTestsScene();
            BuildInputTestScene();
            BuildPlaygroundScene();
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true), new EditorBuildSettingsScene(PhysicsTestsScenePath, true), new EditorBuildSettingsScene(InputTestScenePath, true), new EditorBuildSettingsScene(PlaygroundScenePath, true) };   // Smoke is scene 0 (--smoke)
            AssetDatabase.SaveAssets();
            Debug.Log("SETUP OK");
            if (!_chained) EditorApplication.Exit(0);   // RG-134: SetupAndBuild continues with Build in the same editor process
        }
        catch (Exception e)
        {
            Debug.LogError("SETUP FAILED: " + e);
            EditorApplication.Exit(1);
        }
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

    // glTFast shader-graph materials rendered nothing in the RG-011 player: every material becomes URP/Lit with the same name and colour.
    static Material LitFrom(Material src, Dictionary<Material, Material> map)
    {
        if (map.TryGetValue(src, out var m)) return m;
        Directory.CreateDirectory("Assets/Materials/Car");
        m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = src.name };
        m.SetColor("_BaseColor", src.GetColor("baseColorFactor"));   // gamma-space value of the linear glTF factor; Lit converts back (as in RG-011)
        m.SetFloat("_Metallic", 0f);
        m.SetFloat("_Smoothness", src.name == "body_paint" ? 0.55f : 0.15f);
        if (src.name == "headlight" || src.name == "taillight")
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", m.GetColor("_BaseColor") * 2f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        m = BuilderAssets.SaveMaterial(m, "Assets/Materials/Car/" + src.name + ".mat");
        map[src] = m;
        return m;
    }

    static void BuildCarPrefab()
    {
        var glb = AssetDatabase.LoadAssetAtPath<GameObject>(CarGlb);
        if (glb == null) throw new Exception("GLB not imported: " + CarGlb + " (run tools/game-unity/sync-car.ps1)");
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(glb);
        PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

        var root = new GameObject(CarId);
        string[] parts = { "body_LOD0", "body_LOD1", "body_LOD2", "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR", "COL_body" };
        foreach (string n in parts)
        {
            var t = FindDeep(inst.transform, n);
            if (t == null) throw new Exception("node missing in GLB: " + n);
            t.SetParent(root.transform, false);   // glTFast already mirrored X, so glTF (asset front +Z) is the SDK/Unity frame as is
        }
        UnityEngine.Object.DestroyImmediate(inst);

        var map = new Dictionary<Material, Material>();
        foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var src = mr.sharedMaterials; var dst = new Material[src.Length];
            for (int i = 0; i < src.Length; i++) dst[i] = LitFrom(src[i], map);
            mr.sharedMaterials = dst;
        }

        // collision: convex hull, not rendered
        var colT = root.transform.Find("COL_body");
        var mesh = colT.GetComponent<MeshFilter>().sharedMesh;
        UnityEngine.Object.DestroyImmediate(colT.GetComponent<MeshRenderer>());
        UnityEngine.Object.DestroyImmediate(colT.GetComponent<MeshFilter>());
        var mc = colT.gameObject.AddComponent<MeshCollider>();
        mc.sharedMesh = mesh; mc.convex = true;

        // LODs: body LOD0..2 plus the (single-LOD) wheels in every level
        var wheels = new List<Renderer>();
        foreach (string w in new[] { "wheel_FL", "wheel_FR", "wheel_RL", "wheel_RR" }) wheels.Add(root.transform.Find(w).GetComponent<MeshRenderer>());
        var lods = new LOD[3];
        float[] heights = { 0.40f, 0.15f, 0.04f };
        for (int i = 0; i < 3; i++)
        {
            var rs = new List<Renderer> { root.transform.Find("body_LOD" + i).GetComponent<MeshRenderer>() };
            rs.AddRange(wheels);
            lods[i] = new LOD(heights[i], rs.ToArray());
        }
        var group = root.AddComponent<LODGroup>();
        group.SetLODs(lods);
        group.fadeMode = LODFadeMode.None;
        group.RecalculateBounds();

        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 1200f;   // placeholder: the real value is applied from VehicleSpec at runtime
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;   // RG-023: render rate differs from the 50 Hz step; the adapter enforces the same at runtime

        Directory.CreateDirectory("Assets/Prefabs");
        PrefabUtility.SaveAsPrefabAsset(root, CarPrefabPath);
        UnityEngine.Object.DestroyImmediate(root);
    }

    static void BuildSmokeScene(UniversalRenderPipelineAsset low)
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var sunGo = new GameObject("Sun");
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.1f; sun.shadows = LightShadows.Hard;
        sunGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.35f, 0.40f, 0.50f).gamma;
        RenderSettings.skybox = null;
        RenderSettings.fog = false;

        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.70f, 0.90f).gamma;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 300f;
        var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
        ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None;
        camGo.transform.position = new Vector3(0f, 2.5f, -9f);
        camGo.transform.LookAt(new Vector3(0f, 0.5f, 0f));

        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);   // flat plane: top face at y = 0
        ground.name = "Ground";
        ground.transform.position = new Vector3(0f, -0.5f, 0f);
        ground.transform.localScale = new Vector3(400f, 1f, 400f);
        var gm = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "ground" };
        gm.SetColor("_BaseColor", new Color(0.30f, 0.30f, 0.32f));
        gm.SetFloat("_Smoothness", 0f);
        Directory.CreateDirectory("Assets/Materials");
        gm = BuilderAssets.SaveMaterial(gm, "Assets/Materials/ground.mat");
        ground.GetComponent<MeshRenderer>().sharedMaterial = gm;

        var smoke = new GameObject("Smoke").AddComponent<SmokeTest>();
        smoke.carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarPrefabPath);
        smoke.cam = cam;

        Directory.CreateDirectory("Assets/Scenes");
        BuilderAssets.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
    }

    // RG-023: scenario runner scene. Scenery is procedural primitives created by PhysicsTestRunner; it is not the playground (RG-036).
    static void BuildPhysicsTestsScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sunGo = new GameObject("Sun");
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1f;
        sunGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.70f, 0.90f).gamma;
        var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
        ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None;
        camGo.transform.position = new Vector3(0f, 6f, -14f);
        camGo.transform.LookAt(new Vector3(0f, 0.5f, 0f));
        var runner = new GameObject("PhysicsTests").AddComponent<PhysicsTestRunner>();
        runner.carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarPrefabPath);
        Directory.CreateDirectory("Assets/Scenes");
        BuilderAssets.SaveScene(scene, PhysicsTestsScenePath);
    }

    // RG-031: input test circuit scene (automated input tests and manual laps). The circuit itself is built at runtime from primitives by InputTestRunner
    // (not the playground, RG-036). The materials are existing project assets (referenced so they are included in the player); no new material assets are created.
    static void BuildInputTestScene()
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
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 600f;
        var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
        ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None;
        camGo.transform.position = new Vector3(0f, 6f, -14f);
        camGo.transform.LookAt(new Vector3(0f, 0.5f, 0f));
        var runner = new GameObject("InputTests").AddComponent<InputTestRunner>();
        runner.carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarPrefabPath);
        runner.groundMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Bench/grass.mat");
        runner.roadMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Bench/asphalt.mat");
        runner.wallMatA = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Bench/wall_a.mat");
        runner.wallMatB = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Bench/wall_b.mat");
        runner.lineMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Bench/metal.mat");
        if (runner.groundMat == null || runner.roadMat == null || runner.wallMatA == null || runner.wallMatB == null || runner.lineMat == null)
            throw new Exception("circuit materials missing under Assets/Materials/Bench (run tools/game-unity/sync-bench-scene.ps1 and the benchmark Setup first)");
        Directory.CreateDirectory("Assets/Scenes");
        BuilderAssets.SaveScene(scene, InputTestScenePath);
    }

    // RG-036: the playground scene. The world itself is built at runtime from code (Assets/Scripts/World); the scene holds the sun, the camera and the references
    // (car prefab, materials). Existing Bench materials are reused; wet asphalt, gravel and the bump stripes are the only new materials (Assets/Materials/Playground).
    static Material PlaygroundMat(string name, Color baseColor, float smoothness)
    {
        string path = "Assets/Materials/Playground/" + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        Directory.CreateDirectory("Assets/Materials/Playground");
        m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
        m.SetColor("_BaseColor", baseColor);
        m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", smoothness);
        m.SetFloat("_SpecularHighlights", 0f); m.SetFloat("_EnvironmentReflections", 0f);
        m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material BenchMat(string name)
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Bench/" + name + ".mat");
        if (m == null) throw new Exception("material missing: Assets/Materials/Bench/" + name + ".mat (run tools/game-unity/sync-bench-scene.ps1 and the benchmark Setup first)");
        return m;
    }

    static void BuildPlaygroundScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var sunGo = new GameObject("Sun");
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional; sun.intensity = 1.1f; sun.shadows = LightShadows.Hard;
        sunGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.35f, 0.40f, 0.50f).gamma;
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        var camGo = new GameObject("Main Camera"); camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.55f, 0.70f, 0.90f).gamma;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 800f;
        var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
        ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None;
        camGo.transform.position = new Vector3(0f, 4f, -12f);
        camGo.transform.LookAt(new Vector3(0f, 0.5f, 0f));
        var pg = new GameObject("Playground").AddComponent<PlaygroundGame>();
        pg.carPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarPrefabPath);
        pg.dry = BenchMat("asphalt"); pg.grass = BenchMat("grass"); pg.wallA = BenchMat("wall_a"); pg.wallB = BenchMat("wall_b"); pg.line = BenchMat("metal");
        pg.wet = PlaygroundMat("wet_asphalt", new Color(0.30f, 0.31f, 0.36f), 0.7f);
        pg.gravel = PlaygroundMat("gravel", new Color(0.66f, 0.58f, 0.46f), 0.05f);
        pg.bump = PlaygroundMat("bump_stripe", new Color(0.95f, 0.78f, 0.15f), 0.1f);
        Directory.CreateDirectory("Assets/Scenes");
        BuilderAssets.SaveScene(scene, PlaygroundScenePath);
    }

    // ---------- Phase B: separate benchmark scene (RG-010 package, protocol 1.2 S1), port of RG-011 BenchmarkBuilder.Setup ----------
    const string BenchGlb = "Assets/Models/benchmark-playground/benchmark-playground.glb";
    const string BenchScenePath = "Assets/Scenes/Benchmark.unity";

    public static void SetupBenchmark()
    {
        try
        {
            var low = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/URP_Low.asset");
            if (low == null) throw new Exception("run GameBuilder.Setup first (URP_Low missing)");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var glb = AssetDatabase.LoadAssetAtPath<GameObject>(BenchGlb);
            if (glb == null) throw new Exception("benchmark glb not imported: " + BenchGlb + " (run tools/game-unity/sync-bench-scene.ps1)");
            var root = (GameObject)PrefabUtility.InstantiatePrefab(glb);
            root.name = "SharedScene";
            // RG-010 manifest convention is z' = -z (x, y unchanged). glTFast negates X, so a 180 deg turn about +Y composes to exactly that (as in RG-011).
            root.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            ReplaceBenchMaterials(root);

            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional; sun.intensity = 1f; sun.shadows = LightShadows.Hard;
            sunGo.transform.rotation = Quaternion.LookRotation(new Vector3(-0.399501f, -0.799002f, 0.449439f), Vector3.up);
            sun.color = new Color(1.0f, 0.96f, 0.88f).gamma;

            var camGo = new GameObject("RouteCamera"); camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.70f, 0.90f).gamma;
            var ud = camGo.AddComponent<UniversalAdditionalCameraData>();
            ud.renderPostProcessing = false; ud.antialiasing = AntialiasingMode.None; ud.renderShadows = true;

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.35f, 0.40f, 0.50f).gamma;
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.defaultReflectionMode = UnityEngine.Rendering.DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.fog = false;

            var bench = new GameObject("Benchmark").AddComponent<BenchmarkRunner>();
            bench.lowAsset = low; bench.cam = cam; bench.sun = sun; bench.sceneRoot = root.transform;

            Directory.CreateDirectory("Assets/Scenes");
            BuilderAssets.SaveScene(scene, BenchScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("SETUP BENCH OK");
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogError("SETUP BENCH FAILED: " + e);
            EditorApplication.Exit(1);
        }
    }

    // manifest import_adaptation (unity): URP Lit with baseColor only, metallic 0, smoothness 0 (the glTFast shader-graph materials rendered nothing in RG-011).
    static void ReplaceBenchMaterials(GameObject root)
    {
        Directory.CreateDirectory("Assets/Materials/Bench");
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        var map = new Dictionary<Material, Material>();
        foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var src = mr.sharedMaterials; var dst = new Material[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                if (!map.TryGetValue(src[i], out var m))
                {
                    m = new Material(lit) { name = src[i].name };
                    m.SetColor("_BaseColor", src[i].GetColor("baseColorFactor"));
                    var tex = src[i].GetTexture("baseColorTexture");
                    if (tex != null) m.SetTexture("_BaseMap", tex);
                    m.SetFloat("_Metallic", 0f); m.SetFloat("_Smoothness", 0f);
                    m.SetFloat("_SpecularHighlights", 0f); m.SetFloat("_EnvironmentReflections", 0f);
                    m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    m = BuilderAssets.SaveMaterial(m, "Assets/Materials/Bench/" + src[i].name + ".mat");
                    map[src[i]] = m;
                }
                dst[i] = m;
            }
            mr.sharedMaterials = dst;
        }
    }

    // Separate benchmark player (only Benchmark.unity), release Mono: -buildOut <dir>
    public static void BuildBench()
    {
        string outDir = CmdArg("-buildOut", "../../artifacts/rg030/bench-build");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { BenchScenePath }, locationPathName = Path.Combine(outDir, "NightRacerBench.exe"),
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD BENCH " + report.summary.result + " size=" + report.summary.totalSize + " errors=" + report.summary.totalErrors
            + " backend=" + PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) + " unity=" + Application.unityVersion);
        EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }

    static string CmdArg(string name, string def)
    {
        var a = Environment.GetCommandLineArgs();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
        return def;
    }

    public static void Build()
    {
        string outDir = CmdArg("-buildOut", "../../artifacts/rg030/build");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath, PhysicsTestsScenePath, InputTestScenePath, PlaygroundScenePath }, locationPathName = Path.Combine(outDir, "NightRacer.exe"),
            target = BuildTarget.StandaloneWindows64, options = BuildOptions.None   // release player: no Development flag
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("BUILD " + report.summary.result + " size=" + report.summary.totalSize + " time=" + report.summary.totalTime + " errors=" + report.summary.totalErrors
            + " backend=" + PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) + " api=" + PlayerSettings.GetApiCompatibilityLevel(NamedBuildTarget.Standalone));
        EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
    }
}
