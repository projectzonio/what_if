using System;
using System.Collections.Generic;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>One rendered frame as the player would see it: the camera and car transforms at the end of LateUpdate, plus the clipping margins.</summary>
    public struct ProbeSample
    {
        public float T;
        public Vector3 Cam, Car, CarCentre;
        public Quaternion CamRot, CarRot;
        public float YawRateRadS, SpeedMps, Fov;
        public CameraProfileKind Profile;
        /// <summary>Distance between the camera's near-plane sphere and the car's renderer-bounds box (negative = overlapping); the requirement is >= carClearance.</summary>
        public float CarMargin;
        /// <summary>Distance between the near-plane sphere and the nearest world collider (m). Large when nothing is within the search radius.</summary>
        public float WorldMargin;
        /// <summary>The line from the pivot to the camera crosses a world collider: the camera is behind a wall.</summary>
        public bool BehindWall;
        /// <summary>The near-plane sphere overlaps a world collider.</summary>
        public bool InsideWorld;
        public int Marker;
    }

    /// <summary>
    /// RG-032 test probe: runs after everything else in LateUpdate (execution order 10000) and records what the screen would show. Test only.
    /// Definitions of the metrics are in benchmarks/game-unity/camera/README.md.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public sealed class CameraProbe : MonoBehaviour
    {
        public const float SearchRadiusM = 4f;

        public CameraRig Rig;
        public Camera Cam;
        public Transform Car;
        public Rigidbody Body;
        public bool Recording;
        /// <summary>Written into each sample (a test sets it to tag phases, e.g. the barrier impact window).</summary>
        public int Marker;
        public readonly List<ProbeSample> Samples = new List<ProbeSample>(32768);

        readonly Collider[] _buf = new Collider[64];

        /// <summary>Radius of the sphere that contains the whole near plane: near * sqrt(1 + tan^2(fov/2) (1 + aspect^2)).</summary>
        public static float NearSphereRadius(float near, float fovDeg, float aspect)
        {
            float tan = Mathf.Tan(fovDeg * 0.5f * Mathf.Deg2Rad);
            return near * Mathf.Sqrt(1f + tan * tan * (1f + aspect * aspect));
        }

        /// <summary>Signed distance from a point (in the car's local frame, relative to the bounds centre) to the box. Negative inside.</summary>
        public static float BoxDistance(Vector3 q, Vector3 extents)
        {
            Vector3 a = new Vector3(Mathf.Abs(q.x) - extents.x, Mathf.Abs(q.y) - extents.y, Mathf.Abs(q.z) - extents.z);
            float outside = new Vector3(Mathf.Max(a.x, 0f), Mathf.Max(a.y, 0f), Mathf.Max(a.z, 0f)).magnitude;
            return outside > 0f ? outside : Mathf.Max(a.x, Mathf.Max(a.y, a.z));
        }

        Vector3 CastOrigin(Vector3 carPos, Quaternion carRot)
        {
            CameraProfileDto p = Rig.Solver.Profile;
            return Rig.Solver.Kind == CameraProfileKind.Bumper ? carPos + carRot * new Vector3(0f, p.offset.y, 0f) : carPos + Vector3.up * p.lookAtHeight;
        }

        void LateUpdate()
        {
            if (!Recording || Rig == null || Cam == null || Car == null) return;
            Car.GetPositionAndRotation(out Vector3 carPos, out Quaternion carRot);
            Cam.transform.GetPositionAndRotation(out Vector3 camPos, out Quaternion camRot);
            var s = new ProbeSample
            {
                T = Time.time, Cam = camPos, CamRot = camRot, Car = carPos, CarRot = carRot, Fov = Cam.fieldOfView, Marker = Marker,
                Profile = Rig.Solver != null ? Rig.Solver.Kind : CameraProfileKind.Chase,
                CarCentre = carPos + carRot * Rig.CarBoundsCenter,
                SpeedMps = Body != null ? Body.linearVelocity.magnitude : 0f,
                YawRateRadS = Body != null ? Body.angularVelocity.y : 0f,
            };
            float nearR = NearSphereRadius(Cam.nearClipPlane, Cam.fieldOfView, Cam.aspect);
            Vector3 q = Quaternion.Inverse(carRot) * (camPos - carPos) - Rig.CarBoundsCenter;
            s.CarMargin = BoxDistance(q, Rig.CarBoundsExtents) - nearR;

            int mask = Rig.ObstacleMask;
            if (s.Profile == CameraProfileKind.Cockpit) s.BehindWall = false;
            else
            {
                Vector3 origin = CastOrigin(carPos, carRot);
                s.BehindWall = UPhysics.Linecast(origin, camPos, mask, QueryTriggerInteraction.Ignore);
            }
            s.InsideWorld = UPhysics.CheckSphere(camPos, nearR, mask, QueryTriggerInteraction.Ignore);
            float best = 100f;
            int n = UPhysics.OverlapSphereNonAlloc(camPos, SearchRadiusM, _buf, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = _buf[i];
                float d;
                if (c is BoxCollider || c is SphereCollider || c is CapsuleCollider || (c is MeshCollider mc && mc.convex))
                {
                    Vector3 cp = UPhysics.ClosestPoint(camPos, c, c.transform.position, c.transform.rotation);
                    d = (cp - camPos).magnitude;
                }
                else d = SearchRadiusM;
                if (d < best) best = d;
            }
            s.WorldMargin = best - nearR;
            Samples.Add(s);
        }

        // ------------------------------------------------------------------ analysis

        /// <summary>
        /// RMS / max of the frame-to-frame second differences over the frames i where 'member' holds for i-1, i and i+1 and the frame times are evenly spaced:
        ///  - car in camera space: the car's bounds centre in the camera's frame, |v[i+1] - 2 v[i] + v[i-1]| (mm);
        ///  - camera yaw: second difference of the camera's heading (deg);
        ///  - camera world position and, for reference, the car's world position (mm).
        /// </summary>
        public SegmentStats Analyze(string name, Func<ProbeSample, bool> member)
        {
            var r = new SegmentStats { segment = name };
            double sumV = 0, sumY = 0, sumC = 0, sumP = 0;
            for (int i = 1; i < Samples.Count - 1; i++)
            {
                ProbeSample a = Samples[i - 1], b = Samples[i], c = Samples[i + 1];
                if (!member(a) || !member(b) || !member(c)) continue;
                float d1 = b.T - a.T, d2 = c.T - b.T;
                if (d1 <= 0f || Mathf.Abs(d1 - d2) > 0.25f * d1) continue;   // only evenly spaced frames (captured frame time)
                Vector3 va = Quaternion.Inverse(a.CamRot) * (a.CarCentre - a.Cam), vb = Quaternion.Inverse(b.CamRot) * (b.CarCentre - b.Cam), vc = Quaternion.Inverse(c.CamRot) * (c.CarCentre - c.Cam);
                double dv = (vc - 2f * vb + va).magnitude * 1000.0;
                double dy = Mathf.DeltaAngle(Yaw(b.CamRot), Yaw(c.CamRot)) - (double)Mathf.DeltaAngle(Yaw(a.CamRot), Yaw(b.CamRot));
                double dc = (c.Cam - 2f * b.Cam + a.Cam).magnitude * 1000.0;
                double dp = (c.Car - 2f * b.Car + a.Car).magnitude * 1000.0;
                r.triples++;
                sumV += dv * dv; sumY += dy * dy; sumC += dc * dc; sumP += dp * dp;
                r.carInCameraMaxMm = Math.Max(r.carInCameraMaxMm, dv);
                r.cameraYawMaxDeg = Math.Max(r.cameraYawMaxDeg, Math.Abs(dy));
                r.cameraWorldMaxMm = Math.Max(r.cameraWorldMaxMm, dc);
            }
            if (r.triples > 0)
            {
                r.carInCameraRmsMm = Math.Sqrt(sumV / r.triples);
                r.cameraYawRmsDeg = Math.Sqrt(sumY / r.triples);
                r.cameraWorldRmsMm = Math.Sqrt(sumC / r.triples);
                r.carWorldRmsMm = Math.Sqrt(sumP / r.triples);
            }
            return r;
        }

        static float Yaw(Quaternion q) { return CameraMath.HeadingDeg(q); }
    }
}
