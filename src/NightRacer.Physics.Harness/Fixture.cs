namespace NightRacer.Physics.Harness;

/// <summary>How the reference fixture carries the car vertically.</summary>
public enum SupportMode
{
    /// <summary>Flat-ground ray per wheel; the plugin's wheel forces carry the body (needs a plugin with suspension load, e.g. TestRig).</summary>
    Suspension,

    /// <summary>Planar kinematic support: height, pitch and roll are locked, the plugin only moves the car on the ground (for plugins without suspension, e.g. Dummy).</summary>
    Planar,
}

/// <summary>Harness-level step codes above the SDK <see cref="PhysicsStatus"/> values.</summary>
public static class HarnessStatus
{
    /// <summary>The plugin threw during Step. Reported and neutralised; not a crash sandbox.</summary>
    public const int PluginException = 100;

    public static bool IsRejected(int status) => status >= (int)PhysicsStatus.InvalidDt;

    public static string Name(int status) => status == PluginException ? "PluginException" : ((PhysicsStatus)status).ToString();
}

/// <summary>Faults injected into the inputs that the plugin is shown for one step (the fixture's own state stays finite).</summary>
public struct StepFault
{
    public float? DtOverride;
    public bool CorruptContact;
    public bool CorruptState;
    public bool ShortContacts;
}

/// <summary>Fixture state sampled before a step. World frame for position, body frame for velocities.</summary>
public struct StateSample
{
    public double Time;
    public double X, Y, Z;
    public double Yaw, Pitch, Roll;
    public double Vx, Vy, Vz;
    public double Wx, Wy, Wz;

    public double Speed => Math.Sqrt(Vx * Vx + Vy * Vy + Vz * Vz);

    public bool IsFinite => double.IsFinite(Time) && double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z)
        && double.IsFinite(Yaw) && double.IsFinite(Pitch) && double.IsFinite(Roll)
        && double.IsFinite(Vx) && double.IsFinite(Vy) && double.IsFinite(Vz)
        && double.IsFinite(Wx) && double.IsFinite(Wy) && double.IsFinite(Wz);
}

/// <summary>One logged step: the state the plugin saw, the (sanitised) input, and what was applied.</summary>
public struct StepRecord
{
    public StateSample S;
    public double Throttle, Brake, Steer, Handbrake;
    public double Fx, Fy, Fz, Tx, Ty, Tz;
    public double Gear, Rpm;
    public int Status;
    public int ContactCount;
    public bool PluginCalled;
    public bool TelemetryFinite;
}

/// <summary>
/// Reference fixture (RG-024): a plain rigid-body integrator and a flat-ground ray contact. It is a test aid for plugin algorithms,
/// NOT evidence of engine collisions or solver behaviour (that is RG-023/RG-028/RG-037).
///  - Integrator: semi-implicit Euler at the fixed dt (velocities first, then pose), double precision, body-frame equations
///    v' = F/m + R^T g - w x v, I w' = tau - w x (I w); orientation by the exponential map of w*dt.
///  - Contact: per wheel a ray along body -Y from the attachment point to the plane y = 0; suspension length = hit distance - radius;
///    contact if length &lt;= rest + travel; length is clamped to [0, rest + travel]; rate is the finite difference of the length.
///    No body-vs-ground collision exists: a car without working suspension simply falls through.
///  - Host policy mirrors the Unity adapter: forces of wheels without contact are zeroed, rejected or throwing steps apply zero plugin
///    forces (gravity stays), and driver input is sanitised before the plugin sees it.
/// </summary>
public sealed class RigidBodyFixture
{
    private readonly VehicleSpec _spec;
    private readonly PhysicsConfig _config;
    private readonly SupportMode _support;
    private readonly double _dt;
    private readonly int _n;
    private readonly double[] _prevLength;
    private readonly bool[] _havePrev;
    private readonly WheelContact[] _contacts;
    private readonly WheelForce[] _wheelForces;
    private double _cx, _cy, _cz;
    private double _qx, _qy, _qz, _qw;
    private double _vx, _vy, _vz, _wx, _wy, _wz;
    private double _time;
    private double _plannedComY;

