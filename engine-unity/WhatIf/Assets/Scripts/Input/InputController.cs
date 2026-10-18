using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// Unity wrapper of <see cref="InputPipeline"/> (RG-031): Update polls and processes with the real frame dt, FixedUpdate hands one DriverInput to the
    /// <see cref="VehiclePhysicsAdapter"/>. Runs before the adapter in FixedUpdate (execution order -100), so the shift press consumed in this step is the
    /// one the adapter reads in the same step.
    /// The reset action calls RequestTeleport to the pose set in <see cref="SetResetPose"/>; the real spawn/reset logic is RG-036.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class InputController : MonoBehaviour
    {
        public VehiclePhysicsAdapter Adapter;
        public InputPipeline Pipeline;
        // RG-034 begin: the nitro of the drive loops. Null = no nitro (tests and automated modes); set by the drive modes via NitroDrive.For(plugin).
        public NitroDrive Nitro;
        // RG-034 end
        /// <summary>Number of reset presses that were turned into a teleport request.</summary>
        public int ResetsRequested { get; private set; }

        Vector3 _resetPos;
        Quaternion _resetRot = Quaternion.identity;
        bool _hasResetPose;

        public void Init(VehiclePhysicsAdapter adapter, InputPipeline pipeline)
        {
            Adapter = adapter;
            Pipeline = pipeline;
        }

        public void SetResetPose(Vector3 position, Quaternion rotation)
        {
            _resetPos = position; _resetRot = rotation; _hasResetPose = true;
        }

        void Update()
        {
            if (Pipeline == null) return;
            Pipeline.Update(Time.deltaTime);
            if (Pipeline.Last.ResetPressed && Adapter != null && _hasResetPose)
            {
                Adapter.RequestTeleport(_resetPos, _resetRot, Vector3.zero, Vector3.zero);
                Pipeline.ResetState();
                ResetsRequested++;
            }
        }

        void FixedUpdate()
        {
            if (Pipeline == null || Adapter == null) return;
            DriverInput input = default;
            Pipeline.FixedStep(ref input);
            // RG-034 begin: meter tick + Boost request (0 unless the plugin supports boost and the meter allows it)
            if (Nitro != null) Nitro.Step(Pipeline.Last.Nitro, Time.fixedDeltaTime, ref input);
            // RG-034 end
            Adapter.Input = input;
        }
    }
}
