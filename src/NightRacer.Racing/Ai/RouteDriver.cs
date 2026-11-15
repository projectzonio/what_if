using System;
using NightRacer.Physics;

namespace NightRacer.Racing.Ai
{
    /// <summary>Tunables of the route driver. Nothing here is plugin-specific: the grip factor adapts at run time (RG-061).</summary>
    public sealed class DriverConfig
    {
        public double WheelbaseM = 2.7;
        /// <summary>Steering angle at full lock (rad); the driver divides its wanted wheel angle by this.</summary>
        public double MaxSteerRad = 0.55;
        public double LookaheadMinM = 5.0, LookaheadMaxM = 14.0, LookaheadBase = 4.0, LookaheadPerMps = 0.55;
        public double GripStart = 0.7, GripMin = 0.35, GripMax = 1.1;
        public double GripRaise = 1.05, GripDrop = 0.85;
        /// <summary>Length of one window without a slide after which the grip factor is raised.</summary>
        public double WindowM = 150.0;
        /// <summary>Slide = wheel/side slip above this (rad) ...</summary>
        public double SlipLimitRad = 0.20;
        /// <summary>... or lateral error above this fraction of the road width.</summary>
        public double SlideLateralFraction = 0.40;
        /// <summary>Minimum time between two grip drops, s.</summary>
        public double DropCooldownS = 1.5;
        public double Kp = 0.35, Ki = 0.10, KBrake = 0.45, IntegralMax = 3.0;
        /// <summary>Speed error (m/s) below which the brake stays off.</summary>
        public double BrakeDeadband = 0.6;
        public double SteerRate = 6.0;   // max change of the Steer command per second (a human hand, avoids chatter)
        public double FinishMarginM = 3.0;
        /// <summary>The car starts turning this far before a corner vertex and straightens this far after it, so the corner speed applies over that span.</summary>
        public double CornerLeadM = 8.0;
    }

    public struct CarState
    {
        public double X, Z;          // world metres (x east, z north)
        public double Hx, Hz;        // unit heading
        public double Speed;         // forward speed, m/s
        public double YawRate;       // rad/s, positive = turning right (+X when heading +Z)
        public double SlipRad;       // max of |wheel slip angle| and body side-slip angle
        public double TimeS;
    }

    /// <summary>Pure pursuit on a <see cref="RaceRoute"/> + speed target = reference speed x grip factor + PI on the speed error. Output is a <see cref="DriverInput"/>,
    /// the only thing the physics plugins read. Unity-free; the state arrives through <see cref="CarState"/>.</summary>
    public sealed class RouteDriver
    {
        readonly RaceRoute _route;
        readonly DriverConfig _c;
        readonly int _n;
        int _idx;                      // index of the last route point behind the car (progress cursor)
        double _s, _lateral, _integral, _steerCmd, _lastDropT = -1e9, _windowStartS;
        bool _windowSlid;
        public double Grip { get; private set; }
        public double S { get { return _s; } }
        /// <summary>Signed offset from the centreline (m), positive = left of the driving direction.</summary>
        public double Lateral { get { return _lateral; } }
        public double MaxAbsLateral { get; private set; }
        public int Slides { get; private set; }
        public double TargetSpeed { get; private set; }
        public bool Finished { get; private set; }
        public double LookaheadX { get; private set; }
        public double LookaheadZ { get; private set; }

        public RouteDriver(RaceRoute route, DriverConfig config = null)
        {
            if (route == null || route.Points.Length < 2) throw new ArgumentException("route needs at least 2 points");
            _route = route; _c = config ?? new DriverConfig(); _n = route.Points.Length;
            Grip = _c.GripStart;
        }

