using NightRacer.Game;
using NightRacer.Physics;
using UnityEngine;

namespace WhatIf.PlanetViewer
{
    /// <summary>
    /// Wheel meshes of the placeholder car follow the suspension, steering and speed (RG-237: the planet's own copy of the RG-053 wheel follower, which stays with the
    /// KN5 car code). Values and order of rotations are unchanged.
    /// </summary>
    public sealed class PlanetCarWheels : MonoBehaviour
    {
        Transform[] wheels;
        VehiclePhysicsAdapter adapter;
        float spin;

        /// <summary>Attaches the follower when every wheel node of the vehicle data exists under the car.</summary>
        public static void Attach(GameObject car, VehicleProfile profile)
        {
            WheelNodesDto wn = profile.Dto.model.wheelNodes;
            if (wn == null) return;
            var found = new[] { Find(car.transform, wn.FL), Find(car.transform, wn.FR), Find(car.transform, wn.RL), Find(car.transform, wn.RR) };
            foreach (Transform t in found) if (t == null) return;
            car.AddComponent<PlanetCarWheels>().wheels = found;
        }

        static Transform Find(Transform root, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++) { Transform r = Find(root.GetChild(i), name); if (r != null) return r; }
            return null;
        }

        void LateUpdate()
        {
            if (adapter == null) adapter = GetComponent<VehiclePhysicsAdapter>();
            if (adapter == null || adapter.Spec == null || wheels == null) return;
            float forward = Vector3.Dot(adapter.Body.linearVelocity, transform.forward);
            spin = (spin + forward / adapter.Spec.Wheels[0].RadiusM * Mathf.Rad2Deg * Time.deltaTime) % 360f;
            for (int i = 0; i < 4; i++)
            {
                WheelSpec w = adapter.Spec.Wheels[i];
                float length = adapter.SuspensionLengths != null ? adapter.SuspensionLengths[i] : w.SuspensionRestLengthM;
                wheels[i].localPosition = new Vector3(w.AttachmentBody.X, w.AttachmentBody.Y - length, w.AttachmentBody.Z);
                float steer = w.Steered ? adapter.Input.Steer * adapter.Spec.MaxSteerAngleRad * Mathf.Rad2Deg : 0f;
                wheels[i].localRotation = Quaternion.AngleAxis(steer, Vector3.up) * Quaternion.AngleAxis(spin, Vector3.right);
            }
        }
    }
}
