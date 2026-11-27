using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace NightRacer.Game
{
    public enum CameraProfileKind { Chase = 0, Bumper = 1, FreeLook = 2, Cockpit = 3 }

    /// <summary>
    /// One camera profile. Chase and free-look follow the heading, while bumper and cockpit follow the full car transform.
    /// Frames: the car frame is yaw-only for chase / free-look (x right, y up, z forward, origin = the car origin on the ground under its centre)
    /// and the full car transform for the bumper camera.
    /// </summary>
    [Serializable]
    public class CameraProfileDto
    {
        /// <summary>Camera position relative to the car origin (m). Chase / free-look: behind (z &lt; 0) and above; bumper: in front of the car body.</summary>
        public Vector3 offset;
        /// <summary>Height of the look-at pivot above the car origin (m). Chase / free-look look at it and cast the collision sphere from it. Unused by the bumper.</summary>
        public float lookAtHeight;
        /// <summary>Bumper only: fixed pitch added to the car rotation (deg, + = down).</summary>
        public float pitchDeg;
        /// <summary>1/s. Exponential follow rate of the camera offset (chase / free-look): 1 - exp(-k dt) per frame. Unused by the bumper (rigid).</summary>
        public float positionStiffness;
        /// <summary>1/s. Exponential follow rate of the camera heading toward the car heading (chase / free-look). Unused by the bumper (rigid).</summary>
        public float rotationStiffness;
        /// <summary>Vertical field of view (deg) at rest and at <see cref="fovSpeedMps"/> and above.</summary>
        public float fovRest, fovMax;
        /// <summary>Speed (m/s) at which the maximum FOV is reached.</summary>
        public float fovSpeedMps;
        /// <summary>1/s. Exponential follow rate of the FOV.</summary>
        public float fovStiffness;
        /// <summary>Extra distance (m) behind the car at <see cref="fovSpeedMps"/> (chase / free-look). 0 = off.</summary>
        public float speedPullbackM;
        /// <summary>Radius (m) of the sphere cast from the pivot toward the desired camera position. Must cover the near-plane corner distance. Unused by the bumper.</summary>
        public float collisionRadius;
        /// <summary>Free-look only: orbit speed at full stick (deg/s), pitch limits (deg, + = camera above the pivot) and the 1/s rate at which the orbit eases back behind the car when the stick is released (0 = stays).</summary>
        public float orbitYawRateDegS, orbitPitchRateDegS, orbitPitchMinDeg, orbitPitchMaxDeg, recenterStiffness;
    }

    /// <summary>Content of camera.default.json / UserData/camera.json (RG-032). Same layering and rules as the input settings: an invalid layer is rejected as a whole.</summary>
    [Serializable]
    public class CameraSettings
    {
        public const int CurrentVersion = 1;
        public int version = CurrentVersion;
        /// <summary>"chase", "bumper", "freeLook" or "cockpit".</summary>
        public string startProfile = "chase";
        /// <summary>Seconds of the blend between two profiles after a switch (0 = cut).</summary>
        public float switchBlendS = 0.4f;
        /// <summary>1/s. How fast the camera moves back out after a collision pulled it in (pulling in is immediate).</summary>
        public float collisionEaseOutStiffness = 2.5f;
        /// <summary>Margin (m) added around the car's renderer bounds that the camera sphere must stay outside of.</summary>
        public float carClearanceM = 0.05f;
        /// <summary>Radius (m) of the sphere that stands for the camera's near plane in the "never inside the car" guard: near * sqrt(1 + tan^2(fov/2) * (1 + aspect^2)); 0.23 for near 0.1, 90 deg, 16:9.</summary>
        public float nearPlaneRadiusM = 0.25f;
        public CameraProfileDto chase = new CameraProfileDto();
        public CameraProfileDto bumper = new CameraProfileDto();
        public CameraProfileDto freeLook = new CameraProfileDto();
        public CameraProfileDto cockpit = new CameraProfileDto();

        public CameraSettings Clone() { return JsonUtility.FromJson<CameraSettings>(JsonUtility.ToJson(this)); }

        public CameraProfileDto Profile(CameraProfileKind kind)
        {
            switch (kind)
            {
                case CameraProfileKind.Bumper: return bumper;
                case CameraProfileKind.FreeLook: return freeLook;
                case CameraProfileKind.Cockpit: return cockpit;
                default: return chase;
            }
        }

        public static bool TryKind(string name, out CameraProfileKind kind)
        {
            switch (name)
            {
                case "chase": kind = CameraProfileKind.Chase; return true;
                case "bumper": kind = CameraProfileKind.Bumper; return true;
                case "freeLook": kind = CameraProfileKind.FreeLook; return true;
                case "cockpit": kind = CameraProfileKind.Cockpit; return true;
                default: kind = CameraProfileKind.Chase; return false;
            }
        }

        /// <summary>The compiled-in defaults. camera.default.json must say the same (a test compares them); last resort when the file is missing or broken.</summary>
        public static CameraSettings BuiltIn()
        {
            return new CameraSettings
            {
                version = CurrentVersion,
                startProfile = "chase",
                switchBlendS = 0.4f,
                collisionEaseOutStiffness = 2.5f,
                carClearanceM = 0.05f,
                nearPlaneRadiusM = 0.25f,
                chase = new CameraProfileDto
                {
                    offset = new Vector3(0f, 2.4f, -6.2f), lookAtHeight = 1.5f, pitchDeg = 0f,
                    positionStiffness = 9f, rotationStiffness = 3.5f,
                    fovRest = 62f, fovMax = 84f, fovSpeedMps = 55f, fovStiffness = 3f,
                    speedPullbackM = 1.2f, collisionRadius = 0.35f,
                    orbitYawRateDegS = 0f, orbitPitchRateDegS = 0f, orbitPitchMinDeg = 0f, orbitPitchMaxDeg = 0f, recenterStiffness = 0f,
                },
                bumper = new CameraProfileDto
                {
                    offset = new Vector3(0f, 0.75f, 2.5f), lookAtHeight = 0.75f, pitchDeg = 1f,
                    positionStiffness = 0f, rotationStiffness = 0f,
                    fovRest = 70f, fovMax = 90f, fovSpeedMps = 55f, fovStiffness = 3f,
                    speedPullbackM = 0f, collisionRadius = 0.35f,
                    orbitYawRateDegS = 0f, orbitPitchRateDegS = 0f, orbitPitchMinDeg = 0f, orbitPitchMaxDeg = 0f, recenterStiffness = 0f,
                },
                freeLook = new CameraProfileDto
                {
                    offset = new Vector3(0f, 2.2f, -6.5f), lookAtHeight = 1.5f, pitchDeg = 0f,
                    positionStiffness = 9f, rotationStiffness = 3.5f,
                    fovRest = 62f, fovMax = 84f, fovSpeedMps = 55f, fovStiffness = 3f,
                    speedPullbackM = 0.6f, collisionRadius = 0.35f,
                    orbitYawRateDegS = 140f, orbitPitchRateDegS = 70f, orbitPitchMinDeg = -5f, orbitPitchMaxDeg = 55f, recenterStiffness = 1.5f,
                },
                cockpit = new CameraProfileDto
                {
                    offset = new Vector3(-0.34f, 1.13f, -0.15f), pitchDeg = 4f,
                    fovRest = 62f, fovMax = 72f, fovSpeedMps = 55f, fovStiffness = 3f,
                    collisionRadius = 0.08f,
                },
            };
        }

        // ------------------------------------------------------------------ validation

        static bool Fin(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
        static string S(float v) { return v.ToString(CultureInfo.InvariantCulture); }

        static void Range(string name, float v, float lo, float hi, List<string> errors)
        {
            if (!Fin(v) || v < lo || v > hi) errors.Add(name + " must be " + S(lo) + ".." + S(hi) + " (is " + S(v) + ")");
        }

        static void CheckProfile(string name, CameraProfileDto p, CameraProfileKind kind, List<string> errors)
        {
            if (p == null) { errors.Add(name + ": missing"); return; }
            Range(name + ".offset.x", p.offset.x, -30f, 30f, errors); Range(name + ".offset.y", p.offset.y, -5f, 30f, errors); Range(name + ".offset.z", p.offset.z, -60f, 60f, errors);
            Range(name + ".lookAtHeight", p.lookAtHeight, -2f, 6f, errors);
            Range(name + ".pitchDeg", p.pitchDeg, -45f, 45f, errors);
            bool follows = kind == CameraProfileKind.Chase || kind == CameraProfileKind.FreeLook;
            Range(name + ".positionStiffness", p.positionStiffness, follows ? 0.1f : 0f, 200f, errors);
            Range(name + ".rotationStiffness", p.rotationStiffness, follows ? 0.1f : 0f, 200f, errors);
            Range(name + ".fovRest", p.fovRest, 20f, 120f, errors);
            Range(name + ".fovMax", p.fovMax, 20f, 120f, errors);
            if (Fin(p.fovRest) && Fin(p.fovMax) && p.fovMax < p.fovRest) errors.Add(name + ".fovMax must be >= fovRest (is " + S(p.fovMax) + " < " + S(p.fovRest) + ")");
            Range(name + ".fovSpeedMps", p.fovSpeedMps, 1f, 200f, errors);
            Range(name + ".fovStiffness", p.fovStiffness, 0.1f, 200f, errors);
            Range(name + ".speedPullbackM", p.speedPullbackM, 0f, 10f, errors);
            Range(name + ".collisionRadius", p.collisionRadius, 0.05f, 1.5f, errors);
            if (kind == CameraProfileKind.FreeLook)
            {
                Range(name + ".orbitYawRateDegS", p.orbitYawRateDegS, 10f, 720f, errors);
                Range(name + ".orbitPitchRateDegS", p.orbitPitchRateDegS, 10f, 720f, errors);
                Range(name + ".orbitPitchMinDeg", p.orbitPitchMinDeg, -60f, 85f, errors);
                Range(name + ".orbitPitchMaxDeg", p.orbitPitchMaxDeg, -60f, 85f, errors);
                if (Fin(p.orbitPitchMinDeg) && Fin(p.orbitPitchMaxDeg) && p.orbitPitchMinDeg >= p.orbitPitchMaxDeg) errors.Add(name + ".orbitPitchMinDeg must be < orbitPitchMaxDeg");
                Range(name + ".recenterStiffness", p.recenterStiffness, 0f, 100f, errors);
            }
        }

        /// <summary>Checks ranges and the profile name. An empty list means valid.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (version != CurrentVersion) errors.Add("version must be " + CurrentVersion + " (is " + version + ")");
            if (!TryKind(startProfile, out _)) errors.Add("startProfile must be chase, bumper, freeLook or cockpit (is '" + startProfile + "')");
            Range("switchBlendS", switchBlendS, 0f, 3f, errors);
            Range("collisionEaseOutStiffness", collisionEaseOutStiffness, 0.1f, 100f, errors);
            Range("carClearanceM", carClearanceM, 0f, 1f, errors);
            Range("nearPlaneRadiusM", nearPlaneRadiusM, 0.01f, 1f, errors);
            CheckProfile("chase", chase, CameraProfileKind.Chase, errors);
            CheckProfile("bumper", bumper, CameraProfileKind.Bumper, errors);
            CheckProfile("freeLook", freeLook, CameraProfileKind.FreeLook, errors);
            CheckProfile("cockpit", cockpit, CameraProfileKind.Cockpit, errors);
            return errors;
        }
    }

    /// <summary>Result of loading the camera settings (see <see cref="CameraSettingsLoader.Load"/>).</summary>
    public sealed class CameraSettingsResult
    {
        public CameraSettings Settings;
        /// <summary>"built-in", "defaults-file" or "defaults-file+user" (the last layer that was accepted).</summary>
        public string Source = "built-in";
        public bool DefaultsFileUsed, UserFileUsed;
        public readonly List<string> Messages = new List<string>();
    }

    public static class CameraSettingsLoader
    {
        public const string DefaultsRelativePath = "Settings/camera.default.json";
        public const string UserFileName = "camera.json";

        /// <summary>StreamingAssets/Settings/camera.default.json</summary>
        public static string DefaultsPath => Path.Combine(Application.streamingAssetsPath, DefaultsRelativePath);

        /// <summary>&lt;player folder&gt;/UserData/camera.json (next to the executable, portable, ADR-014; same rule as input.json).</summary>
        public static string UserPath => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "UserData", UserFileName);

        static CameraSettings Layer(CameraSettings baseline, string json, string label, out string error)
        {
            error = null;
            CameraSettings candidate = baseline.Clone();
            if (string.IsNullOrWhiteSpace(json)) { error = label + ": empty"; return null; }
            try { JsonUtility.FromJsonOverwrite(json, candidate); }
            catch (Exception e) { error = label + ": not valid JSON (" + e.Message + ")"; return null; }
            List<string> errors = candidate.Validate();
            if (errors.Count > 0) { error = label + ": " + string.Join("; ", errors); return null; }
            return candidate;
        }

        /// <summary>Pure parsing. Null json = that layer is absent. An invalid layer is rejected as a whole, the previous layer stays: broken user file -> defaults file -> built-in. Never throws.</summary>
        public static CameraSettingsResult Parse(string defaultsJson, string userJson)
        {
            var res = new CameraSettingsResult { Settings = CameraSettings.BuiltIn() };
            if (defaultsJson == null) res.Messages.Add("defaults file missing: using the built-in defaults");
            else
            {
                CameraSettings d = Layer(res.Settings, defaultsJson, "defaults file", out string err);
                if (d == null) res.Messages.Add(err + " -> using the built-in defaults");
                else { res.Settings = d; res.Source = "defaults-file"; res.DefaultsFileUsed = true; }
            }
            if (userJson != null)
            {
                CameraSettings u = Layer(res.Settings, userJson, "user file", out string err);
                if (u == null) res.Messages.Add(err + " -> ignoring the user file, using " + res.Source);
                else { res.Settings = u; res.Source = res.Source + "+user"; res.UserFileUsed = true; }
            }
            return res;
        }

        static string ReadOrNull(string path, CameraSettingsResult messages, string label)
        {
            try { return File.Exists(path) ? File.ReadAllText(path) : null; }
            catch (Exception e) { messages.Messages.Add(label + " cannot be read (" + e.Message + ")"); return null; }
        }

        /// <summary>Reads both files, parses and logs ONE warning line per rejected layer. A missing user file is normal and silent. Never throws.</summary>
        public static CameraSettingsResult Load(string defaultsPath, string userPath)
        {
            var io = new CameraSettingsResult();
            string d = ReadOrNull(defaultsPath, io, "defaults file");
            string u = ReadOrNull(userPath, io, "user file");
            CameraSettingsResult res = Parse(d, u);
            res.Messages.InsertRange(0, io.Messages);
            foreach (string m in res.Messages) Debug.LogWarning("[NightRacer] camera settings: " + m);
            Debug.Log("[NightRacer] camera settings: source " + res.Source + " (defaults " + defaultsPath + ", user " + userPath + (u == null ? " not present" : "") + ")");
            return res;
        }

        public static CameraSettingsResult LoadDefaultLocations() { return Load(DefaultsPath, UserPath); }
    }
}
