using System;
using System.Globalization;
using System.IO;
using NightRacer.Game;
using NightRacer.Physics;
using UnityEngine;
using WhatIf.Workshop.Client;

namespace WhatIf.Workshop.Kart
{
    /// <summary>
    /// Combines real keyboard input with scripted oracle held keys so both manual driving and oracle <c>hold</c> steps pass through <see cref="InputPipeline"/>.
    /// </summary>
    sealed class HybridKeyboardBackend : IKeyboardBackend
    {
        readonly UnityKeyboardBackend _unity = new UnityKeyboardBackend();
        readonly FakeKeyboardBackend _fake = new FakeKeyboardBackend();

        public void Set(KeyCode key, bool down) => _fake.Set(key, down);
        public void ReleaseAll() => _fake.ReleaseAll();
        public bool IsDown(KeyCode key) => _unity.IsDown(key) || _fake.IsDown(key);
        public bool PressedThisFrame(KeyCode key) => _unity.PressedThisFrame(key) || _fake.PressedThisFrame(key);
    }

    /// <summary>
    /// Workshop <-> Kart bridge in <c>Assembly-CSharp</c> (WI-079).
    /// Spawns <c>whatif-kart</c> in <c>KartTrackDef.pitBox</c> on floor 5, handles enter/exit with <c>F</c>,
    /// wires <see cref="VehiclePhysicsAdapter"/> + <see cref="InputController"/> + <see cref="CameraRig"/>,
    /// and tracks progress along the track centerline.
    /// </summary>
    [DefaultExecutionOrder(-40)]   // after InputController (-100), before the adapter reads Input: the oracle autopilot overrides the pipeline's DriverInput
    public sealed class WorkshopKartBridge : MonoBehaviour, IKartHost, IKartAutopilotHost
    {
        public const float EnterReachMeters = 2.5f;
        public const KeyCode ToggleKey = KeyCode.F;

        public WorkshopBootstrap Boot;
        public GameObject KartPrefab;

        GameObject _kartGo;
        VehiclePhysicsAdapter _adapter;
        InputController _ctl;
        HybridKeyboardBackend _kb;
        CameraRig _rig;
        KartTrackDef _track;
        FloorDef _floor;

        float[] _cumLen;
        float _totalArcLen;
        int _prevNearestIdx;
        bool _hasNearest;
        bool _hasMoved;
        float _stuckTimer;
        float _diagTimer;
        float _lastFz, _lastLen, _lastDrive;
        bool _mutantEnterIgnored;
        bool _walkerWasAuto;

        // WI-082 oracle autopilot (pure pursuit along the centerline). Only the oracle step "kartAutopilot" switches it on; a player has no way to.
        // All values are "navrh, nezmereno" until tuned in the lab.
        public const float AutopilotMaxSpeedMps = 8f;
        public const float AutopilotLookaheadMinM = 6f;
        public const float AutopilotLookaheadMaxM = 8f;
        bool _apOn, _apPause;
        float _apWheelbase = 1f, _apMaxSteerRad = 0.5f;
        bool _mutantWideCam;
        CameraSettings _kartCam;   // camera.default.json is read once, not at every enter (follow-up WI-079 round 2)

        public bool HasKart => _kartGo != null;
        public bool IsDriving { get; private set; }
        public float DistanceAlongTrackMeters { get; private set; }
        public float KartSpeedMetersPerSec => _adapter != null && _adapter.Body != null ? _adapter.Body.linearVelocity.magnitude : 0f;
        public bool StuckTriggered { get; private set; }
        public bool AutopilotOn => _apOn;
        public float TrackLengthMeters => _totalArcLen;
        /// <summary>Completed laps along the centerline: a lap is the track length +-5 % (the projection increments of <see cref="DistanceAlongTrackMeters"/>).</summary>
        public int LapsCompleted => _totalArcLen > 1f ? Mathf.Max(0, Mathf.FloorToInt((DistanceAlongTrackMeters + 0.05f * _totalArcLen) / _totalArcLen)) : 0;
        /// <summary>World Y of the kart body, extremes since the last enter (WI-081 overpass checks).</summary>
        public float KartMaxY { get; private set; } = float.NaN;
        public float KartMinY { get; private set; } = float.NaN;

        public bool IsNearKart
        {
            get
            {
                if (!HasKart || Boot == null || Boot.Walker == null) return false;
                Vector3 feet = Boot.Walker.Feet;
                Vector3 kp = _kartGo.transform.position;
                if (Mathf.Abs(feet.y - kp.y) > 2.0f) return false;
                return Vector2.Distance(new Vector2(feet.x, feet.z), new Vector2(kp.x, kp.z)) <= EnterReachMeters;
            }
        }