        /// <summary>Projects the car onto the route near the cursor. Only moves forward (S never decreases), so a shortcut across a block cannot jump the progress.</summary>
        void Progress(ref CarState st)
        {
            var p = _route.Points;
            double best = double.MaxValue; int bi = _idx; double bt = 0;
            int end = Math.Min(_n - 2, _idx + 40);
            for (int i = _idx; i <= end; i++)
            {
                double ax = p[i].X, az = p[i].Z, bx = p[i + 1].X, bz = p[i + 1].Z, ex = bx - ax, ez = bz - az, l2 = ex * ex + ez * ez;
                double t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((st.X - ax) * ex + (st.Z - az) * ez) / l2));
                double dx = st.X - (ax + ex * t), dz = st.Z - (az + ez * t), d = dx * dx + dz * dz;
                if (d < best) { best = d; bi = i; bt = t; }
            }
            _idx = bi;
            double s = p[bi].S + (p[bi + 1].S - p[bi].S) * bt;
            if (s > _s) _s = s;
            double ex2 = p[bi + 1].X - p[bi].X, ez2 = p[bi + 1].Z - p[bi].Z, l = Math.Sqrt(ex2 * ex2 + ez2 * ez2);
            double cx = p[bi].X + ex2 * bt, cz = p[bi].Z + ez2 * bt;
            // left normal of the driving direction (dx,dz) is (-dz,dx)
            _lateral = l < 1e-9 ? 0 : ((st.X - cx) * (-ez2 / l) + (st.Z - cz) * (ex2 / l));
            if (Math.Abs(_lateral) > MaxAbsLateral) MaxAbsLateral = Math.Abs(_lateral);
        }

        /// <summary>Linear walk along the polyline from the cursor to arc length s (clamped to the end).</summary>
        void PointAt(double s, out double x, out double z)
        {
            double dx, dz, w, y;
            _route.At(Math.Min(s, _route.LengthM), out x, out z, out y, out dx, out dz, out w);
        }

        double WidthHere()
        {
            double x, z, y, dx, dz, w;
            _route.At(_s, out x, out z, out y, out dx, out dz, out w);
            return w > 0 ? w : 7.0;
        }

        /// <summary>Speed the car may carry now: the min over the road ahead of (grip x reference) corner speed, raised by what it can still shed in the distance (grip x a_brake).</summary>
        double SpeedTarget(double v)
        {
            var p = _route.Points;
            double aB = Math.Max(2.0, _route.Profile.ABrake * Grip);
            double horizon = Math.Min(250.0, v * v / (2 * aB) + 40.0);
            double best = double.MaxValue;
            for (int i = Math.Max(0, _idx - 4); i < _n; i++)
            {
                double ds = p[i].S - _s;
                if (ds > horizon) break;
                if (ds < -_c.CornerLeadM) continue;
                ds = Math.Max(0, ds - _c.CornerLeadM);
                double vc = Math.Max(_route.Profile.VMin * 0.8, p[i].V * Grip);
                double allowed = Math.Sqrt(vc * vc + 2 * aB * ds);
                if (allowed < best) best = allowed;
            }
            if (best == double.MaxValue) best = Math.Max(_route.Profile.VMin, p[_n - 1].V * Grip);
            return best;
        }

        void GripBook(ref CarState st, double dt)
        {
            double width = WidthHere();
            bool slide = st.SlipRad > _c.SlipLimitRad || Math.Abs(_lateral) > _c.SlideLateralFraction * width;
            if (slide)
            {
                _windowSlid = true;
                if (st.TimeS - _lastDropT >= _c.DropCooldownS)
                {
                    Grip = Math.Max(_c.GripMin, Grip * _c.GripDrop); _lastDropT = st.TimeS; Slides++;
                    _integral = 0;
                }
            }
            if (_s - _windowStartS >= _c.WindowM)
            {
                if (!_windowSlid) Grip = Math.Min(_c.GripMax, Grip * _c.GripRaise);
                _windowStartS = _s; _windowSlid = false;
            }
        }

        public DriverInput Step(CarState st, double dt)
        {
            var input = new DriverInput();
            if (dt <= 0) dt = 0.02;
            Progress(ref st);
            GripBook(ref st, dt);
            double v = Math.Max(0, st.Speed);
            if (_s >= _route.LengthM - _c.FinishMarginM) Finished = true;

            // pure pursuit
            double ld = Math.Max(_c.LookaheadMinM, Math.Min(_c.LookaheadMaxM, _c.LookaheadBase + _c.LookaheadPerMps * v));
            double tx, tz;
            PointAt(_s + ld, out tx, out tz);
            LookaheadX = tx; LookaheadZ = tz;
            double dx = tx - st.X, dz = tz - st.Z, dist = Math.Sqrt(dx * dx + dz * dz);
            double wantSteer = 0;
            if (dist > 1e-3)
            {
                // right-hand component and forward component of the target in the car frame
                double right = dx * st.Hz - dz * st.Hx, fwd = dx * st.Hx + dz * st.Hz;
                double alpha = Math.Atan2(right, fwd);               // angle to the target, + = right
                double delta = Math.Atan2(2.0 * _c.WheelbaseM * Math.Sin(alpha), dist);
                wantSteer = Math.Max(-1, Math.Min(1, delta / _c.MaxSteerRad));
            }
            double maxD = _c.SteerRate * dt;
            _steerCmd += Math.Max(-maxD, Math.Min(maxD, wantSteer - _steerCmd));
            input.Steer = (float)_steerCmd;

            // speed
            double target = Finished ? 0 : SpeedTarget(v);
            // steering large -> do not ask for more than the corner speed of the current wheel angle
            TargetSpeed = target;
            double err = target - v;
            _integral = Math.Max(-_c.IntegralMax, Math.Min(_c.IntegralMax, _integral + err * dt));
            if (err > 0)
            {
                input.Throttle = (float)Math.Max(0, Math.Min(1, _c.Kp * err + _c.Ki * _integral));
            }
            else
            {
                _integral = Math.Min(_integral, 0);
                if (err < -_c.BrakeDeadband) input.Brake = (float)Math.Max(0, Math.Min(1, _c.KBrake * (-err - _c.BrakeDeadband) + 0.1));
                else input.Throttle = (float)Math.Max(0, Math.Min(1, 0.15 * target / 10.0));   // coast: tiny throttle to hold speed
            }
            if (Finished && v > 0.5) { input.Throttle = 0; input.Brake = (float)Math.Min(1.0, 0.4 + v / 20.0); }
            return input;
        }
    }
}
