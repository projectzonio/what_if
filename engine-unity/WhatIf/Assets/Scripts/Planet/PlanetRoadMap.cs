using System;
using System.Collections.Generic;
using UnityEngine;
using GSectorId = NightRacer.Streaming.SectorId;

namespace NightRacer.StreamingRuntime
{
    /// <summary>
    /// RG-187: planet entry points of the WorldGen road map (partial class, additive, the Streaming files are untouched). The planet bakes its terrain on its own 65 x 65 lattice, not on the WorldGen 4 m tile,
    /// so the road bench of WorldGenTerrain (Flatten: RG-119 bench, RG-180 nearest point per road, lowest road wins, -3 cm) is evaluated per point here with the same segments (CollectFlat) and the same rules.
    /// </summary>
    public sealed partial class WorldGenMap
    {
        public struct RoadSample { public float X, Z, Y, Off; public int Run; public bool Bridge; }

        public struct RibbonQuad
        {
            public int MapIdx, MapKind, Edge, Sample, NodeA, NodeB;
            public ulong OwnerId, ConnA, ConnB;
            public string MapName, CorridorPrefix;
            public bool Bridge, IsStartEnd, IsEndEnd;
            public WhatIf.Planet.Vec3 EntranceDirA, EntranceDirB;
            public double Ax, Az, Ay, Bx, Bz, By, Tx, Tz, Nx, Nz, Len, HalfTotal;
            public double HeightAt(double x, double z)
            {
                if (Len < 1e-6) return 0.5 * (Ay + By);
                double t = ((x - Ax) * Tx + (z - Az) * Tz) / Len;
                if (t < 0) t = 0; else if (t > 1) t = 1;
                double h = Ay + (By - Ay) * t;
                if (!Bridge && HalfTotal > ShoulderM)
                {
                    double half = HalfTotal - ShoulderM;
                    double lat = Math.Abs((x - Ax) * Nx + (z - Az) * Nz);
                    if (lat > half) h -= Math.Min(1.0, (lat - half) / ShoulderM) * (Lift - ShoulderY);
                }
                return h;
            }
            public NightRacer.WorldGen.V2[] Quad()
            {
                double wx = Nx * HalfTotal, wz = Nz * HalfTotal;
                return new[]
                {
                    new NightRacer.WorldGen.V2(Ax - wx, Az - wz),
                    new NightRacer.WorldGen.V2(Bx - wx, Bz - wz),
                    new NightRacer.WorldGen.V2(Bx + wx, Bz + wz),
                    new NightRacer.WorldGen.V2(Ax + wx, Az + wz)
                };
            }
        }

        public struct PatchTri
        {
            public double Ax, Ay, Az, Bx, By, Bz, Cx, Cy, Cz;
            public bool IsRoadQuad;
            public double MinX, MaxX, MinZ, MaxZ;
            public PatchTri(double ax, double ay, double az, double bx, double by, double bz, double cx, double cy, double cz, bool rq)
            {
                Ax = ax; Ay = ay; Az = az; Bx = bx; By = by; Bz = bz; Cx = cx; Cy = cy; Cz = cz; IsRoadQuad = rq;
                MinX = Math.Min(ax, Math.Min(bx, cx)); MaxX = Math.Max(ax, Math.Max(bx, cx));
                MinZ = Math.Min(az, Math.Min(bz, cz)); MaxZ = Math.Max(az, Math.Max(bz, cz));
            }
            public double HeightAt(double x, double z)
            {
                double v0x = Bx - Ax, v0z = Bz - Az, v1x = Cx - Ax, v1z = Cz - Az, v2x = x - Ax, v2z = z - Az;
                double d00 = v0x * v0x + v0z * v0z, d01 = v0x * v1x + v0z * v1z, d11 = v1x * v1x + v1z * v1z;
                double d20 = v2x * v0x + v2z * v0z, d21 = v2x * v1x + v2z * v1z, den = d00 * d11 - d01 * d01;
                if (Math.Abs(den) < 1e-12) return (Ay + By + Cz * 0 + Cy) / 3.0;
                double v = (d11 * d20 - d01 * d21) / den, w = (d00 * d21 - d01 * d20) / den;
                return (1.0 - v - w) * Ay + v * By + w * Cy;
            }
            public NightRacer.WorldGen.V2[] Poly() => new[] { new NightRacer.WorldGen.V2(Ax, Az), new NightRacer.WorldGen.V2(Bx, Bz), new NightRacer.WorldGen.V2(Cx, Cz) };
        }