        public string HudHint
        {
            get
            {
                if (!HasKart) return "";
                if (IsDriving) return "WASD/šipky jízda, R reset, C kamera, F vystoupit";
                if (IsNearKart) return "Stiskni F pro nasednutí do motokáry";
                return "";
            }
        }

        void Awake()
        {
            if (Boot == null) Boot = GetComponent<WorkshopBootstrap>();
            if (Boot != null)
            {
                Boot.KartHost = this;
                Boot.FloorShown += OnFloorShown;
            }
        }

        void OnDestroy()
        {
            if (Boot != null) Boot.FloorShown -= OnFloorShown;
            DespawnKart();
        }

        void OnFloorShown(FloorDef floor, KartTrackDef track)
        {
            DespawnKart();
            _floor = floor;
            _track = track;
            if (floor == null || track == null || track.pitBox == null) return;
            SpawnKart(floor, track);
        }

        void SpawnKart(FloorDef floor, KartTrackDef track)
        {
            if (KartPrefab == null)
            {
                Debug.LogError("WORKSHOP KART KartPrefab is null");
                return;
            }
            string kartDir = Path.Combine(Application.streamingAssetsPath, "Cars/whatif-kart");
            VehicleLoadResult load = VehicleLoader.Load(kartDir);
            if (!load.Ok)
            {
                Debug.LogError("WORKSHOP KART VehicleLoader failed: " + load.Error);
                return;
            }

            Vector3 spawnPos = new Vector3(track.pitBox.spawnX, (float)floor.elevation + 0.02f, track.pitBox.spawnZ);
            Quaternion spawnRot = Quaternion.Euler(0f, track.pitBox.spawnYawDeg, 0f);
            _kartGo = Instantiate(KartPrefab, spawnPos, spawnRot);
            _kartGo.name = load.Profile.Spec.Id;

            if (!VerifyWheelGeometry(_kartGo.transform, load.Profile))
            {
                Destroy(_kartGo);
                _kartGo = null;
                return;
            }

            _adapter = _kartGo.AddComponent<VehiclePhysicsAdapter>();
            _adapter.StepObserver = info =>
            {
                if (info.Contacts != null && info.Contacts.Length > 0) _lastLen = info.Contacts[0].SuspensionLengthM;
                if (info.WheelForces != null && info.WheelForces.Length > 2)
                {
                    _lastFz = info.WheelForces[0].ForceBody.Y;
                    _lastDrive = info.WheelForces[2].ForceBody.Z;
                }
            };
            WriteArcadeU2Handling(kartDir, load.Profile.Handling);
            string prevProfileDir = PhysicsPluginSource.CarProfileDir;
            PhysicsPluginSource.CarProfileDir = kartDir;
            IPhysicsPlugin plugin;
            DrivePluginChoice choice;
            try
            {
                plugin = PhysicsPluginSource.ConfigureDrive(_adapter, load.Profile.Spec, p => p, out choice);
            }
            finally
            {
                PhysicsPluginSource.CarProfileDir = prevProfileDir;
            }
            if (plugin == null)
            {
                Debug.LogError("WORKSHOP KART ConfigureDrive failed: " + (choice != null && choice.Selection != null ? choice.Selection.Notice : "unknown"));
                Destroy(_kartGo);
                _kartGo = null;
                return;
            }

            WorkshopKartVisuals.Attach(_kartGo, load.Profile);
            ReadSteeringGeometry(load.Profile.Spec);

            InputSettingsResult inRes = InputSettingsLoader.LoadDefaultLocations();
            _kb = new HybridKeyboardBackend();
            InputPipeline pipe = InputPipeline.Create(inRes.Settings, _kb, new FakeXInputBackend());
            _ctl = _kartGo.AddComponent<InputController>();
            _ctl.Init(_adapter, pipe);
            _ctl.SetResetPose(spawnPos, spawnRot);
            _ctl.enabled = false;

            BuildArcTable(track);
            DistanceAlongTrackMeters = 0f;
            _hasNearest = false;
            _hasMoved = false;
            _stuckTimer = 0f;
            StuckTriggered = false;

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "WORKSHOP KART spawned id={0} plugin={1} pos=({2:F2},{3:F2},{4:F2}) yaw={5:F1}",
                load.Profile.Spec.Id, choice.Id, spawnPos.x, spawnPos.y, spawnPos.z, track.pitBox.spawnYawDeg));
        }

        void ReadSteeringGeometry(VehicleSpec spec)
        {
            float fz = 0f, rz = 0f; int nf = 0, nr = 0;
            if (spec != null && spec.Wheels != null)
            {
                foreach (WheelSpec w in spec.Wheels)
                {
                    if (w.Steered) { fz += w.AttachmentBody.Z; nf++; } else { rz += w.AttachmentBody.Z; nr++; }
                }
                if (spec.MaxSteerAngleRad > 0.05f) _apMaxSteerRad = spec.MaxSteerAngleRad;
            }
            if (nf > 0 && nr > 0) _apWheelbase = Mathf.Max(0.5f, Mathf.Abs(fz / nf - rz / nr));
        }

        static void WriteArcadeU2Handling(string kartDir, HandlingDto h)
        {
            if (h == null || h.engine == null || h.transmission == null) return;
            var ci = CultureInfo.InvariantCulture;
            float gear = h.transmission.gearRatios != null && h.transmission.gearRatios.Length > 0 ? h.transmission.gearRatios[0] : 1.0f;
            float idle = Mathf.Clamp(h.engine.idleRpm, 400f, 2000f);
            float redline = Mathf.Clamp(h.engine.redlineRpm, 3000f, 15000f);
            float peakRpm = Mathf.Clamp(h.engine.peakTorqueRpm, idle + 100f, redline - 100f);
            float torque = Mathf.Clamp(h.engine.peakTorqueNm, 20f, 2000f);
            float rev = Mathf.Clamp(h.transmission.reverseRatio, 0.5f, 8f);
            float finalDrive = Mathf.Clamp(h.transmission.finalDrive, 1f, 10f);
            float eff = Mathf.Clamp(h.transmission.drivelineEfficiency, 0.5f, 1f);
            float shift = Mathf.Clamp(h.transmission.shiftTimeS, 0f, 1f);

            float launchRpm = Mathf.Clamp(idle + 1500f, idle, redline - 500f);
            float downLight = Mathf.Clamp(idle + 200f, idle, 15000f);
            float downNorm = Mathf.Clamp(idle + 1000f, downLight, 15000f);
            float upNorm = Mathf.Clamp(redline - 600f, 1000f, redline - 300f);
            float upLight = Mathf.Clamp(idle + (redline - idle) * 0.45f, 1000f, upNorm);

            string json = string.Format(ci,
                "{{\n" +
                "  \"schemaVersion\": 1,\n" +
                "  \"name\": \"whatif-kart-arcade-u2\",\n" +
                "  \"note\": \"Derived at runtime from whatif-kart/handling.default.json for ArcadeU2 schemaVersion 1.\",\n" +
                "  \"engine\": {{ \"idleRpm\": {0:F1}, \"redlineRpm\": {1:F1}, \"peakTorqueNm\": {2:F1}, \"launchRpm\": {10:F1}, \"engineBrakeNm\": 10.0, \"torqueRpm\": [{0:F1}, {3:F1}, {4:F1}, {1:F1}], \"torqueFactor\": [0.65, 0.85, 1.0, 0.82] }},\n" +
                "  \"transmission\": {{ \"gearRatios\": [{5:F3}], \"reverseRatio\": {6:F3}, \"finalDrive\": {7:F3}, \"efficiency\": {8:F3}, \"shiftTimeS\": {9:F3}, \"upshiftRpm\": {11:F1}, \"upshiftRpmLight\": {12:F1}, \"downshiftRpm\": {13:F1}, \"downshiftRpmLight\": {14:F1} }},\n" +
                "  \"brakes\": {{ \"maxTorqueNmFront\": 100.0, \"maxTorqueNmRear\": 260.0, \"handbrakeTorqueNmRear\": 260.0 }},\n" +
                "  \"steering\": {{ \"rateFullLockPerS\": 6.0, \"returnRatePerS\": 8.0 }},\n" +
                "  \"suspension\": {{ \"naturalFrequencyHz\": 4.5, \"dampingRatio\": 0.65 }},\n" +
                "  \"aero\": {{ \"dragArea\": 0.42, \"downforceArea\": 0.0 }}\n" +
                "}}\n",
                idle, redline, torque, (idle + peakRpm) * 0.5f, peakRpm, gear, rev, finalDrive, eff, shift,
                launchRpm, upNorm, upLight, downNorm, downLight);
            File.WriteAllText(Path.Combine(kartDir, "handling.arcade-u2.json"), json);
        }

        static bool VerifyWheelGeometry(Transform root, VehicleProfile profile)
        {
            WheelNodesDto wn = profile.Dto.model.wheelNodes;
            Transform fl = root.Find(wn.FL), fr = root.Find(wn.FR), rl = root.Find(wn.RL), rr = root.Find(wn.RR);
            if (fl == null || fr == null || rl == null || rr == null)
            {
                Debug.LogError("WORKSHOP KART wheel nodes missing on prefab");
                return false;
            }
            float wb = (fl.localPosition.z - rl.localPosition.z + fr.localPosition.z - rr.localPosition.z) * 0.5f;
            float tr = (fr.localPosition.x - fl.localPosition.x + rr.localPosition.x - rl.localPosition.x) * 0.5f;
            bool wbOk = Mathf.Abs(wb - profile.Dto.wheelbaseM) <= 0.001f;
            bool trOk = Mathf.Abs(tr - profile.Dto.trackWidthM) <= 0.001f;
            bool nodesOk = true;
            Transform[] ws = { fl, fr, rl, rr };
            for (int i = 0; i < 4; i++)
            {
                var a = profile.Spec.Wheels[i].AttachmentBody;
                nodesOk &= Mathf.Abs(ws[i].localPosition.x - a.X) <= 0.001f
                    && Mathf.Abs(ws[i].localPosition.z - a.Z) <= 0.001f
                    && Mathf.Abs(ws[i].localPosition.y + profile.Spec.Wheels[i].SuspensionRestLengthM - a.Y) <= 0.001f;
            }
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "WORKSHOP KART geoCheck wb={0:F4}/{1:F4} ({2}) track={3:F4}/{4:F4} ({5}) nodes={6}",
                wb, profile.Dto.wheelbaseM, wbOk, tr, profile.Dto.trackWidthM, trOk, nodesOk));
            return wbOk && trOk && nodesOk;
        }

        void DespawnKart()
        {
            if (IsDriving) TryExitKart();
            if (_kartGo != null)
            {
                Destroy(_kartGo);
                _kartGo = null;
            }
            _adapter = null;
            _ctl = null;
            _kb = null;
            _cumLen = null;
            _totalArcLen = 0f;
            DistanceAlongTrackMeters = 0f;
            StuckTriggered = false;
        }

        void BuildArcTable(KartTrackDef track)
        {
            if (track.centerlineX == null || track.centerlineX.Length < 4) return;
            int n = track.centerlineX.Length - 1;
            _cumLen = new float[n + 1];
            for (int i = 0; i < n; i++)
            {
                float dx = track.centerlineX[i + 1] - track.centerlineX[i];
                float dz = track.centerlineZ[i + 1] - track.centerlineZ[i];
                _cumLen[i + 1] = _cumLen[i] + Mathf.Sqrt(dx * dx + dz * dz);
            }
            _totalArcLen = _cumLen[n];
        }

        public bool TryGetKartBoundsCenter(out Vector3 worldCenter)
        {
            if (_kartGo == null)
            {
                worldCenter = Vector3.zero;
                return false;
            }
            Renderer[] renderers = _kartGo.GetComponentsInChildren<Renderer>();
            bool hasBounds = false;
            Bounds combined = default;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled) continue;
                if (!hasBounds)
                {
                    combined = r.bounds;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(r.bounds);
                }
            }
            worldCenter = hasBounds ? combined.center : _kartGo.transform.position;
            return true;
        }

        public void SetMutantEnterIgnored(bool ignored) => _mutantEnterIgnored = ignored;
        public void SetHeldKey(KeyCode key, bool down) => _kb?.Set(key, down);
        public void ReleaseAllHeldKeys() => _kb?.ReleaseAll();

        public bool TryEnterKart()
        {
            if (!HasKart || IsDriving || !IsNearKart) return false;
            if (_mutantEnterIgnored)
            {
                WorkshopUiLog.Warn("oracle", "MUTANT kart-enter-ignored: enter request ignored");
                return false;
            }

            IsDriving = true;
            _walkerWasAuto = !Boot.Walker.InputEnabled;
            Boot.Walker.InputEnabled = false;
            Boot.Walker.enabled = false;
            var cc = Boot.Walker.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;

            Camera cam = Camera.main;
            if (cam != null)
            {
                cam.transform.SetParent(null, true);
                _rig = cam.GetComponent<CameraRig>();
                if (_rig == null) _rig = cam.gameObject.AddComponent<CameraRig>();
                if (_kartCam == null) _kartCam = BuildKartCameraSettings();
                _rig.Configure(_kartCam);
                _rig.enabled = true;
                _rig.Attach(_kartGo.transform);
            }

            if (_ctl != null) _ctl.enabled = true;
            KartMaxY = KartMinY = float.NaN;
            _stuckTimer = 0f;
            StuckTriggered = false;
            Debug.Log("WORKSHOP KART entered");
            return true;
        }

        public void SetMutantWideCameraSphere(bool on) { _mutantWideCam = on; _kartCam = null; }

        CameraSettings BuildKartCameraSettings()
        {
            CameraSettings kartCam = CameraSettingsLoader.LoadDefaultLocations().Settings.Clone();
            kartCam.chase.offset = new Vector3(0f, 1.3f, -3.2f);
            kartCam.chase.lookAtHeight = 0.45f;
            kartCam.freeLook.offset = new Vector3(0f, 1.3f, -3.2f);
            kartCam.freeLook.lookAtHeight = 0.45f;
            // Barriers hug the kart: the default 0.35 m sphere (from the pivot toward the camera) touches a barrier next to the kart and pulls the camera in above it.
            // CameraRig casts against everything except the Car layer and is read-only here, so the kart profile uses the smallest allowed radius (0.05 m, CameraSettings.Validate).
            float r = _mutantWideCam ? 0.35f : 0.05f;   // oracle mutant kart-camera-wide restores the default radius
            kartCam.chase.collisionRadius = r;
            kartCam.freeLook.collisionRadius = r;
            return kartCam;
        }

        public void SetAutopilot(bool on, bool pause)
        {
            _apOn = on && IsDriving;
            _apPause = pause;
            if (!_apOn && _adapter != null) _adapter.Input = default;
        }

        public bool TryExitKart()
        {
            if (!IsDriving) return false;
            IsDriving = false;
            _apOn = false;
            if (_kb != null) _kb.ReleaseAll();
            if (_ctl != null) _ctl.enabled = false;
            if (_adapter != null) _adapter.Input = default;

            if (_rig != null)
            {
                _rig.enabled = false;
            }

            Camera cam = Camera.main;
            if (cam != null && Boot != null && Boot.Walker != null && Boot.Walker.Head != null)
            {
                cam.transform.SetParent(Boot.Walker.Head, false);
                cam.transform.localPosition = Vector3.zero;
                cam.transform.localRotation = Quaternion.identity;
            }

            if (Boot != null && Boot.Walker != null)
            {
                Boot.Walker.enabled = true;
                Boot.Walker.InputEnabled = !_walkerWasAuto;
                if (_kartGo != null && _floor != null)
                {
                    Vector3 side = _kartGo.transform.position + _kartGo.transform.right * 1.5f;
                    side.y = (float)_floor.elevation;
                    float yaw = _kartGo.transform.eulerAngles.y;
                    Boot.Walker.Teleport(side, yaw);
                }
            }

            Debug.Log("WORKSHOP KART exited");
            return true;
        }

        void Update()
        {
            if (!HasKart || Boot == null) return;
            bool consoleOpen = Boot.Console != null && Boot.Console.IsOpen;
            bool panelOpen = Boot.Panel != null && Boot.Panel.Shaft != null;
            if (!consoleOpen && !panelOpen && Input.GetKeyDown(ToggleKey))
            {
                if (IsDriving) TryExitKart();
                else if (IsNearKart) TryEnterKart();
            }

            if (IsDriving && _adapter != null && _adapter.Body != null)
            {
                UpdateTrackProgress();
            }
        }

        void FixedUpdate()
        {
            if (!_apOn || !IsDriving || _adapter == null || _adapter.Body == null) return;
            _adapter.Input = ComputeAutopilotInput();
        }

        /// <summary>Pure pursuit: aim at the centerline point 6-8 m ahead of the nearest vertex, steer by the bicycle-model angle, hold a speed cap that drops in curves.</summary>
        DriverInput ComputeAutopilotInput()
        {
            var inp = default(DriverInput);
            Transform tr = _kartGo.transform;
            float speed = Vector3.Dot(_adapter.Body.linearVelocity, tr.forward);
            if (_apPause) { inp.Brake = 1f; return inp; }
            float look = Mathf.Clamp(AutopilotLookaheadMinM + 0.25f * Mathf.Abs(speed), AutopilotLookaheadMinM, AutopilotLookaheadMaxM);
            if (!TryPointAhead(look, out Vector3 target)) { inp.Brake = 1f; return inp; }
            Vector3 local = tr.InverseTransformPoint(target);
            float alpha = Mathf.Atan2(local.x, Mathf.Max(0.01f, local.z));
            float delta = Mathf.Atan(2f * _apWheelbase * Mathf.Sin(alpha) / look);
            inp.Steer = Mathf.Clamp(delta / _apMaxSteerRad, -1f, 1f);
            float vTarget = Mathf.Lerp(AutopilotMaxSpeedMps, 3.5f, Mathf.Clamp01(Mathf.Abs(alpha) / 0.6f));
            if (speed < vTarget) inp.Throttle = Mathf.Clamp01((vTarget - speed) * 0.6f);
            else inp.Brake = Mathf.Clamp01((speed - vTarget) * 0.4f);
            return inp;
        }

        bool TryPointAhead(float lookaheadM, out Vector3 target)
        {
            target = default;
            if (_cumLen == null || _track == null || !_hasNearest) return false;
            int n = _cumLen.Length - 1;
            float baseArc = _cumLen[_prevNearestIdx];
            for (int k = 1; k <= n; k++)
            {
                int idx = (_prevNearestIdx + k) % n;
                float a = _cumLen[idx] - baseArc;
                if (a < 0f) a += _totalArcLen;
                if (a >= lookaheadM || k == n)
                {
                    target = new Vector3(_track.centerlineX[idx], _adapter.Body.position.y, _track.centerlineZ[idx]);
                    return true;
                }
            }
            return false;
        }

        void UpdateTrackProgress()
        {
            float by = _adapter.Body.position.y;
            if (float.IsNaN(KartMaxY) || by > KartMaxY) KartMaxY = by;
            if (float.IsNaN(KartMinY) || by < KartMinY) KartMinY = by;
            if (_cumLen == null || _track == null || _track.centerlineX == null) return;
            Vector3 pos = _adapter.Body.position;
            float[] cx = _track.centerlineX;
            float[] cz = _track.centerlineZ;
            int n = cx.Length - 1;

            int bestIdx = _prevNearestIdx;
            float bestD2 = float.MaxValue;
            float prevArc = _cumLen[_prevNearestIdx];
            for (int i = 0; i < n; i++)
            {
                if (_hasNearest)
                {
                    float dArc = Mathf.Abs(_cumLen[i] - prevArc);
                    dArc = Mathf.Min(dArc, _totalArcLen - dArc);
                    if (dArc > 20f) continue;
                }
                float dx = cx[i] - pos.x;
                float dz = cz[i] - pos.z;
                float d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }

            if (_hasNearest)
            {
                float ds = _cumLen[bestIdx] - _cumLen[_prevNearestIdx];
                if (ds < -_totalArcLen * 0.5f) ds += _totalArcLen;
                else if (ds > _totalArcLen * 0.5f) ds -= _totalArcLen;
                DistanceAlongTrackMeters += ds;
            }
            _prevNearestIdx = bestIdx;
            _hasNearest = true;

            float speed = _adapter.Body.linearVelocity.magnitude;
            _diagTimer += Time.deltaTime;
            if (_diagTimer >= 0.5f)
            {
                _diagTimer = 0f;
                int cCount = 0;
                if (_adapter.Contacts != null)
                    for (int i = 0; i < _adapter.Contacts.Length; i++) if (_adapter.Contacts[i].InContact) cCount++;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "WORKSHOP KART diag pos=({0:F2},{1:F2},{2:F2}) vel={3:F2} thr={4:F2} str={5:F2} fz0={6:F1} len0={7:F3} drv2={8:F1} contacts={9} steps={10} dist={11:F2} camPull={12} camGuard={13}",
                    pos.x, pos.y, pos.z, speed, _adapter.Input.Throttle, _adapter.Input.Steer, _lastFz, _lastLen, _lastDrive,
                    cCount, _adapter.Stats.FixedSteps, DistanceAlongTrackMeters,
                    _rig != null ? _rig.CollisionPullFrames : -1L, _rig != null ? _rig.GuardFrames : -1L));
            }
            if (speed >= 0.5f)
            {
                _hasMoved = true;
                _stuckTimer = 0f;
            }
            else if (_hasMoved || Mathf.Abs(_adapter.Input.Throttle) > 0.1f)
            {
                _stuckTimer += Time.deltaTime;
                if (_stuckTimer > 3.0f) StuckTriggered = true;
            }
        }
    }
}