    public RigidBodyFixture(VehicleSpec spec, PhysicsConfig config, SupportMode support)
    {
        _spec = spec;
        _config = config;
        _support = support;
        _dt = config.FixedDt;
        _n = spec.Wheels.Length;
        _prevLength = new double[_n];
        _havePrev = new bool[_n];
        _contacts = new WheelContact[_n];
        _wheelForces = new WheelForce[_n];
    }

    public double Dt => _dt;

    public float FrictionScale { get; set; } = 1f;

    /// <summary>Puts the car at zero suspension compression on the ground, at rest except for the given forward speed. Returns the state for <see cref="IPhysicsPlugin.Reset"/>.</summary>
    public VehicleState Reset(double forwardSpeedMps)
    {
        double refY = 0;
        foreach (WheelSpec w in _spec.Wheels)
        {
            refY += w.SuspensionRestLengthM + w.RadiusM - w.AttachmentBody.Y;
        }

        refY /= _n;
        _qx = _qy = _qz = 0;
        _qw = 1;
        _cx = _spec.CenterOfMassBody.X;
        _cy = refY + _spec.CenterOfMassBody.Y;
        _cz = _spec.CenterOfMassBody.Z;
        _plannedComY = _cy;
        _vx = _vy = 0;
        _vz = forwardSpeedMps;
        _wx = _wy = _wz = 0;
        _time = 0;
        Array.Clear(_havePrev);
        return MakePluginState();
    }

    public StateSample Sample()
    {
        Matrix(out double r00, out double r01, out double r02, out double r10, out double r11, out double r12, out double r20, out double r21, out double r22);
        double bx = _spec.CenterOfMassBody.X, by = _spec.CenterOfMassBody.Y, bz = _spec.CenterOfMassBody.Z;
        double fx = r02, fy = r12, fz = r22;
        return new StateSample
        {
            Time = _time,
            X = _cx - (r00 * bx + r01 * by + r02 * bz),
            Y = _cy - (r10 * bx + r11 * by + r12 * bz),
            Z = _cz - (r20 * bx + r21 * by + r22 * bz),
            Yaw = Math.Atan2(fx, fz),
            Pitch = Math.Asin(Math.Clamp(fy, -1, 1)),
            Roll = Math.Asin(Math.Clamp(r10, -1, 1)),
            Vx = _vx,
            Vy = _vy,
            Vz = _vz,
            Wx = _wx,
            Wy = _wy,
            Wz = _wz,
        };
    }

    public StepRecord Step(IPhysicsPlugin plugin, DriverInput input, StepFault fault = default)
    {
        var rec = new StepRecord { S = Sample(), TelemetryFinite = true };
        PhysicsStatus inputStatus = PhysicsValidation.SanitizeDriverInput(ref input);
        rec.Throttle = input.Throttle;
        rec.Brake = input.Brake;
        rec.Steer = input.Steer;
        rec.Handbrake = input.Handbrake;

        float dtPlugin = fault.DtOverride ?? (float)_dt;
        VehicleState state = MakePluginState();
        if (fault.CorruptState)
        {
            state.LinearVelocityBody.X = float.PositiveInfinity;
        }

        BuildContacts();
        if (fault.CorruptContact)
        {
            _contacts[0].SuspensionLengthM = float.NaN;
        }

        ReadOnlySpan<WheelContact> shown = fault.ShortContacts ? _contacts.AsSpan(0, _n - 1) : _contacts.AsSpan();
        int status = (int)PhysicsValidation.ValidateStepInputs(dtPlugin, in state, shown, _n);
        var forces = new VehicleForces();
        var telemetry = new VehicleTelemetry();
        Array.Clear(_wheelForces);
        if (!HarnessStatus.IsRejected(status))
        {
            rec.PluginCalled = true;
            try
            {
                plugin.Step(dtPlugin, in input, in state, shown, ref forces, _wheelForces, ref telemetry);
                status = (int)PhysicsValidation.ValidateOutput(in forces, _wheelForces, _config.MaxForceN, _config.MaxTorqueNm);
            }
            catch (Exception)
            {
                status = HarnessStatus.PluginException;
            }
        }

        if (HarnessStatus.IsRejected(status))
        {
            forces = default;
            telemetry = default;
            Array.Clear(_wheelForces);
        }
        else if (inputStatus != PhysicsStatus.Ok)
        {
            status = (int)PhysicsStatus.DriverInputSanitized;
        }

        rec.Status = status;
        rec.Gear = telemetry.Gear;
        rec.Rpm = telemetry.EngineRpm;
        rec.TelemetryFinite = float.IsFinite(telemetry.EngineRpm) && float.IsFinite(telemetry.SpeedMps)
            && float.IsFinite(telemetry.ThrottleApplied) && float.IsFinite(telemetry.BrakeApplied);
        Integrate(in forces, ref rec);
        return rec;
    }

