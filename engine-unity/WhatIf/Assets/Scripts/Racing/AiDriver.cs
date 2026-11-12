using System;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.Racing;
using NightRacer.Racing.Ai;
using UnityEngine;

namespace NightRacer.RacingRuntime
{
    // RG-061: drives the spawned car through VehiclePhysicsAdapter.Input (= DriverInput, the only thing a physics plugin reads) with the library RouteDriver
    // (src/NightRacer.Racing/Ai). It never teleports and never moves the transform; collisions come from the real hull collider. Attached by RaceAiBootstrap
    // (--race-ai) or by a later race / traffic ticket.
    [DefaultExecutionOrder(-40)]   // before the adapter's own FixedUpdate reads Input
    public sealed class AiDriver : MonoBehaviour
    {
        public VehiclePhysicsAdapter Adapter;
        public RaceRoute Route;
        public RouteDriver Driver { get; private set; }
        public Func<Collider, string> Surface;   // optional classifier: "road" | "ground" | ... (the agent host provides one)

        // counters of this attachment
        public int Contacts, NonRoadContacts;
        public string FirstContact = "";
        public double MaxSlipRad;
        public float MaxSpeed;
        public double SimTimeS { get { return Time.fixedTimeAsDouble - _t0; } }

        Rigidbody _rb;
        double _t0, _slip;
        Action<StepInfo> _prevObserver;
        bool _attached;
        public bool Stopped;

        public static DriverConfig ConfigFor(VehicleSpec spec)
        {
            var c = new DriverConfig();
            if (spec == null || spec.Wheels == null) return c;
            double fz = 0, rz = 0; int nf = 0, nr = 0;
            foreach (WheelSpec w in spec.Wheels)
            {
                if (w.Steered) { fz += w.AttachmentBody.Z; nf++; } else { rz += w.AttachmentBody.Z; nr++; }
            }
            if (nf > 0 && nr > 0) c.WheelbaseM = Math.Max(1.5, Math.Abs(fz / nf - rz / nr));
            if (spec.MaxSteerAngleRad > 0.05f) c.MaxSteerRad = spec.MaxSteerAngleRad;
            return c;
        }

        /// <summary>Call right after AddComponent and after setting Adapter / Route (OnEnable runs inside AddComponent, before the fields exist).</summary>
        public void Begin()
        {
            _rb = GetComponent<Rigidbody>();
            if (Adapter == null) Adapter = GetComponent<VehiclePhysicsAdapter>();
            if (Adapter == null || Route == null || _rb == null) { Debug.LogError("[NightRacer] AiDriver: adapter, rigidbody and route are required"); enabled = false; return; }
            Driver = new RouteDriver(Route, ConfigFor(Adapter.Spec));
            _t0 = Time.fixedTimeAsDouble;
            _prevObserver = Adapter.StepObserver;
            Adapter.StepObserver = Observe;
            _attached = true;
            var ctl = GetComponent<NightRacer.Game.InputController>();
            if (ctl != null) ctl.enabled = false;   // a human controller would overwrite Adapter.Input every fixed step
        }

        void OnDisable()
        {
            if (_attached && Adapter != null) { Adapter.StepObserver = _prevObserver; Adapter.Input = default(DriverInput); }
            _attached = false;
        }

        void Observe(StepInfo s)
        {
            if (_prevObserver != null) _prevObserver(s);
            double m = 0;
            if (s.WheelForces != null) foreach (WheelForce w in s.WheelForces) m = Math.Max(m, Math.Abs(w.SlipAngleRad));
            _slip = m;
        }

        void FixedUpdate()
        {
            if (Driver == null || Adapter == null) return;
            if (Stopped) { Adapter.Input = new DriverInput { Brake = 1f }; return; }
            Vector3 f = transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
            f.Normalize();
            Vector3 local = transform.InverseTransformDirection(_rb.linearVelocity);
            double speed = local.z;
            double side = Mathf.Abs(local.z) > 3f ? Math.Atan2(Math.Abs(local.x), Math.Abs(local.z)) : 0.0;
            var st = new CarState
            {
                X = _rb.position.x, Z = _rb.position.z, Hx = f.x, Hz = f.z, Speed = speed,
                YawRate = _rb.angularVelocity.y, SlipRad = Math.Max(_slip, side), TimeS = SimTimeS
            };
            if (st.SlipRad > MaxSlipRad) MaxSlipRad = st.SlipRad;
            if (st.Speed > MaxSpeed) MaxSpeed = (float)st.Speed;
            Adapter.Input = Driver.Step(st, Time.fixedDeltaTime);
        }

        void OnCollisionEnter(Collision c)
        {
            Contacts++;
            string kind = Surface != null ? Surface(c.collider) : "other";
            if (kind != "road")
            {
                NonRoadContacts++;
                if (FirstContact.Length == 0) FirstContact = c.collider.name + " (" + kind + ") at s=" + (Driver != null ? Driver.S.ToString("F0") : "?");
            }
        }
    }
}
