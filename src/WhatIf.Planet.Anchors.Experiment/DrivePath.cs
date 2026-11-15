using System;
using System.Collections.Generic;
using System.Linq;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;

namespace WhatIf.Planet.Anchors.Experiment
{
    /// <summary>A path along corridor centrelines (RG-178 s6): constant speed along a chain of corridors, directions interpolated between 10 m stations.</summary>
    public sealed class CorridorPath
    {
        public readonly List<Vec3> Pts = new List<Vec3>(); readonly List<double> cum = new List<double>(); public string Description = ""; public int RegionBorders, FaceEdges; public double LengthM;
        public Vec3 DirAtS(double s)
        {
            s = Math.Max(0, Math.Min(LengthM, s)); int lo = 0, hi = cum.Count - 1;
            while (hi - lo > 1) { int m = (lo + hi) / 2; if (cum[m] <= s) lo = m; else hi = m; }
            double span = cum[hi] - cum[lo], t = span > 0 ? (s - cum[lo]) / span : 0;
            return (Pts[lo] * (1 - t) + Pts[hi] * t).Normalized();
        }
        void Finish()
        {
            cum.Clear(); double c = 0; cum.Add(0);
            for (int i = 1; i < Pts.Count; i++) { c += SettlementField.Gc(Pts[i - 1], Pts[i]); cum.Add(c); }
            LengthM = c; RegionBorders = 0; FaceEdges = 0; RegionId prev = default; bool have = false;
            for (double s = 0; s <= LengthM; s += 10)
            {
                var r = CubeSphere.RegionOf(DirAtS(s), SectorId.RegionLevel);
                if (have && !r.Equals(prev)) { RegionBorders++; if (r.Face != prev.Face) FaceEdges++; }
                prev = r; have = true;
            }
        }

        /// <summary>The chain of routed corridors of an anchor set that crosses the most old region borders within maxM: start at every routed corridor (both directions), continue at the end settlement with the unused link of smallest turning angle.</summary>
        public static CorridorPath Best(AnchorSet set, double maxM)
        {
            var routed = set.Corridors.Where(c => c.Routed).ToList(); CorridorPath best = null;
            foreach (var start in routed.OrderByDescending(c => c.LengthM).Take(40))
                for (int dirn = 0; dirn < 2; dirn++)
                {
                    var used = new HashSet<ulong> { start.Link.Key }; var p = new CorridorPath(); var chain = new List<string>();
                    void Add(Corridor c, bool fwd) { for (int k = 0; k < c.X.Length; k++) { int i = fwd ? k : c.X.Length - 1 - k; p.Pts.Add(c.Chart.ToDir(c.X[i], c.Z[i])); } chain.Add($"{c.Link.RoadClass} {c.Link.A.Cell}-{c.Link.B.Cell} {(c.LengthM / 1000):F1} km"); }
                    Add(start, dirn == 0); double len = start.LengthM; var endS = dirn == 0 ? start.Link.B : start.Link.A;
                    while (len < maxM)
                    {
                        var prev = p.Pts[p.Pts.Count - 2]; var last = p.Pts[p.Pts.Count - 1]; Corridor bestC = null; bool bf = true; double bestTurn = double.MaxValue;
                        foreach (var c in routed)
                        {
                            if (used.Contains(c.Link.Key)) continue;
                            bool fwd; if (c.Link.A.Id == endS.Id) fwd = true; else if (c.Link.B.Id == endS.Id) fwd = false; else continue;
                            var nxt = c.Chart.ToDir(c.X[fwd ? 3 : c.X.Length - 4], c.Z[fwd ? 3 : c.Z.Length - 4]);
                            double turn = Math.Abs(Vec3.Angle(last - prev, nxt - last));
                            if (turn < bestTurn) { bestTurn = turn; bestC = c; bf = fwd; }
                        }
                        if (bestC == null) break;
                        used.Add(bestC.Link.Key); Add(bestC, bf); len += bestC.LengthM; endS = bf ? bestC.Link.B : bestC.Link.A;
                    }
                    p.Description = string.Join(" > ", chain); p.Finish();
                    if (best == null || p.RegionBorders > best.RegionBorders || (p.RegionBorders == best.RegionBorders && p.LengthM > best.LengthM)) best = p;
                }
            return best;
        }
    }
}