        public sealed class StarPatchModel
        {
            public int MapIdx, MapKind, NodeId;
            public ulong OwnerId;
            public string MapName;
            public double MinX, MaxX, MinZ, MaxZ;
            public HashSet<int> IncidentEdges = new HashSet<int>();
            public List<PatchTri> Tris = new List<PatchTri>();
            public List<string> CutSteps = new List<string>();
        }

        public static List<NightRacer.WorldGen.V2> ClipConvexPolys(NightRacer.WorldGen.V2[] subj, NightRacer.WorldGen.V2[] clip)
        {
            double sa = 0;
            for (int i = 0; i < clip.Length; i++) { var p0 = clip[i]; var p1 = clip[(i + 1) % clip.Length]; sa += p0.X * p1.Z - p1.X * p0.Z; }
            bool ccw = sa >= 0;
            var poly = new List<NightRacer.WorldGen.V2>(subj);
            for (int i = 0; i < clip.Length && poly.Count > 0; i++)
            {
                var a = clip[i]; var b = clip[(i + 1) % clip.Length];
                if (!ccw) { var tmp = a; a = b; b = tmp; }
                double ex = b.X - a.X, ez = b.Z - a.Z;
                var input = poly; poly = new List<NightRacer.WorldGen.V2>();
                var s = input[input.Count - 1]; double sVal = ex * (s.Z - a.Z) - ez * (s.X - a.X);
                for (int j = 0; j < input.Count; j++)
                {
                    var e = input[j]; double eVal = ex * (e.Z - a.Z) - ez * (e.X - a.X);
                    if (eVal >= -1e-9)
                    {
                        if (sVal < -1e-9) { double t = sVal / (sVal - eVal); poly.Add(new NightRacer.WorldGen.V2(s.X + (e.X - s.X) * t, s.Z + (e.Z - s.Z) * t)); }
                        poly.Add(e);
                    }
                    else if (sVal >= -1e-9) { double t = sVal / (sVal - eVal); poly.Add(new NightRacer.WorldGen.V2(s.X + (e.X - s.X) * t, s.Z + (e.Z - s.Z) * t)); }
                    s = e; sVal = eVal;
                }
            }
            return poly;
        }

        public void CollectRibbonQuads(int mapIdx, string mapName, WhatIf.Planet.Anchors.Chart mapCh, WhatIf.Planet.Anchors.Chart commonCh, HashSet<WhatIf.Planet.SectorId> loadedSectors, List<RibbonQuad> dst)
            => CollectRibbonQuads(mapIdx, mapName, 0, 0, 0, 0, default, default, mapCh, commonCh, loadedSectors, dst);

