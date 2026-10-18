using System.Globalization;
using System.Text;
using NightRacer.Physics;
using UnityEngine;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-027 measurement for the drive reset (user report 2026-10-18: after R the throttle reacts but the car does not drive; it works again after the
    /// 2nd-4th reset). Read-only: watches <see cref="AdapterStats.Teleports"/> and writes `[reset-diag]` lines to the player log: the pose and the
    /// ground under it at each reset, then a sample every 0.5 s for 4 s (speed, input, gear, rpm, wheels in contact, rigidbody sleeping, rejected steps),
    /// and one `STUCK` line with the per-wheel contacts when the throttle is held but the car stays below 0.5 m/s for 1 s. No allocation between events.
    /// </summary>
    public sealed class ResetDiagnostics : MonoBehaviour
    {
        const float SampleEveryS = 0.5f, WindowS = 4f, StuckSpeed = 0.5f, StuckAfterS = 1f;
        VehiclePhysicsAdapter _ad;
        HudTelemetryTap _tap;
        int _seen;
        float _since = -1f, _nextSample, _stuckFor, _lastSpeed;
        bool _stuckLogged;
        long _rejectedAtReset;

        public static ResetDiagnostics Attach(GameObject car, VehiclePhysicsAdapter adapter)
        {
            var d = car.AddComponent<ResetDiagnostics>();
            d._ad = adapter;
            d._tap = adapter.Plugin as HudTelemetryTap;
            return d;
        }

        static string F(float v) { return v.ToString("F2", CultureInfo.InvariantCulture); }

        string Line()
        {
            Rigidbody rb = _ad.Body;
            WheelContact[] c = _ad.Contacts;
            int touch = 0;
            for (int i = 0; i < c.Length; i++) if (c[i].InContact) touch++;
            DriverInput inp = _ad.Input;
            string gear = _tap != null ? _tap.Telemetry.Gear + " rpm " + F(_tap.Telemetry.EngineRpm) : "n/a";
            return "t " + F(Time.time - _since0) + " speed " + F(rb.linearVelocity.magnitude) + " throttle " + F(inp.Throttle) + " brake " + F(inp.Brake)
                + " gear " + gear + " wheels " + touch + "/" + c.Length + " y " + F(rb.position.y) + " sleeping " + rb.IsSleeping()
                + " rejected+" + (_ad.Stats.RejectedSteps - _rejectedAtReset) + " faulted " + _ad.Faulted;
        }

        float _since0;

        void Update()
        {
            if (_ad == null || _ad.Body == null) return;
            Rigidbody rb = _ad.Body;
            int tp = _ad.Stats.Teleports;
            if (tp != _seen)
            {
                // the first teleport is the spawn placement, later ones are resets (R, checkpoint, auto reset)
                bool spawn = _seen == 0;
                _seen = tp;
                _since = Time.time; _since0 = Time.time; _nextSample = SampleEveryS; _stuckFor = 0f; _stuckLogged = false; _rejectedAtReset = _ad.Stats.RejectedSteps;
                var sb = new StringBuilder(256);
                sb.Append("[reset-diag] ").Append(spawn ? "spawn" : "reset").Append(" #").Append(tp).Append(" at pos ").Append(F(rb.position.x)).Append(' ').Append(F(rb.position.y)).Append(' ').Append(F(rb.position.z))
                  .Append(" yaw ").Append(F(rb.rotation.eulerAngles.y)).Append(" speed before ").Append(F(_lastSpeed));
                if (UPhysics.Raycast(rb.position + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                    sb.Append(" | ground ").Append(hit.collider.name).Append(" at ").Append(F(hit.distance - 2f)).Append(" m, normal.y ").Append(F(hit.normal.y));
                else sb.Append(" | NO GROUND within 4 m below");
                Debug.Log(sb.Append(" | ").Append(Line()).ToString());
            }
            _lastSpeed = rb.linearVelocity.magnitude;
            if (_since < 0f) return;
            float t = Time.time - _since;
            if (t > WindowS) { _since = -1f; return; }
            if (t >= _nextSample) { _nextSample += SampleEveryS; Debug.Log("[reset-diag] " + Line()); }
            if (_stuckLogged) return;
            if (_ad.Input.Throttle > 0.5f && rb.linearVelocity.magnitude < StuckSpeed) _stuckFor += Time.unscaledDeltaTime; else _stuckFor = 0f;
            if (_stuckFor >= StuckAfterS)
            {
                _stuckLogged = true;
                var sb = new StringBuilder(384);
                sb.Append("[reset-diag] STUCK ").Append(F(t)).Append(" s after the reset: throttle held, speed < ").Append(F(StuckSpeed)).Append(" m/s | ").Append(Line());
                WheelContact[] c = _ad.Contacts;
                for (int i = 0; i < c.Length; i++)
                    sb.Append(" | w").Append(i).Append(c[i].InContact ? " contact susp " + F(c[i].SuspensionLengthM) + " n.y " + F(c[i].NormalBody.Y) : " AIR");
                sb.Append(" | rb drag ").Append(F(rb.linearDamping)).Append(" kinematic ").Append(rb.isKinematic).Append(" angVel ").Append(F(rb.angularVelocity.magnitude));
                if (_tap != null) sb.Append(" | slip ratio w0 ").Append(F(_tap.SlipRatio[0])).Append(" throttleApplied ").Append(F(_tap.Telemetry.ThrottleApplied)).Append(" brakeApplied ").Append(F(_tap.Telemetry.BrakeApplied));
                Debug.LogWarning(sb.ToString());
            }
        }
    }
}
