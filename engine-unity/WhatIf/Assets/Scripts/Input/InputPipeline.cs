using NightRacer.Physics;

namespace NightRacer.Game
{
    /// <summary>
    /// Device sources -> binding map (inside the sources) -> processing -> SDK DriverInput (RG-031). Plain C#, no MonoBehaviour, no Unity time:
    /// the caller passes dt, so tests can drive it at any frame rate and fixed-step ratio. <see cref="InputController"/> is the thin Unity wrapper.
    ///
    /// Two clocks:
    ///  - <see cref="Update"/> once per rendered frame: poll the devices, choose the active one, process, count edges.
    ///  - <see cref="FixedStep"/> once per physics step: compose the DriverInput. Continuous values are the latest processed frame;
    ///    shift presses are queued by Update and handed out ONE per step, so a press reaches exactly one fixed step: never lost when there are more
    ///    frames than steps (the queue holds it), never duplicated when there are more steps than frames (it is consumed once).
    ///
    /// The active device is the only thing a device switch changes (SetMode / auto choice). The physics plugin never sees it.
    /// </summary>
    public sealed class InputPipeline
    {
        /// <summary>Queued shift presses per direction; presses beyond this are dropped and counted (ShiftDropped).</summary>
        public const int MaxQueuedShifts = 8;

        readonly IInputSource _keyboard, _gamepad;
        readonly InputProcessor _processor;
        InputDeviceMode _mode;
        InputDeviceKind _active = InputDeviceKind.Keyboard;
        RawInput _rawKeyboard, _rawGamepad;
        int _queuedUp, _queuedDown;
        InputFrame _last;

        public InputStats Stats { get; } = new InputStats();
        public InputSettings Settings { get; }
        public InputDeviceKind Active => _active;
        public InputDeviceMode Mode => _mode;
        public InputFrame Last => _last;
        public IInputSource Keyboard => _keyboard;
        public IInputSource Gamepad => _gamepad;

        public InputPipeline(IInputSource keyboard, IInputSource gamepad, InputSettings settings)
        {
            _keyboard = keyboard; _gamepad = gamepad; Settings = settings;
            _processor = new InputProcessor(settings);
            _mode = settings.DeviceMode;
            if (_mode == InputDeviceMode.Gamepad) _active = InputDeviceKind.Gamepad;
        }

        /// <summary>Production wiring: the Unity keyboard and the native XInput.</summary>
        public static InputPipeline Create(InputSettings settings, IKeyboardBackend keyboard = null, IXInputBackend xinput = null)
        {
            return new InputPipeline(new KeyboardSource(keyboard ?? new UnityKeyboardBackend(), KeyboardMap.From(settings.keyboard)),
                                     new XInputSource(xinput ?? new NativeXInputBackend(), PadMap.From(settings.gamepad)), settings);
        }

        /// <summary>Forces a device (mode Keyboard/Gamepad) or returns to the automatic choice. No restart, no physics change.</summary>
        public void SetMode(InputDeviceMode mode)
        {
            _mode = mode;
            if (mode == InputDeviceMode.Keyboard) Switch(InputDeviceKind.Keyboard);
            else if (mode == InputDeviceMode.Gamepad) Switch(InputDeviceKind.Gamepad);
        }

        void Switch(InputDeviceKind to)
        {
            if (to == _active) return;
            _active = to;
            Stats.DeviceSwitches++;
        }

        public void Update(float dt)
        {
            _keyboard.Poll(dt, ref _rawKeyboard);
            _gamepad.Poll(dt, ref _rawGamepad);

            if (_mode == InputDeviceMode.Auto)
            {
                if (_active == InputDeviceKind.Gamepad && !_gamepad.Available) Switch(InputDeviceKind.Keyboard);   // unplugged: back to the keyboard
                else if (_active == InputDeviceKind.Keyboard && _rawGamepad.Activity && !_rawKeyboard.Activity) Switch(InputDeviceKind.Gamepad);
                else if (_active == InputDeviceKind.Gamepad && _rawKeyboard.Activity && !_rawGamepad.Activity) Switch(InputDeviceKind.Keyboard);
            }

            RawInput raw = _active == InputDeviceKind.Gamepad ? _rawGamepad : _rawKeyboard;
            DriverInput processed = default;
            _processor.Process(dt, in raw, ref processed, Stats);

            if (raw.ShiftUpPressed) { Stats.ShiftUpPressed++; if (_queuedUp < MaxQueuedShifts) _queuedUp++; else Stats.ShiftDropped++; }
            if (raw.ShiftDownPressed) { Stats.ShiftDownPressed++; if (_queuedDown < MaxQueuedShifts) _queuedDown++; else Stats.ShiftDropped++; }
            if (raw.ResetPressed) Stats.ResetPresses++;
            if (raw.CameraNextPressed) Stats.CameraNextPresses++;
            _processor.ProcessLook(in raw, out float lookX, out float lookY, Stats);
            processed.ShiftUp = raw.ShiftUpPressed;
            processed.ShiftDown = raw.ShiftDownPressed;

            Stats.Frames++;
            _last = new InputFrame { Frame = Stats.Frames, Dt = dt, Device = _active, Raw = raw, Processed = processed, Nitro = raw.Nitro, ResetPressed = raw.ResetPressed, CameraNextPressed = raw.CameraNextPressed, LookX = lookX, LookY = lookY };
        }

        /// <summary>Composes the DriverInput of one physics step (call exactly once per fixed step, before the adapter reads it).</summary>
        public void FixedStep(ref DriverInput input)
        {
            input = _last.Processed;
            input.ShiftUp = false; input.ShiftDown = false;
            if (_queuedUp > 0) { _queuedUp--; input.ShiftUp = true; Stats.ShiftUpDelivered++; }
            if (_queuedDown > 0) { _queuedDown--; input.ShiftDown = true; Stats.ShiftDownDelivered++; }
            Stats.FixedSteps++;
        }

        /// <summary>Clears smoothing state and queued presses (a hard reset of the input path).</summary>
        public void ResetState()
        {
            _processor.Reset();
            _queuedUp = 0; _queuedDown = 0;
        }
    }
}
