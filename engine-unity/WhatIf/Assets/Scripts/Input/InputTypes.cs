using System;
using NightRacer.Physics;

namespace NightRacer.Game
{
    public enum InputDeviceKind { Keyboard = 0, Gamepad = 1 }

    /// <summary>Which device feeds the car. Auto = the device that was used last (gamepad falls back to the keyboard when it is unplugged).</summary>
    public enum InputDeviceMode { Auto = 0, Keyboard = 1, Gamepad = 2 }

    /// <summary>
    /// Device values of one poll before any processing (RG-031). Axis fields are in the nominal range but are NOT clamped or checked here:
    /// a source may hand over NaN/Inf (tests do), the processor counts and neutralises them.
    /// Edge fields (*Pressed) are "pressed since the previous poll", computed by the source, so a tap shorter than a frame is not lost.
    /// </summary>
    public struct RawInput
    {
        /// <summary>-1..1, +1 = right. Digital sources: -1, 0 or 1.</summary>
        public float Steer;
        /// <summary>0..1 each. Digital sources: 0 or 1.</summary>
        public float Throttle, Brake, Handbrake;
        /// <summary>True when the steer axis comes from keys (ramp-up / return-to-centre) instead of an analog stick.</summary>
        public bool SteerDigital;
        /// <summary>True when throttle/brake/handbrake come from keys or buttons.</summary>
        public bool PedalsDigital;
        /// <summary>Nitro is held (an action, not a DriverInput field).</summary>
        public bool Nitro;
        public bool ShiftUpPressed, ShiftDownPressed, ResetPressed;
        /// <summary>RG-032: the camera-next action went down since the previous poll (edge).</summary>
        public bool CameraNextPressed;
        /// <summary>RG-032: free-look axes, -1..1 (+X right, +Y up). Digital sources: -1, 0 or 1. Not clamped here, like the other axes.</summary>
        public float LookX, LookY;
        /// <summary>Anything deliberate happened on this device (a bound key is down, a stick or trigger is beyond 0.2). Drives the auto device choice.</summary>
        public bool Activity;
    }

    /// <summary>One processed frame. Both the raw device values and the values sent to physics are kept (telemetry, tests, HUD).</summary>
    public struct InputFrame
    {
        public long Frame;
        public float Dt;
        public InputDeviceKind Device;
        public RawInput Raw;
        /// <summary>Continuous values in SDK ranges (steer -1..1; throttle, brake, handbrake 0..1). ShiftUp/ShiftDown are the edges of THIS frame; the fixed step gets the latched ones.</summary>
        public DriverInput Processed;
        public bool Nitro;
        public bool ResetPressed;
        /// <summary>RG-032: camera-next edge of THIS frame and the processed free-look axes (deadzone, curve, sensitivity, invert; no smoothing).</summary>
        public bool CameraNextPressed;
        public float LookX, LookY;
    }

    /// <summary>Counters of the input path. Plain fields, one instance per pipeline.</summary>
    public sealed class InputStats
    {
        public long Frames;
        public long FixedSteps;
        public long NonFiniteRaw;
        public long ShiftUpPressed, ShiftDownPressed;
        public long ShiftUpDelivered, ShiftDownDelivered;
        public long ShiftDropped;
        public long ResetPresses;
        public long CameraNextPresses;
        public long DeviceSwitches;
    }

    /// <summary>A device. Poll must not allocate and must not throw.</summary>
    public interface IInputSource
    {
        InputDeviceKind Kind { get; }
        /// <summary>False for a gamepad that is not connected: its poll returns neutral values.</summary>
        bool Available { get; }
        void Poll(float dt, ref RawInput raw);
    }

    /// <summary>Test source: returns <see cref="Value"/>; the edge fields are consumed by one poll.</summary>
    public sealed class ScriptedSource : IInputSource
    {
        public InputDeviceKind Kind { get; }
        public bool Available { get; set; } = true;
        public RawInput Value;
        public ScriptedSource(InputDeviceKind kind) { Kind = kind; }

        public void Poll(float dt, ref RawInput raw)
        {
            raw = Value;
            Value.ShiftUpPressed = false; Value.ShiftDownPressed = false; Value.ResetPressed = false;
        }
    }
}
