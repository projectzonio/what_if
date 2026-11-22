using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;
using WG = NightRacer.WorldGen;

public static class Rg206Scan
{
    public const double ShoulderM = 1.5;
    public const double LiftM = 0.05;
    public const double ShoulderYM = 0.02;
    public const double SlabThickM = 0.18;
    public const double CutOverlapM = 0.02;
    public const double StepTolM = 0.05;

    public static int Run(string[] args = null)
    {
        bool planetOnly = args != null && args.Any(a => a == "--planet-only");
        int totalDefects = 0;

        Console.WriteLine("=== RG-206 / RG-216 EXACT QUAD, STARPATCH & ENTRANCE AUDIT ===");
        totalDefects += ScanPlanetSite("p1", new Vec3(0.1383395819644689, 0.9563947640893876, 0.257237663036151), 1);
        totalDefects += ScanPlanetSite("p1c", new Vec3(0.13979881853000312, 0.956146391408813, 0.25737204303016364), 1);
        totalDefects += ScanPlanetSite("p2road", new Vec3(0.57838441874164692, 0.57606007688317251, 0.57760388847223043), 1);
        totalDefects += ScanPlanetSite("p2", new Vec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258), 1);

        // Also scan region F2.L10.r605.c684 explicitly (reported by user in RG-202 drive from p1)
        totalDefects += ScanPlanetRegion(new RegionId(2, 10, 605, 684), 1, "seed1-F2.L10.r605.c684");

        if (!planetOnly)
        {
            Console.WriteLine("\n=== WORLDGEN 10KM EXACT QUAD & STARPATCH SCAN ===");
            totalDefects += ScanWorldGen();
        }

