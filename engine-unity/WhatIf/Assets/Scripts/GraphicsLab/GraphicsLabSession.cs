using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NightRacer.Game;
using NightRacer.Kn5Test;
using NightRacer.Kn5Test.Atmosphere;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

namespace NightRacer.GraphicsLab
{
    // What the KN5 runner hands to the lab (one RG-076 block in Kn5TestRunner.RunDrive, after the drive scene is complete).
    public sealed class GraphicsLabContext
    {
        public string[] Args;
        public Camera Cam;
        public Light Sun;
        public GameObject TrackRoot, Car;
        public VehiclePhysicsAdapter Adapter;
        public Kn5Route Route;
        public string ReportDir, Series, TrackTextureProfile, CarTextureProfile;
        public Action<string, bool, string> AddCheck;
    }

    // RG-076 opt-in graphics lab in the KN5 drive mode. Arguments (all need --graphics-lab):
    //   --graphics-lab <preset.json>                    apply + verify, then the normal interactive drive (frame times recorded, report written on exit)
    //   --graphics-lab-measure <warmupS>,<durationS>    scripted route walk (NSX-R + HUD + minimap + chase camera), raw frame CSV + report, then the run ends
    //   --graphics-lab-shots <m>[,<m>...]               the car held at those route metres, one screenshot each, then the run ends
    //   --graphics-lab-selftest                         refusal table + apply/verify + restore/verify, then the run ends
    //   --graphics-lab-out <dir>                        output directory (default: the KN5 report directory)
    // The active URP asset is cloned at runtime (the project asset, e.g. URP_Low, is never written) and restored with every other touched value on teardown.
    public sealed partial class GraphicsLabSession : MonoBehaviour
    {
        public string Refused { get; private set; }
        public bool EndsRun { get { return mode != "apply"; } }

        GraphicsLabContext ctx;
        GraphicsLabConfig cfg;
        GraphicsLabCapabilities caps;
        string mode = "apply", outDir, configPath, configJson = "";
        readonly LabReport report = new LabReport();
        Original original;
        UniversalRenderPipelineAsset clone;
        bool restored;
        List<Texture> trackTextures = new List<Texture>(), carTextures = new List<Texture>();   // collected once: read-back during a measurement stays cheap

        sealed class Original
        {
            public RenderPipelineAsset pipeline;
            public UniversalRenderPipelineAsset source;
            public string sourceFingerprint;
            public bool sunEnabled; public float sunIntensity; public LightShadows sunShadows;
            public int vsync, cap;
            public AnisotropicFiltering aniso;
            public readonly Dictionary<Texture, int> anisoLevels = new Dictionary<Texture, int>();
            public string reflMode; public int reflRes, reflInterval;   // RG-082 (null mode = no Kn5Reflections in this run)
            public GraphicsLabState state;
        }

        public static GraphicsLabSession Attach(GameObject host, GraphicsLabContext ctx)
        {
            var s = host.AddComponent<GraphicsLabSession>();
            s.ctx = ctx;
            return s;
        }

        string Arg(string name) { for (int i = 0; i < ctx.Args.Length - 1; i++) if (ctx.Args[i] == name) return ctx.Args[i + 1]; return null; }
        bool Has(string name) { return Array.IndexOf(ctx.Args, name) >= 0; }