        /// <summary>RG-206 / RG-217: projects all non-tunnel ribbon segments of this map that lie in loadedSectors into commonCh for the cross-map 3D overlap, entrance &amp; clearance gate.</summary>
        public void CollectRibbonQuads(int mapIdx, string mapName, int mapKind, ulong ownerId, ulong connA, ulong connB, WhatIf.Planet.Vec3 entDirA, WhatIf.Planet.Vec3 entDirB,
            WhatIf.Planet.Anchors.Chart mapCh, WhatIf.Planet.Anchors.Chart commonCh, HashSet<WhatIf.Planet.SectorId> loadedSectors, List<RibbonQuad> dst)
        {
            string corrPrefix = "";
            if (mapName != null && mapName.StartsWith("corridor ", StringComparison.Ordinal))
            {
                int hashIdx = mapName.IndexOf(" #", StringComparison.Ordinal);
                corrPrefix = hashIdx > 0 ? mapName.Substring(0, hashIdx) : mapName;
            }
            for (int ei = 0; ei < geo.Length; ei++)
            {
                Geo g = geo[ei]; if (g == null || g.Tunnel || g.N < 2) continue;
                var e = Graph.Edges[g.Edge];
                double hw = g.Half + (g.Bridge ? 0.0 : ShoulderM);
                for (int k = 0; k < g.N - 1; k++)
                {
                    WhatIf.Planet.Vec3 da = mapCh.ToDir(g.X[k], g.Z[k]);
                    if (loadedSectors != null && !loadedSectors.Contains(WhatIf.Planet.SectorId.At(da))) continue;
                    WhatIf.Planet.Vec3 db = mapCh.ToDir(g.X[k + 1], g.Z[k + 1]);
                    commonCh.ToLocal(da, out double ax, out double az);
                    commonCh.ToLocal(db, out double bx, out double bz);
                    double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
                    if (len < 1e-4) continue;
                    double tx = dx / len, tz = dz / len;
                    dst.Add(new RibbonQuad
                    {
                        MapIdx = mapIdx, MapKind = mapKind, OwnerId = ownerId, ConnA = connA, ConnB = connB,
                        MapName = mapName, CorridorPrefix = corrPrefix,
                        Edge = g.Edge, Sample = k, NodeA = e.A, NodeB = e.B,
                        Bridge = g.Bridge,
                        IsStartEnd = k < 2 && degree[e.A] == 1,
                        IsEndEnd = k >= g.N - 3 && degree[e.B] == 1,
                        EntranceDirA = entDirA, EntranceDirB = entDirB,
                        Ax = ax, Az = az, Ay = g.Y[k] - Lift,
                        Bx = bx, Bz = bz, By = g.Y[k + 1] - Lift,
                        Tx = tx, Tz = tz, Nx = -tz, Nz = tx, Len = len, HalfTotal = hw
                    });
                }
            }
        }

