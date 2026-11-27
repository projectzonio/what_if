using System;
using UnityEngine;
using UInput = UnityEngine.Input;

namespace NightRacer.Game
{
    /// <summary>Key state seen by <see cref="KeyboardSource"/>. The Unity implementation uses the legacy Input Manager (activeInputHandler 0; no Input System package, RG-031 decision 1).</summary>
    public interface IKeyboardBackend
    {
        bool IsDown(KeyCode key);
        /// <summary>The key went down since the previous frame/poll (a tap shorter than a frame still counts).</summary>
        bool PressedThisFrame(KeyCode key);
    }

    public sealed class UnityKeyboardBackend : IKeyboardBackend
    {
        public bool IsDown(KeyCode key) { return UInput.GetKey(key); }
        public bool PressedThisFrame(KeyCode key) { return UInput.GetKeyDown(key); }
    }

    /// <summary>Test keyboard: Press/Release set the state; the edge is consumed by the first PressedThisFrame read of that key.</summary>
    public sealed class FakeKeyboardBackend : IKeyboardBackend
    {
        readonly bool[] _down = new bool[512];
        readonly bool[] _edge = new bool[512];

        public void Press(KeyCode key) { int k = (int)key; if (k < 0 || k >= _down.Length) return; if (!_down[k]) _edge[k] = true; _down[k] = true; }
        public void Release(KeyCode key) { int k = (int)key; if (k >= 0 && k < _down.Length) _down[k] = false; }
        public void Set(KeyCode key, bool down) { if (down) Press(key); else Release(key); }
        public void ReleaseAll() { Array.Clear(_down, 0, _down.Length); Array.Clear(_edge, 0, _edge.Length); }

        public bool IsDown(KeyCode key) { int k = (int)key; return k >= 0 && k < _down.Length && _down[k]; }

        public bool PressedThisFrame(KeyCode key)
        {
            int k = (int)key;
            if (k < 0 || k >= _edge.Length || !_edge[k]) return false;
            _edge[k] = false;
            return true;
        }
    }

    /// <summary>Resolved keyboard bindings: KeyCode arrays built once from the settings, so polling does no parsing.</summary>
    public sealed class KeyboardMap
    {
        public KeyCode[] Throttle, Brake, Left, Right, Handbrake, Nitro, ShiftUp, ShiftDown, Reset;
        public KeyCode[] CameraNext, LookLeft, LookRight, LookUp, LookDown;   // RG-032

        static KeyCode[] Keys(string[] names)
        {
            if (names == null) return Array.Empty<KeyCode>();
            var list = new System.Collections.Generic.List<KeyCode>(names.Length);
            foreach (string n in names) if (InputSettings.TryKey(n, out KeyCode k)) list.Add(k);
            return list.ToArray();
        }

        /// <summary>The settings must have passed <see cref="InputSettings.Validate"/>; unknown names are skipped.</summary>
        public static KeyboardMap From(KeyboardBindingsDto d)
        {
            return new KeyboardMap
            {
                Throttle = Keys(d.throttle), Brake = Keys(d.brake), Left = Keys(d.steerLeft), Right = Keys(d.steerRight), Handbrake = Keys(d.handbrake),
                Nitro = Keys(d.nitro), ShiftUp = Keys(d.shiftUp), ShiftDown = Keys(d.shiftDown), Reset = Keys(d.reset),
                CameraNext = Keys(d.cameraNext), LookLeft = Keys(d.lookLeft), LookRight = Keys(d.lookRight), LookUp = Keys(d.lookUp), LookDown = Keys(d.lookDown),
            };
        }
    }

    /// <summary>Keyboard device. All axes are digital (the processor ramps them). No allocation per poll.</summary>
    public sealed class KeyboardSource : IInputSource
    {
        readonly IKeyboardBackend _kb;
        readonly KeyboardMap _map;

        public KeyboardSource(IKeyboardBackend backend, KeyboardMap map) { _kb = backend; _map = map; }

        public InputDeviceKind Kind => InputDeviceKind.Keyboard;
        public bool Available => true;

        bool Any(KeyCode[] keys)
        {
            for (int i = 0; i < keys.Length; i++) if (_kb.IsDown(keys[i])) return true;
            return false;
        }

        bool AnyPressed(KeyCode[] keys)
        {
            bool r = false;
            for (int i = 0; i < keys.Length; i++) if (_kb.PressedThisFrame(keys[i])) r = true;   // read every key so every edge is consumed
            return r;
        }

        public void Poll(float dt, ref RawInput raw)
        {
            bool l = Any(_map.Left), r = Any(_map.Right), th = Any(_map.Throttle), br = Any(_map.Brake), hb = Any(_map.Handbrake), nit = Any(_map.Nitro);
            raw.Steer = (r ? 1f : 0f) - (l ? 1f : 0f);       // both keys = 0
            raw.Throttle = th ? 1f : 0f; raw.Brake = br ? 1f : 0f; raw.Handbrake = hb ? 1f : 0f;
            raw.SteerDigital = true; raw.PedalsDigital = true;
            raw.Nitro = nit;
            raw.ShiftUpPressed = AnyPressed(_map.ShiftUp); raw.ShiftDownPressed = AnyPressed(_map.ShiftDown); raw.ResetPressed = AnyPressed(_map.Reset);
            raw.CameraNextPressed = AnyPressed(_map.CameraNext);
            raw.LookX = (Any(_map.LookRight) ? 1f : 0f) - (Any(_map.LookLeft) ? 1f : 0f);
            raw.LookY = (Any(_map.LookUp) ? 1f : 0f) - (Any(_map.LookDown) ? 1f : 0f);
            raw.Activity = l || r || th || br || hb || nit || raw.ShiftUpPressed || raw.ShiftDownPressed || raw.ResetPressed;
        }
    }
}
