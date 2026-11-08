using System;
using System.Collections.Generic;
using NightRacer.WorldGen;

namespace NightRacer.Racing
{
    public static class RouteType
    {
        public const string Sprint = "sprint", Circuit = "circuit";
    }

    /// <summary>One graph edge walked in a direction (or, for a mod route, a polyline piece with Edge = -1). From/To are node ids; S0/S1 route length at its ends.</summary>
    public sealed class RouteSegment
    {
        public int Edge = -1, From, To;
        public bool Forward = true, Oneway;
        public double S0, S1;
        public string Class = "";
    }

    /// <summary>One sample of the route centreline. Curv is signed (left positive) in the driving direction, V the reference speed (m/s), Seg the index into Segments.</summary>
    public struct RoutePoint
    {
        public double X, Z, Y, S, Curv, Width, V;
        public int Seg;
    }

    /// <summary>A gate across the road at route length S. (Dx, Dz) is the unit driving direction = the gate normal.</summary>
    public sealed class Gate
    {
        public string Id = "";
        public double S, X, Z, Y, Dx, Dz, WidthM;
    }

    public sealed class RouteSector
    {
        public int Index;
        public double S0, S1;
        /// <summary>Junction node the sector ends at, or -1 (route end, or a plain third).</summary>
        public int EndNode = -1;
    }

    /// <summary>A braking zone: the profile falls from VFrom (m/s) at S to VTo at CornerS.</summary>
    public sealed class BrakePoint
    {
        public double S, VFrom, VTo, CornerS;
    }

    /// <summary>Reference speed profile parameters. A reference, not physics: a driver (RG-061) scales them per plugin.</summary>
    public sealed class SpeedProfile
    {
        public double ALat = 7.0;          // m/s2, lateral acceleration in corners (v = sqrt(aLat / |curv|))
        public double ABrake = 9.0;        // m/s2
        public double AAccel = 5.0;        // m/s2
        public double VMax = 70.0;         // m/s (252 km/h)
        public double VMin = 4.0;          // m/s, floor in hairpins
        public double LimitFactor = 1.25;  // road MaxSpeedKmh * factor caps the speed on graph routes
        public double VStart = 0.0;        // m/s at the start of a sprint (standing start)
        public double MinDropKmh = 15.0;   // smaller drops are no brake point
        public double TurnRadiusM = 12.0;  // junction corner between two graph edges: a 90 deg turn counts as a bend of this radius
    }

    public sealed class RaceRoute
    {
        public const string Schema = "nightracer.race-route.v1";

        public string Type = RouteType.Sprint;
        public int Laps = 1;
        /// <summary>"worldgen" or "mod".</summary>
        public string SourceKind = "worldgen";
        /// <summary>Free text: spec/seed/from/to or the index file name.</summary>
        public string SourceNote = "";
        public SpeedProfile Profile = new SpeedProfile();
        public List<RouteSegment> Segments = new List<RouteSegment>();
        public RoutePoint[] Points = new RoutePoint[0];
        public Gate Start, Finish;
        public List<RouteSector> Sectors = new List<RouteSector>();
        public List<Gate> Checkpoints = new List<Gate>();
        public List<BrakePoint> BrakePoints = new List<BrakePoint>();

        public bool IsCircuit { get { return Type == RouteType.Circuit; } }
        public double LengthM { get { return Points.Length == 0 ? 0 : Points[Points.Length - 1].S; } }

        /// <summary>Index of the last point with S &lt;= s (clamped).</summary>
        public int IndexAt(double s)
        {
            int lo = 0, hi = Points.Length - 1;
            if (hi <= 0 || s <= Points[0].S) return 0;
            if (s >= Points[hi].S) return hi - 1;
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (Points[m].S <= s) lo = m; else hi = m; }
            return lo;
        }

