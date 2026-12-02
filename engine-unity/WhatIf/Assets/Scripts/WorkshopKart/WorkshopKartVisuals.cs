using NightRacer.Game;
using NightRacer.Physics;
using UnityEngine;

namespace WhatIf.Workshop.Kart
{
    /// <summary>
    /// Updates kart wheel meshes (suspension travel, steering, spin) and the <c>steering_wheel</c> node around its local Z column axis (WI-079).
    /// Pattern of <c>PlanetCarWheels</c>.
    /// </summary>
    public sealed class WorkshopKartVisuals : MonoBehaviour
    {
        Transform[] _wheels;
        Transform _steeringWheel;
        Quaternion _steerBaseRot;
        VehiclePhysicsAdapter _adapter;
        float _spin;

        public static void Attach(GameObject kart, VehicleProfile profile)
        {
            if (kart == null || profile == null || profile.Dto == null || profile.Dto.model == null || profile.Dto.model.wheelNodes == null)
                return;
            WheelNodesDto wn = profile.Dto.model.wheelNodes;
            var found = new[]
            {
                Find(kart.transform, wn.FL),
                Find(kart.transform, wn.FR),
                Find(kart.transform, wn.RL),
                Find(kart.transform, wn.RR)
            };
            foreach (Transform t in found) if (t == null) return;

            var vis = kart.AddComponent<WorkshopKartVisuals>();
            vis._wheels = found;
            vis._steeringWheel = Find(kart.transform, "steering_wheel");
            if (vis._steeringWheel != null) vis._steerBaseRot = vis._steeringWheel.localRotation;
        }

        static Transform Find(Transform root, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform r = Find(root.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }

        void LateUpdate()
        {
            if (_adapter == null) _adapter = GetComponent<VehiclePhysicsAdapter>();
            if (_adapter == null || _adapter.Spec == null || _wheels == null) return;

            float forward = Vector3.Dot(_adapter.Body.linearVelocity, transform.forward);
            _spin = (_spin + forward / _adapter.Spec.Wheels[0].RadiusM * Mathf.Rad2Deg * Time.deltaTime) % 360f;
            for (int i = 0; i < 4; i++)
            {
                WheelSpec w = _adapter.Spec.Wheels[i];
                float length = _adapter.SuspensionLengths != null ? _adapter.SuspensionLengths[i] : w.SuspensionRestLengthM;
                _wheels[i].localPosition = new Vector3(w.AttachmentBody.X, w.AttachmentBody.Y - length, w.AttachmentBody.Z);
                float steer = w.Steered ? _adapter.Input.Steer * _adapter.Spec.MaxSteerAngleRad * Mathf.Rad2Deg : 0f;
                _wheels[i].localRotation = Quaternion.AngleAxis(steer, Vector3.up) * Quaternion.AngleAxis(_spin, Vector3.right);
            }

            if (_steeringWheel != null)
            {
                float steerDeg = _adapter.Input.Steer * _adapter.Spec.MaxSteerAngleRad * Mathf.Rad2Deg * 1.5f;
                _steeringWheel.localRotation = _steerBaseRot * Quaternion.AngleAxis(steerDeg, Vector3.forward);
            }
        }
    }
}
