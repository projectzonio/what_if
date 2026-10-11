using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>XINPUT_GAMEPAD (xinput.h). Blittable, so the P/Invoke marshals it without allocation.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    }

    /// <summary>XINPUT_STATE (xinput.h), 16 bytes.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    /// <summary>Controls a binding can name. Axes first, then the XINPUT_GAMEPAD_* button masks.</summary>
    public enum PadControl
    {
        LeftStickX, LeftStickY, RightStickX, RightStickY, LeftTrigger, RightTrigger,
        DPadUp, DPadDown, DPadLeft, DPadRight, Start, Back, LeftThumb, RightThumb, LeftShoulder, RightShoulder, A, B, X, Y,
    }

    public interface IXInputBackend
    {
        /// <summary>0 = success (state filled), 1167 = device not connected, anything else = failure. Must not throw.</summary>
        int GetState(int userIndex, out XInputState state);
    }

    /// <summary>
    /// The system XInput (xinput1_4.dll, Windows 10; no redistributable). XInputGetState(user, XINPUT_STATE*).
    /// If the DLL or the entry point is missing (not Windows) the backend reports <see cref="XInputSource.ErrorUnavailable"/> and logs once.
    /// </summary>
    public sealed class NativeXInputBackend : IXInputBackend
    {
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        static extern uint XInputGetState(uint userIndex, out XInputState state);

        bool _unavailable;
        public bool Unavailable => _unavailable;

        public int GetState(int userIndex, out XInputState state)
        {
            state = default;
            if (_unavailable) return XInputSource.ErrorUnavailable;
            try { return (int)XInputGetState((uint)userIndex, out state); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException)
            {
                _unavailable = true;
                Debug.LogWarning("[NightRacer] XInput is not available (" + e.GetType().Name + "): gamepad input is off, keyboard stays active");
                return XInputSource.ErrorUnavailable;
            }
        }
    }

    /// <summary>Test XInput: a pad in one slot with a settable state. Counts the calls (the poll budget of a disconnected slot is checked with it).</summary>
    public sealed class FakeXInputBackend : IXInputBackend
    {
        public bool Connected;
        public int Slot;
        public XInputState State;
        public int Calls;
        public int ReturnOverride = -1;   // >= 0: every call returns this instead (error injection)

        public int GetState(int userIndex, out XInputState state)
        {
            Calls++;
            state = default;
            if (ReturnOverride >= 0) return ReturnOverride;
            if (!Connected || userIndex != Slot) return XInputSource.ErrorNotConnected;
            state = State;
            State.PacketNumber++;
            return 0;
        }

        public void SetSticks(float lx, float ly = 0f) { State.Gamepad.ThumbLX = ToStick(lx); State.Gamepad.ThumbLY = ToStick(ly); }
        public void SetRightStick(float rx, float ry = 0f) { State.Gamepad.ThumbRX = ToStick(rx); State.Gamepad.ThumbRY = ToStick(ry); }
        public void SetTriggers(float left, float right) { State.Gamepad.LeftTrigger = ToTrigger(left); State.Gamepad.RightTrigger = ToTrigger(right); }
        public void SetButton(PadControl c, bool down)
        {
            ushort m = XInputSource.ButtonMask(c);
            if (m == 0) return;
            if (down) State.Gamepad.Buttons |= m; else State.Gamepad.Buttons &= (ushort)~m;
        }

        public static short ToStick(float v) { return (short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767); }
        public static byte ToTrigger(float v) { return (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255); }
    }

    /// <summary>Resolved gamepad bindings (controls parsed once from the settings).</summary>
    public sealed class PadMap
    {
        public PadControl Steer;
        public bool HasThrottle, HasBrake, HasHandbrake, HasNitro, HasShiftUp, HasShiftDown, HasReset;
        public PadControl Throttle, Brake, Handbrake, Nitro, ShiftUp, ShiftDown, Reset;
        public bool HasCameraNext, HasLookX, HasLookY;   // RG-032
        public PadControl CameraNext, LookX, LookY;

        static bool Get(string name, out PadControl c) { return XInputSource.TryControl(name, out c); }

        /// <summary>The settings must have passed <see cref="InputSettings.Validate"/>.</summary>
        public static PadMap From(GamepadBindingsDto d)
        {
            var m = new PadMap();
            Get(d.steer, out m.Steer);
            m.HasThrottle = Get(d.throttle, out m.Throttle); m.HasBrake = Get(d.brake, out m.Brake); m.HasHandbrake = Get(d.handbrake, out m.Handbrake);
            m.HasNitro = Get(d.nitro, out m.Nitro); m.HasShiftUp = Get(d.shiftUp, out m.ShiftUp); m.HasShiftDown = Get(d.shiftDown, out m.ShiftDown); m.HasReset = Get(d.reset, out m.Reset);
            m.HasCameraNext = Get(d.cameraNext, out m.CameraNext); m.HasLookX = Get(d.lookX, out m.LookX); m.HasLookY = Get(d.lookY, out m.LookY);
            return m;
        }
    }

    /// <summary>
    /// XInput gamepad device. Polls the first connected slot (0..3). A disconnected pad costs one rescan of the four slots per <see cref="ReconnectIntervalS"/>
    /// (XInputGetState on an empty slot is slow), and a connect/disconnect is logged once per transition: no error and no log spam while unplugged.
    /// Stick/trigger values are normalised here (sticks /32767, triggers /255); deadzone and curve belong to the processor.
    /// </summary>
    public sealed class XInputSource : IInputSource
    {
        public const int ErrorNotConnected = 1167;      // ERROR_DEVICE_NOT_CONNECTED
        public const int ErrorUnavailable = -1;         // the XInput DLL cannot be used on this machine
        public const float ReconnectIntervalS = 1f;
        public const int MaxUsers = 4;
        const float ActivityThreshold = 0.2f;

        readonly IXInputBackend _xi;
        readonly PadMap _map;
        int _user = -1;
        float _retryIn;
        bool _everLoggedUnavailable;
        ushort _prevShiftUp, _prevShiftDown, _prevReset, _prevCameraNext;   // as 0/1 "held" flags of the previous poll
        XInputState _state;

        public XInputSource(IXInputBackend backend, PadMap map) { _xi = backend; _map = map; }

        public InputDeviceKind Kind => InputDeviceKind.Gamepad;
        public bool Available => _user >= 0;
        public bool Connected => _user >= 0;
        public int UserIndex => _user;
        /// <summary>Number of GetState calls made so far (tests check the poll budget while unplugged).</summary>
        public long BackendCalls { get; private set; }

        public static bool TryControl(string name, out PadControl c)
        {
            c = default;
            if (string.IsNullOrEmpty(name) || !char.IsLetter(name[0])) return false;
            return Enum.TryParse(name, true, out c);
        }

        public static ushort ButtonMask(PadControl c)
        {
            switch (c)
            {
                case PadControl.DPadUp: return 0x0001;
                case PadControl.DPadDown: return 0x0002;
                case PadControl.DPadLeft: return 0x0004;
                case PadControl.DPadRight: return 0x0008;
                case PadControl.Start: return 0x0010;
                case PadControl.Back: return 0x0020;
                case PadControl.LeftThumb: return 0x0040;
                case PadControl.RightThumb: return 0x0080;
                case PadControl.LeftShoulder: return 0x0100;
                case PadControl.RightShoulder: return 0x0200;
                case PadControl.A: return 0x1000;
                case PadControl.B: return 0x2000;
                case PadControl.X: return 0x4000;
                case PadControl.Y: return 0x8000;
                default: return 0;
            }
        }

        static float Stick(short v) { return Mathf.Clamp(v / 32767f, -1f, 1f); }

        /// <summary>Value of a control in its natural range: sticks -1..1, triggers 0..1, buttons 0 or 1.</summary>
        public static float Read(in XInputState s, PadControl c)
        {
            switch (c)
            {
                case PadControl.LeftStickX: return Stick(s.Gamepad.ThumbLX);
                case PadControl.LeftStickY: return Stick(s.Gamepad.ThumbLY);
                case PadControl.RightStickX: return Stick(s.Gamepad.ThumbRX);
                case PadControl.RightStickY: return Stick(s.Gamepad.ThumbRY);
                case PadControl.LeftTrigger: return s.Gamepad.LeftTrigger / 255f;
                case PadControl.RightTrigger: return s.Gamepad.RightTrigger / 255f;
                default: return (s.Gamepad.Buttons & ButtonMask(c)) != 0 ? 1f : 0f;
            }
        }

        static float Positive(float v) { return v > 0f ? v : 0f; }

        void Disconnected(ref RawInput raw)
        {
            raw.Steer = 0f; raw.Throttle = 0f; raw.Brake = 0f; raw.Handbrake = 0f;
            raw.SteerDigital = false; raw.PedalsDigital = false;
            raw.Nitro = false; raw.ShiftUpPressed = false; raw.ShiftDownPressed = false; raw.ResetPressed = false; raw.Activity = false;
            _prevShiftUp = 0; _prevShiftDown = 0; _prevReset = 0; _prevCameraNext = 0;
            raw.CameraNextPressed = false; raw.LookX = 0f; raw.LookY = 0f;
        }

        // Finds the first connected slot; returns false if none.
        bool Scan()
        {
            for (int u = 0; u < MaxUsers; u++)
            {
                BackendCalls++;
                int r = _xi.GetState(u, out _state);
                if (r == 0) { _user = u; Debug.Log("[NightRacer] gamepad connected (XInput slot " + u + ")"); return true; }
                if (r == ErrorUnavailable) { return false; }
            }
            return false;
        }

        public void Poll(float dt, ref RawInput raw)
        {
            if (_user < 0)
            {
                _retryIn -= dt;
                if (_retryIn > 0f || !Scan())
                {
                    if (_retryIn <= 0f) _retryIn = ReconnectIntervalS;
                    Disconnected(ref raw);
                    return;
                }
            }
            else
            {
                BackendCalls++;
                int r = _xi.GetState(_user, out _state);
                if (r != 0)
                {
                    if (r != ErrorNotConnected && !_everLoggedUnavailable) { _everLoggedUnavailable = true; Debug.LogWarning("[NightRacer] XInput returned error " + r + "; treating the gamepad as disconnected"); }
                    Debug.Log("[NightRacer] gamepad disconnected (XInput slot " + _user + ")");
                    _user = -1; _retryIn = ReconnectIntervalS;
                    Disconnected(ref raw);
                    return;
                }
            }

            raw.Steer = Read(in _state, _map.Steer);
            raw.SteerDigital = false; raw.PedalsDigital = false;
            raw.Throttle = _map.HasThrottle ? Positive(Read(in _state, _map.Throttle)) : 0f;
            raw.Brake = _map.HasBrake ? Positive(Read(in _state, _map.Brake)) : 0f;
            raw.Handbrake = _map.HasHandbrake ? Positive(Read(in _state, _map.Handbrake)) : 0f;
            raw.Nitro = _map.HasNitro && Read(in _state, _map.Nitro) > 0.5f;
            ushort up = (ushort)(_map.HasShiftUp && Read(in _state, _map.ShiftUp) > 0.5f ? 1 : 0);
            ushort down = (ushort)(_map.HasShiftDown && Read(in _state, _map.ShiftDown) > 0.5f ? 1 : 0);
            ushort rst = (ushort)(_map.HasReset && Read(in _state, _map.Reset) > 0.5f ? 1 : 0);
            raw.ShiftUpPressed = up == 1 && _prevShiftUp == 0; raw.ShiftDownPressed = down == 1 && _prevShiftDown == 0; raw.ResetPressed = rst == 1 && _prevReset == 0;
            _prevShiftUp = up; _prevShiftDown = down; _prevReset = rst;
            ushort cam = (ushort)(_map.HasCameraNext && Read(in _state, _map.CameraNext) > 0.5f ? 1 : 0);
            raw.CameraNextPressed = cam == 1 && _prevCameraNext == 0; _prevCameraNext = cam;
            raw.LookX = _map.HasLookX ? Read(in _state, _map.LookX) : 0f;
            raw.LookY = _map.HasLookY ? Read(in _state, _map.LookY) : 0f;
            raw.Activity = Mathf.Abs(raw.Steer) > ActivityThreshold || raw.Throttle > ActivityThreshold || raw.Brake > ActivityThreshold || raw.Handbrake > ActivityThreshold
                           || raw.Nitro || up == 1 || down == 1 || rst == 1;
        }
    }
}
