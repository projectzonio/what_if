using System;
using System.Collections.Generic;
using System.Globalization;

namespace NightRacer.Racing
{
    public static class RouteCode
    {
        public const string NoStartFinish = "no-start-finish", TooShort = "too-short", Discontinuity = "discontinuity", WrongDirection = "wrong-direction",
            CheckpointOrder = "checkpoint-order", NotClosed = "not-closed", Malformed = "malformed";
    }

    public sealed class RouteFinding
    {
        public string Code, Message;
        public double S, X, Z;
        public override string ToString() { return Code + " at s=" + S.ToString("0.#", CultureInfo.InvariantCulture) + " (" + X.ToString("0.#", CultureInfo.InvariantCulture) + ", " + Z.ToString("0.#", CultureInfo.InvariantCulture) + "): " + Message; }
    }

    public sealed class ValidatorOptions
    {
        public double MinSprintM = 300, MinCircuitM = 300;
        public double MaxGapM = 20;          // largest allowed distance between consecutive points
        public double ClosureTolM = 2;       // circuit: end point to start point
        public double MaxHeadingFlipDeg = 120;
        public double GateTolM = 1;          // start/finish/checkpoint must lie on the route within this distance (plus half its width)
    }

    public static class RouteValidator
    {
        static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        static RouteFinding Find(string code, string msg, double s, double x, double z) { return new RouteFinding { Code = code, Message = msg, S = s, X = x, Z = z }; }

