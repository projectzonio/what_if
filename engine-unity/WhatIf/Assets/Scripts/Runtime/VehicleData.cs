using System;
using System.IO;
using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    // Game-side DTOs for vehicle.json / handling.default.json (draft v0, RG-030). Public fields so JsonUtility can fill them;
    // member names equal the camelCase JSON members, which for `spec` are the SDK v1 VehicleSpec members.
    [Serializable] public class VecDto { public float x, y, z; }

    [Serializable]
    public class WheelDto
    {
        public VecDto attachmentBody;
        public float radiusM, widthM, suspensionRestLengthM, suspensionTravelM;
        public bool steered, driven;
    }

    [Serializable]
    public class SpecDto
    {
        public string id;
        public float massKg;
        public VecDto centerOfMassBody, inertiaDiagonalKgM2;
        public float maxSteerAngleRad;
        public WheelDto[] wheels;
    }

    [Serializable] public class LodDto { public string node; public int triangles; }
    [Serializable] public class WheelNodesDto { public string FL, FR, RL, RR; }

    [Serializable]
    public class ModelDto
    {
        public string file, axes;
        public LodDto[] lods;
        public WheelNodesDto wheelNodes;
        public string colliderNode, frontMarkerMaterial, rearMarkerMaterial;
    }

    [Serializable] public class HandlingRefDto { public string file; }

    [Serializable]
    public class VehicleDto
    {
        public int schemaVersion;
        public bool draft;
        public SpecDto spec;
        public string[] wheelOrder;
        public float wheelbaseM, trackWidthM;
        public ModelDto model;
        public HandlingRefDto handling;
    }

    // Plugin-owned data (RG-025 will own it). The game only reads it so the car profile is complete; gearing never enters VehicleSpec.
    [Serializable] public class EngineDto { public float idleRpm, redlineRpm, peakTorqueNm, peakTorqueRpm, inertiaKgM2; }
    [Serializable] public class TransmissionDto { public float[] gearRatios; public float reverseRatio, finalDrive, drivelineEfficiency, shiftTimeS; }

    [Serializable]
    public class HandlingDto
    {
        public int schemaVersion;
        public bool draft;
        public EngineDto engine;
        public TransmissionDto transmission;
    }

    public sealed class VehicleProfile
    {
        public VehicleDto Dto;
        public HandlingDto Handling;
        public VehicleSpec Spec;
    }

    public sealed class VehicleLoadResult
    {
        public bool Ok;
        public string Error = "";
        public string Dir = "";
        public VehicleProfile Profile;
    }

    public static class VehicleLoader
    {
        public const string DefaultFolder = "Cars/nr-placeholder-car";

        public static string DefaultDir => Path.Combine(Application.streamingAssetsPath, DefaultFolder);

        // Reads vehicle.json (+ the handling draft it references) at runtime, maps the spec to the SDK VehicleSpec and validates it.
        // Never throws: an invalid or missing file is logged and returned as Ok == false (the car is refused, there is no fallback default).
        public static VehicleLoadResult Load(string dir)
        {
            var res = new VehicleLoadResult { Dir = dir };
            try
            {
                string vehiclePath = Path.Combine(dir, "vehicle.json");
                if (!File.Exists(vehiclePath)) return Fail(res, "vehicle.json not found in " + dir);
                var dto = JsonUtility.FromJson<VehicleDto>(File.ReadAllText(vehiclePath));
                if (dto == null) return Fail(res, "vehicle.json is not valid JSON");
                if (dto.schemaVersion != 0 || !dto.draft) return Fail(res, "unsupported vehicle.json (expected schemaVersion 0, draft true)");
                if (dto.spec == null || dto.spec.wheels == null) return Fail(res, "vehicle.json: spec/wheels missing");
                if (dto.spec.centerOfMassBody == null || dto.spec.inertiaDiagonalKgM2 == null) return Fail(res, "vehicle.json: spec vectors missing");
                foreach (var w in dto.spec.wheels)
                    if (w == null || w.attachmentBody == null) return Fail(res, "vehicle.json: wheel entry incomplete");
                if (dto.model == null || dto.model.wheelNodes == null || string.IsNullOrEmpty(dto.model.colliderNode)) return Fail(res, "vehicle.json: model section incomplete");
                if (dto.wheelOrder == null || dto.wheelOrder.Length != dto.spec.wheels.Length) return Fail(res, "vehicle.json: wheelOrder must match spec.wheels");
                if (dto.handling == null || string.IsNullOrEmpty(dto.handling.file)) return Fail(res, "vehicle.json: handling.file missing");

                VehicleSpec spec = ToSpec(dto.spec);
                if (!spec.Validate(out string reason)) return Fail(res, "VehicleSpec invalid: " + reason);

                if (dto.spec.wheels.Length == 4 && !WheelbaseAndTrackAgree(dto, out string geo)) return Fail(res, geo);

                string handlingPath = Path.Combine(dir, dto.handling.file);
                if (!File.Exists(handlingPath)) return Fail(res, "handling file not found: " + dto.handling.file);
                var handling = JsonUtility.FromJson<HandlingDto>(File.ReadAllText(handlingPath));
                if (handling == null || handling.transmission == null || handling.transmission.gearRatios == null || handling.transmission.gearRatios.Length == 0)
                    return Fail(res, "handling file incomplete (transmission.gearRatios)");

                res.Profile = new VehicleProfile { Dto = dto, Handling = handling, Spec = spec };
                res.Ok = true;
                return res;
            }
            catch (Exception e)
            {
                return Fail(res, "exception while loading vehicle data: " + e.GetType().Name + ": " + e.Message);
            }
        }

        static VehicleLoadResult Fail(VehicleLoadResult r, string msg)
        {
            r.Ok = false;
            r.Error = msg;
            Debug.LogError("[NightRacer] vehicle data refused: " + msg);
            return r;
        }

        static Vec3 V(VecDto v) => new Vec3(v.x, v.y, v.z);

        public static VehicleSpec ToSpec(SpecDto s)
        {
            var wheels = new WheelSpec[s.wheels.Length];
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelDto w = s.wheels[i];
                wheels[i] = new WheelSpec
                {
                    AttachmentBody = V(w.attachmentBody), RadiusM = w.radiusM, WidthM = w.widthM,
                    SuspensionRestLengthM = w.suspensionRestLengthM, SuspensionTravelM = w.suspensionTravelM,
                    Steered = w.steered, Driven = w.driven,
                };
            }
            return new VehicleSpec
            {
                Id = s.id, MassKg = s.massKg, CenterOfMassBody = V(s.centerOfMassBody), InertiaDiagonalKgM2 = V(s.inertiaDiagonalKgM2),
                MaxSteerAngleRad = s.maxSteerAngleRad, Wheels = wheels,
            };
        }

        static string F(float v) { return v.ToString(System.Globalization.CultureInfo.InvariantCulture); }

        // The stated wheelbase/track must agree with the wheel attachment points (1 mm), wheel order FL, FR, RL, RR.
        static bool WheelbaseAndTrackAgree(VehicleDto d, out string msg)
        {
            VecDto fl = d.spec.wheels[0].attachmentBody, fr = d.spec.wheels[1].attachmentBody, rl = d.spec.wheels[2].attachmentBody, rr = d.spec.wheels[3].attachmentBody;
            float[] wb = { fl.z - rl.z, fr.z - rr.z }, tr = { fr.x - fl.x, rr.x - rl.x };
            foreach (float v in wb) if (Mathf.Abs(v - d.wheelbaseM) > 0.001f) { msg = "wheelbaseM " + F(d.wheelbaseM) + " disagrees with the wheel attachments (" + F(v) + ")"; return false; }
            foreach (float v in tr) if (Mathf.Abs(v - d.trackWidthM) > 0.001f) { msg = "trackWidthM " + F(d.trackWidthM) + " disagrees with the wheel attachments (" + F(v) + ")"; return false; }
            msg = "";
            return true;
        }
    }
}
