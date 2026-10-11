using System;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>
    /// The camera of the game (RG-032): chase / bumper / free-look around one car.
    ///
    /// Wiring (one component, one call): put this component on the Camera object, then call <see cref="Attach"/> with the car transform.
    /// If the car has an <see cref="InputController"/> in its hierarchy the rig also reads the camera-next edge and the free-look axes from its pipeline.
    ///
    /// Order (the risk named by the ticket): the car's Rigidbody has interpolation on, so Unity writes the interpolated pose to the car Transform after the
    /// physics step and before rendering. The rig runs in LateUpdate (execution order +100), reads that interpolated Transform, never Rigidbody.position /
    /// rotation, and never moves in FixedUpdate. The maths lives in <see cref="CameraSolver"/> (plain C#, dt from the caller).
    /// Test hooks <see cref="Timing"/> and <see cref="Source"/> exist only to build the deliberately wrong order for the negative control; the defaults are the right ones.
    /// No allocation per frame (<see cref="MeasureAllocations"/> measures it).
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class CameraRig : MonoBehaviour, ICameraObstacles
    {
        public enum TimingMode { LateUpdate = 0, Update = 1, FixedUpdate = 2 }
        public enum PoseSource { Transform = 0, RigidbodyPose = 1 }

        /// <summary>TEST ONLY: when the rig ticks. Anything but LateUpdate is the wrong order and exists as a negative control.</summary>
        public TimingMode Timing = TimingMode.LateUpdate;
        /// <summary>TEST ONLY: where the car pose is read. RigidbodyPose is the wrong source (the last physics step, not the interpolated render pose).</summary>
        public PoseSource Source = PoseSource.Transform;
        /// <summary>Measure managed allocation of each tick (GC.GetTotalMemory delta, valid only while the GC is disabled by the test). Off in production.</summary>
        public bool MeasureAllocations;
        /// <summary>TEST ONLY: replaces the free-look axes from the input (scripted orbit).</summary>
        public bool UseLookOverride;
        public float LookOverrideX, LookOverrideY;

        public Camera Cam;
        public CameraSolver Solver { get; private set; }
        public Transform Target { get; private set; }
        public Rigidbody TargetBody { get; private set; }
        public InputController TargetInput { get; private set; }
        public CameraPose Pose => _pose;
        /// <summary>Car renderer bounds in the car's local space (centre, half extents).</summary>
        public Vector3 CarBoundsCenter => _boundsCenter;
        public Vector3 CarBoundsExtents => _boundsExtents;
        public long Ticks { get; private set; }
        public long AllocatedBytes { get; private set; }
        public long MaxAllocatedBytesInTick { get; private set; }
        public int ProfileSwitchesFromInput { get; private set; }
        /// <summary>Frames in which the sphere cast pulled the camera in, and frames in which the last guard had to lift it out of the car.</summary>
        public long CollisionPullFrames { get; private set; }
        public long GuardFrames { get; private set; }
        /// <summary>Physics layer mask the collision sphere is cast against: everything except the Car layer.</summary>
        public int ObstacleMask => _mask;

        CameraPose _pose;
        Vector3 _boundsCenter, _boundsExtents;
        int _mask = ~0;
        long _lastInputFrame = -1;
        Vector3 _prevPos;
        bool _hasPrev;

        void Awake()
        {
            if (Cam == null) Cam = GetComponent<Camera>();
            if (Solver == null) Configure(CameraSettingsLoader.LoadDefaultLocations().Settings);
        }

        /// <summary>Takes the settings (defaults + user file, already validated by <see cref="CameraSettingsLoader"/>). Resets the camera.</summary>
        public void Configure(CameraSettings settings)
        {
            if (Solver == null) Solver = new CameraSolver(settings);
            else Solver.Configure(settings);
            int car = VehiclePhysicsAdapter.CarLayer;
            _mask = car >= 0 ? ~(1 << car) : ~0;
        }

        /// <summary>The whole wiring: follow this car. Finds its Rigidbody (speed), InputController (camera-next, free-look) and renderer bounds.</summary>
        public void Attach(Transform target)
        {
            if (Cam == null) Cam = GetComponent<Camera>();
            if (Solver == null) Configure(CameraSettingsLoader.LoadDefaultLocations().Settings);
            Target = target;
            TargetBody = target != null ? target.GetComponentInParent<Rigidbody>() : null;
            TargetInput = target != null ? target.GetComponentInParent<InputController>() : null;
            _lastInputFrame = -1;
            _hasPrev = false;
            if (target != null) ComputeBounds(target, out _boundsCenter, out _boundsExtents);
            Solver.Reset();
        }

        public void SetProfile(CameraProfileKind kind) { Solver?.SetProfile(kind); }

        public void NextProfile() { if (Solver != null) Solver.SetProfile(Solver.Next()); }

        /// <summary>Local-space bounds of all renderers under 'root' (8 corners of each renderer's local bounds), computed once.</summary>
        public static void ComputeBounds(Transform root, out Vector3 center, out Vector3 extents)
        {
            Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), max = -min;
            bool any = false;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                Matrix4x4 m = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                Bounds b = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 w = m.MultiplyPoint3x4(c);
                    min = Vector3.Min(min, w); max = Vector3.Max(max, w); any = true;
                }
            }
            if (!any) { center = Vector3.zero; extents = Vector3.zero; return; }
            center = (min + max) * 0.5f; extents = (max - min) * 0.5f;
        }

        // ------------------------------------------------------------------ obstacles (sphere cast against the world, not the car)

        public float FreeDistance(Vector3 origin, Vector3 direction, float maxDistance, float radius)
        {
            if (UPhysics.SphereCast(origin, radius, direction, out RaycastHit hit, maxDistance, _mask, QueryTriggerInteraction.Ignore)) return hit.distance;
            return maxDistance;
        }

        // ------------------------------------------------------------------ ticks

        void LateUpdate() { if (Timing == TimingMode.LateUpdate) Tick(Time.deltaTime); }
        void Update() { if (Timing == TimingMode.Update) Tick(Time.deltaTime); }
        void FixedUpdate() { if (Timing == TimingMode.FixedUpdate) Tick(Time.fixedDeltaTime); }

        /// <summary>One camera update with the given dt. Public so a test can drive it; the Unity callbacks call it.</summary>
        public void Tick(float dt)
        {
            if (Target == null || Solver == null) return;
            long a0 = MeasureAllocations ? GC.GetTotalMemory(false) : 0L;

            Vector3 pos; Quaternion rot;
            if (Source == PoseSource.RigidbodyPose && TargetBody != null) { pos = TargetBody.position; rot = TargetBody.rotation; }
            else Target.GetPositionAndRotation(out pos, out rot);

            float speed;
            if (TargetBody != null) speed = TargetBody.linearVelocity.magnitude;
            else { speed = _hasPrev && dt > 0f ? (pos - _prevPos).magnitude / dt : 0f; }
            _prevPos = pos; _hasPrev = true;

            float lx = 0f, ly = 0f;
            if (TargetInput != null && TargetInput.Pipeline != null)
            {
                InputFrame f = TargetInput.Pipeline.Last;
                if (f.Frame != _lastInputFrame)
                {
                    _lastInputFrame = f.Frame;
                    if (f.CameraNextPressed) { NextProfile(); ProfileSwitchesFromInput++; }
                }
                lx = f.LookX; ly = f.LookY;
            }
            if (UseLookOverride) { lx = LookOverrideX; ly = LookOverrideY; }

            var target = new CameraTarget { Position = pos, Rotation = rot, Speed = speed, BoundsCenter = _boundsCenter, BoundsExtents = _boundsExtents, HasBounds = _boundsExtents.sqrMagnitude > 0f };
            Solver.Update(dt, in target, lx, ly, this, ref _pose);
            if (Solver.Info.CollisionPull) CollisionPullFrames++;
            if (Solver.Info.PushedOutOfCar) GuardFrames++;

            transform.SetPositionAndRotation(_pose.Position, _pose.Rotation);
            if (Cam != null) Cam.fieldOfView = _pose.Fov;
            Ticks++;
            if (MeasureAllocations)
            {
                long used = GC.GetTotalMemory(false) - a0;
                AllocatedBytes += used;
                if (used > MaxAllocatedBytesInTick) MaxAllocatedBytesInTick = used;
            }
        }
    }
}