        /// <summary>RG-217: collects loaded StarPatch junction models (fan + roadQuad + cut-step checks) in commonCh datum (minus Lift) to mirror Rg206Scan in PlanetView.RoadCheck.</summary>
        public void CollectStarPatches(int mapIdx, string mapName, int mapKind, ulong ownerId, WhatIf.Planet.Anchors.Chart mapCh, WhatIf.Planet.Anchors.Chart commonCh,
            HashSet<WhatIf.Planet.SectorId> loadedSectors, List<StarPatchModel> dst)
        {
            for (int node = 0; node < Graph.Nodes.Count; node++)
            {
                if (degree[node] < 3) continue;
                var gn = Graph.Nodes[node];
                if (loadedSectors != null && !loadedSectors.Contains(WhatIf.Planet.SectorId.At(mapCh.ToDir(gn.P.X, gn.P.Z)))) continue;
                var strips = new List<Strip>();
                var stripEdges = new List<int>();
                foreach (int ei in incident[node])
                {
                    Strip s = MakeStrip(node, ei);
                    if (s != null) { strips.Add(s); stripEdges.Add(ei); }
                }
                if (strips.Count == 0) continue;
                double px = gn.P.X, pz = gn.P.Z;
                var bx = new List<double>(); var bz = new List<double>();
                foreach (Strip s in strips)
                {
                    for (int q = 0; q < 4; q++) { bx.Add(s.Vx[q]); bz.Add(s.Vz[q]); }
                    bx.Add(s.Cx + s.Nx * s.Half); bz.Add(s.Cz + s.Nz * s.Half); bx.Add(s.Cx - s.Nx * s.Half); bz.Add(s.Cz - s.Nz * s.Half);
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
                for (int i = 0; i < bx.Count; i++) { double dx = bx[i] - px, dz = bz[i] - pz; if (dx * dx + dz * dz >= 1e-10) ang.Add(Math.Atan2(dz, dx)); }
                ang.Sort();
                var boundary = new List<Vector3>(); var owner = new List<Strip>();
                double last = double.NegativeInfinity; const double eps = 1e-7;
                foreach (double th in ang)
                {
                    if (th - last < 1e-9) continue; last = th;
                    double ux = Math.Cos(th), uz = Math.Sin(th);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        double vx = Math.Cos(th + side * eps), vz = Math.Sin(th + side * eps), r = 0; Strip own = null;
                        foreach (Strip s in strips) { if (vx * s.Dx + vz * s.Dz >= 0) { double t = StripExit(s, ux, uz); if (t > r) { r = t; own = s; } } }
                        Vector3 p = StarPoint(strips, own, px + ux * r, pz + uz * r, (float)gn.Y + Lift);
                        if (boundary.Count > 0 && (boundary[boundary.Count - 1] - p).sqrMagnitude < 1e-10f) continue;
                        boundary.Add(p); owner.Add(own);
                    }
                }
                if (boundary.Count > 1 && (boundary[0] - boundary[boundary.Count - 1]).sqrMagnitude < 1e-10f) { boundary.RemoveAt(boundary.Count - 1); owner.RemoveAt(owner.Count - 1); }
                for (int i = 0; i < boundary.Count && boundary.Count >= 3; i++)
                {
                    if (owner[i] != null) continue;
                    int ip = (i + boundary.Count - 1) % boundary.Count, inx = (i + 1) % boundary.Count;
                    Strip sa = owner[ip], sb = owner[inx];
                    if (sa == null || sb == null || sa == sb) continue;
                    Vector3 pa = boundary[ip], pb = boundary[inx];
                    double ex = -sa.Dx, ez = -sa.Dz, fx = -sb.Dx, fz = -sb.Dz, den = ex * fz - ez * fx, cosGap = -(sa.Dx * sb.Dx + sa.Dz * sb.Dz);
                    if (Math.Abs(den) > 1e-9 && cosGap >= 0.5)
                    {
                        double wx = pb.x - pa.x, wz = pb.z - pa.z, t = (wx * fz - wz * fx) / den;
                        if (t >= 0 && t < 2 * Math.Max(sa.W, sb.W)) { boundary[i] = new Vector3((float)(pa.x + ex * t), (pa.y + pb.y) * 0.5f, (float)(pa.z + ez * t)); owner[i] = sa; continue; }
                    }
                    boundary.RemoveAt(i); owner.RemoveAt(i); i--;
                }
                for (int i = 0; i < boundary.Count && boundary.Count > 3; i++)
                {
                    int ip = (i + boundary.Count - 1) % boundary.Count, inx = (i + 1) % boundary.Count;
                    foreach (Strip s in strips) { if (!IsCorner(s, boundary[i]) && OnCut(s, boundary[i]) && OnCut(s, boundary[ip]) && OnCut(s, boundary[inx])) { boundary.RemoveAt(i); owner.RemoveAt(i); i--; break; } }
                }
                var origBoundary = new List<Vector3>(boundary);
                for (int i = 0; i < boundary.Count; i++)
                    foreach (Strip s in strips)
                    {
                        if (IsCorner(s, origBoundary[i]) || !OnCut(s, origBoundary[i])) continue;
                        float cutDy = s.Len > 1e-6 ? (float)((s.Y1 - s.Y0) / s.Len * CutOverlapM) : 0f;
                        boundary[i] += new Vector3((float)(s.Dx * CutOverlapM), cutDy, (float)(s.Dz * CutOverlapM));
                        break;
                    }
                if (boundary.Count < 3) continue;
                var sp = new StarPatchModel { MapIdx = mapIdx, MapKind = mapKind, OwnerId = ownerId, NodeId = node, MapName = mapName, MinX = double.PositiveInfinity, MaxX = double.NegativeInfinity, MinZ = double.PositiveInfinity, MaxZ = double.NegativeInfinity };
                foreach (int ei in stripEdges) sp.IncidentEdges.Add(ei);
                void ToCommon(Vector3 v, out double cx, out double cy, out double cz)
                {
                    commonCh.ToLocal(mapCh.ToDir(v.x, v.z), out cx, out cz);
                    cy = v.y - Lift;
                }
                void AddTri(double ax, double ay, double az, double bx2, double by2, double bz2, double cx2, double cy2, double cz2, bool rq)
                {
                    if (Math.Abs((bx2 - ax) * (cz2 - az) - (bz2 - az) * (cx2 - ax)) * 0.5 < 1e-6) return;
                    var t = new PatchTri(ax, ay, az, bx2, by2, bz2, cx2, cy2, cz2, rq);
                    sp.Tris.Add(t);
                    sp.MinX = Math.Min(sp.MinX, t.MinX); sp.MaxX = Math.Max(sp.MaxX, t.MaxX);
                    sp.MinZ = Math.Min(sp.MinZ, t.MinZ); sp.MaxZ = Math.Max(sp.MaxZ, t.MaxZ);
                }
                var centre = new Vector3((float)px, (float)gn.Y + Lift, (float)pz);
                ToCommon(centre, out double ctx, out double cty, out double ctz);
                for (int i = 0; i < boundary.Count; i++)
                {
                    ToCommon(boundary[i], out double ax, out double ay, out double az);
                    ToCommon(boundary[(i + 1) % boundary.Count], out double bx2, out double by2, out double bz2);
                    AddTri(ctx, cty, ctz, ax, ay, az, bx2, by2, bz2, false);
                }
                for (int si = 0; si < strips.Count; si++)
                {
                    Strip s = strips[si];
                    float y0 = (float)s.Y0;
                    var nr = new Vector3((float)(s.Px - s.Nx * s.Half), y0, (float)(s.Pz - s.Nz * s.Half));
                    var nl = new Vector3((float)(s.Px + s.Nx * s.Half), y0, (float)(s.Pz + s.Nz * s.Half));
                    nr.y = OnSlopedLeg(strips, s, nr, y0); nl.y = OnSlopedLeg(strips, s, nl, y0);
                    ToCommon(nr, out double x0, out double cy0, out double z0);
                    ToCommon(s.Corners[1], out double x1, out double cy1, out double z1);
                    ToCommon(s.Corners[2], out double x2, out double cy2, out double z2);
                    ToCommon(nl, out double x3, out double cy3, out double z3);
                    AddTri(x0, cy0, z0, x1, cy1, z1, x2, cy2, z2, true);
                    AddTri(x0, cy0, z0, x2, cy2, z2, x3, cy3, z3, true);
                    double dy = Math.Abs((gn.Y + Lift) - s.Y0);
                    if (dy > 0.05) sp.CutSteps.Add(mapName + " StarPatch node " + node + " edge " + stripEdges[si] + " dy=" + dy.ToString("F3") + "m");
                }
                if (sp.Tris.Count > 0) dst.Add(sp);
            }
        }