        /// <summary>Point, unit direction and interpolated width at route length s (clamped).</summary>
        public void At(double s, out double x, out double z, out double y, out double dx, out double dz, out double width)
        {
            int i = IndexAt(s);
            var a = Points[i]; var b = Points[Math.Min(i + 1, Points.Length - 1)];
            double span = b.S - a.S, t = span <= 1e-9 ? 0 : Math.Max(0, Math.Min(1, (s - a.S) / span));
            x = a.X + (b.X - a.X) * t; z = a.Z + (b.Z - a.Z) * t; y = a.Y + (b.Y - a.Y) * t; width = a.Width + (b.Width - a.Width) * t;
            double ex = b.X - a.X, ez = b.Z - a.Z, l = Math.Sqrt(ex * ex + ez * ez);
            if (l < 1e-9) { int k = i; while (k > 0 && l < 1e-9) { k--; ex = a.X - Points[k].X; ez = a.Z - Points[k].Z; l = Math.Sqrt(ex * ex + ez * ez); } }
            if (l < 1e-9) { dx = 1; dz = 0; } else { dx = ex / l; dz = ez / l; }
        }

        public Gate GateAt(string id, double s, double margin)
        {
            double x, z, y, dx, dz, w;
            At(s, out x, out z, out y, out dx, out dz, out w);
            return new Gate { Id = id, S = s, X = x, Z = z, Y = y, Dx = dx, Dz = dz, WidthM = w + margin };
        }

        // ---------------- JSON ----------------

        static double R(double v, int digits) { return Math.Round(v, digits); }

        static JObj GateJson(Gate g)
        {
            return new JObj().Add("id", g.Id).Add("s", R(g.S, 2)).Add("x", R(g.X, 2)).Add("z", R(g.Z, 2)).Add("y", R(g.Y, 2))
                .Add("dx", R(g.Dx, 4)).Add("dz", R(g.Dz, 4)).Add("width_m", R(g.WidthM, 1));
        }

        /// <summary>Canonical JSON (fixed key order, invariant numbers, rounded): same route -> same bytes. Points are [x, z, y, s, curv, width, v, seg].</summary>
        public string ToJson()
        {
            var o = new JObj();
            o.Add("schema", Schema);
            o.Add("type", Type);
            o.Add("laps", Laps);
            o.Add("length_m", R(LengthM, 2));
            o.Add("source", new JObj().Add("kind", SourceKind).Add("note", SourceNote));
            o.Add("profile", new JObj().Add("a_lat", Profile.ALat).Add("a_brake", Profile.ABrake).Add("a_accel", Profile.AAccel).Add("v_max", Profile.VMax)
                .Add("v_min", Profile.VMin).Add("limit_factor", Profile.LimitFactor).Add("v_start", Profile.VStart).Add("min_drop_kmh", Profile.MinDropKmh).Add("turn_radius_m", Profile.TurnRadiusM));
            o.Add("start", Start == null ? null : GateJson(Start));
            o.Add("finish", Finish == null ? null : GateJson(Finish));
            var segs = new List<JObj>();
            foreach (var s in Segments)
                segs.Add(new JObj().Add("edge", s.Edge).Add("from", s.From).Add("to", s.To).Add("forward", s.Forward).Add("oneway", s.Oneway)
                    .Add("s0", R(s.S0, 2)).Add("s1", R(s.S1, 2)).Add("class", s.Class));
            o.Add("segments", segs);
            var sec = new List<JObj>();
            foreach (var s in Sectors) sec.Add(new JObj().Add("index", s.Index).Add("s0", R(s.S0, 2)).Add("s1", R(s.S1, 2)).Add("end_node", s.EndNode));
            o.Add("sectors", sec);
            var cps = new List<JObj>();
            foreach (var g in Checkpoints) cps.Add(GateJson(g));
            o.Add("checkpoints", cps);
            var bps = new List<JObj>();
            foreach (var b in BrakePoints) bps.Add(new JObj().Add("s", R(b.S, 2)).Add("v_from", R(b.VFrom, 2)).Add("v_to", R(b.VTo, 2)).Add("corner_s", R(b.CornerS, 2)));
            o.Add("brake_points", bps);
            var pts = new List<double[]>();
            foreach (var p in Points)
                pts.Add(new[] { R(p.X, 2), R(p.Z, 2), R(p.Y, 2), R(p.S, 2), R(p.Curv, 5), R(p.Width, 1), R(p.V, 2), p.Seg });
            o.Add("points", pts);
            return Json.Write(o, true) + "\n";
        }

