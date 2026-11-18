using System;
using UnityEngine;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Flight
{
    /// <summary>
    /// Chase camera with spring boom (g/accel lag without jitter), mouse orbit, and terrain clearance.
    /// Calls AdaptCamera(altM) every frame. Runs in LateUpdate reading the interpolated Transform.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class PlaneCamera : MonoBehaviour
    {
        public Camera Cam;
        public PlaneController Plane;
        public Action<double> AdaptAltitude;
        public bool ManualOrbitEnabled = true;
        public Func<bool> SuppressManualOrbit;

        public float BoomDistance = 14.5f;
        public float BoomHeight = 2.6f;
        public float LookAheadZ = 4.0f;

        float orbitYawDeg;
        float orbitPitchDeg = 7.5f;
        Vector3 smoothGOffset;
        Vector3 prevVelW;
        bool hasPrevVel;
        int worldMask = ~0;

        public void Attach(Camera cam, PlaneController plane, Action<double> adaptAltitude, int planeLayer)
        {
            Cam = cam;
            Plane = plane;
            AdaptAltitude = adaptAltitude;
            worldMask = ~(1 << planeLayer);
            orbitYawDeg = 0f;
            orbitPitchDeg = 7.5f;
            smoothGOffset = Vector3.zero;
            hasPrevVel = false;
            Snap();
        }

        public void SetOrbit(float yawDeg, float pitchDeg, float distance = -1f)
        {
            orbitYawDeg = yawDeg;
            orbitPitchDeg = Mathf.Clamp(pitchDeg, -45f, 75f);
            if (distance > 1f) BoomDistance = distance;
        }

        public void OnRebase(Quaternion betweenRot)
        {
            if (hasPrevVel) prevVelW = betweenRot * prevVelW;
            smoothGOffset = betweenRot * smoothGOffset;
        }

        public void Snap()
        {
            if (Cam == null || Plane == null) return;
            UpdatePose(0.016f, true);
        }

        void LateUpdate()
        {
            if (Cam == null || Plane == null) return;
            if (ManualOrbitEnabled && (SuppressManualOrbit == null || !SuppressManualOrbit()))
            {
                if (Input.GetKeyDown(KeyCode.C)) { orbitYawDeg = 0f; orbitPitchDeg = 7.5f; }
                bool orbiting = Cursor.lockState == CursorLockMode.Locked || Input.GetMouseButton(1) || Input.GetMouseButton(0);
                if (orbiting)
                {
                    orbitYawDeg += Input.GetAxis("Mouse X") * 2.8f;
                    orbitPitchDeg = Mathf.Clamp(orbitPitchDeg - Input.GetAxis("Mouse Y") * 2.2f, -45f, 75f);
                }
                float scroll = Input.GetAxis("Mouse ScrollWheel");
                if (Mathf.Abs(scroll) > 1e-4f) BoomDistance = Mathf.Clamp(BoomDistance - scroll * 8f, 6f, 35f);
            }
            UpdatePose(Time.unscaledDeltaTime, false);
        }

        void UpdatePose(float dt, bool snap)
        {
            Transform tr = Plane.transform;
            Vector3 pPos = tr.position;
            Quaternion pRot = tr.rotation;

            // Compute smooth acceleration lag in world space without jitter
            Vector3 velW = (!Plane.ExternalKinematicMode && Plane.Body != null) ? Plane.Body.linearVelocity : Vector3.zero;
            Vector3 targetLag = Vector3.zero;
            if (!Plane.ExternalKinematicMode && hasPrevVel && dt > 1e-4f)
            {
                Vector3 accelW = (velW - prevVelW) / dt;
                targetLag = Vector3.ClampMagnitude(-accelW * 0.035f, 1.8f);
            }
            prevVelW = velW;
            hasPrevVel = true;

            if (snap) smoothGOffset = Vector3.zero;
            else smoothGOffset = Vector3.Lerp(smoothGOffset, targetLag, 1f - Mathf.Exp(-Mathf.Max(dt, 0.001f) * 6.5f));

            // Orbit around aircraft heading + level horizon pitch, subtly blended with aircraft roll/pitch
            Vector3 fwdFlat = Vector3.ProjectOnPlane(pRot * Vector3.forward, Vector3.up);
            if (fwdFlat.sqrMagnitude < 1e-4f) fwdFlat = tr.forward;
            Vector3 baseFwd = Vector3.Slerp(fwdFlat.normalized, pRot * Vector3.forward, 0.55f).normalized;
            Vector3 baseUp = Vector3.Slerp(Vector3.up, pRot * Vector3.up, 0.35f).normalized;
            Quaternion chaseBasis = Quaternion.LookRotation(baseFwd, baseUp);
            Quaternion orbitRot = chaseBasis * Quaternion.Euler(orbitPitchDeg, orbitYawDeg, 0f);

            Vector3 pivot = pPos + Vector3.up * 0.9f;
            Vector3 desiredCam = pivot - orbitRot * Vector3.forward * BoomDistance + Vector3.up * BoomHeight * 0.35f + smoothGOffset;

            // Terrain/road collision guard
            Vector3 toCam = desiredCam - pivot;
            float dist = toCam.magnitude;
            if (dist > 0.5f)
            {
                RaycastHit hit;
                if (UPhysics.SphereCast(pivot, 0.35f, toCam / dist, out hit, dist, worldMask, QueryTriggerInteraction.Ignore))
                {
                    desiredCam = pivot + (toCam / dist) * Mathf.Max(2.5f, hit.distance - 0.25f);
                }
            }

            Vector3 lookTarget = pPos + baseFwd * LookAheadZ + Vector3.up * 0.4f;
            if (Plane.Effects != null && Plane.Effects.CameraShakeAmplitude > 0.001f)
            {
                float amp = Plane.Effects.CameraShakeAmplitude;
                float t = Time.unscaledTime * 47.0f;
                Vector3 shake = new Vector3(Mathf.Sin(t * 1.13f), Mathf.Cos(t * 1.71f), Mathf.Sin(t * 0.89f)) * amp;
                desiredCam += shake;
            }
            Cam.transform.SetPositionAndRotation(desiredCam, Quaternion.LookRotation((lookTarget - desiredCam).normalized, Vector3.up));
            AdaptAltitude?.Invoke(Plane.AltMslM);
            if (Cam.nearClipPlane > 1.5f) Cam.nearClipPlane = 1.5f;
        }
    }
}