        Console.WriteLine($"\nAUDIT SUMMARY: totalDefects={totalDefects} ({(totalDefects == 0 ? "PASS" : "FAIL")})");
        return totalDefects == 0 ? 0 : 1;
    }

    public struct V3
    {
        public double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    public struct RibbonSeg
    {
        public string MapName;
        public int MapKind; // 0 = settlement, 1 = corridor
        public ulong OwnerId;
        public ulong ConnA, ConnB; // settlement IDs for corridor, or global node key for street
        public int NodeA, NodeB;   // local node IDs for settlement/worldgen
        public int EdgeId, SampleIdx;
        public string Class, Span;
        public int Layer;
        public double Ax, Az, Ay, Bx, Bz, By;
        public double Tx, Tz, Nx, Nz, Len, HalfTotal; // HalfTotal = HalfWidth + Shoulder (or HalfWidth for bridge)
        public bool IsEntranceStart, IsEntranceEnd;
        public Vec3 EntranceDirA, EntranceDirB;

        public double HeightAt(double x, double z)
        {
            if (Len < 1e-6) return 0.5 * (Ay + By);
            double t = ((x - Ax) * Tx + (z - Az) * Tz) / Len;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            double h = Ay + (By - Ay) * t;
            if (Span != "bridge" && HalfTotal > ShoulderM)
            {
                double half = HalfTotal - ShoulderM;
                double lat = Math.Abs((x - Ax) * Nx + (z - Az) * Nz);
                if (lat > half) h -= Math.Min(1.0, (lat - half) / ShoulderM) * (LiftM - ShoulderYM);
            }
            return h;
        }

        public void GetQuad(out (double x, double z)[] q)
        {
            double wx = Nx * HalfTotal, wz = Nz * HalfTotal;
            q = new (double x, double z)[4]
            {
                (Ax - wx, Az - wz),
                (Bx - wx, Bz - wz),
                (Bx + wx, Bz + wz),
                (Ax + wx, Az + wz)
            };
        }
    }

    sealed class Geo
    {
        public int Edge, N;
        public double Half;
        public bool Bridge;
        public double[] X, Z, Y, Nx, Nz, S;
    }

    sealed class Strip
    {
        public int EdgeId;
        public double Px, Pz, Cx, Cz, Nx, Nz, Dx, Dz, Len, Half, Sh, W, Y0, Y1;
        public readonly double[] Vx = new double[4], Vz = new double[4];
        public V3[] Corners; // shR, roadR, roadL, shL
    }

    struct PatchTri
    {
        public V3 A, B, C;
        public bool IsRoadQuad;
        public double MinX, MaxX, MinZ, MaxZ;

        public PatchTri(V3 a, V3 b, V3 c, bool isRoadQuad)
        {
            A = a; B = b; C = c; IsRoadQuad = isRoadQuad;
            MinX = Math.Min(a.X, Math.Min(b.X, c.X));
            MaxX = Math.Max(a.X, Math.Max(b.X, c.X));
            MinZ = Math.Min(a.Z, Math.Min(b.Z, c.Z));
            MaxZ = Math.Max(a.Z, Math.Max(b.Z, c.Z));
        }

        public double HeightAt(double x, double z)
        {
            double v0x = B.X - A.X, v0z = B.Z - A.Z;
            double v1x = C.X - A.X, v1z = C.Z - A.Z;
            double v2x = x - A.X, v2z = z - A.Z;
            double d00 = v0x * v0x + v0z * v0z;
            double d01 = v0x * v1x + v0z * v1z;
            double d11 = v1x * v1x + v1z * v1z;
            double d20 = v2x * v0x + v2z * v0z;
            double d21 = v2x * v1x + v2z * v1z;
            double denom = d00 * d11 - d01 * d01;
            if (Math.Abs(denom) < 1e-12) return (A.Y + B.Y + C.Y) / 3.0;
            double v = (d11 * d20 - d01 * d21) / denom;
            double w = (d00 * d21 - d01 * d20) / denom;
            double u = 1.0 - v - w;
            return u * A.Y + v * B.Y + w * C.Y;
        }

        public (double x, double z)[] ToPoly() => new[] { (A.X, A.Z), (B.X, B.Z), (C.X, C.Z) };
    }

    sealed class StarPatchModel
    {
        public string MapName;
        public ulong OwnerId;
        public int NodeId;
        public double CentreX, CentreY, CentreZ;
        public double MinX, MaxX, MinZ, MaxZ;
        public HashSet<int> IncidentEdges = new HashSet<int>();
        public List<PatchTri> Tris = new List<PatchTri>();
        public List<(int edgeId, double dy, double x, double z, string desc)> CutSteps = new List<(int, double, double, double, string)>();
    }

    static List<(double x, double z)> ClipQuads((double x, double z)[] subj, (double x, double z)[] clip)
        => ClipConvexPolys(subj, clip);

    static List<(double x, double z)> ClipConvexPolys(IReadOnlyList<(double x, double z)> subj, IReadOnlyList<(double x, double z)> clip)
    {
        double signedArea = 0;
        for (int i = 0; i < clip.Count; i++)
        {
            var p0 = clip[i];
            var p1 = clip[(i + 1) % clip.Count];
            signedArea += p0.x * p1.z - p1.x * p0.z;
        }
        bool ccw = signedArea >= 0;

        var poly = new List<(double x, double z)>(subj);
        for (int i = 0; i < clip.Count && poly.Count > 0; i++)
        {
            var a = clip[i];
            var b = clip[(i + 1) % clip.Count];
            if (!ccw) { var tmp = a; a = b; b = tmp; }
            double ex = b.x - a.x, ez = b.z - a.z;
            var input = poly;
            poly = new List<(double x, double z)>();
            var s = input[input.Count - 1];
            double sVal = ex * (s.z - a.z) - ez * (s.x - a.x);
            for (int j = 0; j < input.Count; j++)
            {
                var e = input[j];
                double eVal = ex * (e.z - a.z) - ez * (e.x - a.x);
                if (eVal >= -1e-9)
                {
                    if (sVal < -1e-9)
                    {
                        double t = sVal / (sVal - eVal);
                        poly.Add((s.x + (e.x - s.x) * t, s.z + (e.z - s.z) * t));
                    }
                    poly.Add(e);
                }
                else if (sVal >= -1e-9)
                {
                    double t = sVal / (sVal - eVal);
                    poly.Add((s.x + (e.x - s.x) * t, s.z + (e.z - s.z) * t));
                }
                s = e;
                sVal = eVal;
            }
        }
        return poly;
    }

    static double PolyArea(List<(double x, double z)> p, out double cx, out double cz)
    {
        cx = 0; cz = 0;
        if (p.Count < 3) return 0;
        double a = 0;
        for (int i = 0; i < p.Count; i++)
        {
            var p0 = p[i]; var p1 = p[(i + 1) % p.Count];
            a += p0.x * p1.z - p1.x * p0.z;
            cx += p0.x; cz += p0.z;
        }
        cx /= p.Count; cz /= p.Count;
        return 0.5 * Math.Abs(a);
    }

    static void DirAccum(double dx, double dz, ref double tx, ref double tz)
    {
        double l = Math.Sqrt(dx * dx + dz * dz);
        if (l < 1e-9) return;
        tx += dx / l; tz += dz / l;
    }

    static void AwayDir(Geo g, int end, out double dx, out double dz)
    {
        int a = end == 0 ? 0 : g.N - 1, b = end == 0 ? 1 : g.N - 2;
        dx = g.X[b] - g.X[a]; dz = g.Z[b] - g.Z[a];
        double l = Math.Sqrt(dx * dx + dz * dz);
        if (l < 1e-9) { dx = 1; dz = 0; return; }
        dx /= l; dz /= l;
    }

    static V3 Pt(Geo g, int k, double off, double y)
        => new V3(g.X[k] + g.Nx[k] * off, y, g.Z[k] + g.Nz[k] * off);

    static double SqrDistXZ(V3 a, V3 b)
    {
        double dx = a.X - b.X, dz = a.Z - b.Z;
        return dx * dx + dz * dz;
    }

    static double JunctionTrim(WG.RoadGraph g, int[] deg, List<int>[] inc, int node, int ei, double baseTrim)
    {
        var e = g.Edges[ei];
        if (deg[node] < 3 || e.Pts == null || e.Pts.Length < 2) return baseTrim;
        var p0 = g.Nodes[node].P;
        var p1 = e.A == node ? e.Pts[1] : e.Pts[e.Pts.Length - 2];
        double dx = p1.X - p0.X, dz = p1.Z - p0.Z, l = Math.Sqrt(dx * dx + dz * dz);
        if (l < 1e-6) return baseTrim;
        dx /= l; dz /= l;
        double best = baseTrim;
        foreach (int oj in inc[node])
        {
            if (oj == ei) continue;
            var o = g.Edges[oj];
            if (o.Span == "tunnel" || o.Pts == null || o.Pts.Length < 2) continue;
            var q1 = o.A == node ? o.Pts[1] : o.Pts[o.Pts.Length - 2];
            double odx = q1.X - p0.X, odz = q1.Z - p0.Z, ol = Math.Sqrt(odx * odx + odz * odz);
            if (ol < 1e-6) continue;
            odx /= ol; odz /= ol;
            double dot = dx * odx + dz * odz;
            if (dot <= -0.1) continue;
            double wj = o.WidthM * 0.5 + (o.Span == "bridge" ? 0.0 : ShoulderM);
            double sin = Math.Sqrt(Math.Max(0.0, 1.0 - dot * dot));
            double reach = Math.Max(0.0, baseTrim * dot) + wj * sin + 0.5;
            if (reach > best) best = reach;
        }
        return Math.Min(best, baseTrim + 8.0);
    }

    static Geo MakeGeo(WG.GEdge e, double trimA, double trimB)
    {
        int m = e.Pts.Length;
        if (m < 2) return null;
        var s = new double[m];
        for (int i = 1; i < m; i++) s[i] = s[i - 1] + WG.V2.Dist(e.Pts[i], e.Pts[i - 1]);
        double len = s[m - 1];
        if (len < 1.0) return null;
        double allow = Math.Max(0.0, len - 1.0);
        double trimSum = trimA + trimB;
        if (trimSum > allow && trimSum > 1e-9)
        {
            double kCap = allow / trimSum;
            trimA *= kCap; trimB *= kCap;
        }
        double a = trimA, b = len - trimB;
        var xs = new List<double>(); var zs = new List<double>(); var ys = new List<double>(); var ss = new List<double>();
        void AddStation(double d)
        {
            int i = 0;
            while (i < m - 2 && s[i + 1] < d) i++;
            double t = s[i + 1] > s[i] ? (d - s[i]) / (s[i + 1] - s[i]) : 0.0;
            xs.Add(e.Pts[i].X + (e.Pts[i + 1].X - e.Pts[i].X) * t);
            zs.Add(e.Pts[i].Z + (e.Pts[i + 1].Z - e.Pts[i].Z) * t);
            ys.Add(e.H[i] + (e.H[i + 1] - e.H[i]) * t + LiftM);
            ss.Add(d);
        }
        var stations = new List<double>();
        for (int i = 0; i < m; i++) if (s[i] > a + 1e-6 && s[i] < b - 1e-6) stations.Add(s[i]);
        stations.Sort();
        AddStation(a);
        double lastS = a;
        foreach (double d in stations) { if (d - lastS < 0.2 || b - d < 0.2) continue; AddStation(d); lastS = d; }
        AddStation(b);
        int n = xs.Count;
        var g = new Geo
        {
            Edge = e.Id,
            N = n,
            Half = e.WidthM * 0.5,
            Bridge = e.Span == "bridge",
            X = xs.ToArray(),
            Z = zs.ToArray(),
            Y = ys.ToArray(),
            S = ss.ToArray(),
            Nx = new double[n],
            Nz = new double[n]
        };
        for (int k = 0; k < n; k++)
        {
            double tx = 0, tz = 0;
            if (k > 0) DirAccum(g.X[k] - g.X[k - 1], g.Z[k] - g.Z[k - 1], ref tx, ref tz);
            if (k < n - 1) DirAccum(g.X[k + 1] - g.X[k], g.Z[k + 1] - g.Z[k], ref tx, ref tz);
            double l = Math.Sqrt(tx * tx + tz * tz);
            if (l < 1e-9) { tx = 1; tz = 0; l = 1; }
            g.Nx[k] = -tz / l; g.Nz[k] = tx / l;
        }
        return g;
    }

    static Strip MakeStrip(WG.RoadGraph graph, Geo[] geo, int node, int ei)
    {
        WG.GEdge e = graph.Edges[ei]; Geo g = geo[ei];
        if (g == null) return null;
        WG.GNode gn = graph.Nodes[node];
        bool atA = e.A == node;
        int k = atA ? 0 : g.N - 1;
        double sg = atA ? 1.0 : -1.0;
        var s = new Strip
        {
            EdgeId = ei,
            Px = gn.P.X,
            Pz = gn.P.Z,
            Cx = g.X[k],
            Cz = g.Z[k],
            Half = g.Half,
            Sh = g.Bridge ? 0.0 : ShoulderM
        };
        double nl = Math.Sqrt(g.Nx[k] * g.Nx[k] + g.Nz[k] * g.Nz[k]);
        if (nl < 1e-9) return null;
        s.Nx = sg * g.Nx[k] / nl; s.Nz = sg * g.Nz[k] / nl;
        s.Dx = s.Nz; s.Dz = -s.Nx;
        s.Len = (s.Cx - s.Px) * s.Dx + (s.Cz - s.Pz) * s.Dz;
        if (s.Len < 0.05) return null;
        s.W = s.Half + s.Sh;
        s.Y0 = (atA ? e.H[0] : e.H[e.H.Length - 1]) + LiftM;
        s.Y1 = g.Y[k];
        s.Vx[0] = s.Px - s.Nx * s.W; s.Vz[0] = s.Pz - s.Nz * s.W;
        s.Vx[1] = s.Cx - s.Nx * s.W; s.Vz[1] = s.Cz - s.Nz * s.W;
        s.Vx[2] = s.Cx + s.Nx * s.W; s.Vz[2] = s.Cz + s.Nz * s.W;
        s.Vx[3] = s.Px + s.Nx * s.W; s.Vz[3] = s.Pz + s.Nz * s.W;
        double h = g.Half, shy = g.Y[k] - LiftM + ShoulderYM;
        V3 roadL = Pt(g, k, sg * h, g.Y[k]), roadR = Pt(g, k, -sg * h, g.Y[k]);
        V3 shL = s.Sh > 0 ? Pt(g, k, sg * (h + ShoulderM), shy) : roadL;
        V3 shR = s.Sh > 0 ? Pt(g, k, -sg * (h + ShoulderM), shy) : roadR;
        s.Corners = new[] { shR, roadR, roadL, shL };
        return s;
    }

    static double StripExit(Strip s, double ux, double uz)
    {
        if (ux * s.Dx + uz * s.Dz < -1e-9) return 0.0;
        double best = 0.0;
        for (int q = 0; q < 3; q++)
        {
            double ax = s.Vx[q], az = s.Vz[q], ex = s.Vx[q + 1] - ax, ez = s.Vz[q + 1] - az;
            double den = ux * ez - uz * ex;
            if (Math.Abs(den) < 1e-12) continue;
            double wx = ax - s.Px, wz = az - s.Pz;
            double t = (wx * ez - wz * ex) / den, sp = (wx * uz - wz * ux) / den;
            if (sp < -1e-9 || sp > 1 + 1e-9 || t < 0) continue;
            if (t > best) best = t;
        }
        return best;
    }

    static void SegHit(double ax, double az, double bx, double bz, double cx, double cz, double dx, double dz, List<double> outX, List<double> outZ)
    {
        double ex = bx - ax, ez = bz - az, fx = dx - cx, fz = dz - cz, den = ex * fz - ez * fx;
        if (Math.Abs(den) < 1e-12) return;
        double wx = cx - ax, wz = cz - az, t = (wx * fz - wz * fx) / den, u = (wx * ez - wz * ex) / den;
        if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9) return;
        outX.Add(ax + ex * t); outZ.Add(az + ez * t);
    }

    static bool IsCorner(Strip s, V3 p)
    {
        foreach (V3 v in s.Corners) if (Math.Abs((float)v.X - (float)p.X) < 1e-5f && Math.Abs((float)v.Z - (float)p.Z) < 1e-5f) return true;
        return false;
    }

    static bool OnCut(Strip s, V3 p)
    {
        V3 a = s.Corners[0], b = s.Corners[3];
        double ex = b.X - a.X, ez = b.Z - a.Z, l2 = ex * ex + ez * ez;
        if (l2 < 1e-12) return false;
        double t = ((p.X - a.X) * ex + (p.Z - a.Z) * ez) / l2;
        if (t < -1e-4 || t > 1 + 1e-4) return false;
        double dx = p.X - (a.X + ex * t), dz = p.Z - (a.Z + ez * t);
        return dx * dx + dz * dz < 1e-6;
    }

    static V3 StarPoint(List<Strip> strips, Strip own, double x, double z, double centreY)
    {
        foreach (Strip s in strips)
            foreach (V3 v in s.Corners)
                if ((v.X - x) * (v.X - x) + (v.Z - z) * (v.Z - z) < 1e-6) return v;
        foreach (Strip s in strips) if (OnCut(s, new V3(x, 0, z))) { own = s; break; }
        if (own == null) return new V3(x, centreY, z);
        double a = ((x - own.Px) * own.Dx + (z - own.Pz) * own.Dz) / own.Len;
        if (a < 0) a = 0; else if (a > 1) a = 1;
        double axx = own.Px + (own.Cx - own.Px) * a, axz = own.Pz + (own.Cz - own.Pz) * a;
        double lat = Math.Abs((x - axx) * own.Nx + (z - axz) * own.Nz);
        double y = own.Y0 + (own.Y1 - own.Y0) * a;
        if (own.Sh > 0 && lat > own.Half) y -= Math.Min(1.0, (lat - own.Half) / own.Sh) * (LiftM - ShoulderYM);
        return new V3(x, y, z);
    }

    static double OnSlopedLeg(List<Strip> strips, Strip self, V3 p, double fallback, out bool matched)
    {
        foreach (Strip o in strips)
        {
            if (o == self || Math.Abs(o.Y1 - o.Y0) < 0.005) continue;
            double along = (p.X - o.Px) * o.Dx + (p.Z - o.Pz) * o.Dz, lat = (p.X - o.Px) * o.Nx + (p.Z - o.Pz) * o.Nz;
            if (along >= -1e-6 && along <= o.Len + 1e-6 && Math.Abs(lat) <= o.Half + 1e-6)
            {
                matched = true;
                return o.Y0 + (o.Y1 - o.Y0) * along / o.Len;
            }
        }
        matched = false;
        return fallback;
    }

    static StarPatchModel BuildStarPatch(string mapName, ulong ownerId, WG.RoadGraph graph, Geo[] geo, List<int>[] incident, int node, Chart srcChart, Chart dstChart)
    {
        WG.GNode gn = graph.Nodes[node];
        var strips = new List<Strip>();
        foreach (int ei in incident[node]) { Strip s = MakeStrip(graph, geo, node, ei); if (s != null) strips.Add(s); }
        if (strips.Count == 0) return null;

        double px = gn.P.X, pz = gn.P.Z;
        var bx = new List<double>(); var bz = new List<double>();
        foreach (Strip s in strips)
        {
            for (int q = 0; q < 4; q++) { bx.Add(s.Vx[q]); bz.Add(s.Vz[q]); }
            bx.Add(s.Cx + s.Nx * s.Half); bz.Add(s.Cz + s.Nz * s.Half);
            bx.Add(s.Cx - s.Nx * s.Half); bz.Add(s.Cz - s.Nz * s.Half);
        }
        for (int i = 0; i < strips.Count; i++)
            for (int j = i + 1; j < strips.Count; j++)
                for (int qi = 0; qi < 3; qi++)
                    for (int qj = 0; qj < 3; qj++)
                    {
                        Strip a = strips[i], b = strips[j];
                        SegHit(a.Vx[qi], a.Vz[qi], a.Vx[qi + 1], a.Vz[qi + 1], b.Vx[qj], b.Vz[qj], b.Vx[qj + 1], b.Vz[qj + 1], bx, bz);
                    }

        var ang = new List<double>();
        for (int i = 0; i < bx.Count; i++)
        {
            double dx = bx[i] - px, dz = bz[i] - pz;
            if (dx * dx + dz * dz < 1e-10) continue;
            ang.Add(Math.Atan2(dz, dx));
        }
        ang.Sort();
        var boundary = new List<V3>(); var owner = new List<Strip>();
        double last = double.NegativeInfinity;
        const double eps = 1e-7;
        double centreY = gn.Y + LiftM;

        foreach (double th in ang)
        {
            if (th - last < 1e-9) continue;
            last = th;
            double ux = Math.Cos(th), uz = Math.Sin(th);
            for (int side = -1; side <= 1; side += 2)
            {
                double vx = Math.Cos(th + side * eps), vz = Math.Sin(th + side * eps);
                double r = 0; Strip own = null;
                foreach (Strip s in strips)
                {
                    if (vx * s.Dx + vz * s.Dz < 0) continue;
                    double t = StripExit(s, ux, uz);
                    if (t > r) { r = t; own = s; }
                }
                V3 p = StarPoint(strips, own, px + ux * r, pz + uz * r, centreY);
                if (boundary.Count > 0 && SqrDistXZ(boundary[boundary.Count - 1], p) < 1e-10) continue;
                boundary.Add(p); owner.Add(own);
            }
        }
        if (boundary.Count > 1 && SqrDistXZ(boundary[0], boundary[boundary.Count - 1]) < 1e-10)
        {
            boundary.RemoveAt(boundary.Count - 1);
            owner.RemoveAt(owner.Count - 1);
        }

        for (int i = 0; i < boundary.Count && boundary.Count >= 3; i++)
        {
            if (owner[i] != null) continue;
            int ip = (i + boundary.Count - 1) % boundary.Count, inx = (i + 1) % boundary.Count;
            Strip sa = owner[ip], sb = owner[inx];
            if (sa == null || sb == null || sa == sb) continue;
            V3 pa = boundary[ip], pb = boundary[inx];
            double ex = -sa.Dx, ez = -sa.Dz, fx = -sb.Dx, fz = -sb.Dz, den = ex * fz - ez * fx;
            double cosGap = -(sa.Dx * sb.Dx + sa.Dz * sb.Dz);
            if (Math.Abs(den) > 1e-9 && cosGap >= 0.5)
            {
                double wx = pb.X - pa.X, wz = pb.Z - pa.Z, t = (wx * fz - wz * fx) / den;
                if (t >= 0 && t < 2 * Math.Max(sa.W, sb.W))
                {
                    boundary[i] = new V3(pa.X + ex * t, (pa.Y + pb.Y) * 0.5, pa.Z + ez * t);
                    owner[i] = sa;
                    continue;
                }
            }
            boundary.RemoveAt(i); owner.RemoveAt(i); i--;
        }

        for (int i = 0; i < boundary.Count && boundary.Count > 3; i++)
        {
            int ip = (i + boundary.Count - 1) % boundary.Count, inx = (i + 1) % boundary.Count;
            foreach (Strip s in strips)
            {
                if (IsCorner(s, boundary[i]) || !OnCut(s, boundary[i]) || !OnCut(s, boundary[ip]) || !OnCut(s, boundary[inx])) continue;
                boundary.RemoveAt(i); owner.RemoveAt(i); i--;
                break;
            }
        }

        var origBoundary = new List<V3>(boundary);
        for (int i = 0; i < boundary.Count; i++)
            foreach (Strip s in strips)
            {
                if (IsCorner(s, origBoundary[i]) || !OnCut(s, origBoundary[i])) continue;
                double cutDy = s.Len > 1e-6 ? (s.Y1 - s.Y0) / s.Len * CutOverlapM : 0.0;
                boundary[i] = new V3(boundary[i].X + s.Dx * CutOverlapM, boundary[i].Y + cutDy, boundary[i].Z + s.Dz * CutOverlapM);
                break;
            }

        if (boundary.Count < 3) return null;

        V3 ToDst(V3 p)
        {
            if (srcChart == null || dstChart == null) return p;
            Vec3 d = srcChart.ToDir(p.X, p.Z);
            dstChart.ToLocal(d, out double x, out double z);
            return new V3(x, p.Y, z);
        }

        var model = new StarPatchModel
        {
            MapName = mapName,
            OwnerId = ownerId,
            NodeId = node,
            MinX = double.PositiveInfinity,
            MaxX = double.NegativeInfinity,
            MinZ = double.PositiveInfinity,
            MaxZ = double.NegativeInfinity
        };
        foreach (var s in strips) model.IncidentEdges.Add(s.EdgeId);

        V3 centre = ToDst(new V3(px, centreY, pz));
        model.CentreX = centre.X; model.CentreY = centre.Y; model.CentreZ = centre.Z;

        void AddTri(V3 a, V3 b, V3 c, bool isRoadQuad)
        {
            double area = Math.Abs((b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X)) * 0.5;
            if (area < 1e-6) return;
            var t = new PatchTri(a, b, c, isRoadQuad);
            model.Tris.Add(t);
            model.MinX = Math.Min(model.MinX, t.MinX);
            model.MaxX = Math.Max(model.MaxX, t.MaxX);
            model.MinZ = Math.Min(model.MinZ, t.MinZ);
            model.MaxZ = Math.Max(model.MaxZ, t.MaxZ);
        }

        for (int i = 0; i < boundary.Count; i++)
        {
            V3 a = ToDst(boundary[i]), b = ToDst(boundary[(i + 1) % boundary.Count]);
            AddTri(centre, a, b, false);
        }

        foreach (Strip s in strips)
        {
            double y0 = s.Y0;
            var nr = new V3(s.Px - s.Nx * s.Half, y0, s.Pz - s.Nz * s.Half);
            var nl = new V3(s.Px + s.Nx * s.Half, y0, s.Pz + s.Nz * s.Half);
            nr.Y = OnSlopedLeg(strips, s, nr, y0, out bool mr);
            nl.Y = OnSlopedLeg(strips, s, nl, y0, out bool ml);
            V3 dnr = ToDst(nr), drr = ToDst(s.Corners[1]), drl = ToDst(s.Corners[2]), dnl = ToDst(nl);
            AddTri(dnr, drr, drl, true);
            AddTri(dnr, drl, dnl, true);

            // Check node-height vs edge-endpoint-height mismatch (StarPatch centre = gn.Y + Lift, while edge = e.H[atNode] + Lift)
            double dyEdgeNode = Math.Abs(centreY - s.Y0);
            if (dyEdgeNode > StepTolM)
            {
                var pDst = ToDst(new V3(s.Px, s.Y0, s.Pz));
                model.CutSteps.Add((s.EdgeId, dyEdgeNode, pDst.X, pDst.Z, $"StarPatch centreY={centreY:F3}m vs edge Y0={s.Y0:F3}m (signed={centreY - s.Y0:+0.000;-0.000;0.000}m)"));
            }
            else
            {
                // Flag only if node corners do not lie on s.Y0 (when unmatched) or diverged unexpectedly
                double dyNodeR = mr ? 0.0 : Math.Abs(nr.Y - s.Y0);
                double dyNodeL = ml ? 0.0 : Math.Abs(nl.Y - s.Y0);
                if (dyNodeR > StepTolM || dyNodeL > StepTolM)
                {
                    var pDst = ToDst(new V3(s.Px, s.Y0, s.Pz));
                    model.CutSteps.Add((s.EdgeId, Math.Max(dyNodeR, dyNodeL), pDst.X, pDst.Z, $"OnSlopedLeg node-corner vs leg Y0 ({nr.Y:F3}/{nl.Y:F3} vs {s.Y0:F3})"));
                }
            }
        }

        return model.Tris.Count > 0 ? model : null;
    }

    static void BuildGraphRibbonsAndPatches(
        string mapName, ulong ownerId, WG.RoadGraph g, Chart srcChart, Chart dstChart,
        HashSet<int> entNodes, List<RibbonSeg> segs, List<StarPatchModel> patches)
    {
        var deg = g.Degrees();
        var inc = g.Incident();
        var trim = new double[g.Nodes.Count];
        for (int n = 0; n < g.Nodes.Count; n++)
        {
            if (deg[n] < 3) continue;
            double half = 0;
            foreach (int ei in inc[n]) half = Math.Max(half, g.Edges[ei].WidthM * 0.5);
            trim[n] = half + 2.0;
        }

        var geo = new Geo[g.Edges.Count];
        foreach (var e in g.Edges)
        {
            if (e.Pts == null || e.Pts.Length < 2 || e.Span == "tunnel") continue;
            double ta = JunctionTrim(g, deg, inc, e.A, e.Id, trim[e.A]);
            double tb = JunctionTrim(g, deg, inc, e.B, e.Id, trim[e.B]);
            geo[e.Id] = MakeGeo(e, ta, tb);
        }

        // MitreDegree2
        foreach (var node in g.Nodes)
        {
            if (deg[node.Id] != 2) continue;
            var list = inc[node.Id];
            if (list.Count != 2 || list[0] == list[1]) continue;
            Geo g1 = geo[list[0]], g2 = geo[list[1]];
            if (g1 == null || g2 == null) continue;
            int e1 = g.Edges[list[0]].A == node.Id ? 0 : 1, e2 = g.Edges[list[1]].A == node.Id ? 0 : 1;
            int k1 = e1 == 0 ? 0 : g1.N - 1, k2 = e2 == 0 ? 0 : g2.N - 1;
            AwayDir(g1, e1, out double d1x, out double d1z);
            AwayDir(g2, e2, out double d2x, out double d2z);
            double mx = d2x - d1x, mz = d2z - d1z, ml = Math.Sqrt(mx * mx + mz * mz);
            if (ml < 1e-9) continue;
            mx /= ml; mz /= ml;
            double nx = -mz, nz = mx;
            double c1 = nx * g1.Nx[k1] + nz * g1.Nz[k1], c2 = nx * g2.Nx[k2] + nz * g2.Nz[k2];
            if (Math.Abs(c1) < 0.5 || Math.Abs(c2) < 0.5) continue;
            g1.Nx[k1] = Math.Sign(c1) * nx / Math.Abs(c1); g1.Nz[k1] = Math.Sign(c1) * nz / Math.Abs(c1);
            g2.Nx[k2] = Math.Sign(c2) * nx / Math.Abs(c2); g2.Nz[k2] = Math.Sign(c2) * nz / Math.Abs(c2);
        }

        foreach (var e in g.Edges)
        {
            var ge = geo[e.Id];
            if (ge == null) continue;
            double hw = e.WidthM * 0.5 + (e.Span == "bridge" ? 0.0 : ShoulderM);
            for (int k = 0; k + 1 < ge.N; k++)
            {
                Vec3 da = srcChart != null ? srcChart.ToDir(ge.X[k], ge.Z[k]) : default;
                Vec3 db = srcChart != null ? srcChart.ToDir(ge.X[k + 1], ge.Z[k + 1]) : default;
                double ax, az, bx, bz;
                if (srcChart != null && dstChart != null)
                {
                    dstChart.ToLocal(da, out ax, out az);
                    dstChart.ToLocal(db, out bx, out bz);
                }
                else
                {
                    ax = ge.X[k]; az = ge.Z[k];
                    bx = ge.X[k + 1]; bz = ge.Z[k + 1];
                }
                double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
                if (len < 1e-4) continue;
                double tx = dx / len, tz = dz / len;
                segs.Add(new RibbonSeg
                {
                    MapName = mapName,
                    MapKind = 0,
                    OwnerId = ownerId,
                    ConnA = (ownerId << 16) | (uint)e.A,
                    ConnB = (ownerId << 16) | (uint)e.B,
                    NodeA = e.A,
                    NodeB = e.B,
                    EdgeId = e.Id,
                    SampleIdx = k,
                    Class = e.Class,
                    Span = e.Span,
                    Layer = e.Layer,
                    Ax = ax,
                    Az = az,
                    Ay = ge.Y[k],
                    Bx = bx,
                    Bz = bz,
                    By = ge.Y[k + 1],
                    Tx = tx,
                    Tz = tz,
                    Nx = -tz,
                    Nz = tx,
                    Len = len,
                    HalfTotal = hw,
                    IsEntranceStart = k == 0 && entNodes != null && entNodes.Contains(e.A),
                    IsEntranceEnd = k == ge.N - 2 && entNodes != null && entNodes.Contains(e.B),
                    EntranceDirA = da,
                    EntranceDirB = db
                });
            }
        }

        foreach (var n in g.Nodes)
        {
            if (deg[n.Id] < 3) continue;
            var sp = BuildStarPatch(mapName, ownerId, g, geo, inc, n.Id, srcChart, dstChart);
            if (sp != null) patches.Add(sp);
        }
    }

    static int ScanPlanetSite(string name, Vec3 dir, ulong seed)
    {
        var reg = CubeSphere.RegionOf(dir.Normalized(), SectorId.RegionLevel);
        var sec = SectorId.At(dir.Normalized());
        Console.WriteLine($"\n>>> Site {name}: dir=({dir.X:F6},{dir.Y:F6},{dir.Z:F6}) region={reg} sector={sec}");
        return ScanPlanetRegion(reg, seed, name, dir.Normalized());
    }

    static int ScanPlanetRegion(RegionId reg, ulong seed, string label, Vec3? focusDir = null)
    {
        var w = new AnchorWorld(seed) { KeepGraphs = true, KeepRoadGraphs = true, WorldByteCap = 0 };
        w.Prepare(reg);
        var ch = new Chart(focusDir ?? CubeSphere.RegionCentre(reg));

        var settlements = w.SettlementsNear(reg);
        var links = w.LinksNear(reg);
        var segs = new List<RibbonSeg>();
        var patches = new List<StarPatchModel>();

        foreach (var s in settlements)
        {
            var sw = w.World(s);
            if (!sw.Ok || sw.Roads == null) continue;
            var g = sw.Roads;
            var entNodes = new HashSet<int>();
            foreach (var en in sw.Ents)
            {
                var nd = g.Nodes.OrderBy(n => WG.V2.Dist(n.P, en.Point)).FirstOrDefault();
                if (nd != null && WG.V2.Dist(nd.P, en.Point) < 1.0) entNodes.Add(nd.Id);
            }
            BuildGraphRibbonsAndPatches($"settlement {s.Id} ({s.Class} {s.Cell})", s.Id, g, sw.Chart, ch, entNodes, segs, patches);
        }

        foreach (var l in links)
        {
            var rl = w.Route(l);
            if (rl == null) continue;
            var c = rl.C;
            int totalStations = c.X.Length;
            Vec3 endDirA = c.Chart.ToDir(c.X[0], c.Z[0]);
            Vec3 endDirB = c.Chart.ToDir(c.X[totalStations - 1], c.Z[totalStations - 1]);
            for (int segIdx = 0; segIdx < rl.SegmentCount; segIdx++)
            {
                var seg = rl.Seg(segIdx);
                int i0 = c.Joints[segIdx], i1 = c.Joints[segIdx + 1];
                for (int i = i0; i < i1; i++)
                {
                    Vec3 da = c.Chart.ToDir(c.X[i], c.Z[i]);
                    Vec3 db = c.Chart.ToDir(c.X[i + 1], c.Z[i + 1]);
                    ch.ToLocal(da, out double ax, out double az);
                    ch.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-4) continue;
                    double tx = dx / len, tz = dz / len;
                    bool isBr = seg.IsBridgeStation(i - seg.I0);
                    segs.Add(new RibbonSeg
                    {
                        MapName = $"corridor {l.Key:X16} ({l.RoadClass} {l.A.Cell}->{l.B.Cell}) #{segIdx}",
                        MapKind = 1,
                        OwnerId = l.Key,
                        ConnA = l.A.Id,
                        ConnB = l.B.Id,
                        EdgeId = segIdx,
                        SampleIdx = i,
                        Class = l.RoadClass,
                        Span = isBr ? "bridge" : "ground",
                        Layer = isBr ? 1 : 0,
                        Ax = ax,
                        Az = az,
                        Ay = seg.Y[i - seg.I0] + LiftM,
                        Bx = bx,
                        Bz = bz,
                        By = seg.Y[i + 1 - seg.I0] + LiftM,
                        Tx = tx,
                        Tz = tz,
                        Nx = -tz,
                        Nz = tx,
                        Len = len,
                        HalfTotal = rl.HalfWidthM + (isBr ? 0.0 : ShoulderM),
                        IsEntranceStart = i < 3,
                        IsEntranceEnd = i >= totalStations - 4,
                        EntranceDirA = endDirA,
                        EntranceDirB = endDirB
                    });
                }
            }
        }

        const double Cell = 40.0;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            double pad = s.HalfTotal + 2.0;
            int x0 = (int)Math.Floor((Math.Min(s.Ax, s.Bx) - pad) / Cell);
            int x1 = (int)Math.Floor((Math.Max(s.Ax, s.Bx) + pad) / Cell);
            int z0 = (int)Math.Floor((Math.Min(s.Az, s.Bz) - pad) / Cell);
            int z1 = (int)Math.Floor((Math.Max(s.Az, s.Bz) + pad) / Cell);
            for (int cz = z0; cz <= z1; cz++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    if (!grid.TryGetValue((cx, cz), out var list)) grid[(cx, cz)] = list = new List<int>();
                    list.Add(i);
                }
        }

        var findings = new Dictionary<(string kind, ulong oA, ulong oB, int eA, int eB),
            (string kind, double area, double maxDy, double minDy, double signedDy, double x, double z, string descA, string descB, bool clCross)>();

        void RecordFinding(string kind, ulong oA, ulong oB, int eA, int eB, double area, double maxDy, double minDy, double signedDy, double x, double z, string descA, string descB, bool clCross)
        {
            var key = (kind, Math.Min(oA, oB), Math.Max(oA, oB), eA, eB);
            if (!findings.TryGetValue(key, out var prev) || maxDy > prev.maxDy || (clCross && !prev.clCross))
            {
                findings[key] = (kind, area, maxDy, minDy, signedDy, x, z, descA, descB, clCross || prev.clCross);
            }
        }

        // 1. Ribbon-vs-Ribbon (including < 35 m entrance zones!)
        for (int i = 0; i < segs.Count; i++)
        {
            var a = segs[i];
            int cx0 = (int)Math.Floor((Math.Min(a.Ax, a.Bx) - a.HalfTotal) / Cell);
            int cx1 = (int)Math.Floor((Math.Max(a.Ax, a.Bx) + a.HalfTotal) / Cell);
            int cz0 = (int)Math.Floor((Math.Min(a.Az, a.Bz) - a.HalfTotal) / Cell);
            int cz1 = (int)Math.Floor((Math.Max(a.Az, a.Bz) + a.HalfTotal) / Cell);
            a.GetQuad(out var qa);

            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!grid.TryGetValue((cx, cz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (j <= i) continue;
                        var b = segs[j];
                        if (a.OwnerId == b.OwnerId)
                        {
                            if (a.MapKind == 1) continue;
                            if (a.ConnA == b.ConnA || a.ConnA == b.ConnB || a.ConnB == b.ConnA || a.ConnB == b.ConnB) continue;
                        }

                        bool isEntranceZone = false;
                        if (a.MapKind != b.MapKind)
                        {
                            var corr = a.MapKind == 1 ? a : b;
                            var st = a.MapKind == 0 ? a : b;
                            if (corr.ConnA == st.OwnerId && SettlementField.Gc(corr.EntranceDirA, st.EntranceDirA) < 35.0) isEntranceZone = true;
                            if (corr.ConnB == st.OwnerId && SettlementField.Gc(corr.EntranceDirB, st.EntranceDirA) < 35.0) isEntranceZone = true;
                        }

                        b.GetQuad(out var qb);
                        var poly = ClipQuads(qa, qb);
                        double area = PolyArea(poly, out double px, out double pz);
                        if (area < 0.25) continue;

                        bool clCross = WG.Geo.SegCross(new WG.V2(a.Ax, a.Az), new WG.V2(a.Bx, a.Bz), new WG.V2(b.Ax, b.Az), new WG.V2(b.Bx, b.Bz), out _, out _, true);
                        double maxDy = 0, minDy = double.MaxValue;
                        foreach (var pt in poly)
                        {
                            double dy = Math.Abs(a.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z));
                            if (dy > maxDy) maxDy = dy;
                            if (dy < minDy) minDy = dy;
                        }
                        double ya = a.HeightAt(px, pz), yb = b.HeightAt(px, pz);
                        double cDy = Math.Abs(ya - yb);
                        maxDy = Math.Max(maxDy, cDy);

                        if ((a.Span == "bridge" || b.Span == "bridge") && minDy >= 4.95) continue;
                        if (isEntranceZone && maxDy <= StepTolM) continue;

                        string kind = isEntranceZone ? "ENTRANCE-OVERLAP" : "QUAD-OVERLAP";
                        RecordFinding(kind, a.OwnerId, b.OwnerId,
                            a.MapKind == 0 ? a.EdgeId : -1, b.MapKind == 0 ? b.EdgeId : -1,
                            area, maxDy, minDy, ya - yb, px, pz,
                            $"{a.MapName} edge={a.EdgeId} sample={a.SampleIdx} ({a.Class}, y={ya:F2}m)",
                            $"{b.MapName} edge={b.EdgeId} sample={b.SampleIdx} ({b.Class}, y={yb:F2}m)",
                            clCross);
                    }
                }
        }

        // 2. StarPatch cut-line steps & StarPatch-vs-Ribbon overlaps
        foreach (var sp in patches)
        {
            foreach (var cs in sp.CutSteps)
            {
                RecordFinding("STARPATCH-CUT-STEP", sp.OwnerId, sp.OwnerId, sp.NodeId, cs.edgeId,
                    0.0, cs.dy, cs.dy, cs.dy, cs.x, cs.z,
                    $"{sp.MapName} StarPatch node={sp.NodeId} (y={sp.CentreY:F2}m)",
                    $"edge={cs.edgeId} {cs.desc}", false);
            }

            int cx0 = (int)Math.Floor(sp.MinX / Cell);
            int cx1 = (int)Math.Floor(sp.MaxX / Cell);
            int cz0 = (int)Math.Floor(sp.MinZ / Cell);
            int cz1 = (int)Math.Floor(sp.MaxZ / Cell);
            var seenSegs = new HashSet<int>();

            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!grid.TryGetValue((cx, cz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (!seenSegs.Add(j)) continue;
                        var b = segs[j];
                        if (Math.Max(b.Ax, b.Bx) + b.HalfTotal < sp.MinX || Math.Min(b.Ax, b.Bx) - b.HalfTotal > sp.MaxX) continue;
                        if (Math.Max(b.Az, b.Bz) + b.HalfTotal < sp.MinZ || Math.Min(b.Az, b.Bz) - b.HalfTotal > sp.MaxZ) continue;

                        bool isIncident = b.MapKind == 0 && b.OwnerId == sp.OwnerId && sp.IncidentEdges.Contains(b.EdgeId);
                        b.GetQuad(out var qb);

                        foreach (var tri in sp.Tris)
                        {
                            if (tri.MaxX < Math.Min(b.Ax, b.Bx) - b.HalfTotal || tri.MinX > Math.Max(b.Ax, b.Bx) + b.HalfTotal) continue;
                            if (tri.MaxZ < Math.Min(b.Az, b.Bz) - b.HalfTotal || tri.MinZ > Math.Max(b.Az, b.Bz) + b.HalfTotal) continue;

                            var poly = ClipConvexPolys(qb, tri.ToPoly());
                            double area = PolyArea(poly, out double px, out double pz);
                            if (area < 0.10) continue;

                            double maxDy = 0, minDy = double.MaxValue, maxPosDy = double.NegativeInfinity;
                            foreach (var pt in poly)
                            {
                                double sdy = tri.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z);
                                double dy = Math.Abs(sdy);
                                if (dy > maxDy) maxDy = dy;
                                if (dy < minDy) minDy = dy;
                                if (sdy > maxPosDy) maxPosDy = sdy;
                            }
                            double py = tri.HeightAt(px, pz), ry = b.HeightAt(px, pz);
                            maxDy = Math.Max(maxDy, Math.Abs(py - ry));
                            maxPosDy = Math.Max(maxPosDy, py - ry);

                            if (b.Span == "bridge" && minDy >= 4.95) continue;
                            // Buried incident fan triangles sit below the incident road/shoulder slab (WorldGenSectorSource.cs:641);
                            // flag incident fan overlaps when they protrude above the incident ribbon (> StepTolM), and always flag roadQuad > StepTolM.
                            if (isIncident && !tri.IsRoadQuad)
                            {
                                if (maxPosDy <= StepTolM) continue;
                            }
                            else if (maxDy <= StepTolM) continue;

                            bool isEnt = b.MapKind == 1 && (b.ConnA == sp.OwnerId || b.ConnB == sp.OwnerId) &&
                                ((b.ConnA == sp.OwnerId && SettlementField.Gc(b.EntranceDirA, ch.ToDir(sp.CentreX, sp.CentreZ)) < 100.0) ||
                                 (b.ConnB == sp.OwnerId && SettlementField.Gc(b.EntranceDirB, ch.ToDir(sp.CentreX, sp.CentreZ)) < 100.0));

                            string kind = isIncident ? "STARPATCH-INCIDENT-STEP" : (isEnt ? "ENTRANCE-STARPATCH-STEP" : "STARPATCH-OVERLAP");
                            RecordFinding(kind, sp.OwnerId, b.OwnerId, sp.NodeId, b.EdgeId,
                                area, maxDy, minDy, py - ry, px, pz,
                                $"{sp.MapName} StarPatch node={sp.NodeId} ({(tri.IsRoadQuad ? "roadQuad" : "fan")}, slabY={py:F2}m, skirtBottom={py - SlabThickM:F2}m)",
                                $"{b.MapName} edge={b.EdgeId} sample={b.SampleIdx} ({b.Class}, y={ry:F2}m)",
                                false);
                        }
                    }
                }
        }

        // 2b. Entrance endpoint join check (corridor end vs settlement entrance node/edge within 35 m)
        var settlementById = new Dictionary<ulong, (Settlement s, SettlementWorld sw)>();
        foreach (var s in settlements)
        {
            var sw = w.World(s);
            if (sw.Ok && sw.Roads != null) settlementById[s.Id] = (s, sw);
        }
        foreach (var l in links)
        {
            var rl = w.Route(l);
            if (rl == null || rl.SegmentCount == 0) continue;
            var c = rl.C;
            void CheckEnd(ulong sid, double cx, double cz, double cy)
            {
                if (!settlementById.TryGetValue(sid, out var entry)) return;
                Vec3 endDir = c.Chart.ToDir(cx, cz);
                entry.sw.Chart.ToLocal(endDir, out double sx, out double sz);
                var g = entry.sw.Roads;
                WG.GNode bestNode = null;
                double bestD = double.MaxValue;
                foreach (var n in g.Nodes)
                {
                    double d = Math.Sqrt((n.P.X - sx) * (n.P.X - sx) + (n.P.Z - sz) * (n.P.Z - sz));
                    if (d < bestD) { bestD = d; bestNode = n; }
                }
                if (bestNode != null && bestD < 35.0)
                {
                    double dy = Math.Abs(cy - bestNode.Y);
                    if (dy > StepTolM)
                    {
                        ch.ToLocal(endDir, out double lx, out double lz);
                        RecordFinding("ENTRANCE-ENDPOINT-STEP", l.Key, sid, bestNode.Id, -1,
                            0.0, dy, dy, cy - bestNode.Y, lx, lz,
                            $"corridor {l.Key:X16} ({l.RoadClass}) endY={cy + LiftM:F2}m (distToNode={bestD:F2}m)",
                            $"settlement {sid} ({entry.s.Class}) node={bestNode.Id} nodeY={bestNode.Y + LiftM:F2}m",
                            false);
                    }
                }
            }
            var seg0 = rl.Seg(0);
            CheckEnd(l.A.Id, c.X[0], c.Z[0], seg0.Y[0]);
            var segLast = rl.Seg(rl.SegmentCount - 1);
            CheckEnd(l.B.Id, c.X[c.X.Length - 1], c.Z[c.Z.Length - 1], segLast.Y[segLast.Y.Length - 1]);
        }

        // 3. StarPatch-vs-StarPatch overlaps
        for (int i = 0; i < patches.Count; i++)
        {
            var pa = patches[i];
            for (int j = i + 1; j < patches.Count; j++)
            {
                var pb = patches[j];
                if (pa.MaxX < pb.MinX || pb.MaxX < pa.MinX || pa.MaxZ < pb.MinZ || pb.MaxZ < pa.MinZ) continue;
                foreach (var ta in pa.Tris)
                {
                    var qa = ta.ToPoly();
                    foreach (var tb in pb.Tris)
                    {
                        if (ta.MaxX < tb.MinX || tb.MaxX < ta.MinX || ta.MaxZ < tb.MinZ || tb.MaxZ < ta.MinZ) continue;
                        var poly = ClipConvexPolys(qa, tb.ToPoly());
                        double area = PolyArea(poly, out double px, out double pz);
                        if (area < 0.10) continue;
                        double ya = ta.HeightAt(px, pz), yb = tb.HeightAt(px, pz);
                        double maxDy = Math.Abs(ya - yb), minDy = maxDy;
                        foreach (var pt in poly)
                        {
                            double dy = Math.Abs(ta.HeightAt(pt.x, pt.z) - tb.HeightAt(pt.x, pt.z));
                            if (dy > maxDy) maxDy = dy;
                            if (dy < minDy) minDy = dy;
                        }
                        if (maxDy <= StepTolM) continue;
                        RecordFinding("STARPATCH-VS-STARPATCH", pa.OwnerId, pb.OwnerId, pa.NodeId, pb.NodeId,
                            area, maxDy, minDy, ya - yb, px, pz,
                            $"{pa.MapName} StarPatch node={pa.NodeId} (y={ya:F2}m)",
                            $"{pb.MapName} StarPatch node={pb.NodeId} (y={yb:F2}m)",
                            false);
                    }
                }
            }
        }

        Console.WriteLine($"[{label}] Overlaps & junction/entrance defects found: {findings.Count}");
        foreach (var kv in findings.OrderBy(x => Math.Sqrt(x.Value.x * x.Value.x + x.Value.z * x.Value.z)))
        {
            var v = kv.Value;
            double dFocus = Math.Sqrt(v.x * v.x + v.z * v.z);
            Vec3 pDir = ch.ToDir(v.x, v.z);
            var secId = SectorId.At(pDir);
            Console.WriteLine($"  {v.kind} dist={dFocus:F0}m at ({v.x:F1},{v.z:F1}) sector={secId} (region {secId.Region}) area={v.area:F2}m2 dy=[{v.minDy:F3}..{v.maxDy:F3}m] signedDy={v.signedDy:+0.000;-0.000;0.000}m clCross={v.clCross}:");
            Console.WriteLine($"    A: {v.descA}");
            Console.WriteLine($"    B: {v.descB}");
        }
        return findings.Count;
    }

    public static int CheckRegionOverlaps(RegionId reg, ulong seed, out int bridgeCount, out double minBridgeClear, out string firstFinding)
    {
        bridgeCount = 0; minBridgeClear = double.PositiveInfinity; firstFinding = "";
        var w = new AnchorWorld(seed) { KeepGraphs = true, KeepRoadGraphs = true, WorldByteCap = 0 };
        w.Prepare(reg);
        var ch = new Chart(CubeSphere.RegionCentre(reg));
        var segs = new List<RibbonSeg>();

        foreach (var s in w.SettlementsNear(reg))
        {
            var sw = w.World(s);
            if (!sw.Ok || sw.Roads == null) continue;
            var g = sw.Roads; var deg = g.Degrees(); var inc = g.Incident(); var trim = new double[g.Nodes.Count];
            for (int n = 0; n < g.Nodes.Count; n++) { if (deg[n] < 3) continue; double half = 0; foreach (int ei in inc[n]) half = Math.Max(half, g.Edges[ei].WidthM * 0.5); trim[n] = half + 2.0; }
            foreach (var e in g.Edges)
            {
                if (e.Pts == null || e.Pts.Length < 2 || e.Span == "tunnel") continue;
                double hw = e.WidthM * 0.5 + (e.Span == "bridge" ? 0.0 : ShoulderM);
                var sArr = new double[e.Pts.Length]; for (int i = 1; i < e.Pts.Length; i++) sArr[i] = sArr[i - 1] + WG.V2.Dist(e.Pts[i], e.Pts[i - 1]);
                double totalLen = sArr[sArr.Length - 1], ta = trim[e.A], tb = trim[e.B];
                for (int k = 0; k + 1 < e.Pts.Length; k++)
                {
                    double midS = 0.5 * (sArr[k] + sArr[k + 1]); if (midS < ta || midS > totalLen - tb) continue;
                    Vec3 da = sw.Chart.ToDir(e.Pts[k].X, e.Pts[k].Z), db = sw.Chart.ToDir(e.Pts[k + 1].X, e.Pts[k + 1].Z);
                    ch.ToLocal(da, out double ax, out double az); ch.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz); if (len < 1e-4) continue;
                    segs.Add(new RibbonSeg { MapName = $"settlement {s.Id}", MapKind = 0, OwnerId = s.Id, ConnA = (s.Id << 16) | (uint)e.A, ConnB = (s.Id << 16) | (uint)e.B, EdgeId = e.Id, SampleIdx = k, Class = e.Class, Span = e.Span, Layer = e.Layer, Ax = ax, Az = az, Ay = e.H[k], Bx = bx, Bz = bz, By = e.H[k + 1], Tx = dx / len, Tz = dz / len, Nx = -dz / len, Nz = dx / len, Len = len, HalfTotal = hw, EntranceDirA = da, EntranceDirB = db });
                }
            }
        }
        foreach (var l in w.LinksNear(reg))
        {
            var rl = w.Route(l); if (rl == null) continue;
            var c = rl.C; int totalStations = c.X.Length;
            Vec3 endDirA = c.Chart.ToDir(c.X[0], c.Z[0]), endDirB = c.Chart.ToDir(c.X[totalStations - 1], c.Z[totalStations - 1]);
            for (int segIdx = 0; segIdx < rl.SegmentCount; segIdx++)
            {
                var seg = rl.Seg(segIdx);
                if (seg.Bridges != null) bridgeCount += seg.Bridges.Count;
                for (int i = c.Joints[segIdx]; i < c.Joints[segIdx + 1]; i++)
                {
                    Vec3 da = c.Chart.ToDir(c.X[i], c.Z[i]), db = c.Chart.ToDir(c.X[i + 1], c.Z[i + 1]);
                    ch.ToLocal(da, out double ax, out double az); ch.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz); if (len < 1e-4) continue;
                    bool isBr = seg.IsBridgeStation(i - seg.I0);
                    segs.Add(new RibbonSeg { MapName = $"corridor {l.Key:X16} #{segIdx}", MapKind = 1, OwnerId = l.Key, ConnA = l.A.Id, ConnB = l.B.Id, EdgeId = segIdx, SampleIdx = i, Class = l.RoadClass, Span = isBr ? "bridge" : "ground", Layer = isBr ? 1 : 0, Ax = ax, Az = az, Ay = seg.Y[i - seg.I0], Bx = bx, Bz = bz, By = seg.Y[i + 1 - seg.I0], Tx = dx / len, Tz = dz / len, Nx = -dz / len, Nz = dx / len, Len = len, HalfTotal = rl.HalfWidthM + (isBr ? 0.0 : ShoulderM), EntranceDirA = endDirA, EntranceDirB = endDirB });
                }
            }
        }

        const double Cell = 40.0;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i]; double pad = s.HalfTotal + 2.0;
            int x0 = (int)Math.Floor((Math.Min(s.Ax, s.Bx) - pad) / Cell), x1 = (int)Math.Floor((Math.Max(s.Ax, s.Bx) + pad) / Cell);
            int z0 = (int)Math.Floor((Math.Min(s.Az, s.Bz) - pad) / Cell), z1 = (int)Math.Floor((Math.Max(s.Az, s.Bz) + pad) / Cell);
            for (int cz = z0; cz <= z1; cz++) for (int cx = x0; cx <= x1; cx++) { if (!grid.TryGetValue((cx, cz), out var list)) grid[(cx, cz)] = list = new List<int>(); list.Add(i); }
        }
        int bad = 0;
        for (int i = 0; i < segs.Count; i++)
        {
            var a = segs[i];
            int cx0 = (int)Math.Floor((Math.Min(a.Ax, a.Bx) - a.HalfTotal) / Cell), cx1 = (int)Math.Floor((Math.Max(a.Ax, a.Bx) + a.HalfTotal) / Cell);
            int cz0 = (int)Math.Floor((Math.Min(a.Az, a.Bz) - a.HalfTotal) / Cell), cz1 = (int)Math.Floor((Math.Max(a.Az, a.Bz) + a.HalfTotal) / Cell);
            a.GetQuad(out var qa);
            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!grid.TryGetValue((cx, cz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (j <= i) continue;
                        var b = segs[j];
                        if (a.OwnerId == b.OwnerId) { if (a.MapKind == 1) continue; if (a.ConnA == b.ConnA || a.ConnA == b.ConnB || a.ConnB == b.ConnA || a.ConnB == b.ConnB) continue; }
                        if (a.MapKind != b.MapKind)
                        {
                            var corr = a.MapKind == 1 ? a : b; var st = a.MapKind == 0 ? a : b;
                            if (corr.ConnA == st.OwnerId && SettlementField.Gc(corr.EntranceDirA, st.EntranceDirA) < 35.0) continue;
                            if (corr.ConnB == st.OwnerId && SettlementField.Gc(corr.EntranceDirB, st.EntranceDirA) < 35.0) continue;
                        }
                        b.GetQuad(out var qb);
                        var poly = ClipQuads(qa, qb);
                        double area = PolyArea(poly, out double px, out double pz);
                        if (area < 0.25) continue;
                        double minDy = double.MaxValue;
                        foreach (var pt in poly) { double dy = Math.Abs(a.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z)); if (dy < minDy) minDy = dy; }
                        if ((a.Span == "bridge" || b.Span == "bridge") && minDy >= 4.95) { minBridgeClear = Math.Min(minBridgeClear, minDy); continue; }
                        bad++;
                        if (firstFinding.Length == 0) firstFinding = $"{a.MapName} vs {b.MapName} dy={minDy:F2}m area={area:F1}m2";
                    }
                }
        }
        return bad;
    }

    static int ScanWorldGen()
    {
        string[] specs = { "tools/worldgen/specs/default-10km.json", "tools/worldgen/specs/terrain-10km.json" };
        var ruleSets = new List<(string name, WG.WorldRules rules)> { ("synthetic", WG.WorldRules.Synthetic()) };
        if (File.Exists("artifacts/worldgen/world-rules.json"))
            ruleSets.Add(("ustinad", WG.WorldRules.FromJson(File.ReadAllText("artifacts/worldgen/world-rules.json"), "ustinad")));
        if (File.Exists("artifacts/worldgen/world-rules-global-tuned.json"))
            ruleSets.Add(("global-tuned", WG.WorldRules.FromJson(File.ReadAllText("artifacts/worldgen/world-rules-global-tuned.json"), "global-tuned")));

        int totalIssues = 0;
        foreach (var (rname, rules) in ruleSets)
        {
            foreach (var spPath in specs)
            {
                if (!File.Exists(spPath)) continue;
                string spName = Path.GetFileNameWithoutExtension(spPath);
                int badSeeds = 0, totalNonShared = 0, totalSharedFork = 0, totalPatchIssues = 0;
                for (int seed = 1; seed <= 20; seed++)
                {
                    var ws = WG.WorldSpec.FromJson(File.ReadAllText(spPath));
                    ws.Seed = seed;
                    var res = WG.Generator.Run(ws, rules);
                    var vf = WG.Validators.FootprintOverlaps(res.Graph, rules);
                    int ns = ScanWorldGenGraphQuads(res.Graph, rules, out int sf, out int spIssues, out string detail);
                    if (ns > 0 || vf.Count > 0 || spIssues > 0)
                    {
                        badSeeds++;
                        totalNonShared += ns;
                        totalSharedFork += vf.Count;
                        totalPatchIssues += spIssues;
                        Console.WriteLine($"  [{rname} / {spName} / seed {seed}] nonSharedQuadOverlaps={ns}, starPatchIssues={spIssues}, validatorFindings={vf.Count}: {(vf.Count > 0 ? vf[0] : detail)}");
                    }
                }
                totalIssues += totalNonShared + totalSharedFork + totalPatchIssues;
                Console.WriteLine($"SUMMARY [{rname} / {spName}]: seedsWithIssues={badSeeds}/20, nonSharedQuadOverlaps={totalNonShared}, starPatchIssues={totalPatchIssues}, validatorFindings={totalSharedFork}");
            }
        }
        return totalIssues;
    }

    static int ScanWorldGenGraphQuads(WG.RoadGraph g, WG.WorldRules rules, out int sharedForkSteps, out int starPatchIssues, out string firstDetail)
    {
        sharedForkSteps = 0;
        starPatchIssues = 0;
        firstDetail = "";
        int nonShared = 0;
        var deg = g.Degrees();

        var segs = new List<RibbonSeg>();
        var patches = new List<StarPatchModel>();
        BuildGraphRibbonsAndPatches("worldgen", 0, g, null, null, null, segs, patches);

        const double Cell = 40.0;
        var grid = new Dictionary<long, List<int>>();
        long CellKey(int cx, int cz) => ((long)cx << 32) | (uint)cz;
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            double pad = s.HalfTotal + 2.0;
            int x0 = (int)Math.Floor((Math.Min(s.Ax, s.Bx) - pad) / Cell), x1 = (int)Math.Floor((Math.Max(s.Ax, s.Bx) + pad) / Cell);
            int z0 = (int)Math.Floor((Math.Min(s.Az, s.Bz) - pad) / Cell), z1 = (int)Math.Floor((Math.Max(s.Az, s.Bz) + pad) / Cell);
            for (int cz = z0; cz <= z1; cz++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    long key = CellKey(cx, cz);
                    if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
                    list.Add(i);
                }
        }

        var reported = new HashSet<(int, int)>();
        for (int i = 0; i < segs.Count; i++)
        {
            var a = segs[i];
            a.GetQuad(out var qa);
            int cx0 = (int)Math.Floor((Math.Min(a.Ax, a.Bx) - a.HalfTotal) / Cell), cx1 = (int)Math.Floor((Math.Max(a.Ax, a.Bx) + a.HalfTotal) / Cell);
            int cz0 = (int)Math.Floor((Math.Min(a.Az, a.Bz) - a.HalfTotal) / Cell), cz1 = (int)Math.Floor((Math.Max(a.Az, a.Bz) + a.HalfTotal) / Cell);
            var seenJ = new HashSet<int>();
            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!grid.TryGetValue(CellKey(cx, cz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (j <= i || !seenJ.Add(j)) continue;
                        var b = segs[j];
                        if (a.EdgeId == b.EdgeId) continue;
                        double reach = a.HalfTotal + b.HalfTotal;
                        if (Math.Max(a.Ax, a.Bx) + reach < Math.Min(b.Ax, b.Bx) || Math.Max(b.Ax, b.Bx) + reach < Math.Min(a.Ax, a.Bx)) continue;
                        if (Math.Max(a.Az, a.Bz) + reach < Math.Min(b.Az, b.Bz) || Math.Max(b.Az, b.Bz) + reach < Math.Min(a.Az, a.Bz)) continue;

                        bool sharesNode = a.ConnA == b.ConnA || a.ConnA == b.ConnB || a.ConnB == b.ConnA || a.ConnB == b.ConnB;
                        if (sharesNode)
                        {
                            int sharedN = (a.ConnA == b.ConnA || a.ConnA == b.ConnB) ? (int)a.ConnA : (int)a.ConnB;
                            if (deg[sharedN] == 2)
                            {
                                bool aAtEnd = (a.ConnA == (ulong)sharedN && a.SampleIdx == 0) || (a.ConnB == (ulong)sharedN && a.SampleIdx == g.Edges[a.EdgeId].Pts.Length - 2);
                                bool bAtEnd = (b.ConnA == (ulong)sharedN && b.SampleIdx == 0) || (b.ConnB == (ulong)sharedN && b.SampleIdx == g.Edges[b.EdgeId].Pts.Length - 2);
                                if (aAtEnd && bAtEnd) continue;
                            }
                        }

                        b.GetQuad(out var qb);
                        var poly = ClipQuads(qa, qb);
                        double area = PolyArea(poly, out double px, out double pz);
                        if (area < 0.25) continue;

                        double maxDy = 0, minDy = double.MaxValue;
                        foreach (var pt in poly)
                        {
                            double dy = Math.Abs(a.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z));
                            if (dy > maxDy) maxDy = dy;
                            if (dy < minDy) minDy = dy;
                        }

                        if ((a.Span == "bridge" || b.Span == "bridge") && minDy >= rules.ClearanceM - 0.05) continue;

                        var pair = (Math.Min(a.EdgeId, b.EdgeId), Math.Max(a.EdgeId, b.EdgeId));
                        if (!sharesNode)
                        {
                            if (reported.Add(pair))
                            {
                                nonShared++;
                                if (firstDetail.Length == 0)
                                    firstDetail = $"non-shared edges {a.EdgeId}({a.Class},{a.Span}) & {b.EdgeId}({b.Class},{b.Span}) area={area:F1}m2 dy=[{minDy:F2}..{maxDy:F2}m] at ({px:F0},{pz:F0})";
                            }
                        }
                        else
                        {
                            if (maxDy > 0.15 && maxDy < 5.0 && reported.Add(pair))
                            {
                                sharedForkSteps++;
                                if (firstDetail.Length == 0)
                                    firstDetail = $"shared-node fork edges {a.EdgeId}({a.Class}) & {b.EdgeId}({b.Class}) area={area:F1}m2 dy=[{minDy:F2}..{maxDy:F2}m] at ({px:F0},{pz:F0})";
                            }
                        }
                    }
                }
        }

        var reportedSp = new HashSet<(int, int)>();
        foreach (var sp in patches)
        {
            foreach (var cs in sp.CutSteps)
            {
                if (reportedSp.Add((sp.NodeId, cs.edgeId)))
                {
                    starPatchIssues++;
                    if (firstDetail.Length == 0)
                        firstDetail = $"StarPatch node {sp.NodeId} edge {cs.edgeId} cut-step dy={cs.dy:F3}m at ({cs.x:F0},{cs.z:F0}): {cs.desc}";
                }
            }
            int cx0 = (int)Math.Floor(sp.MinX / Cell), cx1 = (int)Math.Floor(sp.MaxX / Cell);
            int cz0 = (int)Math.Floor(sp.MinZ / Cell), cz1 = (int)Math.Floor(sp.MaxZ / Cell);
            var seenSegs = new HashSet<int>();
            for (int cz = cz0; cz <= cz1; cz++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!grid.TryGetValue(CellKey(cx, cz), out var list)) continue;
                    foreach (int j in list)
                    {
                        if (!seenSegs.Add(j)) continue;
                        var b = segs[j];
                        if (Math.Max(b.Ax, b.Bx) + b.HalfTotal < sp.MinX || Math.Min(b.Ax, b.Bx) - b.HalfTotal > sp.MaxX) continue;
                        if (Math.Max(b.Az, b.Bz) + b.HalfTotal < sp.MinZ || Math.Min(b.Az, b.Bz) - b.HalfTotal > sp.MaxZ) continue;
                        bool isIncident = sp.IncidentEdges.Contains(b.EdgeId);
                        b.GetQuad(out var qb);
                        foreach (var tri in sp.Tris)
                        {
                            if (tri.MaxX < Math.Min(b.Ax, b.Bx) - b.HalfTotal || tri.MinX > Math.Max(b.Ax, b.Bx) + b.HalfTotal) continue;
                            if (tri.MaxZ < Math.Min(b.Az, b.Bz) - b.HalfTotal || tri.MinZ > Math.Max(b.Az, b.Bz) + b.HalfTotal) continue;
                            var poly = ClipConvexPolys(qb, tri.ToPoly());
                            double area = PolyArea(poly, out double px, out double pz);
                            if (area < 0.10) continue;
                            double maxDy = 0, minDy = double.MaxValue, maxPosDy = double.NegativeInfinity;
                            foreach (var pt in poly)
                            {
                                double sdy = tri.HeightAt(pt.x, pt.z) - b.HeightAt(pt.x, pt.z);
                                double dy = Math.Abs(sdy);
                                if (dy > maxDy) maxDy = dy;
                                if (dy < minDy) minDy = dy;
                                if (sdy > maxPosDy) maxPosDy = sdy;
                            }
                            double py = tri.HeightAt(px, pz), ry = b.HeightAt(px, pz);
                            maxDy = Math.Max(maxDy, Math.Abs(py - ry));
                            maxPosDy = Math.Max(maxPosDy, py - ry);
                            if (b.Span == "bridge" && minDy >= rules.ClearanceM - 0.05) continue;
                            if (isIncident && !tri.IsRoadQuad)
                            {
                                if (maxPosDy <= StepTolM) continue;
                            }
                            else if (maxDy <= StepTolM) continue;
                            if (reportedSp.Add((sp.NodeId, b.EdgeId)))
                            {
                                starPatchIssues++;
                                if (firstDetail.Length == 0)
                                    firstDetail = $"StarPatch node {sp.NodeId} vs edge {b.EdgeId}({b.Class},{b.Span}) area={area:F2}m2 dy=[{minDy:F3}..{maxDy:F3}m] at ({px:F0},{pz:F0})";
                            }
                        }
                    }
                }
        }

        return nonShared;
    }
}
