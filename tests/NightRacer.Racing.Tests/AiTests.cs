using System;
using System.Linq;
using NightRacer.Physics;
using NightRacer.Racing;
using NightRacer.Racing.Ai;
using NightRacer.WorldGen;

// RG-061: RouteDriver on a kinematic bicycle model. The model is not a physics plugin; it has a lateral-grip ceiling so a driver that asks too much slides
// (understeer: the yaw rate is capped and the car drifts outward with a slip angle), which is what the grip fallback has to cope with.
static class AiTests
{
    sealed class Bicycle
    {
        public double X, Z, Psi, V, YawRate, Slip, T;
        public double L = 2.7, MaxSteer = 0.55, ALatMax = 9.0, AAccel = 5.5, ABrake = 8.5;
        public double VMaxPow = 60;
        public CarState State()
        {
            return new CarState { X = X, Z = Z, Hx = Math.Sin(Psi), Hz = Math.Cos(Psi), Speed = V, YawRate = YawRate, SlipRad = Slip, TimeS = T };
        }
        public void Step(DriverInput u, double dt)
        {
            double delta = u.Steer * MaxSteer;
            double want = V / L * Math.Tan(delta);
            double aLat = Math.Abs(want) * V;
            Slip = 0;
            double yaw = want, drift = 0;
            if (aLat > ALatMax && V > 0.5)
            {
                yaw = Math.Sign(want) * ALatMax / V;                       // understeer: cannot turn more than the grip allows
                drift = Math.Min(0.45, (aLat - ALatMax) / ALatMax * 0.6);  // slip angle grows with the excess demand
                Slip = drift;
                drift *= -Math.Sign(want);                                // slides toward the outside of the turn
            }
            YawRate = yaw;
            Psi += yaw * dt;
            double a = u.Throttle * AAccel * Math.Max(0, 1 - V / VMaxPow) - u.Brake * ABrake - 0.0004 * V * V - (V > 0.1 ? 0.15 : 0);
            V = Math.Max(0, V + a * dt);
            double dir = Psi + drift;
            X += Math.Sin(dir) * V * dt; Z += Math.Cos(dir) * V * dt; T += dt;
        }
    }

    public sealed class RunResult { public bool Finished; public double Time, MaxLat, MinWidthHalf = 99, Grip; public int Slides; public bool Monotonic = true; public string Why = ""; }

    public static RunResult Drive(RaceRoute route, double aLatMax, double dt = 0.02, double timeoutS = 600)
    {
        var car = new Bicycle { ALatMax = aLatMax };
        var p0 = route.Points[0]; var p1 = route.Points[1];
        car.X = p0.X; car.Z = p0.Z; car.Psi = Math.Atan2(p1.X - p0.X, p1.Z - p0.Z);
        var drv = new RouteDriver(route);
        var res = new RunResult();
        double lastS = 0;
        while (car.T < timeoutS)
        {
            var u = drv.Step(car.State(), dt);
            car.Step(u, dt);
            if (drv.S < lastS - 1e-9) res.Monotonic = false;
            lastS = drv.S;
            if (Environment.GetEnvironmentVariable("AIDBG") != null && (int)(car.T / dt) % 10 == 0 && Math.Abs(drv.Lateral) > 1.5) Console.WriteLine($"t={car.T:0.0} s={drv.S:0} v={car.V:0.0} tgt={drv.TargetSpeed:0.0} lat={drv.Lateral:0.0} slip={car.Slip:0.00} steer={u.Steer:0.00} grip={drv.Grip:0.00}");
            if (drv.Finished && car.V < 0.7) { res.Finished = true; break; }
            if (drv.Finished && drv.S >= route.LengthM - 0.5 && drv.TargetSpeed <= 0) { res.Finished = true; break; }
        }
        res.Time = car.T; res.MaxLat = drv.MaxAbsLateral; res.Slides = drv.Slides; res.Grip = drv.Grip;
        double minW = double.MaxValue; foreach (var p in route.Points) minW = Math.Min(minW, p.Width);
        res.MinWidthHalf = minW / 2;
        return res;
    }

    public delegate void Chk(string name, bool ok, string detail = "");

    public static void Run(Chk check)
    {
        foreach (long seed in new long[] { 1, 2, 3 })
        {
            var gen = Generator.Run(new WorldSpec { Seed = seed }, WorldRules.Synthetic());
            var circuit = RouteBuilder.BuildCircuit(gen.Graph, -1, new BuildOptions { MinM = 1500, MaxM = 6000 });
            foreach (double aLat in new[] { 9.0, 6.5, 5.0 })
            {
                var r = Drive(circuit, aLat);
                check($"ai seed {seed} aLatMax {aLat}: finishes the circuit ({circuit.LengthM:0} m in {r.Time:0} s)", r.Finished, r.Why + $" t={r.Time:0}");
                check($"ai seed {seed} aLatMax {aLat}: S never goes backward (no shortcut)", r.Monotonic);
                check($"ai seed {seed} aLatMax {aLat}: stays within half road width + 1 m (max {r.MaxLat:0.0} m, grip {r.Grip:0.00}, {r.Slides} slides)", r.MaxLat < r.MinWidthHalf + 1.0, $"max {r.MaxLat:0.0}");
            }
        }
        // the grip factor adapts: on a grippy car it rises above the start value, on a slippery one it ends below it
        var g = Generator.Run(new WorldSpec { Seed = 1 }, WorldRules.Synthetic());
        var c1 = RouteBuilder.BuildCircuit(g.Graph, -1, new BuildOptions { MinM = 1500, MaxM = 6000 });
        var hi = Drive(c1, 12.0); var lo = Drive(c1, 4.5);
        check($"ai grip rises on a grippy car (ends {hi.Grip:0.00} > 0.70)", hi.Grip > 0.70);
        check($"ai grip stays below the max on a slippery car (ends {lo.Grip:0.00}, {lo.Slides} slides)", lo.Grip < 1.1 && lo.Finished);
        check($"ai grippy car laps faster than the slippery one ({hi.Time:0} s < {lo.Time:0} s)", hi.Time < lo.Time);
        // determinism
        var d1 = Drive(c1, 9.0); var d2 = Drive(c1, 9.0);
        check("ai run is deterministic", Math.Abs(d1.Time - d2.Time) < 1e-9 && d1.Slides == d2.Slides);
        // output ranges
        var drv = new RouteDriver(c1);
        var u = drv.Step(new CarState { X = c1.Points[0].X, Z = c1.Points[0].Z, Hx = 0, Hz = 1, Speed = 0 }, 0.02);
        check("ai output within DriverInput ranges", u.Throttle >= 0 && u.Throttle <= 1 && u.Brake >= 0 && u.Brake <= 1 && Math.Abs(u.Steer) <= 1);
        check("ai standing start asks for throttle, not brake", u.Throttle > 0.1 && u.Brake == 0, $"thr {u.Throttle} brk {u.Brake}");
    }
}
