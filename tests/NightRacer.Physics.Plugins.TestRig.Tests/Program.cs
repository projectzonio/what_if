using NightRacer.Physics;
using NightRacer.Physics.Plugins.TestRig;

// Dependency-free tests of the TestRig fixture plugin (RG-023): exit code 0 = all passed, 1 = a check failed.
var failures = 0;

void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
    if (!ok)
    {
        failures++;
    }
}

bool Near(float a, float b, float tol) => MathF.Abs(a - b) <= tol;

// the RG-030 placeholder car: 1200 kg, wheelbase 2.6 m, track 1.6 m, rest 0.25 m, travel 0.15 m
VehicleSpec MakeSpec()
{
    WheelSpec W(float x, float z, bool steered, bool driven) => new WheelSpec
    {
        AttachmentBody = new Vec3(x, 0.57f, z),
        RadiusM = 0.32f,
        WidthM = 0.22f,
        SuspensionRestLengthM = 0.25f,
        SuspensionTravelM = 0.15f,
        Steered = steered,
        Driven = driven,
    };
    return new VehicleSpec
    {
        Id = "rig-test",
        MassKg = 1200f,
        CenterOfMassBody = new Vec3(0f, 0.5f, 0.05f),
        InertiaDiagonalKgM2 = new Vec3(1900f, 2100f, 500f),
        MaxSteerAngleRad = 0.55f,
        Wheels = new[] { W(-0.8f, 1.3f, true, false), W(0.8f, 1.3f, true, false), W(-0.8f, -1.3f, false, true), W(0.8f, -1.3f, false, true) },
    };
}

WheelContact[] Contacts(VehicleSpec spec, float length, float rate, bool inContact = true)
{
    var c = new WheelContact[spec.Wheels.Length];
    for (int i = 0; i < c.Length; i++)
    {
        WheelSpec w = spec.Wheels[i];
        c[i] = new WheelContact
        {
            InContact = inContact,
            PointBody = new Vec3(w.AttachmentBody.X, w.AttachmentBody.Y - length - w.RadiusM, w.AttachmentBody.Z),
            NormalBody = new Vec3(0f, 1f, 0f),
            SuspensionLengthM = length,
            SuspensionVelocityMps = rate,
            Surface = new SurfaceInfo { Kind = SurfaceKind.Asphalt, FrictionScale = 1f, RollingResistance = 0f },
        };
    }
    return c;
}

WheelForce[] Run(TestRigPlugin plugin, VehicleSpec spec, WheelContact[] contacts, DriverInput input, Vec3 velocityBody = default, Vec3 angularBody = default)
{
    var wf = new WheelForce[spec.Wheels.Length];
    var forces = new VehicleForces();
    var tel = new VehicleTelemetry();
    var state = new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = velocityBody, AngularVelocityBody = angularBody };
    plugin.Step(0.02f, in input, in state, contacts, ref forces, wf, ref tel);
    return wf;
}

TestRigPlugin NewPlugin(VehicleSpec spec)
{
    var p = new TestRigPlugin();
    p.Initialize(new PhysicsConfig(), spec);
    return p;
}

float Gravity = 9.81f;

// --- 1. spring sign and static equilibrium -------------------------------------------------------------------------------------
{
    var spec = MakeSpec();
    var p = NewPlugin(spec);
    float x0 = TestRigPlugin.StaticCompressionM(Gravity);
    var atEq = Run(p, spec, Contacts(spec, 0.25f - x0, 0f), default);
    float wheelWeight = 300f * Gravity;
    Check("spring: at the static compression the normal force equals the wheel's weight share (0.1 %)", Near(atEq[0].ForceBody.Y, wheelWeight, wheelWeight * 0.001f));
    var deeper = Run(p, spec, Contacts(spec, 0.25f - x0 - 0.05f, 0f), default);
    var shallower = Run(p, spec, Contacts(spec, 0.25f - x0 + 0.05f, 0f), default);
    Check("spring: more compression gives more upward force, less compression less", deeper[0].ForceBody.Y > atEq[0].ForceBody.Y && shallower[0].ForceBody.Y < atEq[0].ForceBody.Y);
    Check("spring: force is along +Y (the contact normal) and carries no lateral part at rest", Near(atEq[0].ForceBody.X, 0f, 1e-3f) && Near(atEq[0].ForceBody.Z, 0f, 1e-3f));
    Check("spring: stiffness is m_w*(2*pi*f)^2", Near(p.SpringStiffnessNPerM, 300f * MathF.Pow(2f * MathF.PI * 1.5f, 2f), 1f));
    var free = Run(p, spec, Contacts(spec, 0.25f + 0.1f, 0f), default);
    Check("spring: extended beyond the free length never pulls on the ground (force >= 0)", free[0].ForceBody.Y == 0f);
}

// --- 2. damping -----------------------------------------------------------------------------------------------------------------
{
    var spec = MakeSpec();
    var p = NewPlugin(spec);
    float len = 0.25f - TestRigPlugin.StaticCompressionM(Gravity);
    float f0 = Run(p, spec, Contacts(spec, len, 0f), default)[0].ForceBody.Y;
    float fComp = Run(p, spec, Contacts(spec, len, -0.5f), default)[0].ForceBody.Y;
    float fExt = Run(p, spec, Contacts(spec, len, +0.5f), default)[0].ForceBody.Y;
    float c = 2f * 0.3f * MathF.Sqrt(p.SpringStiffnessNPerM * 300f);
    Check("damper: compressing (rate < 0) adds force, extending removes it", fComp > f0 && fExt < f0);
    Check("damper: force change equals c*rate", Near(fComp - f0, c * 0.5f, 1f) && Near(f0 - fExt, c * 0.5f, 1f));
}

