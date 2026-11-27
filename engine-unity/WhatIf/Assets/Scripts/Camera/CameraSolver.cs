using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>Scalar maths of the camera (RG-032). Plain C#; every function takes dt from the caller, so any frame rate gives the same result.</summary>
    public static class CameraMath
    {
        /// <summary>1 - exp(-k dt): the fraction of the remaining distance covered in dt. Composes exactly: two steps of dt/2 equal one step of dt.</summary>
        public static float Factor(float k, float dt)
        {
            if (!(dt > 0f) || !(k > 0f)) return 0f;
            return 1f - Mathf.Exp(-k * dt);
        }

        /// <summary>Exponential smoothing toward a target that is held constant during the step.</summary>
        public static float Smooth(float current, float target, float k, float dt) { return current + (target - current) * Factor(k, dt); }

        public static float SmoothAngle(float currentDeg, float targetDeg, float k, float dt) { return currentDeg + Mathf.DeltaAngle(currentDeg, targetDeg) * Factor(k, dt); }

        /// <summary>
        /// Exact solution of x' = k (T(t) - x) over one step when the target moves linearly from tPrev to tNew (first-order hold). For a target that moves at a
        /// constant speed s the lag settles at exactly s/k at ANY frame rate (plain sample-and-hold smoothing settles at s/k - s dt/2, which depends on dt).
        /// </summary>
        public static float Follow(float x, float tPrev, float tNew, float k, float dt)
        {
            if (!(dt > 0f) || !(k > 0f)) return tNew;
            float e = Mathf.Exp(-k * dt);
            float s = (tNew - tPrev) / dt;
            return tNew - s / k + (x - tPrev + s / k) * e;
        }

        public static Vector3 Follow(Vector3 x, Vector3 tPrev, Vector3 tNew, float k, float dt)
        {
            if (!(dt > 0f) || !(k > 0f)) return tNew;
            float e = Mathf.Exp(-k * dt);
            Vector3 s = (tNew - tPrev) / (dt * k);   // s / k
            return tNew - s + (x - tPrev + s) * e;
        }

        /// <summary>Target FOV for a speed: smoothstep from fovRest (at 0) to fovMax (at fovSpeedMps), clamped. Monotonic non-decreasing in speed.</summary>
        public static float FovForSpeed(float speedMps, float fovRest, float fovMax, float fovSpeedMps)
        {
            if (!(speedMps > 0f)) return fovRest;      // also NaN
            float t = Mathf.Clamp01(speedMps / Mathf.Max(0.01f, fovSpeedMps));
            return fovRest + (fovMax - fovRest) * (t * t * (3f - 2f * t));
        }

        public static float SmoothStep01(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        /// <summary>Heading of a rotation about +Y (deg), from its forward vector, so roll and pitch of the car do not enter.</summary>
        public static float HeadingDeg(Quaternion rotation)
        {
            Vector3 f = rotation * Vector3.forward;
            if (f.x * f.x + f.z * f.z < 1e-6f) { Vector3 u = rotation * Vector3.up; return Mathf.Atan2(u.x, u.z) * Mathf.Rad2Deg; }   // looking straight up/down
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }
    }

    /// <summary>Answers "how far can a sphere travel from here along this direction". The rig implements it with a sphere cast; tests use a fake.</summary>
    public interface ICameraObstacles
    {
        /// <summary>Distance (0..maxDistance) a sphere of the given radius can move from 'origin' along unit 'direction' before it touches a world collider (the car is excluded). maxDistance when free.</summary>
        float FreeDistance(Vector3 origin, Vector3 direction, float maxDistance, float radius);
    }

    /// <summary>What the solver needs to know about the car in one frame. Position / Rotation are the INTERPOLATED render pose of the car.</summary>
    public struct CameraTarget
    {
        public Vector3 Position;
        public Quaternion Rotation;
        /// <summary>Speed in m/s (>= 0).</summary>
        public float Speed;
        /// <summary>Car renderer bounds in the car's local space (centre and half extents), for the "never inside the car" guard.</summary>
        public Vector3 BoundsCenter, BoundsExtents;
        public bool HasBounds;
        public Vector3 CockpitEye;
        public Quaternion CockpitRotation;
        public bool HasCockpitPose;
    }

    public struct CameraPose
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public float Fov;
    }

    /// <summary>Per-frame diagnostics of the solver (for tests and reports).</summary>
    public struct CameraSolverInfo
    {
        /// <summary>Fraction (0..1) of the way from the pivot to the desired camera position that is free of obstacles this frame.</summary>
        public float FreeRatio;
        /// <summary>Fraction actually used (eased back out after a collision).</summary>
        public float UsedRatio;
        public bool CollisionPull;
        public bool Snapped;
        public bool PushedOutOfCar;
        public bool Blending;
        public float PivotY;
    }

    /// <summary>
    /// The camera brain (RG-032), plain C#: no MonoBehaviour, no Unity time and no physics calls except through <see cref="ICameraObstacles"/>.
    /// The caller supplies dt, the car pose and speed, the look axes and the obstacle query, so the maths can be run at 30 / 60 / 144 fps in a unit test.
    ///
    /// Chase / free-look:
    ///  - the heading of the camera follows the car heading (rotationStiffness, <see cref="CameraMath.Follow(float,float,float,float,float)"/>); the free-look orbit angles come on top;
    ///  - the camera sits at car position + a smoothed offset vector (positionStiffness): glued to the car's translation, so the car does not lag in the
    ///    view, the camera only swings around it when the heading changes;
    ///  - a sphere is cast from the pivot (car + lookAtHeight) toward that position; the camera never goes beyond what is free: it is pulled in immediately
    ///    and eases back out with collisionEaseOutStiffness.
    /// Bumper follows the full car transform with a collision cast. Cockpit follows the driver's eye and cuts to/from exterior cameras.
    /// FOV: smoothstep of the speed, followed with fovStiffness. A profile switch blends from the last output pose (kept in car space) over switchBlendS on an
    /// arc around the car. Last guard on every output: the camera sphere is moved up if it would be inside the car's bounds (inflated by carClearanceM).
    /// No allocation per call.
    /// </summary>
    public sealed class CameraSolver
    {
        public CameraSettings Settings { get; private set; }
        public CameraProfileKind Kind { get; private set; }
        public CameraSolverInfo Info;
        public int Switches { get; private set; }
        public int SafetyPushes { get; private set; }
        /// <summary>The user's free-look orbit relative to the chase direction (deg).</summary>
        public float OrbitYawDeg => _orbitYaw;
        public float OrbitPitchDeg => _orbitPitch;
        public CameraPose Last => _last;
        public bool BlendActive => _blendT < Settings.switchBlendS;

        /// <summary>A jump of the car larger than this between two calls snaps the camera instead of flying after it (teleport / reset).</summary>
        public const float TeleportDistanceM = 25f;
        const float BlendPivotHeightM = 1.5f;

        CameraPose _last;
        bool _init;
        float _head, _headT;                        // smoothed camera heading and the (unwrapped) heading it follows, deg
        float _orbitYaw, _orbitPitch, _fov, _usedRatio;
        float _downhillGrade, _uphillGrade;
        Vector3 _offset, _offsetT;                  // smoothed offset from the car origin and the desired offset it follows
        Vector3 _lastCarPos; Quaternion _lastCarRot = Quaternion.identity;
        bool _hasLast;
        Vector3 _blendFromLocal; Quaternion _blendFromRotLocal; float _blendFromFov;
        float _blendT;

        public CameraSolver(CameraSettings settings) { Configure(settings); }

        public void Configure(CameraSettings settings)
        {
            Settings = settings;
            CameraSettings.TryKind(settings.startProfile, out CameraProfileKind k);
            Kind = k;
            _blendT = settings.switchBlendS;
            _init = false; _hasLast = false; _downhillGrade = 0f; _uphillGrade = 0f;
        }

        public CameraProfileDto Profile => Settings.Profile(Kind);

        /// <summary>Forget all state: the next Update places the camera exactly at its desired pose.</summary>
        public void Reset() { _init = false; _hasLast = false; _downhillGrade = 0f; _uphillGrade = 0f; _blendT = Settings.switchBlendS; }

        /// <summary>Switches the profile. Changes only the camera: the outgoing pose is blended into the new one over switchBlendS.</summary>
        public void SetProfile(CameraProfileKind kind)
        {
            if (kind == Kind) return;
            bool crossesCabin = Kind == CameraProfileKind.Cockpit || kind == CameraProfileKind.Cockpit;
            Kind = kind;
            Switches++;
            if (crossesCabin) _blendT = Settings.switchBlendS;
            else if (_hasLast)
            {
                Quaternion inv = Quaternion.Inverse(_lastCarRot);
                _blendFromLocal = inv * (_last.Position - _lastCarPos);
                _blendFromRotLocal = inv * _last.Rotation;
                _blendFromFov = _last.Fov;
                _blendT = 0f;
            }
            _init = false;            // the new profile starts from its own desired pose; the blend hides the jump
            _orbitYaw = 0f; _orbitPitch = 0f;
        }

        public CameraProfileKind Next() { return (CameraProfileKind)(((int)Kind + 1) % 4); }

        /// <summary>Test hook: puts the free-look orbit at an absolute angle (deg). Only meaningful for the free-look profile.</summary>
        public void SetOrbit(float yawDeg, float pitchDeg) { _orbitYaw = yawDeg; _orbitPitch = pitchDeg; }

        /// <summary>Advances the camera by dt (> 0) and writes the pose. lookX / lookY are the free-look axes (-1..1).</summary>
        public void Update(float dt, in CameraTarget t, float lookX, float lookY, ICameraObstacles obstacles, ref CameraPose pose)
        {
            if (!(dt > 0f) || float.IsInfinity(dt)) dt = 1f / 60f;
            if (dt > 0.25f) dt = 0.25f;
            CameraProfileDto p = Profile;
            Info = default;

            if (_hasLast && (t.Position - _lastCarPos).sqrMagnitude > TeleportDistanceM * TeleportDistanceM) { _init = false; _blendT = Settings.switchBlendS; }

            Vector3 aim = default;
            CameraPose raw;
            bool inside = Kind == CameraProfileKind.Cockpit;
            if (inside)
            {
                Info.Snapped = !_init;
                Vector3 eye = t.HasCockpitPose ? t.CockpitEye : p.offset;
                Quaternion eyeRotation = t.HasCockpitPose ? t.CockpitRotation : Quaternion.Euler(p.pitchDeg, 0f, 0f);
                raw = new CameraPose { Position = t.Position + t.Rotation * eye, Rotation = t.Rotation * eyeRotation };
            }
            else if (Kind == CameraProfileKind.Bumper) raw = SolveBumper(dt, in t, p, obstacles);
            else raw = SolveChase(dt, in t, p, lookX, lookY, obstacles, out aim);

            // FOV (shared): follows the speed; the first frame after a snap takes the target
            float fovTarget = CameraMath.FovForSpeed(t.Speed, p.fovRest, p.fovMax, p.fovSpeedMps);
            _fov = _init ? CameraMath.Smooth(_fov, fovTarget, p.fovStiffness, dt) : fovTarget;
            raw.Fov = _fov;
            _init = true;

            bool lookAtPivot = Kind != CameraProfileKind.Bumper;
            if (_blendT < Settings.switchBlendS)
            {
                Info.Blending = true;
                float w = CameraMath.SmoothStep01(_blendT / Mathf.Max(1e-4f, Settings.switchBlendS));
                _blendT += dt;
                Quaternion fromRot = t.Rotation * _blendFromRotLocal;
                raw.Position = t.Position + t.Rotation * ArcAroundCar(_blendFromLocal, Quaternion.Inverse(t.Rotation) * (raw.Position - t.Position), w);
                raw.Rotation = Quaternion.Slerp(fromRot, raw.Rotation, w);
                raw.Fov = Mathf.Lerp(_blendFromFov, raw.Fov, w);
                lookAtPivot = false;
                // the blended path was not cast: clamp it to what is free (immediately)
                Vector3 bp = t.Position + Vector3.up * BlendPivotHeightM;
                Vector3 d = raw.Position - bp;
                float dist = d.magnitude;
                if (obstacles != null && dist > 1e-4f)
                {
                    float freeDist = obstacles.FreeDistance(bp, d / dist, dist, p.collisionRadius);
                    if (freeDist < dist) raw.Position = bp + d / dist * freeDist;
                }
            }

            if (!inside && t.HasBounds && PushOutOfCar(ref raw.Position, in t))
            {
                Info.PushedOutOfCar = true;
                SafetyPushes++;
                if (lookAtPivot) raw.Rotation = LookAt(aim, raw.Position, raw.Rotation);
            }

            _lastCarPos = t.Position; _lastCarRot = t.Rotation; _hasLast = true;
            _last = raw;
            pose = raw;
        }

        // Blend path in the car's frame: the horizontal angle and distance around the car and the height are interpolated separately, so the camera sails around
        // the car at the horizontal distance between its two ends (never through the body) instead of cutting along a straight line.
        static Vector3 ArcAroundCar(Vector3 a, Vector3 b, float w)
        {
            float ra = Mathf.Sqrt(a.x * a.x + a.z * a.z), rb = Mathf.Sqrt(b.x * b.x + b.z * b.z);
            float ta = Mathf.Atan2(a.x, a.z) * Mathf.Rad2Deg, tb = Mathf.Atan2(b.x, b.z) * Mathf.Rad2Deg;
            float d = Mathf.DeltaAngle(ta, tb);
            if (Mathf.Abs(d) > 175f) d = a.x >= 0f ? 180f : -180f;      // from behind to the front: pick a side
            float th = (ta + d * w) * Mathf.Deg2Rad, rho = Mathf.Lerp(ra, rb, w);
            return new Vector3(rho * Mathf.Sin(th), Mathf.Lerp(a.y, b.y, w), rho * Mathf.Cos(th));
        }

        static Quaternion LookAt(Vector3 pivot, Vector3 camPos, Quaternion fallback)
        {
            Vector3 look = pivot - camPos;
            return look.sqrMagnitude > 1e-8f ? Quaternion.LookRotation(look, Vector3.up) : fallback;
        }

        // Sphere cast from 'pivot' toward 'desired'; returns the position to use. Pull in at once, ease back out slowly (never beyond the free distance).
        Vector3 Collide(Vector3 pivot, Vector3 desired, float radius, bool snap, float dt, ICameraObstacles obstacles)
        {
            Vector3 toCam = desired - pivot;
            float dist = toCam.magnitude;
            if (dist < 1e-4f) { Info.FreeRatio = 1f; Info.UsedRatio = 1f; _usedRatio = 1f; return desired; }
            Vector3 dir = toCam / dist;
            float freeDist = obstacles != null ? obstacles.FreeDistance(pivot, dir, dist, radius) : dist;
            float ratio = Mathf.Clamp01(freeDist / dist);
            Info.FreeRatio = ratio;
            if (snap || ratio <= _usedRatio) _usedRatio = ratio;
            else _usedRatio += (ratio - _usedRatio) * CameraMath.Factor(Settings.collisionEaseOutStiffness, dt);
            if (_usedRatio > ratio) _usedRatio = ratio;
            Info.CollisionPull = ratio < 0.999f;
            Info.UsedRatio = _usedRatio;
            return pivot + dir * (dist * _usedRatio);
        }

        CameraPose SolveBumper(float dt, in CameraTarget t, CameraProfileDto p, ICameraObstacles obstacles)
        {
            Info.Snapped = !_init;
            _orbitYaw = 0f; _orbitPitch = 0f;
            Vector3 pivot = t.Position + t.Rotation * new Vector3(0f, p.offset.y, 0f);
            Vector3 desired = t.Position + t.Rotation * p.offset;
            Vector3 pos = Collide(pivot, desired, p.collisionRadius, !_init, dt, obstacles);
            return new CameraPose { Position = pos, Rotation = t.Rotation * Quaternion.Euler(p.pitchDeg, 0f, 0f) };
        }

        CameraPose SolveChase(float dt, in CameraTarget t, CameraProfileDto p, float lookX, float lookY, ICameraObstacles obstacles, out Vector3 aim)
        {
            bool free = Kind == CameraProfileKind.FreeLook;
            bool snap = !_init;
            Info.Snapped = snap;
            float carHeading = CameraMath.HeadingDeg(t.Rotation);

            // free-look orbit: the stick moves it, releasing it eases it back behind the car
            if (free)
            {
                bool active = Mathf.Abs(lookX) > 0.001f || Mathf.Abs(lookY) > 0.001f;
                if (active)
                {
                    _orbitYaw += lookX * p.orbitYawRateDegS * dt;
                    _orbitPitch += lookY * p.orbitPitchRateDegS * dt;
                }
                else if (p.recenterStiffness > 0f)
                {
                    _orbitYaw = CameraMath.SmoothAngle(_orbitYaw, 0f, p.recenterStiffness, dt);
                    _orbitPitch = CameraMath.Smooth(_orbitPitch, 0f, p.recenterStiffness, dt);
                }
                _orbitYaw = Mathf.Repeat(_orbitYaw + 180f, 360f) - 180f;
                _orbitPitch = Mathf.Clamp(_orbitPitch, p.orbitPitchMinDeg, p.orbitPitchMaxDeg);
            }
            else { _orbitYaw = 0f; _orbitPitch = 0f; }

            // heading: follows the car heading (unwrapped so a turn through 180 deg is continuous)
            float headTNew = snap ? carHeading : _headT + Mathf.DeltaAngle(_headT, carHeading);
            _head = snap ? carHeading : CameraMath.Follow(_head, _headT, headTNew, p.rotationStiffness, dt);
            _headT = headTNew;
            float orbitHeading = _head + _orbitYaw;

            float speed01 = Mathf.Clamp01(t.Speed / Mathf.Max(0.01f, p.fovSpeedMps));
            Vector3 local = p.offset;
            local.z -= p.speedPullbackM * (speed01 * speed01 * (3f - 2f * speed01));
            Vector3 pivotRel = new Vector3(0f, p.lookAtHeight, 0f);
            Vector3 rel = local - pivotRel;                                       // pivot -> camera, in the yaw frame
            if (free && Mathf.Abs(_orbitPitch) > 0.001f) rel = Quaternion.AngleAxis(_orbitPitch, Vector3.right) * rel;   // positive pitch lifts the camera
            Quaternion orbitFrame = Quaternion.Euler(0f, orbitHeading, 0f);
            Vector3 offsetTNew = orbitFrame * rel + pivotRel;

            // Uphill ground behind a descending car rises into the camera's flat offset; on a climb, lower the offset smoothly and aim up the hill.
            // Use a filtered estimate from the chassis pitch and a dead band for suspension motion.
            Vector3 carForward = t.Rotation * Vector3.forward;
            Vector3 flatForward = Quaternion.Euler(0f, carHeading, 0f) * Vector3.forward;
            float pitchSlope = -carForward.y / Mathf.Max(0.65f, Vector3.Dot(carForward, flatForward));
            float grade = Mathf.Clamp(pitchSlope - 0.03f, 0f, 0.55f);
            float uphill = Mathf.Clamp(-pitchSlope - 0.03f, 0f, 0.55f);
            _downhillGrade = snap ? grade : CameraMath.Smooth(_downhillGrade, grade, 6f, dt);
            _uphillGrade = snap ? uphill : CameraMath.Smooth(_uphillGrade, uphill, 6f, dt);
            float distanceUphill = Mathf.Max(0f, -Vector3.Dot(offsetTNew, flatForward));
            offsetTNew.y += 1.25f * _downhillGrade * distanceUphill;
            if (_uphillGrade > 0f)
            {
                float minUphillY = Mathf.Min(offsetTNew.y, 1.80f);
                offsetTNew.y = Mathf.Max(minUphillY, offsetTNew.y - 0.75f * _uphillGrade * distanceUphill);
            }

            _offset = snap ? offsetTNew : CameraMath.Follow(_offset, _offsetT, offsetTNew, p.positionStiffness, dt);
            _offsetT = offsetTNew;

            Vector3 pivot = t.Position + pivotRel;
            Info.PivotY = pivot.y;
            Vector3 camPos = Collide(pivot, t.Position + _offset, p.collisionRadius, snap, dt, obstacles);
            // Keep the road beyond the car in the chase frame. An orbit continues to aim at the car.
            aim = free ? pivot : pivot + _downhillGrade * (10f * flatForward - 4f * Vector3.up) + _uphillGrade * (10f * flatForward + 4.5f * Vector3.up);
            return new CameraPose { Position = camPos, Rotation = LookAt(aim, camPos, orbitFrame) };
        }

        // The near-plane sphere (nearPlaneRadiusM + carClearanceM) must not intersect the car's local bounds box. If it does, lift it straight up (car up) above the roof.
        bool PushOutOfCar(ref Vector3 camPos, in CameraTarget t)
        {
            float margin = Settings.nearPlaneRadiusM + Settings.carClearanceM;
            Quaternion inv = Quaternion.Inverse(t.Rotation);
            Vector3 l = inv * (camPos - t.Position) - t.BoundsCenter;
            Vector3 e = t.BoundsExtents + new Vector3(margin, margin, margin);
            if (Mathf.Abs(l.x) >= e.x || Mathf.Abs(l.y) >= e.y || Mathf.Abs(l.z) >= e.z) return false;
            l.y = e.y + 1e-3f;
            camPos = t.Position + t.Rotation * (l + t.BoundsCenter);
            return true;
        }
    }
}