    private VehicleState MakePluginState()
    {
        StateSample s = Sample();
        return new VehicleState
        {
            PositionWorld = new Vec3((float)s.X, (float)s.Y, (float)s.Z),
            Orientation = new Quat((float)_qx, (float)_qy, (float)_qz, (float)_qw),
            LinearVelocityBody = new Vec3((float)_vx, (float)_vy, (float)_vz),
            AngularVelocityBody = new Vec3((float)_wx, (float)_wy, (float)_wz),
            TimeS = _time,
        };
    }

    private void Matrix(out double r00, out double r01, out double r02, out double r10, out double r11, out double r12, out double r20, out double r21, out double r22)
    {
        double x = _qx, y = _qy, z = _qz, w = _qw;
        r00 = 1 - 2 * (y * y + z * z);
        r01 = 2 * (x * y - z * w);
        r02 = 2 * (x * z + y * w);
        r10 = 2 * (x * y + z * w);
        r11 = 1 - 2 * (x * x + z * z);
        r12 = 2 * (y * z - x * w);
        r20 = 2 * (x * z - y * w);
        r21 = 2 * (y * z + x * w);
        r22 = 1 - 2 * (x * x + y * y);
    }

    private void BuildContacts()
    {
        Matrix(out double r00, out double r01, out double r02, out double r10, out double r11, out double r12, out double r20, out double r21, out double r22);
        StateSample s = Sample();
        for (int i = 0; i < _n; i++)
        {
            WheelSpec w = _spec.Wheels[i];
            double maxLen = w.SuspensionRestLengthM + w.SuspensionTravelM;
            var c = new WheelContact
            {
                NormalBody = new Vec3((float)r10, (float)r11, (float)r12),
                Surface = new SurfaceInfo { Kind = SurfaceKind.Asphalt, FrictionScale = FrictionScale, RollingResistance = 0f },
            };
            double length;
            bool hit;
            if (_support == SupportMode.Planar)
            {
                length = w.SuspensionRestLengthM;
                hit = true;
                c.NormalBody = new Vec3(0f, 1f, 0f);
            }
            else
            {
                double ax = w.AttachmentBody.X, ay = w.AttachmentBody.Y, az = w.AttachmentBody.Z;
                double height = s.Y + (r10 * ax + r11 * ay + r12 * az);
                double dirY = -r11;
                if (dirY < -1e-9)
                {
                    length = Math.Max(0, height / -dirY - w.RadiusM);
                    hit = length <= maxLen;
                }
                else
                {
                    length = maxLen;
                    hit = false;
                }
            }

            if (!hit)
            {
                length = maxLen;
            }

            double rate = _havePrev[i] ? (length - _prevLength[i]) / _dt : 0;
            if (_support == SupportMode.Planar)
            {
                rate = 0;
            }

            _prevLength[i] = length;
            _havePrev[i] = true;
            c.InContact = hit;
            c.SuspensionLengthM = (float)length;
            c.SuspensionVelocityMps = (float)rate;
            c.PointBody = new Vec3(w.AttachmentBody.X, (float)(w.AttachmentBody.Y - length - w.RadiusM), w.AttachmentBody.Z);
            _contacts[i] = c;
        }
    }

