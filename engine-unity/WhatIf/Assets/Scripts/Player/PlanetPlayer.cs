using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-188 (What If demo 3): procedural player character for the planet viewer. Capsule body + head + swinging limbs, CharacterController,
    /// walk / run (Shift) / jump (Space), WASD + left stick, mouse (or arrows / right stick when the axis exists) orbit camera with a collision-aware boom.
    /// Gravity is -Y: the planet viewer keeps Unity up = local up (rebase every ~1 km). The component drives the camera in LateUpdate only while <see cref="OnFoot"/>.
    /// It never moves before a collider exists below it (the sector collider bake is async): it holds position and counts the frames.
    /// </summary>
    public sealed class PlanetPlayer : MonoBehaviour
    {
        public Camera Cam;
        public bool OnFoot { get; private set; }
        public float WalkSpeed = 2.2f, RunSpeed = 6f, JumpHeight = 1.1f, Gravity = 9.81f, BoomDistance = 4.2f;

        // scripted input (automation checks): replaces the keyboard while ScriptActive
        public bool ScriptActive; public Vector2 ScriptMove; public bool ScriptRun, ScriptJump; public float ScriptYaw;
        public bool ScriptYawSet;

        // evidence
        public float MinHeightAboveGround = float.MaxValue;   // feet above the collider below (m); < -0.05 = fell through
        public long FramesWaitingForGround, FramesOnFoot;
        public float DistanceWalked;
        public bool GroundReady { get; private set; }

        CharacterController _cc; Transform _body, _lArm, _rArm, _lLeg, _rLeg; Renderer[] _rends;
        float _yaw, _pitch = 14f, _vy, _phase, _boom = 4.2f, _speed; bool _axisRX = true, _axisRY = true; Vector3 _lastPos;
        const float Height = 1.8f, Radius = 0.3f;

        public static PlanetPlayer Create(Camera cam, Material template)
        {
            var go = new GameObject("PlanetPlayer");
            var p = go.AddComponent<PlanetPlayer>(); p.Cam = cam; p.Build(template);
            return p;
        }

        void Build(Material template)
        {
            _cc = gameObject.AddComponent<CharacterController>();
            _cc.height = Height; _cc.radius = Radius; _cc.center = new Vector3(0, Height * 0.5f, 0); _cc.stepOffset = 0.35f; _cc.slopeLimit = 50f; _cc.skinWidth = 0.04f; _cc.minMoveDistance = 0f;
            _body = new GameObject("body").transform; _body.SetParent(transform, false);
            Color skin = new Color(0.86f, 0.68f, 0.55f), shirt = new Color(0.12f, 0.45f, 0.85f), pants = new Color(0.16f, 0.17f, 0.24f);
            Part(PrimitiveType.Capsule, "torso", _body, new Vector3(0, 1.15f, 0), new Vector3(0.46f, 0.38f, 0.30f), shirt, template);
            Part(PrimitiveType.Sphere, "head", _body, new Vector3(0, 1.62f, 0), new Vector3(0.24f, 0.26f, 0.24f), skin, template);
            _lArm = Limb("armL", new Vector3(-0.30f, 1.38f, 0), 0.62f, shirt, template); _rArm = Limb("armR", new Vector3(0.30f, 1.38f, 0), 0.62f, shirt, template);
            _lLeg = Limb("legL", new Vector3(-0.12f, 0.80f, 0), 0.80f, pants, template); _rLeg = Limb("legR", new Vector3(0.12f, 0.80f, 0), 0.80f, pants, template);
            _rends = GetComponentsInChildren<Renderer>();
            SetOnFoot(false);
        }

        // a limb = pivot at the joint, capsule hanging down from it
        Transform Limb(string name, Vector3 joint, float len, Color c, Material t)
        {
            var pivot = new GameObject(name).transform; pivot.SetParent(_body, false); pivot.localPosition = joint;
            Part(PrimitiveType.Capsule, name + "-mesh", pivot, new Vector3(0, -len * 0.5f, 0), new Vector3(0.14f, len * 0.5f, 0.14f), c, t);
            return pivot;
        }

        static void Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Color c, Material template)
        {
            var g = GameObject.CreatePrimitive(type); g.name = name;
            var col = g.GetComponent<Collider>(); if (col != null) Destroy(col);
            g.transform.SetParent(parent, false); g.transform.localPosition = pos; g.transform.localScale = scale;
            var r = g.GetComponent<Renderer>();
            Material m = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default"));
            m.color = c; if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            r.sharedMaterial = m; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }

        /// <summary>Put the character on foot at feet position <paramref name="feet"/> facing <paramref name="yawDeg"/> (camera behind it).</summary>
        public void Enter(Vector3 feet, float yawDeg)
        {
            _cc.enabled = false; transform.position = feet; _cc.enabled = true; _yaw = yawDeg; _vy = 0; _speed = 0; _boom = BoomDistance; _lastPos = feet;
            transform.rotation = Quaternion.identity; _body.localRotation = Quaternion.Euler(0, yawDeg, 0);
            SetOnFoot(true); UnityEngine.Physics.SyncTransforms();
        }

        public void Leave() { SetOnFoot(false); }

        void SetOnFoot(bool on)
        {
            OnFoot = on; _cc.enabled = on; foreach (var r in _rends) r.enabled = on;
            try { Cursor.lockState = on && !ScriptActive ? CursorLockMode.Locked : CursorLockMode.None; Cursor.visible = !on || ScriptActive; } catch { }
        }

        /// <summary>The planet frame was rebased: the same point has a new Unity position (yaw is kept).</summary>
        public void Rebased(Vector3 newFeet)
        {
            bool was = _cc.enabled; _cc.enabled = false; transform.position = newFeet; _lastPos = newFeet; _cc.enabled = was; UnityEngine.Physics.SyncTransforms();
        }

        float Axis(string name, ref bool ok) { if (!ok) return 0f; try { return Input.GetAxis(name); } catch (System.ArgumentException) { ok = false; return 0f; } }

        public bool ReadyBelow(out float groundY)
        {
            RaycastHit h;
            if (UnityEngine.Physics.Raycast(transform.position + Vector3.up * (Height * 0.5f), Vector3.down, out h, 400f, ~0, QueryTriggerInteraction.Ignore)) { groundY = h.point.y; return true; }
            groundY = 0; return false;
        }

        void Update()
        {
            if (!OnFoot) return;
            FramesOnFoot++;
            float dt = Time.deltaTime; if (dt <= 0) return;
            // camera orbit
            float lx = 0, ly = 0;
            if (!ScriptActive)
            {
                lx = Input.GetAxis("Mouse X") * 3f + Axis("RightStickX", ref _axisRX) * 120f * dt + ((Input.GetKey(KeyCode.RightArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f)) * 100f * dt;
                ly = Input.GetAxis("Mouse Y") * 3f + Axis("RightStickY", ref _axisRY) * 80f * dt + ((Input.GetKey(KeyCode.UpArrow) ? 1f : 0f) - (Input.GetKey(KeyCode.DownArrow) ? 1f : 0f)) * 60f * dt;
            }
            _yaw += lx; _pitch = Mathf.Clamp(_pitch - ly, -20f, 70f);
            if (ScriptActive && ScriptYawSet) _yaw = ScriptYaw;
            // wanted move (relative to the camera yaw)
            Vector2 mv; bool run, jump;
            if (ScriptActive) { mv = ScriptMove; run = ScriptRun; jump = ScriptJump; ScriptJump = false; }
            else
            {
                mv = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical")); if (mv.sqrMagnitude > 1f) mv.Normalize();
                run = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || Input.GetKey(KeyCode.JoystickButton8);
                jump = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.JoystickButton0);
            }
            float groundY; bool have = ReadyBelow(out groundY); GroundReady = have;
            if (!have) { FramesWaitingForGround++; _vy = 0; return; }   // collider bake not finished: do not fall into the void
            Quaternion yawQ = Quaternion.Euler(0, _yaw, 0);
            Vector3 wish = yawQ * new Vector3(mv.x, 0, mv.y);
            float target = wish.magnitude * (run ? RunSpeed : WalkSpeed);
            _speed = Mathf.MoveTowards(_speed, target, 18f * dt);
            if (wish.sqrMagnitude > 1e-4f) { Quaternion want = Quaternion.LookRotation(wish, Vector3.up); _body.rotation = Quaternion.RotateTowards(_body.rotation, want, 540f * dt); }
            bool grounded = _cc.isGrounded;
            if (grounded && _vy < 0) _vy = -1f;
            if (grounded && jump) _vy = Mathf.Sqrt(2f * Gravity * JumpHeight);
            _vy -= Gravity * dt; if (_vy < -50f) _vy = -50f;
            Vector3 dir = wish.sqrMagnitude > 1e-4f ? wish.normalized : _body.forward;
            _cc.Move((dir * _speed + Vector3.up * _vy) * dt);
            // never below the collider we raycast: pop up (a fast fall could tunnel through a thin collider)
            float feetAbove = transform.position.y - groundY;
            if (feetAbove < -0.05f) { bool was = _cc.enabled; _cc.enabled = false; transform.position = new Vector3(transform.position.x, groundY + 0.05f, transform.position.z); _cc.enabled = was; _vy = 0; }
            MinHeightAboveGround = Mathf.Min(MinHeightAboveGround, feetAbove);
            Vector3 d = transform.position - _lastPos; d.y = 0; DistanceWalked += d.magnitude; _lastPos = transform.position;
            // limb swing by actual speed
            float sp = new Vector3(_cc.velocity.x, 0, _cc.velocity.z).magnitude;
            _phase += sp * dt * 1.6f; float amp = Mathf.Clamp01(sp / 4f) * 50f * (run && sp > 3f ? 1f : 0.7f), s = Mathf.Sin(_phase) * amp;
            if (!_cc.isGrounded) { s = 35f; }
            _lLeg.localRotation = Quaternion.Euler(s, 0, 0); _rLeg.localRotation = Quaternion.Euler(-s, 0, 0);
            _lArm.localRotation = Quaternion.Euler(-s * 0.8f, 0, 0); _rArm.localRotation = Quaternion.Euler(s * 0.8f, 0, 0);
        }

        void LateUpdate()
        {
            if (!OnFoot || Cam == null) return;
            Vector3 pivot = transform.position + Vector3.up * 1.55f;
            Quaternion look = Quaternion.Euler(_pitch, _yaw, 0);
            Vector3 back = look * Vector3.back;
            float want = BoomDistance, dist = want; RaycastHit h;
            if (UnityEngine.Physics.SphereCast(pivot, 0.2f, back, out h, want, ~0, QueryTriggerInteraction.Ignore)) dist = Mathf.Max(0.6f, h.distance - 0.05f);
            _boom = dist < _boom ? dist : Mathf.MoveTowards(_boom, dist, 8f * Time.deltaTime);
            Cam.transform.SetPositionAndRotation(pivot + back * _boom, look);
            if (_boom < 1.0f) foreach (var r in _rends) r.enabled = false; else foreach (var r in _rends) r.enabled = true;
        }
    }
}