        /// <summary>The cells that own ribbon segments (RG-187 road check).</summary>
        public IEnumerable<GSectorId> ContentCells { get { foreach (var k in segs.Keys) yield return k; } }

        /// <summary>
        /// RG-187 road check: the ground ribbon segments owned by the cell, sampled every 1 m: trk = both wheel tracks (offset -0.8 / +0.8 m from the centreline, Run = edge x 4 + side) at the ribbon height (Y includes the 5 cm lift),
        /// across = every 4 m across the asphalt (1 m steps from -half to +half width). Bridges and tunnels are skipped (the terrain is not under them).
        /// </summary>
        public void RoadSamples(GSectorId cell, List<RoadSample> trk, List<RoadSample> across)
        {
            List<long> l; if (!segs.TryGetValue(cell, out l)) return;
            foreach (long p in l)
            {
                Geo g = geo[(int)(p >> 20)]; int k = (int)(p & 0xFFFFF); if (g.Tunnel) continue;
                double len = Math.Sqrt((g.X[k + 1] - g.X[k]) * (g.X[k + 1] - g.X[k]) + (g.Z[k + 1] - g.Z[k]) * (g.Z[k + 1] - g.Z[k])); int n = Math.Max(1, (int)Math.Ceiling(len)); bool last = k + 2 >= g.N;
                for (int s = 0; s <= (last ? n : n - 1); s++)
                {
                    double t = s / (double)n, y = g.Y[k] + (g.Y[k + 1] - g.Y[k]) * t;
                    if (!g.Bridge)
                        for (int side = 0; side < 2; side++) { double off = side == 0 ? -0.8 : 0.8; Vector3 a = Pt(g, k, off, 0f), b = Pt(g, k + 1, off, 0f); trk.Add(new RoadSample { X = a.x + (b.x - a.x) * (float)t, Z = a.z + (b.z - a.z) * (float)t, Y = (float)y, Off = (float)off, Run = g.Edge * 4 + side }); }
                    if (s % 4 != 0) continue;
                    for (double off = -g.Half; off <= g.Half + 1e-9; off += 1.0)
                    {
                        if (g.Bridge && Math.Abs(off) > 0.1) continue;
                        Vector3 a = Pt(g, k, off, 0f), b = Pt(g, k + 1, off, 0f);
                        across.Add(new RoadSample { X = a.x + (b.x - a.x) * (float)t, Z = a.z + (b.z - a.z) * (float)t, Y = (float)y, Off = (float)off, Run = g.Edge * 4, Bridge = g.Bridge });
                    }
                }
            }
        }

