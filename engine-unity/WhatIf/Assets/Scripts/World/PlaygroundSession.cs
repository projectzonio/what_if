using System;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// Spawn, checkpoint and reset rules of the playground (RG-036), one component per car.
    ///  - Autospawn is done by the creator (PlaygroundGame) at Marker_Spawn; this component then tracks the checkpoint gates (touching a gate within
    ///    <see cref="GateRadius"/> sets it as the last checkpoint and moves the manual-reset pose of the <see cref="InputController"/> there).
    ///  - Manual reset (R / pad Back) is the InputController's job: it teleports to the pose set here (last checkpoint, else the spawn).
    ///  - Auto reset: below the world (y &lt; -5 m, or a non-finite position) at once, or upside down (up vector below the horizon) for more than
    ///    <see cref="UpsideDownLimitS"/> seconds. It teleports to the same pose with zero velocity through <see cref="VehiclePhysicsAdapter.RequestTeleport"/>.
    /// A lap is counted when all gates were touched in order and the start/finish gate is touched again.
    /// </summary>
    public sealed class PlaygroundSession : MonoBehaviour
    {
        public const float UpsideDownLimitS = 3f;
        public const float GateRadius = 8f, GateHeight = 3f;
        public const float ResetCooldownS = 0.3f;

        public VehiclePhysicsAdapter Adapter;
        public InputController Controller;
        public PlaygroundSpec Spec;
        public float StaticY;

        /// <summary>Index into Spec.Checkpoints of the gate touched last; -1 = none (spawn).</summary>
        public int LastCheckpoint { get; private set; } = -1;
        public int GateTouches, FallResets, RollResets, Laps;
        public string LastAutoReason = "";
        /// <summary>How long the car had been upside down when the last automatic reset fired (0 for a fall).</summary>
        public float LastUpsideDownS;
        public float BestLapS = -1f, LastLapS = -1f;
        public float LapNowS => _running ? Time.time - _lapT0 : 0f;
        public Action<string> OnAutoReset;

        bool[] _inside;
        bool _insideFinish;
        int _nextGate;
        float _lapT0, _cooldown, _upsideDown;
        bool _running;

        public void Init(VehiclePhysicsAdapter adapter, InputController controller, PlaygroundSpec spec, float staticY)
        {
            Adapter = adapter; Controller = controller; Spec = spec; StaticY = staticY;
            _inside = new bool[spec.Checkpoints.Count];
            ApplyResetPose();
        }

        /// <summary>Pose of the last checkpoint (or the spawn) with the car origin at its static ride height.</summary>
        public void ResetPose(out Vector3 pos, out Quaternion rot)
        {
            if (LastCheckpoint >= 0) PlaygroundSpec.Pose(Spec.Checkpoints[LastCheckpoint], StaticY, out pos, out rot);
            else PlaygroundSpec.Pose(Spec.Marker("Marker_Spawn"), StaticY, out pos, out rot);
        }

        void ApplyResetPose()
        {
            if (Controller == null) return;
            ResetPose(out Vector3 pos, out Quaternion rot);
            Controller.SetResetPose(pos, rot);
        }

        static bool Finite(Vector3 v) { return float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z); }

        void FixedUpdate()
        {
            if (Adapter == null || Adapter.Body == null) return;
            float dt = Time.fixedDeltaTime;
            if (!_running) { _running = true; _lapT0 = Time.time; }
            _cooldown -= dt;
            Rigidbody rb = Adapter.Body;
            Vector3 p = rb.position;
            CheckGates(p);
            if (_cooldown > 0f) return;
            if (!Finite(p) || p.y < PlaygroundSpec.FallResetY) { AutoReset("fall"); return; }
            bool upsideDown = (rb.rotation * Vector3.up).y < 0f;
            _upsideDown = upsideDown ? _upsideDown + dt : 0f;
            if (_upsideDown > UpsideDownLimitS) AutoReset("roll");
        }

        void CheckGates(Vector3 p)
        {
            for (int i = 0; i < Spec.Checkpoints.Count; i++)
            {
                bool near = Near(p, Spec.Checkpoints[i].Position);
                if (near && !_inside[i])
                {
                    GateTouches++;
                    LastCheckpoint = i;
                    ApplyResetPose();
                    if (i == _nextGate) _nextGate++;
                }
                _inside[i] = near;
            }
            bool nearFinish = Near(p, Spec.StartFinish.Position);
            if (nearFinish && !_insideFinish)
            {
                if (_nextGate >= Spec.Checkpoints.Count)
                {
                    float t = Time.time - _lapT0;
                    Laps++;
                    LastLapS = t;
                    if (BestLapS < 0f || t < BestLapS) BestLapS = t;
                }
                _nextGate = 0;            // touching start/finish restarts the gate sequence and the lap clock; the spawn is the reset pose again
                _lapT0 = Time.time;
                LastCheckpoint = -1;
                ApplyResetPose();
            }
            _insideFinish = nearFinish;
        }

        static bool Near(Vector3 p, Vector3 gate)
        {
            float dx = p.x - gate.x, dz = p.z - gate.z;
            return dx * dx + dz * dz <= GateRadius * GateRadius && Mathf.Abs(p.y - gate.y) <= GateHeight;
        }

        void AutoReset(string reason)
        {
            ResetPose(out Vector3 pos, out Quaternion rot);
            Adapter.RequestTeleport(pos, rot, Vector3.zero, Vector3.zero);
            if (Controller != null && Controller.Pipeline != null) Controller.Pipeline.ResetState();
            if (reason == "fall") FallResets++; else RollResets++;
            LastAutoReason = reason;
            LastUpsideDownS = _upsideDown;
            _cooldown = ResetCooldownS;
            _upsideDown = 0f;
            OnAutoReset?.Invoke(reason);
        }
    }
}