        public static List<RouteFinding> Validate(RaceRoute r, ValidatorOptions o = null)
        {
            o = o ?? new ValidatorOptions();
            var res = new List<RouteFinding>();
            var p = r.Points;
            if (p == null || p.Length < 2) { res.Add(Find(RouteCode.Malformed, "fewer than 2 points", 0, 0, 0)); return res; }
            double len = r.LengthM;
            bool circuit = r.IsCircuit;
            if (r.Type != RouteType.Sprint && r.Type != RouteType.Circuit) res.Add(Find(RouteCode.Malformed, "type '" + r.Type + "' is neither sprint nor circuit", 0, p[0].X, p[0].Z));
            for (int i = 1; i < p.Length; i++)
                if (!(p[i].S > p[i - 1].S - 1e-9)) { res.Add(Find(RouteCode.Malformed, "S not increasing at point " + i, p[i].S, p[i].X, p[i].Z)); return res; }

            // too short
            double min = circuit ? o.MinCircuitM : o.MinSprintM;
            if (len < min) res.Add(Find(RouteCode.TooShort, F(len) + " m < " + F(min) + " m for a " + r.Type, len, p[p.Length - 1].X, p[p.Length - 1].Z));

            // start / finish
            if (r.Start == null || r.Finish == null) res.Add(Find(RouteCode.NoStartFinish, r.Start == null ? "no start gate" : "no finish gate", 0, p[0].X, p[0].Z));
            else
            {
                if (Math.Abs(r.Start.S) > 0.5) res.Add(Find(RouteCode.NoStartFinish, "start gate at s=" + F(r.Start.S) + ", expected 0", r.Start.S, r.Start.X, r.Start.Z));
                if (Math.Abs(r.Finish.S - len) > 0.5) res.Add(Find(RouteCode.NoStartFinish, "finish gate at s=" + F(r.Finish.S) + ", route length " + F(len), r.Finish.S, r.Finish.X, r.Finish.Z));
                OnRoute(r, r.Start, "start gate", o, res);
                OnRoute(r, r.Finish, "finish gate", o, res);
            }

            // discontinuity: segments, then points
            if (r.Segments.Count == 0) res.Add(Find(RouteCode.Discontinuity, "no segments", 0, p[0].X, p[0].Z));
            for (int i = 0; i < r.Segments.Count; i++)
            {
                var s = r.Segments[i];
                if (i == 0 && Math.Abs(s.S0) > 0.5) res.Add(Find(RouteCode.Discontinuity, "first segment starts at s=" + F(s.S0), s.S0, p[0].X, p[0].Z));
                if (i == r.Segments.Count - 1 && Math.Abs(s.S1 - len) > 0.5) res.Add(Find(RouteCode.Discontinuity, "last segment ends at s=" + F(s.S1) + ", route length " + F(len), s.S1, p[p.Length - 1].X, p[p.Length - 1].Z));
                if (i + 1 < r.Segments.Count)
                {
                    var t = r.Segments[i + 1];
                    double x, z, y, dx, dz, w;
                    r.At(s.S1, out x, out z, out y, out dx, out dz, out w);
                    if (s.To != t.From) res.Add(Find(RouteCode.Discontinuity, "segment " + i + " ends at node " + s.To + " but segment " + (i + 1) + " starts at node " + t.From, s.S1, x, z));
                    else if (Math.Abs(s.S1 - t.S0) > 0.5) res.Add(Find(RouteCode.Discontinuity, "segment " + i + " ends at s=" + F(s.S1) + ", next starts at s=" + F(t.S0), s.S1, x, z));
                }
                if (s.Oneway && !s.Forward)
                {
                    double x, z, y, dx, dz, w;
                    r.At(s.S0, out x, out z, out y, out dx, out dz, out w);
                    res.Add(Find(RouteCode.WrongDirection, "segment " + i + " (edge " + s.Edge + ") is one-way and driven against its direction", s.S0, x, z));
                }
            }
            for (int i = 1; i < p.Length; i++)
            {
                double dx = p[i].X - p[i - 1].X, dz = p[i].Z - p[i - 1].Z, d = Math.Sqrt(dx * dx + dz * dz);
                if (d > o.MaxGapM) res.Add(Find(RouteCode.Discontinuity, "point gap " + F(d) + " m > " + F(o.MaxGapM) + " m", p[i - 1].S, p[i - 1].X, p[i - 1].Z));
            }

            // heading flip between consecutive chords
            double lastH = double.NaN; int lastI = 0;
            for (int i = 1; i < p.Length; i++)
            {
                double dx = p[i].X - p[i - 1].X, dz = p[i].Z - p[i - 1].Z;
                if (dx * dx + dz * dz < 1e-6) continue;
                double h = Math.Atan2(dz, dx);
                if (!double.IsNaN(lastH))
                {
                    double diff = Math.Abs(WhatIf.WorldGen.V2.AngDiff(h, lastH)) * 180.0 / Math.PI;
                    if (diff > o.MaxHeadingFlipDeg) res.Add(Find(RouteCode.WrongDirection, "heading flips by " + F(diff) + " deg between samples", p[lastI].S, p[lastI].X, p[lastI].Z));
                }
                lastH = h; lastI = i;
            }

            // closed circuit
            if (circuit)
            {
                double dx = p[p.Length - 1].X - p[0].X, dz = p[p.Length - 1].Z - p[0].Z, d = Math.Sqrt(dx * dx + dz * dz);
                if (d > o.ClosureTolM) res.Add(Find(RouteCode.NotClosed, "circuit end is " + F(d) + " m from its start", len, p[p.Length - 1].X, p[p.Length - 1].Z));
            }

            // checkpoints: strictly increasing S inside (0, length), on the route
            double prev = double.NegativeInfinity;
            for (int i = 0; i < r.Checkpoints.Count; i++)
            {
                var c = r.Checkpoints[i];
                if (c == null) { res.Add(Find(RouteCode.CheckpointOrder, "checkpoint " + i + " is null", 0, 0, 0)); continue; }
                if (!(c.S > prev + 1e-6) || c.S < -1e-6 || c.S >= len - 1e-6)
                    res.Add(Find(RouteCode.CheckpointOrder, "checkpoint " + c.Id + " at s=" + F(c.S) + " does not follow s=" + F(prev) + " inside [0, " + F(len) + ")", c.S, c.X, c.Z));
                else OnRoute(r, c, "checkpoint " + c.Id, o, res);
                prev = Math.Max(prev, c.S);
            }
            return res;
        }

        static void OnRoute(RaceRoute r, Gate g, string what, ValidatorOptions o, List<RouteFinding> res)
        {
            if (g.S < -0.5 || g.S > r.LengthM + 0.5) return;
            double x, z, y, dx, dz, w;
            r.At(Math.Max(0, Math.Min(r.LengthM, g.S)), out x, out z, out y, out dx, out dz, out w);
            double d = Math.Sqrt((x - g.X) * (x - g.X) + (z - g.Z) * (z - g.Z));
            if (d > o.GateTolM + g.WidthM * 0.5) res.Add(Find(RouteCode.Discontinuity, what + " lies " + F(d) + " m off the route at its s", g.S, g.X, g.Z));
        }
    }
}