        /// <summary>True when the 256 m cell owns a ribbon segment or a junction patch (BuildSector of any other cell only returns the empty ground quad).</summary>
        public bool HasContent(GSectorId id) { return segs.ContainsKey(id) || patches.ContainsKey(id); }

        /// <summary>
        /// The road bench at n points (map chart metres xs / zs): bench[i] = terrain height the WorldGen rule wants (NaN: no ground road in reach), cap[i] = a bridge deck's terrain ceiling (+inf: none),
        /// eff[i] = distance to the nearest road outline minus nothing, i.e. (distance to the centreline - road half width) of the nearest ground road (1e9: none in reach). All arrays hold at least n entries and are overwritten.
        /// </summary>
        public void BenchPoints(double[] xs, double[] zs, int n, float[] bench, float[] cap, float[] eff)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
            for (int i = 0; i < n; i++) { x0 = Math.Min(x0, xs[i]); x1 = Math.Max(x1, xs[i]); z0 = Math.Min(z0, zs[i]); z1 = Math.Max(z1, zs[i]); bench[i] = float.NaN; cap[i] = float.PositiveInfinity; eff[i] = 1e9f; }
            if (n == 0) return;
            float cs = CellSize;
            int cx0 = (int)Math.Floor(x0 / cs) - 1, cx1 = (int)Math.Floor(x1 / cs) + 1, cz0 = (int)Math.Floor(z0 / cs) - 1, cz1 = (int)Math.Floor(z1 / cs) + 1;
            var fs = new List<FlatSeg>(); var tun = new List<TunSeg>();
            for (int cz = cz0; cz <= cz1; cz += 3)
                for (int cx = cx0; cx <= cx1; cx += 3)
                {
                    // CollectFlat(id) reads the 3 x 3 cells around id: step 3 covers the range once
                    bool any = false;
                    for (int dz = -1; dz <= 1 && !any; dz++) for (int dx = -1; dx <= 1 && !any; dx++) any = HasContent(new GSectorId(cx + 1 + dx, cz + 1 + dz));
                    if (any) CollectFlat(new GSectorId(cx + 1, cz + 1), fs, tun);
                }
            if (fs.Count == 0 && tun.Count == 0) return;
            // keep what can reach the points
            double pad = FlatMarginM + 30.0;
            fs.RemoveAll(s => Math.Max(s.Ax, s.Bx) < x0 - pad || Math.Min(s.Ax, s.Bx) > x1 + pad || Math.Max(s.Az, s.Bz) < z0 - pad || Math.Min(s.Az, s.Bz) > z1 + pad);
            tun.RemoveAll(s => Math.Max(s.Ax, s.Bx) < x0 - pad || Math.Min(s.Ax, s.Bx) > x1 + pad || Math.Max(s.Az, s.Bz) < z0 - pad || Math.Min(s.Az, s.Bz) > z1 + pad);
            if (fs.Count == 0) return;
            fs.Sort((a, b) => a.Grp.CompareTo(b.Grp));
            for (int i = 0; i < n; i++)
            {
                float px = (float)xs[i], pz = (float)zs[i];
                // tunnel veto (Flatten): nearest tunnel segment, inside the tube and not at a portal end -> the vertex keeps the carved height
                float tD2 = float.MaxValue, tR2 = 0; bool tEnd = false;
                for (int q = 0; q < tun.Count; q++)
                {
                    TunSeg s = tun[q];
                    float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, l2 = dx * dx + dz * dz, len = (float)Math.Sqrt(l2);
                    float raw = l2 > 1e-6f ? ((px - s.Ax) * dx + (pz - s.Az) * dz) / l2 : 0f; float t = Mathf.Clamp01(raw);
                    float ex = px - (s.Ax + dx * t), ez = pz - (s.Az + dz * t), d2 = ex * ex + ez * ez;
                    if (d2 >= tD2) continue;
                    tD2 = d2; tR2 = s.R * s.R; tEnd = (s.FirstOfEdge && raw * len < TileStep) || (s.LastOfEdge && (1f - raw) * len < TileStep);
                }
                if (tD2 < tR2 && !tEnd) continue;
                float bestY = float.MaxValue, capY = float.MaxValue, grpD = float.MaxValue, grpY = 0, effMin = 1e9f; int grp = int.MinValue; bool have = false;
                for (int q = 0; q <= fs.Count; q++)
                {
                    if (q == fs.Count || (grp != int.MinValue && fs[q].Grp != grp))
                    {
                        if (grpD != float.MaxValue) { if (!have || grpY < bestY) bestY = grpY; have = true; }
                        grpD = float.MaxValue;
                        if (q == fs.Count) break;
                    }
                    FlatSeg s = fs[q]; grp = s.Grp;
                    float reach = s.R + FlatMarginM;
                    if (px < Math.Min(s.Ax, s.Bx) - reach || px > Math.Max(s.Ax, s.Bx) + reach || pz < Math.Min(s.Az, s.Bz) - reach || pz > Math.Max(s.Az, s.Bz) + reach) continue;
                    float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, l2 = dx * dx + dz * dz;
                    float t = l2 > 1e-6f ? Mathf.Clamp01(((px - s.Ax) * dx + (pz - s.Az) * dz) / l2) : 0f;
                    float ex = px - (s.Ax + dx * t), ez = pz - (s.Az + dz * t), d2 = ex * ex + ez * ez;
                    if (d2 >= reach * reach) continue;
                    float y = s.Ya + (s.Yb - s.Ya) * t;
                    if (s.Cap) { if (y < capY) capY = y; continue; }
                    if (d2 < grpD) { grpD = d2; grpY = y; }
                    float e = (float)Math.Sqrt(d2) - (s.R - ShoulderM); if (e < effMin) effMin = e;
                }
                if (have) bench[i] = bestY - FlatBiasM;
                if (capY != float.MaxValue) cap[i] = capY;
                eff[i] = effMin;
            }
        }