    private void Integrate(in VehicleForces forces, ref StepRecord rec)
    {
        Matrix(out double r00, out double r01, out double r02, out double r10, out double r11, out double r12, out double r20, out double r21, out double r22);
        double fx = forces.ForceBody.X, fy = forces.ForceBody.Y, fz = forces.ForceBody.Z;
        double tx = forces.TorqueBody.X, ty = forces.TorqueBody.Y, tz = forces.TorqueBody.Z;
        Vec3 com = _spec.CenterOfMassBody;
        for (int i = 0; i < _n; i++)
        {
            if (!_contacts[i].InContact)
            {
                continue;   // host policy: no force without contact
            }

            Vec3 f = _wheelForces[i].ForceBody;
            double rx = _contacts[i].PointBody.X - com.X, ry = _contacts[i].PointBody.Y - com.Y, rz = _contacts[i].PointBody.Z - com.Z;
            fx += f.X;
            fy += f.Y;
            fz += f.Z;
            tx += ry * f.Z - rz * f.Y;
            ty += rz * f.X - rx * f.Z;
            tz += rx * f.Y - ry * f.X;
        }

        rec.ContactCount = 0;
        for (int i = 0; i < _n; i++)
        {
            if (_contacts[i].InContact)
            {
                rec.ContactCount++;
            }
        }

        rec.Fx = fx;
        rec.Fy = fy;
        rec.Fz = fz;
        rec.Tx = tx;
        rec.Ty = ty;
        rec.Tz = tz;

        double m = _spec.MassKg;
        double gx = _config.Gravity.X, gy = _config.Gravity.Y, gz = _config.Gravity.Z;
        double gbx = r00 * gx + r10 * gy + r20 * gz;
        double gby = r01 * gx + r11 * gy + r21 * gz;
        double gbz = r02 * gx + r12 * gy + r22 * gz;
        double ax = fx / m + gbx - (_wy * _vz - _wz * _vy);
        double ay = fy / m + gby - (_wz * _vx - _wx * _vz);
        double az = fz / m + gbz - (_wx * _vy - _wy * _vx);

        double ix = _spec.InertiaDiagonalKgM2.X, iy = _spec.InertiaDiagonalKgM2.Y, iz = _spec.InertiaDiagonalKgM2.Z;
        double lx = ix * _wx, ly = iy * _wy, lz = iz * _wz;
        double gyx = _wy * lz - _wz * ly;
        double gyy = _wz * lx - _wx * lz;
        double gyz = _wx * ly - _wy * lx;
        double awx = (tx - gyx) / ix, awy = (ty - gyy) / iy, awz = (tz - gyz) / iz;

        _vx += ax * _dt;
        _vy += ay * _dt;
        _vz += az * _dt;
        _wx += awx * _dt;
        _wy += awy * _dt;
        _wz += awz * _dt;

        double thx = _wx * _dt, thy = _wy * _dt, thz = _wz * _dt;
        double angle = Math.Sqrt(thx * thx + thy * thy + thz * thz);
        double k = angle > 1e-12 ? Math.Sin(angle / 2) / angle : 0.5;
        double dqx = thx * k, dqy = thy * k, dqz = thz * k, dqw = Math.Cos(angle / 2);
        double nx = _qw * dqx + _qx * dqw + _qy * dqz - _qz * dqy;
        double ny = _qw * dqy - _qx * dqz + _qy * dqw + _qz * dqx;
        double nz = _qw * dqz + _qx * dqy - _qy * dqx + _qz * dqw;
        double nw = _qw * dqw - _qx * dqx - _qy * dqy - _qz * dqz;
        double inv = 1.0 / Math.Sqrt(nx * nx + ny * ny + nz * nz + nw * nw);
        _qx = nx * inv;
        _qy = ny * inv;
        _qz = nz * inv;
        _qw = nw * inv;

        Matrix(out r00, out r01, out r02, out r10, out r11, out r12, out r20, out r21, out r22);
        _cx += (r00 * _vx + r01 * _vy + r02 * _vz) * _dt;
        _cy += (r10 * _vx + r11 * _vy + r12 * _vz) * _dt;
        _cz += (r20 * _vx + r21 * _vy + r22 * _vz) * _dt;
        _time += _dt;

        if (_support == SupportMode.Planar)
        {
            double yaw = Math.Atan2(r02, r22);
            _qx = 0;
            _qy = Math.Sin(yaw / 2);
            _qz = 0;
            _qw = Math.Cos(yaw / 2);
            _vy = 0;
            _wx = 0;
            _wz = 0;
            _cy = _plannedComY;
        }
    }
}
