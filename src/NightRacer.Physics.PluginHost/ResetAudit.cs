using System;
using System.Collections.Generic;
using System.Globalization;

namespace NightRacer.Physics.PluginHost
{
    /// <summary>
    /// RG-027 test aid, engine-free: a pass-through decorator that records the order of the plugin calls (Step / Reset) so a scripted drive reset can be
    /// checked without a human. It changes nothing the plugin sees or writes and allocates only when it is created (it is used with
    /// `--reset-after` only; the normal drive path has no decorator and stays at 0 B per step).
    /// </summary>
    public sealed class ResetAuditPlugin : IPhysicsPlugin
    {
        readonly IPhysicsPlugin _inner;

        public ResetAuditPlugin(IPhysicsPlugin inner) { _inner = inner ?? throw new ArgumentNullException(nameof(inner)); }

        public IPhysicsPlugin Inner => _inner;
        public PhysicsPluginInfo Info => _inner.Info;

        /// <summary>Calls seen so far.</summary>
        public long Steps, Resets;
        /// <summary>The Reset that belongs to the last <see cref="MarkRequested"/>: step count when it arrived, and the state it received.</summary>
        public long StepsAtResetCall = -1;
        public VehicleState StateAtReset;
        public bool ResetSeenAfterRequest;
        /// <summary>The first Step after a Reset: baseline = after the Configure reset (start of the run), after = after the scripted one.</summary>
        public bool HasBaseline, HasAfter;
        public VehicleTelemetry BaselineTelemetry, AfterTelemetry, BeforeTelemetry;
        /// <summary>Driver throttle/brake of the baseline step and of the first step after the scripted reset (the gearbox comparison is strict only when they match).</summary>
        public float BaselineThrottle, BaselineBrake, AfterThrottle, AfterBrake;
        public double BaselineTimeS, AfterTimeS;
        public float Dt;

        VehicleTelemetry _lastTelemetry;
        long _stepsAtRequest = -1, _resetsAtRequest = -1;
        bool _awaitFirstStep, _afterRequest;

        /// <summary>Call right before the reset is requested from the game (the adapter applies it at the start of the next fixed step).</summary>
        public void MarkRequested()
        {
            _stepsAtRequest = Steps; _resetsAtRequest = Resets;
            BeforeTelemetry = _lastTelemetry;
            ResetSeenAfterRequest = false; HasAfter = false;
            _afterRequest = true;
        }

        public long StepsAtRequest => _stepsAtRequest;
        public long ResetsSinceRequest => Resets - _resetsAtRequest;

        public void Initialize(PhysicsConfig config, VehicleSpec spec) { _inner.Initialize(config, spec); }

        public void Reset(in VehicleState initial)
        {
            _inner.Reset(in initial);
            Resets++;
            _awaitFirstStep = true;
            if (_afterRequest && !ResetSeenAfterRequest) { ResetSeenAfterRequest = true; StepsAtResetCall = Steps; StateAtReset = initial; }
        }

        public void Step(float dt, in DriverInput input, in VehicleState state, ReadOnlySpan<WheelContact> contacts,
                         ref VehicleForces forces, Span<WheelForce> wheelForces, ref VehicleTelemetry telemetry)
        {
            _inner.Step(dt, in input, in state, contacts, ref forces, wheelForces, ref telemetry);
            Steps++;
            Dt = dt;
            _lastTelemetry = telemetry;
            if (!_awaitFirstStep) return;
            _awaitFirstStep = false;
            if (_afterRequest) { AfterTelemetry = telemetry; AfterTimeS = state.TimeS; AfterThrottle = input.Throttle; AfterBrake = input.Brake; HasAfter = true; }
            else if (!HasBaseline) { BaselineTelemetry = telemetry; BaselineTimeS = state.TimeS; BaselineThrottle = input.Throttle; BaselineBrake = input.Brake; HasBaseline = true; }
        }
    }

    /// <summary>One line of a <see cref="ResetInvariants"/> result.</summary>
    public readonly struct ResetCheck
    {
        public readonly string Name; public readonly bool Pass; public readonly string Detail;
        public ResetCheck(string name, bool pass, string detail) { Name = name; Pass = pass; Detail = detail; }
    }

    /// <summary>Counters of the game's physics adapter around a scripted reset (plain numbers, so the rule is testable without Unity).</summary>
    public struct AdapterCounters
    {
        public int Teleports, AutoResets;
        public long RejectedSteps, StepExceptions, ResetExceptions;
        public bool Faulted;
    }