        public IEnumerator Run()
        {
            report.series = ctx.Series;
            report.unityVersion = Application.unityVersion; report.graphicsApi = SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceVersion;
            report.adapter = SystemInfo.graphicsDeviceName; report.adapterVendor = SystemInfo.graphicsDeviceVendor; report.processor = SystemInfo.processorType;
            outDir = Arg("--graphics-lab-out") ?? ctx.ReportDir;
            int modes = (Has("--graphics-lab-measure") ? 1 : 0) + (Has("--graphics-lab-shots") ? 1 : 0) + (Has("--graphics-lab-selftest") ? 1 : 0);
            mode = Has("--graphics-lab-measure") ? "measure" : Has("--graphics-lab-shots") ? "shots" : Has("--graphics-lab-selftest") ? "selftest" : "apply";
            report.mode = mode;
            try { Directory.CreateDirectory(outDir); } catch (Exception e) { Refuse("cannot create the output directory: " + e.Message); yield break; }
            if (modes > 1) { Refuse("--graphics-lab-measure, --graphics-lab-shots and --graphics-lab-selftest are exclusive"); yield break; }
            configPath = Arg("--graphics-lab");
            report.configPath = configPath ?? "";
            if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath)) { Refuse("--graphics-lab <preset.json> is missing or not a file: " + configPath); yield break; }
            try { configJson = File.ReadAllText(configPath); } catch (Exception e) { Refuse("cannot read the preset: " + e.Message); yield break; }
            report.configJson = configJson; report.configSha256 = Sha256(configJson);

            caps = DiscoverCapabilities();
            report.capabilities = CapsReport.Of(caps);
            var errors = new List<string>();
            cfg = GraphicsLabConfig.Parse(configJson, caps, errors);
            if (cfg == null) { Refuse("graphics lab preset refused: " + string.Join("; ", errors), errors); yield break; }
            report.configName = cfg.name;

            original = CaptureOriginal();
            report.original = original.state;
            string err = Apply();
            if (err != null) { Refuse(err); yield break; }
            if (cfg.Width > 0 || cfg.fullscreen != null) yield return ApplyScreen();
            yield return null; yield return null;   // the pipeline rebuilds its renderer on the first frame with the clone
            report.applied = ReadState();
            List<string> mm = cfg.Mismatches(report.applied);
            Snapshot("after apply", mm);
            ctx.AddCheck("graphics lab '" + cfg.name + "': every requested value is in effect after apply", mm.Count == 0, mm.Count == 0 ? Summary(report.applied) : string.Join(" | ", mm));
            if (mm.Count > 0) { Refuse("graphics lab: requested values not in effect: " + string.Join(" | ", mm), mm); yield break; }

