using System;
using NightRacer.Game;
using NightRacer.PlanetViewer;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using PVec3 = WhatIf.Planet.Vec3;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Flight
{
    /// <summary>
    /// Unity Rigidbody flight controller (RG-195).
    /// Bridges PlanetView floating-origin frame + Unity Rigidbody with Unity-free Atmosphere, AeroModel,
    /// FlightAssist, and raycast PlaneGear.
    /// </summary>
    public sealed class PlaneController : MonoBehaviour
    {
        public const int PlaneLayer = 8;

        public readonly AeroModel Aero = new AeroModel();
        public readonly FlightAssist Assist = new FlightAssist();
        public readonly PlaneGear Gear = new PlaneGear();

        public Rigidbody Body { get; private set; }
        public PlaneMesh.VisualRefs Visual { get; private set; }
        public PlaneCamera PlaneCam;
        public SpaceplaneEffects Effects { get; private set; }
        public bool ExternalKinematicMode { get; private set; }
        public bool IsSpaceplane { get; private set; }

        public bool ManualInputEnabled = true;
        public bool AssistEnabled { get => Assist.Enabled; set => Assist.Enabled = value; }
        public bool AutopilotOverride;
        public bool GodMode;
        public FlightControlInput ScriptInput;
        public Func<float, FlightControlInput> AutopilotTick;
        public Action OnManualReset;

        public FlightControlInput RawInput { get; set; }
        public FlightControlInput AppliedInput { get; private set; }
        public AeroOutput LastAero { get; private set; }
        public AtmosphereSample LastAtmo { get; private set; }
        public float EnginePower { get; private set; }
        public float Airbrake { get; private set; }
        public PVec3 PlanetDir { get; private set; } = new PVec3(0, 1, 0);

        public float SpeedMs { get; private set; }
        public float VerticalSpeedMs { get; private set; }
        public double AltMslM { get; private set; }
        public double AltAglM { get; private set; }
        public float HeadingDeg { get; private set; }
        public float PitchDeg { get; private set; }
        public float BankDeg { get; private set; }
        public float FpaDeg { get; private set; }
        public float PitchRateDegS { get; private set; }
        public float RollRateDegS { get; private set; }
        public float LoadFactorG { get; private set; } = 1f;
        public bool StallWarning { get; private set; }
        public bool InCrashFreeze { get; private set; }
        public int Crashes { get; private set; }
        public double MaxRebaseJumpM { get; private set; }
        public float MinGroundClearanceM { get; private set; } = float.MaxValue;
        public bool LightsOn { get; private set; }

        Light[] spotLights;

        PlanetView pview;
        ulong planetSeed;
        int worldMask;
        bool restoreInterp;
        float crashTimer;
        bool hasSafePose;
        PVec3 safeDir, safeHeading;
        double safeAltAglM = 350.0;
        float safeSpeedMs = 135f;

        // Smooth keyboard stick state
        float keyElev, keyAil, keyRud;
        float manualThrottle = 0.65f;
        float manualAirbrake;
        bool manualGear = true;
        float manualFlaps;

        NativeXInputBackend xinput;
        float nextPadProbeTime;
        bool padConnected;

        public void Init(PlanetView pv, ulong seed, bool manualInput, float initialThrottle, bool gearDown, float flaps = 0f, bool useSpaceplane = false)
        {
            pview = pv;
            planetSeed = seed;
            ManualInputEnabled = manualInput;
            IsSpaceplane = useSpaceplane;
            manualThrottle = Mathf.Clamp01(initialThrottle);
            manualGear = gearDown;
            manualFlaps = Mathf.Clamp01(flaps);
            worldMask = ~(1 << PlaneLayer);

            if (useSpaceplane)
            {
                Aero.ApplySpaceplaneConfig();
                for (int i = 0; i < Gear.Specs.Length; i++)
                {
                    Gear.Specs[i].SpringK *= 2.0f;
                    Gear.Specs[i].DamperC *= 2.0f;
                }
            }

            Body = gameObject.AddComponent<Rigidbody>();
            Body.mass = Aero.MassKg;
            Body.useGravity = true;
            Body.linearDamping = 0f;
            Body.angularDamping = 0.05f;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
            Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            if (useSpaceplane)
            {
                Visual = SpaceplaneMesh.Build(gameObject, PlaneLayer, out MeshRenderer plasmaRen, out Material plasmaMat);
                Effects = gameObject.AddComponent<SpaceplaneEffects>();
                Effects.Init(plasmaRen, plasmaMat);
                Body.centerOfMass = Vector3.zero;
                Body.inertiaTensor = new Vector3(38000f, 52000f, 16000f);
            }
            else
            {
                Visual = PlaneMesh.Build(gameObject, PlaneLayer);
                Body.centerOfMass = Vector3.zero;
                Body.inertiaTensor = new Vector3(14500f, 18500f, 5200f);
            }
            Body.inertiaTensorRotation = Quaternion.identity;

            Gear.Deploy = gearDown ? 1f : 0f;
            PlaneMesh.SetGearPose(Visual, Gear.Deploy);

            InitSpotlights(Array.IndexOf(Environment.GetCommandLineArgs(), "--kn5-night") >= 0);

            if (manualInput) xinput = new NativeXInputBackend();
        }

        public void InitSpotlights(bool startOn)
        {
            if (spotLights != null) { SetLights(startOn); return; }
            spotLights = new Light[2];
            float fwdZ = IsSpaceplane ? 6.5f : 4.2f;
            float halfX = IsSpaceplane ? 0.55f : 0.85f;
            for (int i = 0; i < 2; i++)
            {
                int side = i == 0 ? -1 : 1;
                var go = new GameObject(side < 0 ? "LandingSpot_L" : "LandingSpot_R");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(side * halfX, -0.15f, fwdZ);
                go.transform.localRotation = Quaternion.Euler(3.5f, 0f, 0f);
                var l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                l.spotAngle = 55f;
                l.innerSpotAngle = 28f;
                l.range = 240f;
                l.intensity = 750f;
                l.color = new Color(1f, 0.94f, 0.84f);
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.ForcePixel;
                spotLights[i] = l;
            }
            SetLights(startOn);
        }

        public void SetLights(bool on)
        {
            LightsOn = on;
            if (spotLights == null) return;
            for (int i = 0; i < spotLights.Length; i++)
            {
                if (spotLights[i] != null) spotLights[i].enabled = on;
            }
        }

        /// <summary>RG-190: drives the spaceplane kinematically from double-precision ReentrySimulation above ~28 km.</summary>
        public void SyncExternalState(Vector3 pos, Quaternion rot, Vector3 velW, double altMslM, double mach, float gLoad, double rho, double heatFluxWm2)
        {
            ExternalKinematicMode = true;
            if (Body != null && !Body.isKinematic) Body.isKinematic = true;
            transform.SetPositionAndRotation(pos, rot);
            if (Body != null) Body.position = pos;

            SampleState(pos, rot, velW, Vector3.zero);
            AltMslM = altMslM;
            LoadFactorG = gLoad;
            LastAtmo = new AtmosphereSample { AltitudeM = altMslM, DensityKgM3 = rho, DensityRatio = rho / Atmosphere.SeaLevelDensity };
            LastAero = new AeroOutput { AirspeedMs = velW.magnitude, Mach = (float)mach, DynamicPressurePa = (float)(0.5 * rho * velW.sqrMagnitude) };
            if (Effects != null) Effects.UpdateEffects(heatFluxWm2, rho, altMslM, mach, gLoad);
        }

        /// <summary>RG-190: hands over smoothly from ReentrySimulation to Rigidbody flight below ~28 km.</summary>
        public void HandoffFromExternal(Vector3 pos, Quaternion rot, Vector3 velW, float throttle = 0.2f)
        {
            ExternalKinematicMode = false;
            Place(pos, rot, velW, false, throttle, true);
            Body.mass = Aero.MassKg;
            Body.centerOfMass = Vector3.zero;
            Body.inertiaTensor = IsSpaceplane ? new Vector3(38000f, 52000f, 16000f) : new Vector3(14500f, 18500f, 5200f);
            Body.inertiaTensorRotation = Quaternion.identity;
        }

        public void Place(Vector3 pos, Quaternion rot, Vector3 vel, bool gearDown, float throttle, bool resetAssist = true)
        {
            Body.isKinematic = false;
            Body.position = pos;
            Body.rotation = rot;
            Body.linearVelocity = vel;
            Body.angularVelocity = Vector3.zero;
            transform.SetPositionAndRotation(pos, rot);
            UPhysics.SyncTransforms();

            manualGear = gearDown;
            manualThrottle = Mathf.Clamp01(throttle);
            EnginePower = manualThrottle;
            manualAirbrake = 0f;
            Airbrake = 0f;
            Gear.Deploy = gearDown ? 1f : 0f;
            PlaneMesh.SetGearPose(Visual, Gear.Deploy);
            if (resetAssist) Assist.Reset();
            SampleState(pos, rot, vel, Vector3.zero);
        }

        public void SetSafeAirPose(PVec3 dir, PVec3 heading, double altAglM, float speedMs)
        {
            safeDir = dir.Normalized();
            safeHeading = heading.Normalized();
            safeAltAglM = Math.Max(320.0, altAglM);
            safeSpeedMs = Mathf.Max(speedMs, 90f);
            hasSafePose = true;
        }

        public void RebaseIfNeeded(Camera cam, double rebaseM)
        {
            if (pview == null) return;
            Vector3 cp = Body.position;
            if (new Vector2(cp.x, cp.z).magnitude <= rebaseM) return;

            PlanetFrame old = pview.Frame;
            PVec3 pc = old.FromUnity(Body.position);
            PVec3 pfoc = old.FromUnity(cp);
            PVec3 pcam = cam != null ? old.FromUnity(cam.transform.position) : pc;
            Quaternion camR = cam != null ? cam.transform.rotation : Quaternion.identity;
            Vector3 lv = Body.linearVelocity, av = Body.angularVelocity;
            Quaternion rr = Body.rotation;

            pview.Rebase(pfoc.Normalized());
            PlanetFrame nf = pview.Frame;
            Quaternion q = PlanetFrame.Between(old, nf);

            Body.interpolation = RigidbodyInterpolation.None;
            restoreInterp = true;
            Vector3 np = nf.ToUnity(pc);
            Body.position = np;
            Body.rotation = q * rr;
            Body.linearVelocity = q * lv;
            Body.angularVelocity = q * av;
            transform.SetPositionAndRotation(np, q * rr);

            if (cam != null) cam.transform.SetPositionAndRotation(nf.ToUnity(pcam), q * camR);
            if (PlaneCam != null) PlaneCam.OnRebase(q);
            UPhysics.SyncTransforms();

            MaxRebaseJumpM = Math.Max(MaxRebaseJumpM, (nf.FromUnity(np) - pc).Length);
        }

        void Update()
        {
            if (restoreInterp && Body != null)
            {
                Body.interpolation = RigidbodyInterpolation.Interpolate;
                restoreInterp = false;
            }

            if (InCrashFreeze)
            {
                crashTimer -= Time.unscaledDeltaTime;
                if (crashTimer <= 0f)
                {
                    InCrashFreeze = false;
                    ResetToSafePose();
                }
                return;
            }

            if (!ManualInputEnabled || AutopilotOverride) return;

            float dt = Time.unscaledDeltaTime;
            // Edge toggles
            if (Input.GetKeyDown(KeyCode.G)) manualGear = !manualGear;
            if (Input.GetKeyDown(KeyCode.V)) manualFlaps = manualFlaps > 0.5f ? 0f : 1f;
            if (Input.GetKeyDown(KeyCode.T)) Assist.Enabled = !Assist.Enabled;
            if (Input.GetKeyDown(KeyCode.I)) GodMode = !GodMode;
            if (Input.GetKeyDown(KeyCode.L)) SetLights(!LightsOn);
            if (Input.GetKeyDown(KeyCode.R))
            {
                if (OnManualReset != null) OnManualReset();
                else ResetToSafePose();
                return;
            }

            // Throttle (0.40/s ramp)
            float thrDelta = 0f;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) thrDelta += 0.40f;
            bool ctrlHeld = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrlHeld) thrDelta -= 0.40f;

            // Keyboard flight controls: W/S nose down/up, A/D roll, Q/E yaw
            float targetElev = (Input.GetKey(KeyCode.S) ? 1f : 0f) - (Input.GetKey(KeyCode.W) ? 1f : 0f);
            float targetAil = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
            float targetRud = (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);
            bool bHeld = Input.GetKey(KeyCode.B);
            float brakes = bHeld ? 1f : 0f;

            const float pressRate = 3.5f;
            const float releaseRate = 5.5f;
            keyElev = Mathf.MoveTowards(keyElev, targetElev, dt * (Mathf.Abs(targetElev) > 0.05f ? pressRate : releaseRate));
            keyAil = Mathf.MoveTowards(keyAil, targetAil, dt * (Mathf.Abs(targetAil) > 0.05f ? pressRate : releaseRate));
            keyRud = Mathf.MoveTowards(keyRud, targetRud, dt * (Mathf.Abs(targetRud) > 0.05f ? pressRate : releaseRate));

            float elev = keyElev, ail = keyAil, rud = keyRud;

            // XInput gamepad: left stick pitch/roll, triggers throttle, bumpers yaw, A brakes
            if (xinput != null && (padConnected || Time.unscaledTime >= nextPadProbeTime))
            {
                XInputState xs;
                int rc = xinput.GetState(0, out xs);
                padConnected = rc == 0;
                if (!padConnected) nextPadProbeTime = Time.unscaledTime + 1.0f;
                else
                {
                    float lx = DeadzoneStick(xs.Gamepad.ThumbLX / 32767f, 0.14f);
                    float ly = DeadzoneStick(xs.Gamepad.ThumbLY / 32767f, 0.14f);
                    if (Mathf.Abs(lx) > 0.01f) ail = Mathf.Clamp(ail + lx, -1f, 1f);
                    if (Mathf.Abs(ly) > 0.01f) elev = Mathf.Clamp(elev - ly, -1f, 1f); // pull back = nose up
                    float rt = xs.Gamepad.RightTrigger / 255f;
                    float lt = xs.Gamepad.LeftTrigger / 255f;
                    if (rt > 0.08f) thrDelta += rt * 0.50f;
                    if (lt > 0.08f) thrDelta -= lt * 0.50f;
                    if ((xs.Gamepad.Buttons & 0x0100) != 0) rud = Mathf.Clamp(rud - 1f, -1f, 1f); // LeftShoulder
                    if ((xs.Gamepad.Buttons & 0x0200) != 0) rud = Mathf.Clamp(rud + 1f, -1f, 1f); // RightShoulder
                    if ((xs.Gamepad.Buttons & 0x1000) != 0) brakes = 1f; // A
                }
            }

            elev = StickCurve(Mathf.Clamp(elev, -1f, 1f));
            ail = StickCurve(Mathf.Clamp(ail, -1f, 1f));
            rud = StickCurve(Mathf.Clamp(rud, -1f, 1f));

            manualThrottle = Mathf.Clamp01(manualThrottle + thrDelta * dt);
            bool airborne = Gear.GroundedCount == 0 && AltAglM > 1.2;
            bool wantAirbrake = airborne && (brakes > 0.5f || (ctrlHeld && manualThrottle <= 0.08f));
            manualAirbrake = Mathf.MoveTowards(manualAirbrake, wantAirbrake ? 1f : 0f, dt * 2.5f);
            Airbrake = manualAirbrake;

            RawInput = new FlightControlInput
            {
                Throttle = manualThrottle,
                Elevator = elev,
                Aileron = ail,
                Rudder = rud,
                Flaps = manualFlaps,
                GearDown = manualGear,
                Brakes = brakes,
                Airbrake = manualAirbrake
            };
        }

        void FixedUpdate()
        {
            if (Body == null || pview == null || InCrashFreeze || ExternalKinematicMode) return;
            float dt = Time.fixedDeltaTime;

            Vector3 pos = Body.position;
            Quaternion rot = Body.rotation;
            Vector3 velW = Body.linearVelocity;
            Vector3 angW = Body.angularVelocity;

            SampleState(pos, rot, velW, angW);

            // Water contact check
            PVec3 pPlanet = pview.Frame.FromUnity(pos);
            PVec3 dir = pPlanet.Normalized();
            var surf = PlanetColors.Surface(planetSeed);
            SurfaceSample ss;
            surf.Sample(dir, out ss);
            if (ss.Kind == SurfaceKind.Ocean || ss.Kind == SurfaceKind.Sea || ss.Kind == SurfaceKind.Lake)
            {
                double waterLevel = ss.Kind == SurfaceKind.Lake ? ss.WaterLevelM : 0.0;
                if (AltMslM <= waterLevel + 0.8)
                {
                    if (GodMode)
                    {
                        Vector3 upW = pview.Frame.DirToUnity(dir).normalized;
                        Vector3 minPos = pview.Frame.ToUnity(dir * (CubeSphere.Radius + waterLevel + 0.85));
                        if (Vector3.Dot(pos - minPos, upW) < 0f)
                        {
                            pos = minPos;
                            Body.position = pos;
                        }
                        float vUp = Vector3.Dot(velW, upW);
                        if (vUp < 1.5f)
                        {
                            velW += upW * (1.5f - vUp);
                            Body.linearVelocity = velW;
                        }
                    }
                    else if (AltMslM <= waterLevel + 0.65)
                    {
                        TriggerCrash("water contact");
                        return;
                    }
                }
            }

            // Select raw input (manual vs autopilot script)
            FlightControlInput raw = AutopilotOverride ? (AutopilotTick != null ? AutopilotTick(dt) : ScriptInput) : RawInput;
            bool airborne = Gear.GroundedCount == 0 && AltAglM > 1.2;

            FlightControlInput cmd = AutopilotOverride
                ? raw
                : Assist.ApplyAssist(raw, SpeedMs, FpaDeg, PitchDeg, BankDeg, PitchRateDegS, RollRateDegS, LastAero.BetaDeg, airborne, dt);
            AppliedInput = cmd;

            // Engine spool (1.8/s) & nonlinear thrust curve (0.25*p + 0.75*p^2)
            float cmdThr = Mathf.Clamp01(cmd.Throttle);
            EnginePower = Mathf.MoveTowards(EnginePower, cmdThr, dt * 1.8f);
            Airbrake = Mathf.Clamp01(cmd.Airbrake);
            FlightControlInput aeroCmd = cmd;
            aeroCmd.Throttle = 0.25f * EnginePower + 0.75f * EnginePower * EnginePower;

            // Body-frame velocities
            Quaternion invRot = Quaternion.Inverse(rot);
            Vector3 vBodyU = invRot * velW;
            Vector3 wBodyU = invRot * angW;

            var atmo = Atmosphere.Sample(AltMslM);
            LastAtmo = atmo;
            var aeroOut = Aero.Evaluate(
                new Vector3(vBodyU.x, vBodyU.y, vBodyU.z) is Vector3 vb ? new FlightVec3(vb.x, vb.y, vb.z) : FlightVec3.Zero,
                new FlightVec3(wBodyU.x, wBodyU.y, wBodyU.z),
                atmo,
                aeroCmd);
            LastAero = aeroOut;

            Body.AddRelativeForce(new Vector3(aeroOut.ForceBodyN.X, aeroOut.ForceBodyN.Y, aeroOut.ForceBodyN.Z), ForceMode.Force);
            Body.AddRelativeTorque(new Vector3(aeroOut.TorqueBodyNm.X, aeroOut.TorqueBodyNm.Y, aeroOut.TorqueBodyNm.Z), ForceMode.Force);

            // Landing gear raycasts + friction
            float steerInput = Mathf.Abs(cmd.Rudder) > 0.05f ? cmd.Rudder : cmd.Aileron * 0.4f;
            Gear.Step(Body, cmd.GearDown, steerInput, cmd.Brakes, worldMask, dt);
            PlaneMesh.SetGearPose(Visual, Gear.Deploy);

            // Hard landing / high-bank ground check on gear
            if (!GodMode && Gear.GroundedCount > 0 && (-VerticalSpeedMs > 8.0f || Mathf.Abs(BankDeg) > 30f))
            {
                TriggerCrash("hard landing / bank > 30 deg");
                return;
            }

            // Load factor G (lift + normal gear reaction along body +Y)
            Vector3 gearLocal = invRot * (Vector3.up * (Gear.States[0].NormalForceN + Gear.States[1].NormalForceN + Gear.States[2].NormalForceN));
            LoadFactorG = (aeroOut.ForceBodyN.Y + gearLocal.y) / (Aero.MassKg * 9.81f);
            float stallThresh = Aero.WingAreaM2 > 21f ? (cmd.Flaps > 0.5f ? 31f : 37f) : (cmd.Flaps > 0.5f ? 39f : 46f);
            StallWarning = airborne && (aeroOut.Stalled || (SpeedMs < stallThresh && AltAglM > 8.0));

            if (Effects != null)
            {
                double qSub = ReentrySimulation.SuttonGravesK * Math.Sqrt(atmo.DensityKgM3 / Math.Max(0.05, Aero.NoseRadiusM)) * SpeedMs * SpeedMs * SpeedMs;
                Effects.UpdateEffects(qSub, atmo.DensityKgM3, AltMslM, aeroOut.Mach, LoadFactorG);
            }

            // Record safe air pose (>= 300 m AGL, level, flying)
            if (AltAglM >= 300.0 && Mathf.Abs(BankDeg) < 25f && SpeedMs > 55f)
            {
                PVec3 fwdP = pview.Frame.DirFromUnity(Vector3.ProjectOnPlane(rot * Vector3.forward, Vector3.up).normalized);
                SetSafeAirPose(dir, fwdP, AltAglM, SpeedMs);
            }
        }

        void OnCollisionEnter(Collision col) { CheckCollisionCrash(col); }
        void OnCollisionStay(Collision col) { CheckCollisionCrash(col); }

        void CheckCollisionCrash(Collision col)
        {
            if (GodMode || InCrashFreeze) return;
            if (col.collider == null || col.collider.gameObject.layer == PlaneLayer) return;
            if (-VerticalSpeedMs > 8.0f || Mathf.Abs(BankDeg) > 30f || !AppliedInput.GearDown)
            {
                TriggerCrash("terrain/road impact col=" + col.collider.name + " agl=" + AltAglM.ToString("F1") + " vs=" + VerticalSpeedMs.ToString("F1") + " b=" + BankDeg.ToString("F1") + " gear=" + AppliedInput.GearDown);
            }
        }

        void TriggerCrash(string why)
        {
            if (InCrashFreeze) return;
            Crashes++;
            InCrashFreeze = true;
            crashTimer = 1.0f;
            Body.linearVelocity = Vector3.zero;
            Body.angularVelocity = Vector3.zero;
            Body.isKinematic = true;
            Debug.Log("[RG-195] plane crash/water (" + why + "), resetting in 1 s");
        }

        public void ResetToSafePose()
        {
            if (pview == null || Body == null) return;
            if (!hasSafePose)
            {
                PVec3 dir = pview.Frame.FromUnity(Body.position).Normalized();
                PVec3 fwd = pview.Frame.DirFromUnity(Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized);
                SetSafeAirPose(dir, fwd, 350.0, 135f);
            }

            pview.Rebase(safeDir);
            double gh = PlanetColors.Surface(planetSeed).Height(safeDir);
            double altMsl = Math.Max(gh, 0.0) + safeAltAglM;
            Vector3 pos = pview.Frame.ToUnity(safeDir * (CubeSphere.Radius + altMsl));
            Vector3 fwdU = pview.Frame.DirToUnity(safeHeading);
            fwdU.y = 0f;
            if (fwdU.sqrMagnitude < 1e-4f) fwdU = Vector3.forward;
            fwdU.Normalize();

            Quaternion rot = Quaternion.LookRotation(fwdU, Vector3.up);
            Place(pos, rot, fwdU * safeSpeedMs, false, 0.65f, true);
            if (PlaneCam != null) PlaneCam.Snap();
        }

        void SampleState(Vector3 pos, Quaternion rot, Vector3 velW, Vector3 angW)
        {
            SpeedMs = velW.magnitude;
            VerticalSpeedMs = velW.y;

            if (pview != null)
            {
                PVec3 pPlanet = pview.Frame.FromUnity(pos);
                PVec3 dir = pPlanet.Normalized();
                PlanetDir = dir;
                AltMslM = pPlanet.Length - CubeSphere.Radius;
                double gh = PlanetColors.Surface(planetSeed).Height(dir);
                AltAglM = Math.Max(0.0, AltMslM - gh);

                RaycastHit hit;
                if (UPhysics.Raycast(pos + Vector3.up * 5f, Vector3.down, out hit, 600f, worldMask, QueryTriggerInteraction.Ignore))
                {
                    float clearance = pos.y - hit.point.y;
                    if (clearance < MinGroundClearanceM) MinGroundClearanceM = clearance;
                    AltAglM = Math.Max(0.0, clearance - 1.02f);
                }
            }

            Vector3 fwd = rot * Vector3.forward;
            Vector3 right = rot * Vector3.right;
            Vector3 up = rot * Vector3.up;

            PitchDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
            BankDeg = Mathf.Atan2(-right.y, up.y) * Mathf.Rad2Deg;
            if (pview != null)
            {
                Vector3 fwdFlat = new Vector3(fwd.x, 0f, fwd.z);
                if (fwdFlat.sqrMagnitude < 1e-6f) fwdFlat = Vector3.forward;
                HeadingDeg = (float)PlanetNavigation.TrueNorthHeadingDeg(PlanetDir, pview.Frame.DirFromUnity(fwdFlat));
            }
            else
            {
                float hdg = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                HeadingDeg = (hdg % 360f + 360f) % 360f;
            }
            FpaDeg = SpeedMs > 2f ? Mathf.Asin(Mathf.Clamp(velW.y / SpeedMs, -1f, 1f)) * Mathf.Rad2Deg : 0f;

            Vector3 angLocal = Quaternion.Inverse(rot) * angW;
            PitchRateDegS = -angLocal.x * Mathf.Rad2Deg;
            RollRateDegS = -angLocal.z * Mathf.Rad2Deg;
        }

        static float StickCurve(float x) => Mathf.Sign(x) * (0.35f * Mathf.Abs(x) + 0.65f * x * x);

        static float DeadzoneStick(float v, float dz)
        {
            float av = Mathf.Abs(v);
            if (av <= dz) return 0f;
            return Mathf.Sign(v) * ((av - dz) / (1f - dz));
        }
    }
}
