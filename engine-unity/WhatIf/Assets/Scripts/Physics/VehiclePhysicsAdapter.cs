using System;
using System.Diagnostics;
using NightRacer.Physics;
using UnityEngine;
using Debug = UnityEngine.Debug;   // System.Diagnostics also has a Debug
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>Counters of the adapter. Plain fields so tests and reports read them directly; arrays are allocated once.</summary>
    public sealed class AdapterStats
    {
        public long FixedSteps;
        /// <summary>Rejected steps indexed by (int)PhysicsStatus (values 10..21 are rejections).</summary>
        public readonly int[] RejectedByStatus = new int[32];
        public long RejectedSteps;
        public long DriverInputSanitized;
        public int AutoResets;
        public bool Faulted;
        public long FaultedSteps;
        public long ZeroedAirborneWheelForces;
        public long StepsWithoutAnyContact;
        public int Teleports;
        /// <summary>Largest number of fixed steps executed in a single rendered frame (catch-up).</summary>
        public int MaxStepsPerFrame;
        /// <summary>Managed bytes allocated by the adapter + plugin inside FixedUpdate (GC.GetTotalMemory delta with the GC disabled, only when MeasureAllocations is on), summed over all steps.</summary>
        public long AllocatedBytesInStep;
        public long LastStepAllocatedBytes;
        /// <summary>RG-022: managed exceptions thrown by the plugin's Step (each also counts as a rejected step) and by Reset (auto-reset / teleport).</summary>
        public long StepExceptions, ResetExceptions;
        /// <summary>Type and message of the last plugin exception, or "" (set on the fault path only).</summary>
        public string LastPluginException = "";

        /// <summary>RG-028 in-engine CPU cost: Stopwatch ticks of plugin.Step alone (<see cref="PluginStepTicks"/>, calls, max, and the first <see cref="SampleCapacity"/> calls for percentiles)
        /// and of the whole adapter FixedUpdate (contacts, validation, plugin, force application). Two timestamp reads per step, no allocation.</summary>
        public long PluginStepCalls, PluginStepTicks, PluginStepMaxTicks, AdapterStepTicks, AdapterStepMaxTicks;
        public const int SampleCapacity = 16384;
        public readonly long[] PluginStepSamples = new long[SampleCapacity];

        /// <summary>Plugin Step time in microseconds at the given percentiles (0..100) over the recorded samples (allocates; report time only). Empty when nothing was recorded.</summary>
        public double[] PluginStepMicroseconds(params double[] percentiles)
        {
            int n = (int)Math.Min(PluginStepCalls, SampleCapacity);
            var r = new double[percentiles.Length];
            if (n == 0) return r;
            var copy = new long[n];
            Array.Copy(PluginStepSamples, copy, n);
            Array.Sort(copy);
            for (int i = 0; i < r.Length; i++)
            {
                int rank = Math.Max(0, Math.Min(n - 1, (int)Math.Ceiling(percentiles[i] / 100.0 * n) - 1));
                r[i] = copy[rank] * 1e6 / Stopwatch.Frequency;
            }
            return r;
        }

        public double TicksToMicroseconds(long ticks) { return ticks * 1e6 / Stopwatch.Frequency; }
    }

    /// <summary>Per-step snapshot handed to <see cref="VehiclePhysicsAdapter.StepObserver"/>. One instance is reused: read it synchronously.</summary>
    public sealed class StepInfo
    {
        public long Step;
        public double SimTimeS;
        public float Dt;
        public PhysicsStatus Status;
        /// <summary>True when the plugin output was accepted and applied.</summary>
        public bool PluginForcesApplied;
        public bool Faulted;
        public DriverInput Input;
        public VehicleState State;
        public Vector3 LinearVelocityWorld, AngularVelocityWorld, CenterOfMassWorld;
        public Quaternion Rotation;
        public Vector3 Position;
        public WheelContact[] Contacts;
        public WheelForce[] WheelForces;     // after the no-contact policy
        public Vector3[] WorldPoints;        // application points
        public Vector3[] WorldForces;        // forces actually applied to the rigidbody (zero for a rejected step)
        public Vector3 BodyForceWorld, BodyTorqueWorld;
        public int WheelsInContact;
        public long AllocatedBytes;
    }

    /// <summary>
    /// Rigidbody + wheel-contact adapter between Unity physics (PhysX) and a Physics SDK plugin (RG-023, ADR-020/021).
    ///
    /// Authority (SDK spec section 3): this component owns the Rigidbody, collisions, gravity, integration and the wheel contact queries.
    /// The plugin owns suspension load and tyre forces. There is no hidden spring or friction model in this class.
    ///
    /// Per fixed step (FixedUpdate, dt = Time.fixedDeltaTime, always the fixed value, never a variable one):
    ///   1. apply a pending teleport (before anything is sampled; nothing from the previous step is pending in PhysX then)
    ///   2. sample VehicleState from the Rigidbody (body frame, SDK axes = Unity axes, identity conversion)
    ///   3. cast the wheel rays -> WheelContact[] (also the analytic suspension rate from the attachment-point velocity)
    ///   4. sanitize DriverInput, PhysicsValidation.ValidateStepInputs
    ///   5. plugin.Step
    ///   6. PhysicsValidation.ValidateOutput
    ///   7. no-contact policy: the force of a wheel that is not in contact is set to zero (its point is undefined)
    ///   8. apply: wheel forces with AddForceAtPosition at the contact point, body force at the centre of mass, body torque
    /// A rejected step applies no plugin forces (gravity and collisions still happen), logs the status and counts it.
    /// A managed exception from Step counts as a rejected step (Stats.StepExceptions); one from Reset is counted and logged (RG-022). Initialize and the
    /// first Reset run in <see cref="Configure"/>, whose exceptions go to the caller (the drive then falls back to another plugin). This try/catch is
    /// error reporting, not isolation: a native crash, an endless loop or malicious code inside a plugin is not contained.
    ///
    /// Repeated rejection: after <see cref="ConsecutiveRejectionsPerReset"/> (= ceil(0.1 s / dt)) consecutive rejected steps the plugin is
    /// Reset with the current state; after <see cref="MaxAutoResets"/> such resets without a good step in between the adapter latches
    /// <see cref="Faulted"/>: the plugin is no longer called and no plugin force is applied until <see cref="RequestTeleport"/> (or ClearFault).
    ///
    /// Rigidbody: interpolation = Interpolate (the render rate differs from 50 Hz and the camera follows the transform; the one-step render
    /// latency of 20 ms is accepted; the adapter itself samples rb.position/rotation, never the interpolated transform). Damping = 0 (resistance is
    /// the plugin's job), sleeping off (a parked car must still react to input and plugin forces), continuous dynamic detection from the prefab.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class VehiclePhysicsAdapter : MonoBehaviour
    {
        public const string CarLayerName = "Car";
        public const int MaxAutoResets = 2;
        /// <summary>A contact needs a surface whose normal is at least this close to the ray direction (cosine), so walls are not drivable ground.</summary>
        public const float MinContactNormalCos = 0.2f;

        /// <summary>Scripted or player input. Read at the start of every step.</summary>
        public DriverInput Input;
        /// <summary>When true (default) the force of a wheel that is not in contact is zeroed. See the class comment and the empty-contact test.</summary>
        public bool ZeroForcesWithoutContact = true;
        /// <summary>Measure managed allocation inside each step (GC.GetTotalMemory delta; valid only while the GC is disabled by the test). Off in production.</summary>
        public bool MeasureAllocations;
        /// <summary>Test hook: called at the end of each step. Null in production.</summary>
        public Action<StepInfo> StepObserver;

        public AdapterStats Stats { get; } = new AdapterStats();
        public bool Faulted => Stats.Faulted;
        public int ConsecutiveRejectionsPerReset { get; private set; } = 5;
        public IPhysicsPlugin Plugin => _plugin;
        public VehicleSpec Spec => _spec;
        public PhysicsConfig Config => _config;
        public Rigidbody Body => _rb;
        /// <summary>Last measured suspension length of each wheel (m), for visuals.</summary>
        public float[] SuspensionLengths => _lengths;
        /// <summary>Wheel contacts of the last fixed step (read-only use: includes the per-wheel SurfaceInfo handed to the plugin; RG-036 HUD).</summary>
        public WheelContact[] Contacts => _contacts;

        Rigidbody _rb;
        VehicleSpec _spec;
        IPhysicsPlugin _plugin;
        PhysicsConfig _config;
        bool _ready;
        int _n;
        int _rayMask;
        float[] _maxRay, _lengths;
        Vector3[] _attach;
        WheelContact[] _contacts;
        WheelForce[] _wheelForces;
        Vector3[] _worldPoints, _worldForces;
        VehicleForces _forces;
        VehicleTelemetry _telemetry;
        VehicleState _state;
        readonly StepInfo _info = new StepInfo();
        double _simTimeS;
        int _consecutive, _resetsSinceGood;
        int _lastFrame = -1, _stepsThisFrame;
        bool _teleportPending;
        Vector3 _tpPos, _tpLin, _tpAng;
        Quaternion _tpRot;
        bool _loggedFault;
        readonly int[] _logCounts = new int[32];
        string _pluginName = "";

        public static int CarLayer => LayerMask.NameToLayer(CarLayerName);

        static Vec3 V(Vector3 v) { return new Vec3(v.x, v.y, v.z); }
        static Vector3 U(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        /// <summary>
        /// Applies the VehicleSpec to the Rigidbody (mass, centre of mass, inertia, damping, sleeping, interpolation), puts the body on the Car layer
        /// and initialises the plugin. Call after the hull collider exists (assigning COM/inertia overrides the automatic collider values).
        /// Throws whatever Initialize / Reset throw (ArgumentException when the plugin rejects the spec). Initialize runs inside the handling carrier
        /// (<see cref="PhysicsPluginSource.BeginInitialize"/>): the plugin's handling file is visible to it only during that call.
        /// </summary>
        public void Configure(VehicleSpec spec, IPhysicsPlugin plugin)
        {
            _ready = false;   // a failed Configure (Initialize/Reset threw) leaves the adapter idle, never half-configured
            _rb = GetComponent<Rigidbody>();
            _spec = spec;
            _plugin = plugin;
            _n = spec.Wheels.Length;

            _rb.mass = spec.MassKg;
            _rb.centerOfMass = U(spec.CenterOfMassBody);
            _rb.inertiaTensor = U(spec.InertiaDiagonalKgM2);
            _rb.inertiaTensorRotation = Quaternion.identity;
            _rb.linearDamping = 0f;
            _rb.angularDamping = 0f;
            _rb.sleepThreshold = 0f;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.useGravity = true;

            int carLayer = CarLayer;
            if (carLayer < 0) throw new InvalidOperationException("layer '" + CarLayerName + "' is missing from TagManager");
            foreach (Transform t in GetComponentsInChildren<Transform>(true)) t.gameObject.layer = carLayer;
            _rayMask = ~(1 << carLayer);

            float dt = Time.fixedDeltaTime;
            _config = new PhysicsConfig { FixedDt = dt, Gravity = V(UPhysics.gravity) };
            ConsecutiveRejectionsPerReset = Mathf.Max(1, Mathf.CeilToInt(0.1f / dt - 1e-3f));

            _attach = new Vector3[_n];
            _maxRay = new float[_n];
            _lengths = new float[_n];
            _contacts = new WheelContact[_n];
            _wheelForces = new WheelForce[_n];
            _worldPoints = new Vector3[_n];
            _worldForces = new Vector3[_n];
            for (int i = 0; i < _n; i++)
            {
                WheelSpec w = spec.Wheels[i];
                _attach[i] = U(w.AttachmentBody);
                _maxRay[i] = w.SuspensionRestLengthM + w.SuspensionTravelM + w.RadiusM;
                _lengths[i] = w.SuspensionRestLengthM + w.SuspensionTravelM;
            }
            _info.Contacts = _contacts; _info.WheelForces = _wheelForces; _info.WorldPoints = _worldPoints; _info.WorldForces = _worldForces;

            try { _pluginName = plugin.Info.Name; }
            catch (Exception) { _pluginName = plugin.GetType().FullName; }
            using (PhysicsPluginSource.BeginInitialize(plugin)) plugin.Initialize(_config, spec);
            SampleState();
            plugin.Reset(in _state);
            _simTimeS = 0.0;
            _ready = true;
        }

        /// <summary>
        /// Teleport reset. Executed at the start of the next fixed step, before the state is sampled, so no force from the previous step is pending:
        /// pose and velocity are set, Rigidbody interpolation history is cleared, the plugin is Reset with the new state, fault latch and rejection
        /// counters are cleared and the wheel contacts are queried again for the first step.
        /// </summary>
        public void RequestTeleport(Vector3 position, Quaternion rotation, Vector3 linearVelocityWorld, Vector3 angularVelocityWorld)
        {
            _tpPos = position; _tpRot = rotation; _tpLin = linearVelocityWorld; _tpAng = angularVelocityWorld;
            _teleportPending = true;
        }

        public void ClearFault()
        {
            Stats.Faulted = false;
            _consecutive = 0; _resetsSinceGood = 0; _loggedFault = false;
        }

        void ApplyTeleport()
        {
            _teleportPending = false;
            RigidbodyInterpolation mode = _rb.interpolation;
            _rb.interpolation = RigidbodyInterpolation.None;      // drops the interpolation history
            _rb.position = _tpPos;
            _rb.rotation = _tpRot;
            transform.SetPositionAndRotation(_tpPos, _tpRot);
            _rb.linearVelocity = _tpLin;
            _rb.angularVelocity = _tpAng;
            UPhysics.SyncTransforms();                             // ray casts must see the colliders at the new pose
            _rb.interpolation = mode;
            ClearFault();
            SampleState();
            _simTimeS = 0.0;
            _state.TimeS = 0.0;
            SafeReset();
            Stats.Teleports++;
        }

        void SampleState()
        {
            Vector3 pos = _rb.position;
            Quaternion rot = _rb.rotation;
            Quaternion inv = Quaternion.Inverse(rot);
            _state.PositionWorld = V(pos);
            _state.Orientation = new Quat(rot.x, rot.y, rot.z, rot.w);
            _state.LinearVelocityBody = V(inv * _rb.linearVelocity);
            _state.AngularVelocityBody = V(inv * _rb.angularVelocity);
            _state.TimeS = _simTimeS;
        }

        // Ray from the suspension attachment point straight down in the body frame, length rest + travel + radius. A hit gives the suspension
        // length (distance - radius, clamped to 0..rest+travel). The length rate is analytic: the rate of change of the ray distance to a
        // static surface is -dot(attachment point velocity, ray direction). Moving ground is not supported (static scenery only).
        // Raycast is the default strategy. A sphere cast would follow ramps and kerbs more smoothly; it is not implemented (documented trade-off).
        int QueryContacts(Vector3 pos, Quaternion rot, Quaternion inv)
        {
            Vector3 down = rot * Vector3.down;
            int inContact = 0;
            for (int i = 0; i < _n; i++)
            {
                WheelSpec w = _spec.Wheels[i];
                Vector3 attachW = pos + rot * _attach[i];
                float full = w.SuspensionRestLengthM + w.SuspensionTravelM;
                var c = new WheelContact { Surface = new SurfaceInfo { Kind = SurfaceKind.Asphalt, FrictionScale = 1f, RollingResistance = 0f } };
                bool hitOk = UPhysics.Raycast(attachW, down, out RaycastHit hit, _maxRay[i], _rayMask, QueryTriggerInteraction.Ignore)
                             && Vector3.Dot(hit.normal, -down) >= MinContactNormalCos;
                if (hitOk)
                {
                    float len = Mathf.Clamp(hit.distance - w.RadiusM, 0f, full);
                    c.InContact = true;
                    c.PointBody = V(inv * (hit.point - pos));
                    c.NormalBody = V(inv * hit.normal);
                    c.SuspensionLengthM = len;
                    c.SuspensionVelocityMps = -Vector3.Dot(_rb.GetPointVelocity(attachW), down);
                    if (hit.collider.TryGetComponent(out SurfaceTag tag)) c.Surface = tag.ToSurfaceInfo();   // hook only; the surface mapping is RG-036
                    _worldPoints[i] = hit.point;
                    _lengths[i] = len;
                    inContact++;
                }
                else
                {
                    // defined values without contact: wheel fully extended, point = lowest point of the wheel at full droop, normal = body up
                    c.InContact = false;
                    c.SuspensionLengthM = full;
                    c.SuspensionVelocityMps = 0f;
                    c.NormalBody = V(Vector3.up);
                    Vector3 p = attachW + down * _maxRay[i];
                    c.PointBody = V(inv * (p - pos));
                    _worldPoints[i] = p;
                    _lengths[i] = full;
                }
                _contacts[i] = c;
            }
            return inContact;
        }

        void CountRejected(PhysicsStatus status)
        {
            int k = (int)status;
            Stats.RejectedSteps++;
            Stats.RejectedByStatus[k]++;
            _logCounts[k]++;
            if (_logCounts[k] == 1 || _logCounts[k] % 100 == 0)   // log the first occurrence of each code and then every 100th (not allocation free: fault path only)
                Debug.LogWarning("[NightRacer] physics step rejected: " + status + " (" + _logCounts[k] + " so far, step " + Stats.FixedSteps + ")");
            AfterRejection();
        }

        // A managed exception from Step: a rejected step without a PhysicsStatus code (SDK v1 has none for it; no SDK change in RG-022).
        void CountStepException(Exception e)
        {
            Stats.RejectedSteps++;
            Stats.StepExceptions++;
            Stats.LastPluginException = e.GetType().Name + ": " + e.Message;
            if (Stats.StepExceptions == 1 || Stats.StepExceptions % 100 == 0)
                Debug.LogError("[NightRacer] plugin '" + _pluginName + "' Step threw " + Stats.LastPluginException + " (" + Stats.StepExceptions + " so far, step " + Stats.FixedSteps + "); counted as a rejected step");
            AfterRejection();
        }

        void SafeReset()
        {
            try { _plugin.Reset(in _state); }
            catch (Exception e)
            {
                Stats.ResetExceptions++;
                Stats.LastPluginException = e.GetType().Name + ": " + e.Message;
                if (Stats.ResetExceptions == 1 || Stats.ResetExceptions % 100 == 0)
                    Debug.LogError("[NightRacer] plugin '" + _pluginName + "' Reset threw " + Stats.LastPluginException + " (" + Stats.ResetExceptions + " so far)");
            }
        }

        void AfterRejection()
        {
            _consecutive++;
            int n = ConsecutiveRejectionsPerReset;
            if (_consecutive >= n * (MaxAutoResets + 1))
            {
                if (!Stats.Faulted) Debug.LogError("[NightRacer] plugin '" + _pluginName + "' faulted after " + _consecutive + " consecutive rejected steps; plugin forces are off until a teleport reset");
                Stats.Faulted = true;
            }
            else if (_consecutive % n == 0)
            {
                Stats.AutoResets++;
                _resetsSinceGood++;
                if (_state.PositionWorld.IsFinite && _state.Orientation.IsFinite && _state.LinearVelocityBody.IsFinite && _state.AngularVelocityBody.IsFinite)
                    SafeReset();
            }
        }

        void FixedUpdate()
        {
            if (!_ready) return;
            long fixedUpdateStart = Stopwatch.GetTimestamp();   // RG-028 CPU measurement
            long alloc0 = MeasureAllocations ? GC.GetTotalMemory(false) : 0L;
            float dt = Time.fixedDeltaTime;
            if (Time.frameCount != _lastFrame) { _lastFrame = Time.frameCount; _stepsThisFrame = 0; }
            if (++_stepsThisFrame > Stats.MaxStepsPerFrame) Stats.MaxStepsPerFrame = _stepsThisFrame;

            if (_teleportPending) ApplyTeleport();

            Vector3 pos = _rb.position;
            Quaternion rot = _rb.rotation;
            Quaternion inv = Quaternion.Inverse(rot);
            SampleState();
            int inContact = QueryContacts(pos, rot, inv);
            if (inContact == 0) Stats.StepsWithoutAnyContact++;

            DriverInput input = Input;
            if (PhysicsValidation.SanitizeDriverInput(ref input) != PhysicsStatus.Ok) Stats.DriverInputSanitized++;

            PhysicsStatus status = PhysicsValidation.ValidateStepInputs(dt, in _state, _contacts, _n);
            bool apply = false;
            if (PhysicsValidation.IsRejected(status)) CountRejected(status);
            else if (Stats.Faulted) { Stats.FaultedSteps++; status = PhysicsStatus.Ok; }
            else
            {
                _forces = default;
                _telemetry = default;
                bool threw = false;
                long stepStart = Stopwatch.GetTimestamp();
                try { _plugin.Step(dt, in input, in _state, _contacts, ref _forces, _wheelForces, ref _telemetry); }
                catch (Exception e) { threw = true; CountStepException(e); }   // no cost on the normal path (no allocation)
                long stepTicks = Stopwatch.GetTimestamp() - stepStart;
                if (Stats.PluginStepCalls < AdapterStats.SampleCapacity) Stats.PluginStepSamples[(int)Stats.PluginStepCalls] = stepTicks;
                Stats.PluginStepCalls++;
                Stats.PluginStepTicks += stepTicks;
                if (stepTicks > Stats.PluginStepMaxTicks) Stats.PluginStepMaxTicks = stepTicks;
                if (!threw)
                {
                    status = PhysicsValidation.ValidateOutput(in _forces, _wheelForces, _config.MaxForceN, _config.MaxTorqueNm);
                    if (PhysicsValidation.IsRejected(status)) CountRejected(status);
                    else
                    {
                        apply = true;
                        _consecutive = 0;
                        _resetsSinceGood = 0;
                    }
                }
            }

            Vector3 bodyForceW = Vector3.zero, bodyTorqueW = Vector3.zero;
            for (int i = 0; i < _n; i++) _worldForces[i] = Vector3.zero;
            if (apply)
            {
                for (int i = 0; i < _n; i++)
                {
                    if (ZeroForcesWithoutContact && !_contacts[i].InContact)
                    {
                        if (_wheelForces[i].ForceBody.X != 0f || _wheelForces[i].ForceBody.Y != 0f || _wheelForces[i].ForceBody.Z != 0f) Stats.ZeroedAirborneWheelForces++;
                        _wheelForces[i].ForceBody = default;
                    }
                    Vector3 fw = rot * U(_wheelForces[i].ForceBody);
                    _worldForces[i] = fw;
                    _rb.AddForceAtPosition(fw, _worldPoints[i], ForceMode.Force);
                }
                bodyForceW = rot * U(_forces.ForceBody);
                bodyTorqueW = rot * U(_forces.TorqueBody);
                _rb.AddForce(bodyForceW, ForceMode.Force);      // at the centre of mass
                _rb.AddTorque(bodyTorqueW, ForceMode.Force);
            }
            else
            {
                for (int i = 0; i < _n; i++) _wheelForces[i] = default;
            }

            _simTimeS += dt;
            Stats.FixedSteps++;
            long allocated = MeasureAllocations ? GC.GetTotalMemory(false) - alloc0 : 0L;
            Stats.LastStepAllocatedBytes = allocated;
            Stats.AllocatedBytesInStep += allocated;
            long fixedUpdateTicks = Stopwatch.GetTimestamp() - fixedUpdateStart;
            Stats.AdapterStepTicks += fixedUpdateTicks;
            if (fixedUpdateTicks > Stats.AdapterStepMaxTicks) Stats.AdapterStepMaxTicks = fixedUpdateTicks;

            if (StepObserver != null)
            {
                StepInfo s = _info;
                s.Step = Stats.FixedSteps - 1; s.SimTimeS = _state.TimeS; s.Dt = dt; s.Status = status; s.PluginForcesApplied = apply; s.Faulted = Stats.Faulted;
                s.Input = input; s.State = _state; s.LinearVelocityWorld = _rb.linearVelocity; s.AngularVelocityWorld = _rb.angularVelocity;
                s.CenterOfMassWorld = _rb.worldCenterOfMass; s.Rotation = rot; s.Position = pos;
                s.BodyForceWorld = bodyForceW; s.BodyTorqueWorld = bodyTorqueW; s.WheelsInContact = inContact; s.AllocatedBytes = allocated;
                StepObserver(s);
            }
        }
    }
}