        static double N(object o, string k, double d = 0) { var j = o as JObj; var v = j == null ? null : j.Get(k); return v is double x ? x : d; }
        static string S(object o, string k, string d = "") { var j = o as JObj; var v = j == null ? null : j.Get(k); return v as string ?? d; }
        static bool B(object o, string k, bool d = false) { var j = o as JObj; var v = j == null ? null : j.Get(k); return v is bool x ? x : d; }

        static Gate GateFrom(object o)
        {
            if (!(o is JObj)) return null;
            return new Gate { Id = S(o, "id"), S = N(o, "s"), X = N(o, "x"), Z = N(o, "z"), Y = N(o, "y"), Dx = N(o, "dx", 1), Dz = N(o, "dz"), WidthM = N(o, "width_m") };
        }

        /// <summary>Reads a route file. Throws FormatException when the JSON is not a race-route v1 document.</summary>
        public static RaceRoute FromJson(string text)
        {
            var root = Json.Parse(text) as JObj;
            if (root == null || S(root, "schema") != Schema) throw new FormatException("not a " + Schema + " document");
            var r = new RaceRoute { Type = S(root, "type"), Laps = (int)N(root, "laps", 1) };
            var src = root.Get("source");
            r.SourceKind = S(src, "kind"); r.SourceNote = S(src, "note");
            var pr = root.Get("profile");
            r.Profile = new SpeedProfile
            {
                ALat = N(pr, "a_lat", 7),
                ABrake = N(pr, "a_brake", 9),
                AAccel = N(pr, "a_accel", 5),
                VMax = N(pr, "v_max", 70),
                VMin = N(pr, "v_min", 4),
                LimitFactor = N(pr, "limit_factor", 1.25),
                VStart = N(pr, "v_start", 0),
                MinDropKmh = N(pr, "min_drop_kmh", 15),
                TurnRadiusM = N(pr, "turn_radius_m", 12),
            };
            r.Start = GateFrom(root.Get("start")); r.Finish = GateFrom(root.Get("finish"));
            var segs = root.Get("segments") as List<object>;
            if (segs != null)
                foreach (var s in segs)
                    r.Segments.Add(new RouteSegment { Edge = (int)N(s, "edge", -1), From = (int)N(s, "from"), To = (int)N(s, "to"), Forward = B(s, "forward", true), Oneway = B(s, "oneway"), S0 = N(s, "s0"), S1 = N(s, "s1"), Class = S(s, "class") });
            var sec = root.Get("sectors") as List<object>;
            if (sec != null) foreach (var s in sec) r.Sectors.Add(new RouteSector { Index = (int)N(s, "index"), S0 = N(s, "s0"), S1 = N(s, "s1"), EndNode = (int)N(s, "end_node", -1) });
            var cps = root.Get("checkpoints") as List<object>;
            if (cps != null) foreach (var c in cps) r.Checkpoints.Add(GateFrom(c));
            var bps = root.Get("brake_points") as List<object>;
            if (bps != null) foreach (var b in bps) r.BrakePoints.Add(new BrakePoint { S = N(b, "s"), VFrom = N(b, "v_from"), VTo = N(b, "v_to"), CornerS = N(b, "corner_s") });
            var pts = root.Get("points") as List<object>;
            if (pts == null) throw new FormatException("points missing");
            r.Points = new RoutePoint[pts.Count];
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i] as List<object>;
                if (a == null || a.Count != 8) throw new FormatException("point " + i + " is not [x,z,y,s,curv,width,v,seg]");
                r.Points[i] = new RoutePoint { X = (double)a[0], Z = (double)a[1], Y = (double)a[2], S = (double)a[3], Curv = (double)a[4], Width = (double)a[5], V = (double)a[6], Seg = (int)(double)a[7] };
            }
            return r;
        }
    }
}
