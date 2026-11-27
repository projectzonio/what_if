using System;
using System.Collections.Generic;
using System.Globalization;
using NightRacer.Physics;
using NightRacer.Physics.PluginHost;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-027 test aid for the drive reset (`--reset-after &lt;sim seconds&gt;`): requests the same teleport as the R key (zero velocity, adapter applies it at the
    /// start of the next fixed step) and checks the reset invariants of <see cref="ResetInvariants"/> through a <see cref="ResetAuditPlugin"/> that sits
    /// between the adapter and the plugin. Not created without the argument, so the normal drive path has no decorator and no extra per-step work.
    /// </summary>
    public sealed class ScriptedReset : MonoBehaviour
    {
        public const string Argument = "--reset-after";
        /// <summary>Fixed steps run after the reset before the checks are taken (the first post-reset Step is then certainly recorded).</summary>
        const int SettleSteps = 25;

        public VehiclePhysicsAdapter Adapter;
        public ResetAuditPlugin Audit;
        public Func<KeyValuePair<Vector3, Quaternion>> Pose;
        public float AfterSimS;
        public bool HasGearbox;

        public bool Requested { get; private set; }
        public bool Done { get; private set; }
        public List<ResetCheck> Checks { get; private set; } = new List<ResetCheck>();
        public float RequestedAtSimS { get; private set; }
        public Vector3 DistanceFromPose { get; private set; }

        AdapterCounters _before;
        long _requestStep;

        /// <summary>Seconds from `--reset-after`, or 0 when absent / invalid.</summary>
        public static float SecondsFromCommandLine()
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
                if (a[i] == Argument && float.TryParse(a[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float s) && s > 0f) return s;
            return 0f;
        }

        /// <summary>Wraps the plugin in the audit decorator when `--reset-after` is given; <paramref name="audit"/> is null otherwise.</summary>
        public static IPhysicsPlugin WrapIfRequested(IPhysicsPlugin plugin, out ResetAuditPlugin audit)
        {
            audit = null;
            if (SecondsFromCommandLine() <= 0f) return plugin;
            audit = new ResetAuditPlugin(plugin);
            return audit;
        }

        /// <summary>Adds the component to the car when `--reset-after` is given and the audit exists; returns it or null.</summary>
        public static ScriptedReset Attach(GameObject car, VehiclePhysicsAdapter adapter, ResetAuditPlugin audit, Func<KeyValuePair<Vector3, Quaternion>> pose)
        {
            float s = SecondsFromCommandLine();
            if (s <= 0f || audit == null) return null;
            var r = car.AddComponent<ScriptedReset>();
            r.Adapter = adapter; r.Audit = audit; r.Pose = pose; r.AfterSimS = s;
            r.HasGearbox = (audit.Info.Provides & PhysicsCapabilities.GearboxTelemetry) != 0;
            return r;
        }

        static AdapterCounters Counters(VehiclePhysicsAdapter a)
        {
            AdapterStats s = a.Stats;
            return new AdapterCounters { Teleports = s.Teleports, AutoResets = s.AutoResets, RejectedSteps = s.RejectedSteps, StepExceptions = s.StepExceptions, ResetExceptions = s.ResetExceptions, Faulted = s.Faulted };
        }

        void Update()
        {
            if (Done || Adapter == null) return;
            long steps = Adapter.Stats.FixedSteps;
            if (!Requested)
            {
                if (steps * (double)Time.fixedDeltaTime < AfterSimS) return;
                _before = Counters(Adapter);
                _requestStep = steps;
                RequestedAtSimS = (float)(steps * (double)Time.fixedDeltaTime);
                KeyValuePair<Vector3, Quaternion> p = Pose();
                Audit.MarkRequested();
                Adapter.RequestTeleport(p.Key, p.Value, Vector3.zero, Vector3.zero);   // the same call the R key makes (InputController)
                Requested = true;
                Debug.Log("[NightRacer] scripted reset requested after " + RequestedAtSimS.ToString("F2", CultureInfo.InvariantCulture) + " s of simulation (step " + steps + ")");
                return;
            }
            if (steps < _requestStep + SettleSteps) return;
            Checks = ResetInvariants.Evaluate(Audit, _before, Counters(Adapter), HasGearbox);
            DistanceFromPose = Adapter.Body.position - Pose().Key;
            Done = true;
            foreach (ResetCheck c in Checks) Debug.Log("[NightRacer] " + (c.Pass ? "PASS " : "FAIL ") + c.Name + " (" + c.Detail + ")");
        }

        public bool AllPassed
        {
            get { foreach (ResetCheck c in Checks) if (!c.Pass) return false; return Done && Checks.Count > 0; }
        }
    }
}