    /// <summary>
    /// The RG-027 drive-reset rule as a pure function: after a requested reset (a) no plugin Step ran between the request and the plugin Reset,
    /// (b) the plugin was Reset exactly once, with zero velocity and zero simulation time, (c) the adapter applied one teleport, the fault latch is
    /// clear and no step was rejected and no exception thrown around it, (d) the first Step after the reset starts from the same gearbox state as
    /// the first Step of the run (gear equal, RPM within 10 % + 50 rpm; compared only when the plugin reports a gearbox) and from simulation time
    /// of about zero (the state time at the start of the step, at most two steps).
    /// </summary>
    public static class ResetInvariants
    {
        public static List<ResetCheck> Evaluate(ResetAuditPlugin audit, AdapterCounters before, AdapterCounters after, bool hasGearbox)
        {
            var r = new List<ResetCheck>();
            string F(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
            r.Add(new ResetCheck("reset: the plugin was Reset once for the request", audit.ResetsSinceRequest == 1, "resets since request " + audit.ResetsSinceRequest));
            r.Add(new ResetCheck("reset: no plugin Step between the request and the Reset", audit.ResetSeenAfterRequest && audit.StepsAtResetCall == audit.StepsAtRequest,
                "steps at request " + audit.StepsAtRequest + ", at Reset " + audit.StepsAtResetCall));
            VehicleState s = audit.StateAtReset;
            double speed = Math.Sqrt((double)s.LinearVelocityBody.X * s.LinearVelocityBody.X + (double)s.LinearVelocityBody.Y * s.LinearVelocityBody.Y + (double)s.LinearVelocityBody.Z * s.LinearVelocityBody.Z);
            double spin = Math.Sqrt((double)s.AngularVelocityBody.X * s.AngularVelocityBody.X + (double)s.AngularVelocityBody.Y * s.AngularVelocityBody.Y + (double)s.AngularVelocityBody.Z * s.AngularVelocityBody.Z);
            r.Add(new ResetCheck("reset: zero velocity and zero simulation time at the Reset", speed == 0.0 && spin == 0.0 && s.TimeS == 0.0,
                "speed " + F(speed) + " m/s, spin " + F(spin) + " rad/s, time " + F(s.TimeS) + " s"));
            r.Add(new ResetCheck("reset: one teleport applied, fault latch clear", after.Teleports == before.Teleports + 1 && !after.Faulted,
                "teleports " + before.Teleports + " -> " + after.Teleports + ", faulted " + after.Faulted));
            long rej = after.RejectedSteps - before.RejectedSteps, se = after.StepExceptions - before.StepExceptions, re = after.ResetExceptions - before.ResetExceptions;
            r.Add(new ResetCheck("reset: no rejected step and no exception around it", rej == 0 && se == 0 && re == 0 && after.AutoResets == before.AutoResets,
                "rejected +" + rej + ", step exceptions +" + se + ", reset exceptions +" + re + ", auto resets +" + (after.AutoResets - before.AutoResets)));
            bool first = audit.HasAfter && audit.AfterTimeS >= 0.0 && audit.AfterTimeS <= 2.0 * Math.Max(audit.Dt, 1e-6f);   // the adapter hands the time at the START of the step: 0 for the first one
            r.Add(new ResetCheck("reset: the first Step after it restarts the simulation time (not the old run time)", first, "has step " + audit.HasAfter + ", time " + F(audit.AfterTimeS) + " s, dt " + F(audit.Dt) + " s"));
            if (hasGearbox)
            {
                VehicleTelemetry b = audit.BaselineTelemetry, a = audit.AfterTelemetry;
                VehicleTelemetry p = audit.BeforeTelemetry;
                bool same = Math.Abs(audit.AfterThrottle - audit.BaselineThrottle) < 0.05f && Math.Abs(audit.AfterBrake - audit.BaselineBrake) < 0.05f;
                // identical driver input in both first steps: strict (gear equal, RPM within 10 % + 50 rpm); otherwise only 'back at neutral or first gear'
                bool ok = audit.HasBaseline && audit.HasAfter && (same ? a.Gear == b.Gear && Math.Abs(a.EngineRpm - b.EngineRpm) <= 0.1 * Math.Abs(b.EngineRpm) + 50.0 : a.Gear >= 0 && a.Gear <= 1);
                r.Add(new ResetCheck("reset: gear and RPM are back at the start-of-run state", ok,
                    "before reset gear " + p.Gear + " rpm " + F(p.EngineRpm) + "; first step of the run gear " + b.Gear + " rpm " + F(b.EngineRpm) + "; after reset gear " + a.Gear + " rpm " + F(a.EngineRpm)
                    + (same ? " (strict: same driver input)" : " (driver input differed: throttle " + F(audit.BaselineThrottle) + " -> " + F(audit.AfterThrottle) + ", gear 0..1 check only)")));
            }
            return r;
        }
    }
}