            switch (mode)
            {
                case "measure": yield return Measure(); break;
                case "shots": yield return Shots(); break;
                case "selftest": yield return SelfTest(); break;
                default: StartManualRecording(); break;   // interactive drive continues in the runner
            }
            if (mode != "apply") WriteReport();
        }

        void Refuse(string why, List<string> errors = null)
        {
            Refused = why;
            report.status = "refused"; report.error = why;
            if (errors != null) report.errors.AddRange(errors);
            Debug.LogError("[graphics-lab] " + why);
            WriteReport();
        }

        // ------------------------------------------------------------------------------------------------ capabilities of THIS player
        GraphicsLabCapabilities DiscoverCapabilities()
        {
            var c = new GraphicsLabCapabilities();
            var a = ActiveSource();
            bool post = false; string rendererNames = "";
            if (a != null)
                foreach (ScriptableRendererData rd in a.rendererDataList)
                {
                    rendererNames += (rendererNames.Length > 0 ? "," : "") + (rd != null ? rd.name : "null");
                    var urd = rd as UniversalRendererData;
                    if (urd != null && urd.postProcessData != null) post = true;
                }
            c.PostProcessing = post;
            c.PostProcessingWhy = post ? "" : "renderer '" + rendererNames + "' has no PostProcessData, URP disables post-processing (no FXAA/SMAA/bloom/colour grading/tonemapping)";
            c.SoftShadows = a != null && a.supportsSoftShadows;
            c.SoftShadowsWhy = c.SoftShadows ? "" : "URP asset '" + (a != null ? a.name : "?") + "' used by every quality level has soft shadows off, so the build strips the _SHADOWS_SOFT variants";
            c.Hdr = post;
            c.HdrWhy = post ? "" : "without post-processing nothing tonemaps an HDR target (no visible change, cost only)";
            c.MaxMsaa = 1;
            foreach (int n in new[] { 8, 4, 2 })
            {
                var d = new RenderTextureDescriptor(Mathf.Max(64, Screen.width), Mathf.Max(64, Screen.height), RenderTextureFormat.Default, 24) { msaaSamples = n };
                if (SystemInfo.GetRenderTextureSupportedMSAASampleCount(d) == n) { c.MaxMsaa = n; break; }
            }
            return c;
        }

        static UniversalRenderPipelineAsset ActiveSource()
        {
            return (QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;
        }

        // ------------------------------------------------------------------------------------------------ apply / read back / restore
        Original CaptureOriginal()
        {
            var o = new Original { pipeline = QualitySettings.renderPipeline, source = ActiveSource() };
            o.sourceFingerprint = Fingerprint(o.source);
            if (ctx.Sun != null) { o.sunEnabled = ctx.Sun.enabled; o.sunIntensity = ctx.Sun.intensity; o.sunShadows = ctx.Sun.shadows; }
            o.vsync = QualitySettings.vSyncCount; o.cap = Application.targetFrameRate; o.aniso = QualitySettings.anisotropicFiltering;
            trackTextures = Textures(ctx.TrackRoot); carTextures = Textures(ctx.Car);
            // RG-082: material switches do not change after load; counted once here (a renderer walk during the measured part would be a hitch)
            matTrack = Kn5FidelityReport.Count("track", ctx.TrackRoot != null ? ctx.TrackRoot.transform : null);
            matCar = Kn5FidelityReport.Count("car", ctx.Car != null ? ctx.Car.transform : null);
            if (Kn5Reflections.Instance != null) { o.reflMode = Kn5Reflections.Instance.Mode; o.reflRes = Kn5Reflections.Instance.Resolution; o.reflInterval = Kn5Reflections.Instance.Interval; }
            foreach (Texture t in trackTextures) o.anisoLevels[t] = t.anisoLevel;
            foreach (Texture t in carTextures) o.anisoLevels[t] = t.anisoLevel;
            o.state = ReadState();
            return o;
        }

        string Apply()
        {
            UniversalRenderPipelineAsset src = original.source;
            if (src == null) return "graphics lab: the active render pipeline is not URP";
            clone = Instantiate(src);
            clone.name = src.name + " (graphics-lab " + cfg.name + ")";
            clone.hideFlags = HideFlags.DontSave;
            if (cfg.shadowResolution.HasValue) clone.mainLightShadowmapResolution = cfg.shadowResolution.Value;
            if (cfg.shadowDistance.HasValue) clone.shadowDistance = (float)cfg.shadowDistance.Value;
            if (cfg.shadowCascades.HasValue) clone.shadowCascadeCount = cfg.shadowCascades.Value;
            if (cfg.shadowCascade2Split.HasValue) clone.cascade2Split = (float)cfg.shadowCascade2Split.Value;   // RG-111
            if (cfg.msaa.HasValue) { clone.msaaSampleCount = cfg.msaa.Value; if (cfg.msaa.Value > 1) ctx.Cam.allowMSAA = true; }
            if (cfg.renderScale.HasValue) clone.renderScale = (float)cfg.renderScale.Value;
            if (cfg.hdr.HasValue) clone.supportsHDR = cfg.hdr.Value;
            QualitySettings.renderPipeline = clone;
            if (ctx.Sun != null)
            {
                if (cfg.light.HasValue) ctx.Sun.enabled = cfg.light.Value;
                if (cfg.lightIntensity.HasValue) ctx.Sun.intensity = (float)cfg.lightIntensity.Value;
                if (cfg.shadows == "off") ctx.Sun.shadows = LightShadows.None;
                else if (cfg.shadows == "hard") ctx.Sun.shadows = LightShadows.Hard;
                else if (cfg.shadows == "soft") ctx.Sun.shadows = LightShadows.Soft;   // RG-083: the project URP asset supports soft shadows now (variants kept)
            }
            else if (cfg.light == true || cfg.lightIntensity.HasValue || cfg.shadows != null) return "graphics lab: the scene has no sun light";
            // RG-083: day atmosphere (sky / sun direction + colour / ambient / fog), restored by Kn5Atmosphere.OnDestroy
            if (cfg.HasAtmosphere)
            {
                atmosphere = gameObject.AddComponent<Kn5Atmosphere>();
                string aw = atmosphere.Apply(ctx.Sun, ctx.Cam, cfg.sky, cfg.sunPitch, cfg.sunHeading, cfg.sunColor, cfg.ambient, cfg.fog, cfg.fogDistance, cfg.clouds);
                if (aw != null) return "graphics lab: " + aw;
            }
            if (cfg.postProcessing == "on") GraphicsLabPostVolume.Create(ctx.Cam);   // RG-192 (ADR-039)
            if (cfg.anisoTrack.HasValue || cfg.anisoCar.HasValue)
            {
                bool any = (cfg.anisoTrack ?? 0) > 0 || (cfg.anisoCar ?? 0) > 0;
                QualitySettings.anisotropicFiltering = any ? AnisotropicFiltering.Enable : AnisotropicFiltering.Disable;
                if (cfg.anisoTrack.HasValue) foreach (Texture t in trackTextures) t.anisoLevel = Math.Max(1, cfg.anisoTrack.Value);
                if (cfg.anisoCar.HasValue) foreach (Texture t in carTextures) t.anisoLevel = Math.Max(1, cfg.anisoCar.Value);
            }
            if (cfg.vsync.HasValue) QualitySettings.vSyncCount = cfg.vsync.Value;
            if (cfg.frameCap.HasValue) Application.targetFrameRate = cfg.frameCap.Value;
            // RG-082: reflection source at run time (the materials' reflection inputs are load-time: --kn5-materials ...,refl)
            if (cfg.reflections != null)
            {
                Kn5Reflections r = Kn5Reflections.Instance;
                if (r == null) { if (cfg.reflections != "off") return "graphics lab: reflections '" + cfg.reflections + "' need the RG-082 materials (pass --kn5-materials ...,refl)"; }
                else
                {
                    string why = r.Apply(cfg.reflections, cfg.reflectionResolution ?? r.Resolution, cfg.reflectionInterval ?? r.Interval);
                    if (why != null) return "graphics lab: " + why;
                }
            }
            return null;
        }

        IEnumerator ApplyScreen()
        {
            int w = cfg.Width > 0 ? cfg.Width : Screen.width, h = cfg.Height > 0 ? cfg.Height : Screen.height;
            FullScreenMode want = cfg.fullscreen == null ? Screen.fullScreenMode : FsMode(cfg.fullscreen);
            Screen.SetResolution(w, h, want);
            float t0 = Time.realtimeSinceStartup, retry = t0 + 6f; int tries = 1, stable = 0;
            while (stable < 60 && Time.realtimeSinceStartup - t0 < 20f)
            {
                bool ok = Screen.width == w && Screen.height == h && Screen.fullScreenMode == want;
                stable = ok ? stable + 1 : 0;
                if (!ok && Time.realtimeSinceStartup > retry) { TakeForeground(); Screen.SetResolution(w, h, want); retry += 6f; tries++; }
                yield return null;
            }
            report.notes.Add("screen " + Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode + " after " + (Time.realtimeSinceStartup - t0).ToString("F1", CultureInfo.InvariantCulture) + " s, SetResolution calls " + tries);
        }

        static FullScreenMode FsMode(string s) { return s == "exclusive" ? FullScreenMode.ExclusiveFullScreen : s == "borderless" ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed; }
        static string FsName(FullScreenMode m) { return m == FullScreenMode.ExclusiveFullScreen ? "exclusive" : m == FullScreenMode.FullScreenWindow ? "borderless" : m == FullScreenMode.Windowed ? "windowed" : m.ToString(); }

        GraphicsLabState ReadState()
        {
            var s = new GraphicsLabState();
            s.width = Screen.width; s.height = Screen.height; s.fullscreen = FsName(Screen.fullScreenMode);
            var a = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            s.pipelineAsset = a != null ? a.name : "(not URP)";
            s.qualityLevel = QualitySettings.names[QualitySettings.GetQualityLevel()];
            Light sun = ctx.Sun;
            s.light = sun != null && sun.isActiveAndEnabled;
            s.lightIntensity = sun != null ? sun.intensity : 0;
            if (a == null || sun == null || !a.supportsMainLightShadows || sun.shadows == LightShadows.None) s.shadows = "off";
            else if (sun.shadows == LightShadows.Soft) s.shadows = a.supportsSoftShadows ? "soft" : "hard (soft requested, unsupported)";
            else s.shadows = "hard";
            if (a != null)
            {
                s.shadowResolution = a.mainLightShadowmapResolution; s.shadowDistance = a.shadowDistance; s.shadowCascades = a.shadowCascadeCount;
                s.shadowCascade2Split = a.cascade2Split;   // RG-111
                s.msaa = ctx.Cam.allowMSAA ? a.msaaSampleCount : 1;
                s.renderScale = a.renderScale;
                s.softShadowsSupported = a.supportsSoftShadows;   // RG-083
                s.hdr = a.supportsHDR && ctx.Cam.allowHDR;
            }
            s.renderWidth = Mathf.RoundToInt(ctx.Cam.pixelWidth * (float)s.renderScale); s.renderHeight = Mathf.RoundToInt(ctx.Cam.pixelHeight * (float)s.renderScale);
            var cd = ctx.Cam.GetComponent<UniversalAdditionalCameraData>();
            bool camPost = cd != null && cd.renderPostProcessing;
            s.postProcessing = camPost && caps != null && caps.PostProcessing;
            s.postAA = !s.postProcessing || cd == null ? "none" : cd.antialiasing == AntialiasingMode.FastApproximateAntialiasing ? "fxaa" : cd.antialiasing == AntialiasingMode.SubpixelMorphologicalAntiAliasing ? "smaa" : cd.antialiasing == AntialiasingMode.None ? "none" : cd.antialiasing.ToString();
            s.anisoMode = QualitySettings.anisotropicFiltering.ToString();
            Group(trackTextures, out s.texturesTrack, out s.anisoTrackMin, out s.anisoTrackMax, out s.texturesTrackWithoutMips, out s.textureTrackMaxSide, out s.textureTrackMiB);
            Group(carTextures, out s.texturesCar, out s.anisoCarMin, out s.anisoCarMax, out s.texturesCarWithoutMips, out s.textureCarMaxSide, out s.textureCarMiB);
            s.textureTrack = ctx.TrackTextureProfile ?? ""; s.textureCar = ctx.CarTextureProfile ?? "";
            s.vsync = QualitySettings.vSyncCount; s.frameCap = Application.targetFrameRate;
            // RG-082 (counts cached in CaptureOriginal; the first call, from CaptureOriginal itself, sees them null and counts 0)
            s.materials = Kn5MaterialFeatures.Effective();
            s.materialNormal = Kn5MaterialFeatures.Normal; s.materialSpecular = Kn5MaterialFeatures.Spec; s.materialDetail = Kn5MaterialFeatures.Detail;
            if (matTrack != null && matCar != null)
            {
                s.materialsNormal = matTrack.normal + matCar.normal; s.materialsSpecular = matTrack.spec + matCar.spec; s.materialsDetail = matTrack.detail + matCar.detail;
                s.materialsReflection = matTrack.refl + matCar.refl; s.materialsReflectionProbe = matTrack.reflProbe + matCar.reflProbe;
            }
            if (atmosphere != null) atmosphere.ReadBack(out s.sky, out s.sunPitch, out s.sunHeading, out s.sunColor, out s.ambient, out s.fog, out s.fogDistance, out s.clouds);   // RG-083
            else
            {
                s.sky = ctx.Cam.clearFlags == CameraClearFlags.Skybox && RenderSettings.skybox != null ? "other" : "off";
                s.ambient = RenderSettings.ambientMode == AmbientMode.Trilight ? "sky" : "flat";
                s.fog = RenderSettings.fog ? RenderSettings.fogMode.ToString() : "off";
                if (ctx.Sun != null) { s.sunPitch = Kn5Atmosphere.Wrap180(ctx.Sun.transform.eulerAngles.x); s.sunHeading = ctx.Sun.transform.eulerAngles.y; s.sunColor = Kn5Atmosphere.Hex(ctx.Sun.color); }
            }
            Kn5Reflections rf = Kn5Reflections.Instance;
            s.reflections = rf != null ? rf.Mode : "unavailable";
            s.reflectionResolution = rf != null ? rf.Resolution : 0; s.reflectionInterval = rf != null ? rf.Interval : 0;
            s.cullDistance = Kn5DistanceCull.Instance != null ? Kn5DistanceCull.Instance.DistanceM : 0; s.mergedMeshes = Kn5Optimize.MergedMeshes;   // RG-090
            return s;
        }
        Kn5FidelityReport.Group matTrack, matCar;   // RG-082
        Kn5Atmosphere atmosphere;   // RG-083

        // effective anisotropic level of a texture: Disable -> 1; Enable -> its level; ForceEnable -> at least 9 (Unity default limits, the lab never changes them)
        static int EffectiveAniso(Texture t)
        {
            switch (QualitySettings.anisotropicFiltering)
            {
                case AnisotropicFiltering.Disable: return 1;
                case AnisotropicFiltering.ForceEnable: return Mathf.Clamp(Math.Max(t.anisoLevel, 9), 1, 16);
                default: return Mathf.Clamp(t.anisoLevel, 1, 16);
            }
        }

        static void Group(List<Texture> textures, out int count, out int anisoMin, out int anisoMax, out int withoutMips, out int maxSide, out double mib)
        {
            count = 0; anisoMin = 0; anisoMax = 0; withoutMips = 0; maxSide = 0; mib = 0;
            foreach (Texture t in textures)
            {
                if (t == null) continue;
                int a = EffectiveAniso(t);
                anisoMin = count == 0 ? a : Math.Min(anisoMin, a); anisoMax = Math.Max(anisoMax, a);
                count++;
                if (t.mipmapCount <= 1) withoutMips++;
                maxSide = Math.Max(maxSide, Math.Max(t.width, t.height));
                long bytes = 0;
                for (int l = 0; l < Math.Max(1, t.mipmapCount); l++) bytes += GraphicsFormatUtility.ComputeMipmapSize(Math.Max(1, t.width >> l), Math.Max(1, t.height >> l), t.graphicsFormat);
                mib += bytes / 1048576.0;
            }
        }

        // the distinct textures of every material under root (the track root and the car are disjoint: separate loaders)
        static List<Texture> Textures(GameObject root)
        {
            var list = new List<Texture>();
            if (root == null) return list;
            var seen = new HashSet<Texture>();
            var ids = new List<int>();
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    m.GetTexturePropertyNameIDs(ids);
                    foreach (int id in ids)
                    {
                        Texture t = m.GetTexture(id);
                        if (t is Texture2D && seen.Add(t)) list.Add(t);
                    }
                }
            return list;
        }

        // every property of the project URP asset the lab could touch: proves the clone never writes through to it
        static string Fingerprint(UniversalRenderPipelineAsset a)
        {
            if (a == null) return "";
            return string.Join(";", a.name, a.msaaSampleCount, a.renderScale.ToString("R", CultureInfo.InvariantCulture), a.mainLightShadowmapResolution, a.shadowDistance.ToString("R", CultureInfo.InvariantCulture),
                a.shadowCascadeCount, a.supportsHDR, a.supportsSoftShadows, a.supportsMainLightShadows);
        }

        // restores every value the lab changed; returns the differences to the state captured before apply (empty = restored)
        public List<string> Restore()
        {
            var diff = new List<string>();
            if (restored || original == null) return diff;
            restored = true;
            QualitySettings.renderPipeline = original.pipeline;
            if (clone != null) { Destroy(clone); clone = null; }
            if (ctx.Sun != null) { ctx.Sun.enabled = original.sunEnabled; ctx.Sun.intensity = original.sunIntensity; ctx.Sun.shadows = original.sunShadows; }
            if (atmosphere != null) atmosphere.Restore();   // RG-083
            QualitySettings.vSyncCount = original.vsync; Application.targetFrameRate = original.cap; QualitySettings.anisotropicFiltering = original.aniso;
            foreach (KeyValuePair<Texture, int> kv in original.anisoLevels) if (kv.Key != null) kv.Key.anisoLevel = kv.Value;
            if (original.reflMode != null && Kn5Reflections.Instance != null) Kn5Reflections.Instance.Apply(original.reflMode, original.reflRes, original.reflInterval);   // RG-082
            if (GraphicsSettings.currentRenderPipeline != (original.pipeline ?? GraphicsSettings.defaultRenderPipeline)) diff.Add("active pipeline is not the original asset");
            string fp = Fingerprint(original.source);
            if (fp != original.sourceFingerprint) diff.Add("project URP asset changed: " + original.sourceFingerprint + " -> " + fp);
            return diff;
        }

        void OnDestroy()
        {
            List<string> d = Restore();
            if (d.Count > 0) Debug.LogError("[graphics-lab] restore: " + string.Join(" | ", d));
        }

        // ------------------------------------------------------------------------------------------------ report
        void Snapshot(string label, List<string> mismatches)
        {
            report.verifications.Add(new Verification { label = label, realtimeS = Time.realtimeSinceStartup, frame = Time.frameCount, mismatches = mismatches.ToArray() });
        }

        static string Summary(GraphicsLabState s)
        {
            return s.width + "x" + s.height + " " + s.fullscreen + " scale " + s.renderScale.ToString("0.##", CultureInfo.InvariantCulture) + ", msaa " + s.msaa + ", light " + (s.light ? "on" : "off")
                + ", shadows " + s.shadows + " " + s.shadowResolution + "/" + s.shadowDistance.ToString("0.#", CultureInfo.InvariantCulture) + " m/" + s.shadowCascades + " casc., aniso " + s.anisoMode
                + " track " + s.anisoTrackMin + ".." + s.anisoTrackMax + " car " + s.anisoCarMin + ".." + s.anisoCarMax + ", textures " + s.textureTrack + "/" + s.textureCar + ", vsync " + s.vsync + ", cap " + s.frameCap
                + ", materials " + s.materials + " (normal " + s.materialsNormal + ", spec " + s.materialsSpecular + ", detail " + s.materialsDetail + ", refl " + s.materialsReflection + "), reflections " + s.reflections;   // RG-082
        }

        void WriteReport()
        {
            if (string.IsNullOrEmpty(outDir)) return;
            if (report.status == "") report.status = "pass";
            try { File.WriteAllText(Path.Combine(outDir, "graphics-lab-" + ctx.Series + ".json"), JsonUtility.ToJson(report, true)); }
            catch (Exception e) { Debug.LogError("[graphics-lab] cannot write the report: " + e.Message); }
        }

        static string Sha256(string text)
        {
            using (var h = SHA256.Create())
            {
                var sb = new StringBuilder();
                foreach (byte b in h.ComputeHash(Encoding.UTF8.GetBytes(text))) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        static void TakeForeground()
        {
            try { IntPtr h = Process.GetCurrentProcess().MainWindowHandle; keybd_event(0x12, 0, 0, UIntPtr.Zero); keybd_event(0x12, 0, 2, UIntPtr.Zero); SetForegroundWindow(h); }
            catch (Exception e) { Debug.Log("[graphics-lab] foreground: " + e.Message); }
        }
    }
}