// --- 3. no contact: zero force, even with throttle and brake ---------------------------------------------------------------------
{
    var spec = MakeSpec();
    var p = NewPlugin(spec);
    var wf = Run(p, spec, Contacts(spec, 0.4f, 0f, inContact: false), new DriverInput { Throttle = 1f, Brake = 1f, Steer = 1f }, new Vec3(0f, 0f, 10f));
    bool zero = true;
    foreach (var w in wf) zero &= w.ForceBody.X == 0f && w.ForceBody.Y == 0f && w.ForceBody.Z == 0f;
    Check("no contact: every wheel force is exactly zero (throttle, brake and speed do not matter)", zero);
    Check("no contact: steered wheels still report the steer angle for visuals", Near(wf[0].SteerAngleRad, 0.55f, 1e-6f) && wf[2].SteerAngleRad == 0f);
}

// --- 4. drive, brake, traction cap ---------------------------------------------------------------------------------------------
{
    var spec = MakeSpec();
    var p = NewPlugin(spec);
    float len = 0.25f - TestRigPlugin.StaticCompressionM(Gravity);
    var drive = Run(p, spec, Contacts(spec, len, 0f), new DriverInput { Throttle = 0.5f });
    Check("drive: forward (+Z) force on driven wheels only", drive[0].ForceBody.Z == 0f && drive[2].ForceBody.Z > 0f && drive[2].ForceBody.Z == drive[3].ForceBody.Z);
    float expectedPerWheel = 0.5f * 0.5f * 1200f * Gravity / 2f;
    Check("drive: throttle 0.5 gives 0.5 * 0.5*m*g split over two driven wheels", Near(drive[2].ForceBody.Z, expectedPerWheel, 1f));
    var brakeFwd = Run(p, spec, Contacts(spec, len, 0f), new DriverInput { Brake = 1f }, new Vec3(0f, 0f, 10f));
    var brakeRev = Run(p, spec, Contacts(spec, len, 0f), new DriverInput { Brake = 1f }, new Vec3(0f, 0f, -10f));
    Check("brake: opposes the direction of travel", brakeFwd[0].ForceBody.Z < 0f && brakeRev[0].ForceBody.Z > 0f);
    var brakeStill = Run(p, spec, Contacts(spec, len, 0f), new DriverInput { Brake = 1f });
    Check("brake: zero longitudinal force at standstill (no creep)", brakeStill[0].ForceBody.Z == 0f);
    var full = Run(p, spec, Contacts(spec, len, 0f), new DriverInput { Throttle = 1f, Steer = 0.3f }, new Vec3(3f, 0f, 5f));
    bool capped = true;
    foreach (var w in full)
    {
        float tangential = MathF.Sqrt(w.ForceBody.X * w.ForceBody.X + w.ForceBody.Z * w.ForceBody.Z);
        capped &= tangential <= 1.0f * w.ForceBody.Y * 1.0001f;
    }
    Check("traction: tangential force never exceeds mu * normal force (mu = 1)", capped);
    var side = Run(p, spec, Contacts(spec, len, 0f), default, new Vec3(2f, 0f, 0f));
    Check("lateral: sideways velocity (+X) is opposed (force toward -X)", side[0].ForceBody.X < 0f && side[3].ForceBody.X < 0f);
}

// --- 5. determinism and allocation ----------------------------------------------------------------------------------------------
{
    var spec = MakeSpec();
    var a = NewPlugin(spec);
    var b = NewPlugin(spec);
    var contacts = Contacts(spec, 0.14f, -0.3f);
    var input = new DriverInput { Throttle = 0.7f, Brake = 0.1f, Steer = -0.4f };
    var wa = Run(a, spec, contacts, input, new Vec3(1f, 0.1f, 12f), new Vec3(0.01f, 0.2f, 0f));
    var wb = Run(b, spec, contacts, input, new Vec3(1f, 0.1f, 12f), new Vec3(0.01f, 0.2f, 0f));
    bool same = true;
    for (int i = 0; i < wa.Length; i++) same &= wa[i].ForceBody.X == wb[i].ForceBody.X && wa[i].ForceBody.Y == wb[i].ForceBody.Y && wa[i].ForceBody.Z == wb[i].ForceBody.Z;
    Check("determinism: two instances, same inputs -> bit-identical forces", same);

    var wf = new WheelForce[4];
    var forces = new VehicleForces();
    var tel = new VehicleTelemetry();
    var state = new VehicleState { Orientation = Quat.Identity, LinearVelocityBody = new Vec3(0f, 0f, 10f) };
    for (int i = 0; i < 1000; i++) a.Step(0.02f, in input, in state, contacts, ref forces, wf, ref tel);   // warm up
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 100000; i++) a.Step(0.02f, in input, in state, contacts, ref forces, wf, ref tel);
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Check($"allocation: 0 bytes over 100000 steps (measured {allocated})", allocated == 0);
    Check("allocation: output stays finite", PhysicsValidation.ValidateOutput(in forces, wf, 1e6f, 1e6f) == PhysicsStatus.Ok);
}

// --- 6. contract: info and spec validation ----------------------------------------------------------------------------------------
{
    var spec = MakeSpec();
    var p = NewPlugin(spec);
    Check("info: API 1.0 and a stable name", p.Info.Name == "testrig" && p.Info.RequiredApi.Major == 1 && p.Info.RequiredApi.Minor == 0);
    bool threw = false;
    try { new TestRigPlugin().Initialize(new PhysicsConfig(), new VehicleSpec()); }
    catch (ArgumentException) { threw = true; }
    Check("Initialize rejects an invalid spec with ArgumentException", threw);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
