using System;

namespace NightRacer.Physics
{
    /// <summary>Reason codes shared by adapter (RG-023) and harness (RG-024). Values >= InvalidDt mean the step is rejected.</summary>
    public enum PhysicsStatus
    {
        Ok = 0,
        /// <summary>Driver input had NaN/Inf or was out of range and was neutralised/clamped; the step still runs.</summary>
        DriverInputSanitized = 1,
        InvalidDt = 10,
        NonFiniteState = 11,
        NonFiniteContact = 12,
        ContactCountMismatch = 13,
        PluginOutputNonFinite = 20,
        PluginOutputOutOfRange = 21,
    }

    public static class PhysicsValidation
    {
        public static bool IsRejected(PhysicsStatus s) => (int)s >= (int)PhysicsStatus.InvalidDt;

        /// <summary>
        /// Non-finite driver fields become 0 (neutral); finite out-of-range fields are clamped. Returns DriverInputSanitized if anything changed.
        /// </summary>
        public static PhysicsStatus SanitizeDriverInput(ref DriverInput input)
        {
            bool changed = false;
            input.Throttle = Fix(input.Throttle, 0f, 1f, ref changed);
            input.Brake = Fix(input.Brake, 0f, 1f, ref changed);
            input.Steer = Fix(input.Steer, -1f, 1f, ref changed);
            input.Handbrake = Fix(input.Handbrake, 0f, 1f, ref changed);
            input.Boost = Fix(input.Boost, 0f, 1f, ref changed);
            return changed ? PhysicsStatus.DriverInputSanitized : PhysicsStatus.Ok;
        }

        /// <summary>
        /// Checks dt, state and contacts. On a rejected status the host must not call the plugin; it applies zero plugin forces for the step,
        /// leaves gravity and collisions to the engine and logs the code.
        /// </summary>
        public static PhysicsStatus ValidateStepInputs(float dt, in VehicleState state, ReadOnlySpan<WheelContact> contacts, int expectedWheels)
        {
            if (!Finite.Is(dt) || dt <= 0f || dt > PhysicsSdk.MaxDt) return PhysicsStatus.InvalidDt;
            if (!state.PositionWorld.IsFinite || !state.Orientation.IsFinite || !state.LinearVelocityBody.IsFinite
                || !state.AngularVelocityBody.IsFinite || double.IsNaN(state.TimeS) || double.IsInfinity(state.TimeS))
                return PhysicsStatus.NonFiniteState;
            if (contacts.Length != expectedWheels) return PhysicsStatus.ContactCountMismatch;
            for (int i = 0; i < contacts.Length; i++)
            {
                ref readonly WheelContact c = ref contacts[i];
                if (!c.PointBody.IsFinite || !c.NormalBody.IsFinite || !Finite.Is(c.SuspensionLengthM) || !Finite.Is(c.SuspensionVelocityMps)
                    || !Finite.Is(c.Surface.FrictionScale) || !Finite.Is(c.Surface.RollingResistance))
                    return PhysicsStatus.NonFiniteContact;
            }
            return PhysicsStatus.Ok;
        }

        /// <summary>
        /// Invalid output = any non-finite value, or a force/torque vector longer than the config limits. On failure the host discards
        /// the whole output (zero plugin forces) and reports the code.
        /// </summary>
        public static PhysicsStatus ValidateOutput(in VehicleForces forces, ReadOnlySpan<WheelForce> wheelForces, float maxForceN, float maxTorqueNm)
        {
            if (!forces.ForceBody.IsFinite || !forces.TorqueBody.IsFinite) return PhysicsStatus.PluginOutputNonFinite;
            for (int i = 0; i < wheelForces.Length; i++)
            {
                ref readonly WheelForce w = ref wheelForces[i];
                if (!w.ForceBody.IsFinite || !Finite.Is(w.SteerAngleRad) || !Finite.Is(w.SpinRateRadS)
                    || !Finite.Is(w.SlipRatio) || !Finite.Is(w.SlipAngleRad))
                    return PhysicsStatus.PluginOutputNonFinite;
            }
            if (forces.ForceBody.Length > maxForceN || forces.TorqueBody.Length > maxTorqueNm) return PhysicsStatus.PluginOutputOutOfRange;
            for (int i = 0; i < wheelForces.Length; i++)
            {
                if (wheelForces[i].ForceBody.Length > maxForceN) return PhysicsStatus.PluginOutputOutOfRange;
            }
            return PhysicsStatus.Ok;
        }

        private static float Fix(float v, float lo, float hi, ref bool changed)
        {
            if (!Finite.Is(v)) { changed = true; return 0f; }
            if (v < lo) { changed = true; return lo; }
            if (v > hi) { changed = true; return hi; }
            return v;
        }
    }
}
