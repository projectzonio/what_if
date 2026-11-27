using System;
using System.Collections.Generic;

namespace NightRacer.Racing
{
    /// <summary>Reference speed along a route: corner limit v = sqrt(aLat / |curv|) capped by the per-point limit, then a backward pass with aBrake and a forward pass with aAccel.
    /// On a circuit both passes run twice round the ring so the profile is periodic. Brake points are the decelerating runs that lose more than MinDropKmh.</summary>
    public static class SpeedPlanner
    {
        /// <param name="limits">Per-point cap in m/s (already includes profile VMax); length = route.Points.Length.</param>
        public static void Plan(RaceRoute r, double[] limits)
        {
            var p = r.Points; int n = p.Length; var pf = r.Profile;
            if (n < 2) return;
            var v = new double[n];
            for (int i = 0; i < n; i++)
            {
                double k = Math.Abs(p[i].Curv);
                double vc = k < 1e-6 ? double.MaxValue : Math.Sqrt(pf.ALat / k);
                v[i] = Math.Max(pf.VMin, Math.Min(vc, limits[i]));
            }
            if (r.IsCircuit)
            {
                int m = n - 1;   // the last point repeats the first
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int step = 0; step < 2 * m; step++)
                    {
                        int i = ((m - 1 - step) % m + m) % m, j = (i + 1) % m;
                        double ds = Dist(p[i], p[j]);
                        v[i] = Math.Min(v[i], Math.Sqrt(v[j] * v[j] + 2 * pf.ABrake * ds));
                    }
                    for (int step = 0; step < 2 * m; step++)
                    {
                        int i = step % m, j = (i + 1) % m;
                        double ds = Dist(p[i], p[j]);
                        v[j] = Math.Min(v[j], Math.Sqrt(v[i] * v[i] + 2 * pf.AAccel * ds));
                    }
                }
                v[n - 1] = v[0];
            }
            else
            {
                for (int i = n - 2; i >= 0; i--) v[i] = Math.Min(v[i], Math.Sqrt(v[i + 1] * v[i + 1] + 2 * pf.ABrake * Dist(p[i], p[i + 1])));
                v[0] = Math.Min(v[0], Math.Max(pf.VStart, 0));
                for (int i = 0; i < n - 1; i++) v[i + 1] = Math.Min(v[i + 1], Math.Sqrt(v[i] * v[i] + 2 * pf.AAccel * Dist(p[i], p[i + 1])));
            }
            for (int i = 0; i < n; i++) p[i].V = v[i];
            r.BrakePoints = Brake(r);
        }

        static double Dist(RoutePoint a, RoutePoint b) { double dx = b.X - a.X, dz = b.Z - a.Z; return Math.Sqrt(dx * dx + dz * dz); }

        public static List<BrakePoint> Brake(RaceRoute r)
        {
            var res = new List<BrakePoint>(); var p = r.Points; int n = p.Length;
            int i = 0;
            while (i < n - 1)
            {
                if (p[i + 1].V < p[i].V - 1e-6)
                {
                    int s = i, e = i;
                    while (e < n - 1 && p[e + 1].V < p[e].V - 1e-6) e++;
                    if ((p[s].V - p[e].V) * 3.6 > r.Profile.MinDropKmh) res.Add(new BrakePoint { S = p[s].S, VFrom = p[s].V, VTo = p[e].V, CornerS = p[e].S });
                    i = e;
                }
                else i++;
            }
            return res;
        }
    }
}