        public struct EdgeCross
        {
            public string MapName; public int Edge, Station, Side; public float Half, Ol;
            public Vector3 RoadPos, OutDir, StartPos; public float InwardYaw;
            public float YRoad, YAsphaltEdge, YShoulderIn, YShoulderOut, YGrass05, YGrass20;
            public string ColRoad, ColShoulder, ColGrass05;
        }

        /// <summary>RG-192 rework 2: candidate grass -> road edge crossing stations in the loaded sectors around the origin of frame (within maxDistM). Pass 0 picks at most one station per road leg (edge).</summary>
        public void EdgeCrossings(string mapName, WhatIf.Planet.Anchors.Chart ch, NightRacer.PlanetViewer.PlanetFrame frame, float maxDistM, List<EdgeCross> res)
        {
            int mask = ~(1 << NightRacer.Game.VehiclePhysicsAdapter.CarLayer);
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1 && res.Count >= 12) break;
                for (int ei = 0; ei < geo.Length; ei++)
                {
                    Geo g = geo[ei]; if (g == null || g.Bridge || g.Tunnel || g.N < 3) continue;
                    double totalLen = g.S[g.N - 1] - g.S[0]; if (totalLen < (pass == 0 ? 14.0 : 24.0)) continue;
                    bool edgeAdded = false;
                    for (int k = 1; k < g.N - 1 && !edgeAdded; k++)
                    {
                        if (g.S[k] - g.S[0] < 6.0 || g.S[g.N - 1] - g.S[k] < 6.0) continue;
                        WhatIf.Planet.Vec3 d = ch.ToDir(g.X[k], g.Z[k]);
                        Vector3 rp = frame.ToUnity(d * (WhatIf.Planet.CubeSphere.Radius + g.Y[k]));
                        if (rp.x * rp.x + rp.z * rp.z > maxDistM * maxDistM) continue;
                        float half = (float)g.Half, ol = half + ShoulderM;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            WhatIf.Planet.Vec3 np = ch.E * (side * g.Nx[k]) + ch.N * (side * g.Nz[k]);
                            Vector3 outU = frame.DirToUnity(np); outU.y = 0f; if (outU.sqrMagnitude < 1e-6f) continue; outU.Normalize();
                            bool tooClose = false;
                            for (int q = 0; q < res.Count; q++)
                            {
                                if (pass == 0 && res[q].MapName == mapName && res[q].Edge == g.Edge) { tooClose = true; break; }
                                if ((res[q].RoadPos - rp).sqrMagnitude < 16f * 16f && res[q].Side == side) { tooClose = true; break; }
                            }
                            if (tooClose) continue;
                            RaycastHit hRoad, hAsp, hShIn, hShOut, hG05, hG20, hG60, hG10, hG14;
                            if (!UnityEngine.Physics.Raycast(rp + Vector3.up * 20f, Vector3.down, out hRoad, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (half - 0.2f) + Vector3.up * 20f, Vector3.down, out hAsp, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (half + 0.1f) + Vector3.up * 20f, Vector3.down, out hShIn, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (ol - 0.1f) + Vector3.up * 20f, Vector3.down, out hShOut, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (ol + 0.5f) + Vector3.up * 20f, Vector3.down, out hG05, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (ol + 2.0f) + Vector3.up * 20f, Vector3.down, out hG20, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (ol + 6.0f) + Vector3.up * 20f, Vector3.down, out hG60, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (ol + 10.0f) + Vector3.up * 20f, Vector3.down, out hG10, 40f, mask)) continue;
                            if (!UnityEngine.Physics.Raycast(rp + outU * (ol + 14.0f) + Vector3.up * 20f, Vector3.down, out hG14, 40f, mask)) continue;
                            if (hRoad.collider.name != "road" || hG05.collider.name != "sector" || hG20.collider.name != "sector" || hG60.collider.name != "sector" || hG10.collider.name != "sector" || hG14.collider.name != "sector") continue;
                            if (hG14.normal.y < 0.9f || hG05.normal.y < 0.85f) continue;
                            if (hG60.normal.y < 0.88f || hG10.normal.y < 0.88f) continue;
                            float yaw = Mathf.Atan2(-outU.x, -outU.z) * Mathf.Rad2Deg;
                            res.Add(new EdgeCross
                            {
                                MapName = mapName, Edge = g.Edge, Station = k, Side = side, Half = half, Ol = ol,
                                RoadPos = rp, OutDir = outU, StartPos = hG14.point, InwardYaw = yaw,
                                YRoad = hRoad.point.y, YAsphaltEdge = hAsp.point.y, YShoulderIn = hShIn.point.y, YShoulderOut = hShOut.point.y, YGrass05 = hG05.point.y, YGrass20 = hG20.point.y,
                                ColRoad = hRoad.collider.name, ColShoulder = hShOut.collider.name, ColGrass05 = hG05.collider.name,
                            });
                            if (pass == 0) { edgeAdded = true; break; }
                        }
                    }
                }
            }
        }
    }
}
