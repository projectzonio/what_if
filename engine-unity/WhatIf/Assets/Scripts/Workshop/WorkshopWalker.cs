using UnityEngine;
using UnityEngine.EventSystems;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Minimal first-person walker of the Workshop (WI-015): CharacterController, WASD + mouse, gravity, Shift = run. Own code on purpose: the main game's player is in an assembly this one must not reference. The transform sits at the FEET; the camera is a child at eye height.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class WorkshopWalker : MonoBehaviour
    {
        public const float EyeHeight = 1.7f, BodyHeight = 1.8f, BodyRadius = 0.3f;   // návrh, nezměřeno
        public float WalkSpeed = 3.5f, RunSpeed = 7.0f, Gravity = 20f, MouseSensitivity = 2.0f;
        public bool InputEnabled = true;

        public Transform Head;
        public Camera Cam;
        public Vector2? AutoWalkTarget;
        CharacterController _cc;
        float _yaw, _pitch, _vy;

        public float Yaw { get { return _yaw; } set { _yaw = value; } }
        public Vector3 Feet { get { return transform.position; } }

        void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _cc.height = BodyHeight; _cc.radius = BodyRadius; _cc.center = new Vector3(0f, BodyHeight * 0.5f, 0f);
            _cc.stepOffset = 0.3f; _cc.skinWidth = 0.03f;
        }

        public void Attach(Camera cam)
        {
            Cam = cam;
            var go = new GameObject("Head"); go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
            Head = go.transform;
            cam.transform.SetParent(Head, false);
            cam.transform.localPosition = Vector3.zero; cam.transform.localRotation = Quaternion.identity;
        }

        /// <summary>Puts the feet at <paramref name="feet"/> and turns to <paramref name="yawDeg"/> (0 = north/+z, 90 = east). The CharacterController is switched off while moving.</summary>
        public void Teleport(Vector3 feet, float yawDeg, float pitchDeg = 0f)
        {
            if (_cc == null) _cc = GetComponent<CharacterController>();
            _cc.enabled = false;
            transform.position = feet + new Vector3(0f, 0.02f, 0f);
            _cc.enabled = true;
            _yaw = yawDeg; _pitch = pitchDeg; _vy = 0f;
            Apply();
        }

        void Apply()
        {
            transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
            if (Head != null) Head.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
        }

        // WI-056: while the console (or its popup) is active the walker stands still and does not touch the cursor; the console owns it.
        // The frame in which the console closes also counts: Esc closes the console AND is read here as "unlock the cursor" in the same frame,
        // whichever of the two Update methods runs first.
        bool _consoleActive;
        int _consoleReleasedFrame = -1;

        public void SetConsoleActive(bool active)
        {
            _consoleActive = active;
            if (!active) _consoleReleasedFrame = Time.frameCount;
        }

        void Update()
        {
            bool consoleHolds = _consoleActive || Time.frameCount == _consoleReleasedFrame;
            if (!consoleHolds)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) Cursor.lockState = CursorLockMode.None;
                else if (InputEnabled && Input.GetKeyDown(KeyCode.Tab))
                    Cursor.lockState = Cursor.lockState == CursorLockMode.Locked ? CursorLockMode.None : CursorLockMode.Locked;
                else if (InputEnabled && Cursor.lockState != CursorLockMode.Locked && Input.GetMouseButtonDown(0)
                    && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
                    Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = Cursor.lockState != CursorLockMode.Locked;
            }

            Vector2 mv = Vector2.zero; bool run = false;
            if (AutoWalkTarget.HasValue)
            {
                Vector2 diff = AutoWalkTarget.Value - new Vector2(transform.position.x, transform.position.z);
                if (diff.sqrMagnitude > 0.04f)
                {
                    _yaw = Mathf.Atan2(diff.x, diff.y) * Mathf.Rad2Deg;
                    _pitch = 0f;
                    mv = Vector2.up;
                    run = true;
                }
            }
            else if (InputEnabled && !consoleHolds)
            {
                if (Cursor.lockState == CursorLockMode.Locked)
                {
                    _yaw += Input.GetAxis("Mouse X") * MouseSensitivity;
                    _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * MouseSensitivity, -85f, 85f);
                }
                mv = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
                if (mv.sqrMagnitude > 1f) mv.Normalize();
                run = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            }
            Apply();
            if (!_cc.enabled) return;
            _vy = _cc.isGrounded ? -1f : _vy - Gravity * Time.deltaTime;
            Vector3 move = (transform.right * mv.x + transform.forward * mv.y) * (run ? RunSpeed : WalkSpeed);
            move.y = _vy;
            _cc.Move(move * Time.deltaTime);
        }
    }
}
