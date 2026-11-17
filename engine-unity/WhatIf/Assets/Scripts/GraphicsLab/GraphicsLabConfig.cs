using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NightRacer.GraphicsLab
{
    // RG-076 graphics lab: one first-party/local JSON experiment preset (schema nightracer.graphics-lab.v1), validated strictly before anything is applied.
    // Every key except schema/name is optional; a missing key keeps the value of the player (runtime clone of the active URP asset, scene light, quality).
    // Unknown keys, duplicates, wrong types, out-of-range values and settings the exported player cannot render are refused with a reason; nothing is ignored.
    // No UnityEngine dependency: compiled into the player AND into tools/graphics-lab/tests (dotnet) for the validation tests.
    public sealed class GraphicsLabConfig
    {
        public const string Schema = "nightracer.graphics-lab.v1";

        public string schema, name;
        public string resolution;            // "WxH"
        public string fullscreen;            // exclusive | borderless | windowed
        public bool? light;                  // main directional light on/off
        public double? lightIntensity;       // 0..8
        public string shadows;               // off | hard | soft (soft: unsupported in this player)
        public int? shadowResolution;        // 512 | 1024 | 2048
        public double? shadowDistance;       // 10..300 m
        public int? shadowCascades;          // 1 | 2 | 4
        public double? shadowCascade2Split;  // RG-111: 0.05..0.9, fraction of shadowDistance where cascade 1 ends; needs shadowCascades 2
        public int? msaa;                    // 1 | 2 | 4 | 8 (checked against the adapter)
        public string postAA;                // none | fxaa | smaa (fxaa/smaa: unsupported, the renderer has no post-processing)
        public string postProcessing;        // off | on (RG-192: on = camera post-processing + runtime Volume, needs PostProcessData in the renderer)
        public bool? hdr;                    // false | true (true: unsupported, nothing would tonemap it)
        public int? anisoTrack, anisoCar;    // 0 (off) | 2 | 4 | 8 | 16
        public string textureTrack, textureCar;   // baseline | high | medium | low: loaded by --kn5-texture-profile / --car-texture-profile, verified here
        public double? renderScale;          // 0.5..2.0
        public int? vsync;                   // 0 | 1 | 2
        public int? frameCap;                // -1 (uncapped) | 15..240
        // RG-082 (additive): material features are load-time (run-lab.ps1 passes --kn5-materials), reflections are applied at run time (Kn5Reflections)
        public bool? materialNormal, materialSpecular, materialDetail;
        public string reflections;           // off | sky | car (car = sky for the track + a probe that follows the car)
        public int? reflectionResolution;    // 64 | 128 | 256 (car only)
        public int? reflectionInterval;      // 0..60 idle frames between probe updates (car only)

        // RG-083 (additive, day only): atmosphere, applied by Kn5Atmosphere
        public string sky;                   // off | gradient
        public double? sunPitch, sunHeading; // degrees: pitch -10..90 (above the horizon = positive), heading 0..360
        public string sunColor;              // RRGGBB
        public string ambient;               // flat | sky (trilight from the sky gradient)
        public string fog;                   // off | linear | exp2
        public double? fogDistance;          // 30..5000 m (linear: end distance; exp2: distance with ~10 % visibility)
        public string clouds;                // off | static | drift (procedural cloud layer in the gradient sky; rework 1)

        // RG-090 (additive, load-time like the material features: run-lab.ps1 passes --kn5-cull / --kn5-optimize merge, the lab verifies what is in effect)
        public double? cullDistance;         // 0 = off, 50..5000 m: renderers farther than this from the camera are switched off (Kn5DistanceCull)
        public bool? mergeMeshes;            // true: --kn5-optimize merge (opaque meshes merged by material / 200 m cell / shadow mode), false: none

        public int Width, Height;            // parsed resolution (0 = keep)

        static readonly string[] Keys =
        {
            "schema", "name", "resolution", "fullscreen", "light", "lightIntensity", "shadows", "shadowResolution", "shadowDistance", "shadowCascades",
            "msaa", "postAA", "postProcessing", "hdr", "anisoTrack", "anisoCar", "textureTrack", "textureCar", "renderScale", "vsync", "frameCap",
            "materialNormal", "materialSpecular", "materialDetail", "reflections", "reflectionResolution", "reflectionInterval",   // RG-082
            "sky", "sunPitch", "sunHeading", "sunColor", "ambient", "fog", "fogDistance", "clouds",   // RG-083
            "cullDistance", "mergeMeshes",   // RG-090
            "shadowCascade2Split",   // RG-111
        };
        public static readonly int[] AnisoLevels = { 0, 2, 4, 8, 16 };
        public static readonly string[] TextureProfiles = { "baseline", "high", "medium", "low" };

        // Parses and validates; null + errors when anything is wrong. caps = what the running player supports (null: parse only, no capability checks).
        public static GraphicsLabConfig Parse(string json, GraphicsLabCapabilities caps, List<string> errors)
        {
            Dictionary<string, object> obj;
            string perr;
            if (!LabJson.TryParseObject(json, out obj, out perr)) { errors.Add("invalid JSON: " + perr); return null; }
            var c = new GraphicsLabConfig();
            int before = errors.Count;
            foreach (string k in obj.Keys) if (Array.IndexOf(Keys, k) < 0) errors.Add("unknown key '" + k + "'");
            c.schema = Str(obj, "schema", errors); c.name = Str(obj, "name", errors);
            c.resolution = Str(obj, "resolution", errors); c.fullscreen = Str(obj, "fullscreen", errors);
            c.light = Bool(obj, "light", errors); c.lightIntensity = Num(obj, "lightIntensity", errors);
            c.shadows = Str(obj, "shadows", errors); c.shadowResolution = Int(obj, "shadowResolution", errors); c.shadowDistance = Num(obj, "shadowDistance", errors);
            c.shadowCascades = Int(obj, "shadowCascades", errors); c.msaa = Int(obj, "msaa", errors);
            c.shadowCascade2Split = Num(obj, "shadowCascade2Split", errors);   // RG-111
            c.postAA = Str(obj, "postAA", errors); c.postProcessing = Str(obj, "postProcessing", errors); c.hdr = Bool(obj, "hdr", errors);
            c.anisoTrack = Int(obj, "anisoTrack", errors); c.anisoCar = Int(obj, "anisoCar", errors);
            c.textureTrack = Str(obj, "textureTrack", errors); c.textureCar = Str(obj, "textureCar", errors);
            c.renderScale = Num(obj, "renderScale", errors); c.vsync = Int(obj, "vsync", errors); c.frameCap = Int(obj, "frameCap", errors);
            c.materialNormal = Bool(obj, "materialNormal", errors); c.materialSpecular = Bool(obj, "materialSpecular", errors); c.materialDetail = Bool(obj, "materialDetail", errors);   // RG-082
            c.reflections = Str(obj, "reflections", errors); c.reflectionResolution = Int(obj, "reflectionResolution", errors); c.reflectionInterval = Int(obj, "reflectionInterval", errors);
            c.sky = Str(obj, "sky", errors); c.sunPitch = Num(obj, "sunPitch", errors); c.sunHeading = Num(obj, "sunHeading", errors); c.sunColor = Str(obj, "sunColor", errors);   // RG-083
            c.ambient = Str(obj, "ambient", errors); c.fog = Str(obj, "fog", errors); c.fogDistance = Num(obj, "fogDistance", errors); c.clouds = Str(obj, "clouds", errors);
            c.cullDistance = Num(obj, "cullDistance", errors); c.mergeMeshes = Bool(obj, "mergeMeshes", errors);   // RG-090
            if (errors.Count == before) c.Validate(caps, errors);
            return errors.Count == before ? c : null;
        }

        void Validate(GraphicsLabCapabilities caps, List<string> e)
        {
            if (schema != Schema) e.Add("schema must be '" + Schema + "', got '" + schema + "'");
            if (string.IsNullOrEmpty(name) || name.Length > 64 || !SafeName(name)) e.Add("name is required: 1-64 characters a-z 0-9 . _ -");
            if (resolution != null)
            {
                string[] p = resolution.Split('x');
                int w, h;
                if (p.Length != 2 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out w) || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out h)
                    || w < 640 || h < 360 || w > 7680 || h > 4320) e.Add("resolution must be WxH between 640x360 and 7680x4320, got '" + resolution + "'");
                else { Width = w; Height = h; }
            }
            OneOf(e, "fullscreen", fullscreen, "exclusive", "borderless", "windowed");
            Range(e, "lightIntensity", lightIntensity, 0, 8);
            OneOf(e, "shadows", shadows, "off", "hard", "soft");
            Member(e, "shadowResolution", shadowResolution, 512, 1024, 2048);
            Range(e, "shadowDistance", shadowDistance, 10, 300);
            Member(e, "shadowCascades", shadowCascades, 1, 2, 4);
            Range(e, "shadowCascade2Split", shadowCascade2Split, 0.05, 0.9);   // RG-111
            if (shadowCascade2Split.HasValue && shadowCascades != 2) e.Add("shadowCascade2Split needs shadowCascades 2");   // RG-111: nothing is ignored
            Member(e, "msaa", msaa, 1, 2, 4, 8);
            OneOf(e, "postAA", postAA, "none", "fxaa", "smaa");
            OneOf(e, "postProcessing", postProcessing, "off", "on");
            Member(e, "anisoTrack", anisoTrack, AnisoLevels);
            Member(e, "anisoCar", anisoCar, AnisoLevels);
            OneOf(e, "textureTrack", textureTrack, TextureProfiles);
            OneOf(e, "textureCar", textureCar, TextureProfiles);
            Range(e, "renderScale", renderScale, 0.5, 2.0);
            Member(e, "vsync", vsync, 0, 1, 2);
            if (frameCap.HasValue && frameCap.Value != -1 && (frameCap.Value < 15 || frameCap.Value > 240)) e.Add("frameCap must be -1 (uncapped) or 15..240, got " + frameCap.Value);
            // hidden interaction: Unity ignores targetFrameRate while vSyncCount > 0; a preset asking for both would measure something else than it says
            if ((vsync ?? 0) > 0 && frameCap.HasValue && frameCap.Value != -1) e.Add("frameCap " + frameCap.Value + " with vsync " + vsync + " is refused: Unity ignores the frame cap while VSync is on");
            if (light == false && (shadows == "hard" || shadows == "soft")) e.Add("shadows '" + shadows + "' need the light on");
            // RG-082
            OneOf(e, "reflections", reflections, "off", "sky", "car");
            Member(e, "reflectionResolution", reflectionResolution, 64, 128, 256);
            if (reflectionInterval.HasValue && (reflectionInterval.Value < 0 || reflectionInterval.Value > 60)) e.Add("reflectionInterval must be 0..60, got " + reflectionInterval.Value);
            if ((reflectionResolution.HasValue || reflectionInterval.HasValue) && reflections != "car") e.Add("reflectionResolution / reflectionInterval need reflections 'car'");
            // RG-083
            OneOf(e, "sky", sky, "off", "gradient");
            Range(e, "sunPitch", sunPitch, -10, 90);
            Range(e, "sunHeading", sunHeading, 0, 360);
            if (sunColor != null && !IsHex6(sunColor)) e.Add("sunColor must be 6 hex digits RRGGBB, got '" + sunColor + "'");
            OneOf(e, "ambient", ambient, "flat", "sky");
            OneOf(e, "fog", fog, "off", "linear", "exp2");
            Range(e, "fogDistance", fogDistance, 30, 5000);
            if (fogDistance.HasValue && (fog == null || fog == "off")) e.Add("fogDistance needs fog 'linear' or 'exp2'");
            OneOf(e, "clouds", clouds, "off", "static", "drift");
            if (clouds != null && clouds != "off" && sky != "gradient") e.Add("clouds '" + clouds + "' need sky 'gradient'");
            // RG-090
            if (cullDistance.HasValue && cullDistance.Value != 0 && (cullDistance.Value < 50 || cullDistance.Value > 5000)) e.Add("cullDistance must be 0 (off) or 50..5000 m, got " + cullDistance.Value.ToString(CultureInfo.InvariantCulture));
            if (caps == null) return;
            // capabilities of the running player (an exported setting that renders nothing different is refused, not silently accepted)
            if (shadows == "soft" && !caps.SoftShadows) e.Add("shadows 'soft' unsupported in this player: " + caps.SoftShadowsWhy);
            if ((postAA == "fxaa" || postAA == "smaa") && !caps.PostProcessing) e.Add("postAA '" + postAA + "' unsupported in this player: " + caps.PostProcessingWhy);
            if (postProcessing == "on" && !caps.PostProcessing) e.Add("postProcessing 'on' unsupported in this player: " + caps.PostProcessingWhy);
            if (hdr == true && !caps.Hdr) e.Add("hdr true unsupported in this player: " + caps.HdrWhy);
            if (msaa.HasValue && msaa.Value > 1 && msaa.Value > caps.MaxMsaa) e.Add("msaa " + msaa.Value + "x unsupported by the adapter (max " + caps.MaxMsaa + "x)");
        }

        // requested vs effective; one line per difference (empty = every requested value is in effect)
        public List<string> Mismatches(GraphicsLabState s)
        {
            var m = new List<string>();
            if (Width > 0 && (s.width != Width || s.height != Height)) m.Add("resolution requested " + Width + "x" + Height + ", effective " + s.width + "x" + s.height);
            if (fullscreen != null && s.fullscreen != fullscreen) m.Add("fullscreen requested " + fullscreen + ", effective " + s.fullscreen);
            if (light.HasValue && s.light != light.Value) m.Add("light requested " + light.Value + ", effective " + s.light);
            if (lightIntensity.HasValue && Math.Abs(s.lightIntensity - lightIntensity.Value) > 1e-4) m.Add("lightIntensity requested " + F(lightIntensity.Value) + ", effective " + F(s.lightIntensity));
            if (shadows != null && s.shadows != shadows) m.Add("shadows requested " + shadows + ", effective " + s.shadows);
            if (shadowResolution.HasValue && s.shadowResolution != shadowResolution.Value) m.Add("shadowResolution requested " + shadowResolution.Value + ", effective " + s.shadowResolution);
            if (shadowDistance.HasValue && Math.Abs(s.shadowDistance - shadowDistance.Value) > 1e-3) m.Add("shadowDistance requested " + F(shadowDistance.Value) + ", effective " + F(s.shadowDistance));
            if (shadowCascades.HasValue && s.shadowCascades != shadowCascades.Value) m.Add("shadowCascades requested " + shadowCascades.Value + ", effective " + s.shadowCascades);
            if (shadowCascade2Split.HasValue && Math.Abs(s.shadowCascade2Split - shadowCascade2Split.Value) > 1e-4) m.Add("shadowCascade2Split requested " + F(shadowCascade2Split.Value) + ", effective " + F(s.shadowCascade2Split));   // RG-111
            if (msaa.HasValue && s.msaa != msaa.Value) m.Add("msaa requested " + msaa.Value + ", effective " + s.msaa);
            if (postAA != null && s.postAA != postAA) m.Add("postAA requested " + postAA + ", effective " + s.postAA);
            if (postProcessing != null && (s.postProcessing ? "on" : "off") != postProcessing) m.Add("postProcessing requested " + postProcessing + ", effective " + (s.postProcessing ? "on" : "off"));
            if (hdr.HasValue && s.hdr != hdr.Value) m.Add("hdr requested " + hdr.Value + ", effective " + s.hdr);
            if (anisoTrack.HasValue) Aniso(m, "anisoTrack", anisoTrack.Value, s.anisoMode, s.anisoTrackMin, s.anisoTrackMax, s.texturesTrack);
            if (anisoCar.HasValue) Aniso(m, "anisoCar", anisoCar.Value, s.anisoMode, s.anisoCarMin, s.anisoCarMax, s.texturesCar);
            if (textureTrack != null && s.textureTrack != textureTrack) m.Add("textureTrack requested " + textureTrack + ", effective " + s.textureTrack + " (pass --kn5-texture-profile)");
            if (textureCar != null && s.textureCar != textureCar) m.Add("textureCar requested " + textureCar + ", effective " + s.textureCar + " (pass --car-texture-profile)");
            if (renderScale.HasValue && Math.Abs(s.renderScale - renderScale.Value) > 1e-4) m.Add("renderScale requested " + F(renderScale.Value) + ", effective " + F(s.renderScale));
            if (vsync.HasValue && s.vsync != vsync.Value) m.Add("vsync requested " + vsync.Value + ", effective " + s.vsync);
            if (frameCap.HasValue && s.frameCap != frameCap.Value) m.Add("frameCap requested " + frameCap.Value + ", effective " + s.frameCap);
            // RG-082: the load-time switch AND at least one material that uses it (track or car)
            Feature(m, "materialNormal", materialNormal, s.materialNormal, s.materialsNormal);
            Feature(m, "materialSpecular", materialSpecular, s.materialSpecular, s.materialsSpecular);
            Feature(m, "materialDetail", materialDetail, s.materialDetail, s.materialsDetail);
            if (reflections != null && s.reflections != reflections) m.Add("reflections requested " + reflections + ", effective " + s.reflections + (s.reflections == "unavailable" ? " (pass --kn5-materials ...,refl)" : ""));
            if (reflections != null && reflections != "off" && s.materialsReflection == 0) m.Add("reflections " + reflections + ": no material reads a reflection (pass --kn5-materials ...,refl)");
            if (reflectionResolution.HasValue && s.reflectionResolution != reflectionResolution.Value) m.Add("reflectionResolution requested " + reflectionResolution.Value + ", effective " + s.reflectionResolution);
            if (reflectionInterval.HasValue && s.reflectionInterval != reflectionInterval.Value) m.Add("reflectionInterval requested " + reflectionInterval.Value + ", effective " + s.reflectionInterval);
            // RG-083
            if (sky != null && s.sky != sky) m.Add("sky requested " + sky + ", effective " + s.sky);
            if (sunPitch.HasValue && Math.Abs(s.sunPitch - sunPitch.Value) > 0.05) m.Add("sunPitch requested " + F(sunPitch.Value) + ", effective " + F(s.sunPitch));
            if (sunHeading.HasValue && Math.Abs(Delta360(s.sunHeading, sunHeading.Value)) > 0.05) m.Add("sunHeading requested " + F(sunHeading.Value) + ", effective " + F(s.sunHeading));
            if (sunColor != null && !string.Equals(s.sunColor, sunColor, StringComparison.OrdinalIgnoreCase)) m.Add("sunColor requested " + sunColor + ", effective " + s.sunColor);
            if (ambient != null && s.ambient != ambient) m.Add("ambient requested " + ambient + ", effective " + s.ambient);
            if (fog != null && s.fog != fog) m.Add("fog requested " + fog + ", effective " + s.fog);
            if (fogDistance.HasValue && Math.Abs(s.fogDistance - fogDistance.Value) > 0.5) m.Add("fogDistance requested " + F(fogDistance.Value) + ", effective " + F(s.fogDistance));
            if (clouds != null && s.clouds != clouds) m.Add("clouds requested " + clouds + ", effective " + s.clouds);
            // RG-090 (load-time: pass --kn5-cull / --kn5-optimize merge)
            if (cullDistance.HasValue && Math.Abs(s.cullDistance - cullDistance.Value) > 0.5) m.Add("cullDistance requested " + F(cullDistance.Value) + ", effective " + F(s.cullDistance) + " (pass --kn5-cull)");
            if (mergeMeshes.HasValue && (s.mergedMeshes > 0) != mergeMeshes.Value) m.Add("mergeMeshes requested " + mergeMeshes.Value + ", effective " + (s.mergedMeshes > 0) + " (pass --kn5-optimize merge)");
            return m;
        }

        static double Delta360(double a, double b) { double d = (a - b) % 360.0; if (d > 180) d -= 360; if (d < -180) d += 360; return d; }

        static void Feature(List<string> m, string key, bool? want, bool flag, int materials)
        {
            if (!want.HasValue) return;
            if (flag != want.Value) m.Add(key + " requested " + want.Value + ", effective " + flag + " (pass --kn5-materials)");
            else if (want.Value && materials == 0) m.Add(key + " requested true, but no loaded material uses it");
        }

        // aniso off = per-texture level <= 1 or the global mode Disable; N = global mode Enable (or ForceEnable) and every texture of the group at N
        static void Aniso(List<string> m, string key, int want, string mode, int min, int max, int count)
        {
            bool off = mode == "Disable" || max <= 1;
            if (want == 0) { if (!off) m.Add(key + " requested off, effective mode " + mode + " levels " + min + ".." + max); return; }
            if (count == 0) { m.Add(key + " requested " + want + ", the group has no textures"); return; }
            if (mode == "Disable" || min != want || max != want) m.Add(key + " requested " + want + ", effective mode " + mode + " levels " + min + ".." + max);
        }

        static bool IsHex6(string s) { if (s.Length != 6) return false; foreach (char ch in s) if (!(ch >= '0' && ch <= '9' || ch >= 'A' && ch <= 'F' || ch >= 'a' && ch <= 'f')) return false; return true; }
        public bool HasAtmosphere { get { return sky != null || sunPitch.HasValue || sunHeading.HasValue || sunColor != null || ambient != null || fog != null || clouds != null; } }
        static string F(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }
        static bool SafeName(string s) { foreach (char ch in s) if (!(ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '.' || ch == '_' || ch == '-')) return false; return true; }
        static void OneOf(List<string> e, string key, string v, params string[] allowed) { if (v != null && Array.IndexOf(allowed, v) < 0) e.Add(key + " must be one of " + string.Join("|", allowed) + ", got '" + v + "'"); }
        static void Member(List<string> e, string key, int? v, params int[] allowed)
        {
            if (!v.HasValue || Array.IndexOf(allowed, v.Value) >= 0) return;
            var a = new string[allowed.Length]; for (int i = 0; i < a.Length; i++) a[i] = allowed[i].ToString(CultureInfo.InvariantCulture);
            e.Add(key + " must be one of " + string.Join("|", a) + ", got " + v.Value);
        }
        static void Range(List<string> e, string key, double? v, double lo, double hi) { if (v.HasValue && (double.IsNaN(v.Value) || v.Value < lo || v.Value > hi)) e.Add(key + " must be " + F(lo) + ".." + F(hi) + ", got " + F(v.Value)); }

        static string Str(Dictionary<string, object> o, string k, List<string> e)
        {
            object v; if (!o.TryGetValue(k, out v)) return null;
            if (v is string s) return s;
            e.Add(k + " must be a string"); return null;
        }
        static bool? Bool(Dictionary<string, object> o, string k, List<string> e)
        {
            object v; if (!o.TryGetValue(k, out v)) return null;
            if (v is bool b) return b;
            e.Add(k + " must be true or false"); return null;
        }
        static double? Num(Dictionary<string, object> o, string k, List<string> e)
        {
            object v; if (!o.TryGetValue(k, out v)) return null;
            if (v is double d) return d;
            e.Add(k + " must be a number"); return null;
        }
        static int? Int(Dictionary<string, object> o, string k, List<string> e)
        {
            object v; if (!o.TryGetValue(k, out v)) return null;
            if (v is double d && d == Math.Floor(d) && Math.Abs(d) < 1e6) return (int)d;
            e.Add(k + " must be an integer"); return null;
        }
    }

    // what the running player can render; filled by the Unity side from the actual pipeline / adapter (tests fill it by hand)
    public sealed class GraphicsLabCapabilities
    {
        public bool SoftShadows, PostProcessing, Hdr;
        public string SoftShadowsWhy = "", PostProcessingWhy = "", HdrWhy = "";
        public int MaxMsaa = 1;
    }

    // effective values read back from the engine after applying (and again during a measurement)
    [Serializable]
    public sealed class GraphicsLabState
    {
        public int width, height, renderWidth, renderHeight;
        public string fullscreen = "";
        public bool light;
        public double lightIntensity;
        public string shadows = "";
        public int shadowResolution, shadowCascades;
        public double shadowDistance;
        public double shadowCascade2Split;   // RG-111
        public int msaa;
        public string postAA = "";
        public bool postProcessing, hdr;
        public string anisoMode = "";
        public int anisoTrackMin, anisoTrackMax, anisoCarMin, anisoCarMax;
        public string textureTrack = "", textureCar = "";
        public int texturesTrack, texturesCar, texturesTrackWithoutMips, texturesCarWithoutMips, textureTrackMaxSide, textureCarMaxSide;
        public double textureTrackMiB, textureCarMiB;
        public double renderScale;
        public int vsync, frameCap;
        public string pipelineAsset = "", qualityLevel = "";
        // RG-082
        public string materials = "";
        public bool materialNormal, materialSpecular, materialDetail;
        public int materialsNormal, materialsSpecular, materialsDetail, materialsReflection, materialsReflectionProbe;
        public string reflections = "";
        public int reflectionResolution, reflectionInterval;
        // RG-083
        public string sky = "off", sunColor = "", ambient = "flat", fog = "off", clouds = "off";
        public double sunPitch, sunHeading, fogDistance;
        public bool softShadowsSupported;
        // RG-090
        public double cullDistance;
        public int mergedMeshes;
    }

    // strict, small JSON reader for the preset: one object; values are string, number (double), true/false, null; nested values and duplicate keys are refused
    public static class LabJson
    {
        public static bool TryParseObject(string text, out Dictionary<string, object> obj, out string error)
        {
            obj = null; error = null;
            if (text == null) { error = "empty"; return false; }
            int i = 0;
            try
            {
                Ws(text, ref i);
                Expect(text, ref i, '{');
                var o = new Dictionary<string, object>(StringComparer.Ordinal);
                Ws(text, ref i);
                if (Peek(text, i) == '}') i++;
                else
                {
                    while (true)
                    {
                        Ws(text, ref i);
                        string k = ReadString(text, ref i);
                        Ws(text, ref i); Expect(text, ref i, ':'); Ws(text, ref i);
                        object v = ReadValue(text, ref i);
                        if (o.ContainsKey(k)) throw new FormatException("duplicate key '" + k + "'");
                        if (v == null) throw new FormatException("null is not allowed for '" + k + "' (omit the key to keep the player value)");
                        o[k] = v;
                        Ws(text, ref i);
                        char c = Peek(text, i);
                        if (c == ',') { i++; continue; }
                        if (c == '}') { i++; break; }
                        throw new FormatException("expected , or } at " + i);
                    }
                }
                Ws(text, ref i);
                if (i != text.Length) throw new FormatException("trailing content at " + i);
                obj = o; return true;
            }
            catch (FormatException e) { error = e.Message; return false; }
        }

        static char Peek(string s, int i) { return i < s.Length ? s[i] : '\0'; }
        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n' || s[i] == '﻿')) i++; }
        static void Expect(string s, ref int i, char c) { if (Peek(s, i) != c) throw new FormatException("expected '" + c + "' at " + i); i++; }

        static object ReadValue(string s, ref int i)
        {
            char c = Peek(s, i);
            if (c == '"') return ReadString(s, ref i);
            if (c == '{' || c == '[') throw new FormatException("nested objects / arrays are not part of the schema (at " + i + ")");
            if (Lit(s, ref i, "true")) return true;
            if (Lit(s, ref i, "false")) return false;
            if (Lit(s, ref i, "null")) return null;
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            double d;
            if (i == st || !double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out d) || double.IsInfinity(d)) throw new FormatException("bad value at " + st);
            return d;
        }

        static bool Lit(string s, ref int i, string lit)
        {
            if (string.CompareOrdinal(s, i, lit, 0, lit.Length) != 0) return false;
            i += lit.Length; return true;
        }

        static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("unterminated string");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c < ' ') throw new FormatException("control character in string at " + (i - 1));
                if (c != '\\') { sb.Append(c); continue; }
                char e = Peek(s, i++);
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("bad \\u escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                    default: throw new FormatException("bad escape at " + (i - 1));
                }
            }
        }
    }
}
