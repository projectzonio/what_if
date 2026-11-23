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

        // RG-223 (ADR-041 V1): one ground ribbon segment as its drawn band (road + both shoulders, the corners are Pt(g, k, +-(half + ShoulderM)) with the mitre normals,
        // exactly the outline BuildSector draws), or a junction node disc (Node: centre A, radius R). Ya / Yb = the road's terrain level (ribbon Y - Lift) at station k / k + 1.
        struct BandSeg { public float Ax, Az, Bx, Bz, L0x, L0z, R0x, R0z, L1x, L1z, R1x, R1z, Ya, Yb, Yc, R; public bool Node, Tri; public int Grp; }   // Tri: a drawn junction patch triangle L0 / L1 / R1 (heights Ya / Yb / Yc), A / B = its box

        // RG-223: the up-facing triangles that Patch (StarPatch) draws for a junction node, at the road's terrain level (drawn y - Lift): x, z, y per corner, 9 floats per triangle. Built once per node, any thread.
        readonly System.Collections.Concurrent.ConcurrentDictionary<int, float[]> patchPieces = new System.Collections.Concurrent.ConcurrentDictionary<int, float[]>();
        float[] PatchPieces(int node)
        {
            return patchPieces.GetOrAdd(node, nd =>
            {
                var c = new Content(); Patch(c, nd); var r = new List<float>();
                for (int t = 0; t + 2 < c.RoadIdx.Count; t += 3)
                {
                    Vector3 a = c.RoadPos[c.RoadIdx[t]], b = c.RoadPos[c.RoadIdx[t + 1]], d = c.RoadPos[c.RoadIdx[t + 2]];
                    Vector3 n = Vector3.Cross(b - a, d - a); float m = n.magnitude; if (m < 1e-6f || Math.Abs(n.y) / m < 0.5f) continue;
                    r.Add(a.x); r.Add(a.z); r.Add(a.y - Lift); r.Add(b.x); r.Add(b.z); r.Add(b.y - Lift); r.Add(d.x); r.Add(d.z); r.Add(d.y - Lift);
                }
                return r.ToArray();
            });
        }

        void CollectBand(GSectorId id, List<BandSeg> band, List<FlatSeg> caps, List<TunSeg> tun)
        {
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var c = new GSectorId(id.X + dx, id.Z + dz);
                    List<long> sl;
                    if (segs.TryGetValue(c, out sl))
                        foreach (long p in sl)
                        {
                            Geo g = geo[(int)(p >> 20)]; int k = (int)(p & 0xFFFFF);
                            if (Graph.Edges[g.Edge].Span == "tunnel")
                            {
                                tun.Add(new TunSeg { Ax = (float)g.X[k], Az = (float)g.Z[k], Bx = (float)g.X[k + 1], Bz = (float)g.Z[k + 1], R = (float)g.Half + ShoulderM + FlatMarginM, Ya = (float)g.Y[k], Yb = (float)g.Y[k + 1], Half = (float)g.Half, FirstOfEdge = k == 0, LastOfEdge = k + 2 >= g.X.Length, Portal = (k == 0 && g.PortalA) || (k + 2 >= g.X.Length && g.PortalB) });
                                continue;
                            }
                            if (g.Bridge)
                            {
                                caps.Add(new FlatSeg { Ax = (float)g.X[k], Az = (float)g.Z[k], Bx = (float)g.X[k + 1], Bz = (float)g.Z[k + 1], Ya = (float)g.Y[k] - Lift - (DeckThickM + 0.1f), Yb = (float)g.Y[k + 1] - Lift - (DeckThickM + 0.1f), R = (float)g.Half + 0.6f, Cap = true, Grp = g.Edge });
                                continue;
                            }
                            double ht = g.Half + ShoulderM;
                            band.Add(new BandSeg
                            {
                                Ax = (float)g.X[k], Az = (float)g.Z[k], Bx = (float)g.X[k + 1], Bz = (float)g.Z[k + 1],
                                L0x = (float)(g.X[k] + g.Nx[k] * ht), L0z = (float)(g.Z[k] + g.Nz[k] * ht), R0x = (float)(g.X[k] - g.Nx[k] * ht), R0z = (float)(g.Z[k] - g.Nz[k] * ht),
                                L1x = (float)(g.X[k + 1] + g.Nx[k + 1] * ht), L1z = (float)(g.Z[k + 1] + g.Nz[k + 1] * ht), R1x = (float)(g.X[k + 1] - g.Nx[k + 1] * ht), R1z = (float)(g.Z[k + 1] - g.Nz[k + 1] * ht),
                                Ya = (float)g.Y[k] - Lift, Yb = (float)g.Y[k + 1] - Lift, R = (float)ht, Grp = g.Edge,
                            });
                        }
                    List<int> pl;
                    if (patches.TryGetValue(c, out pl))
                        foreach (int node in pl)
                        {
                            bool ground = false; double half = 0;   // as CollectFlat: a node where a bridge meets a ground road is benched too
                            foreach (int ei in incident[node]) { if (Graph.Edges[ei].Span == "ground") ground = true; half = Math.Max(half, Graph.Edges[ei].WidthM * 0.5); }
                            if (!ground) continue;
                            NightRacer.WorldGen.GNode gn = Graph.Nodes[node];
                            band.Add(new BandSeg { Ax = (float)gn.P.X, Az = (float)gn.P.Z, Bx = (float)gn.P.X, Bz = (float)gn.P.Z, Ya = (float)gn.Y, Yb = (float)gn.Y, R = (float)half + 2f + ShoulderM, Node = true, Grp = -1 - node });
                            // the drawn patch itself: on a sloped junction its legs fall away from the node height of the disc (measured 0.4 m inside the disc, RG-223)
                            float[] pp = PatchPieces(node);
                            for (int t = 0; t + 8 < pp.Length; t += 9)
                                band.Add(new BandSeg
                                {
                                    Tri = true, L0x = pp[t], L0z = pp[t + 1], Ya = pp[t + 2], L1x = pp[t + 3], L1z = pp[t + 4], Yb = pp[t + 5], R1x = pp[t + 6], R1z = pp[t + 7], Yc = pp[t + 8], R0x = pp[t + 6], R0z = pp[t + 7],
                                    Ax = Math.Min(pp[t], Math.Min(pp[t + 3], pp[t + 6])), Bx = Math.Max(pp[t], Math.Max(pp[t + 3], pp[t + 6])), Az = Math.Min(pp[t + 1], Math.Min(pp[t + 4], pp[t + 7])), Bz = Math.Max(pp[t + 1], Math.Max(pp[t + 4], pp[t + 7])),
                                    R = 0f, Grp = -1 - node,
                                });
                        }
                }
        }

        static float SegDist2(float px, float pz, float ax, float az, float bx, float bz, out float qx, out float qz)
        {
            float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            float t = l2 > 1e-8f ? Mathf.Clamp01(((px - ax) * dx + (pz - az) * dz) / l2) : 0f;
            qx = ax + dx * t; qz = az + dz * t; float ex = px - qx, ez = pz - qz; return ex * ex + ez * ez;
        }

        /// <summary>RG-223: distance from (px, pz) to the drawn band of s (0 inside) and the road's terrain level at the band point nearest to it (the projection), not at the nearest centreline point.</summary>
        static float BandDist(ref BandSeg s, float px, float pz, out float y)
        {
            if (s.Node) { y = s.Ya; float ddx = px - s.Ax, ddz = pz - s.Az; return Math.Max(0f, (float)Math.Sqrt(ddx * ddx + ddz * ddz) - s.R); }
            if (s.Tri)
            {
                float tqx = px, tqz = pz, t2 = 0f;
                if (!InTri(px, pz, s.L0x, s.L0z, s.L1x, s.L1z, s.R1x, s.R1z))
                {
                    float ex, ez, e2;
                    t2 = SegDist2(px, pz, s.L0x, s.L0z, s.L1x, s.L1z, out tqx, out tqz);
                    e2 = SegDist2(px, pz, s.L1x, s.L1z, s.R1x, s.R1z, out ex, out ez); if (e2 < t2) { t2 = e2; tqx = ex; tqz = ez; }
                    e2 = SegDist2(px, pz, s.R1x, s.R1z, s.L0x, s.L0z, out ex, out ez); if (e2 < t2) { t2 = e2; tqx = ex; tqz = ez; }
                }
                y = TriPlane(s.L0x, s.L0z, s.Ya, s.L1x, s.L1z, s.Yb, s.R1x, s.R1z, s.Yc, tqx, tqz, 1e3f, Math.Min(s.Ya, Math.Min(s.Yb, s.Yc)));
                return (float)Math.Sqrt(t2);
            }
            // polygon L0 -> L1 -> R1 -> R0; inside = the same side of all four edges
            float c0 = (s.L1x - s.L0x) * (pz - s.L0z) - (s.L1z - s.L0z) * (px - s.L0x);
            float c1 = (s.R1x - s.L1x) * (pz - s.L1z) - (s.R1z - s.L1z) * (px - s.L1x);
            float c2 = (s.R0x - s.R1x) * (pz - s.R1z) - (s.R0z - s.R1z) * (px - s.R1x);
            float c3 = (s.L0x - s.R0x) * (pz - s.R0z) - (s.L0z - s.R0z) * (px - s.R0x);
            float qx = px, qz = pz, d2 = 0f;
            bool inside = (c0 >= 0 && c1 >= 0 && c2 >= 0 && c3 >= 0) || (c0 <= 0 && c1 <= 0 && c2 <= 0 && c3 <= 0);
            if (!inside)
            {
                float ex, ez, e2;
                d2 = SegDist2(px, pz, s.L0x, s.L0z, s.L1x, s.L1z, out qx, out qz);
                e2 = SegDist2(px, pz, s.L1x, s.L1z, s.R1x, s.R1z, out ex, out ez); if (e2 < d2) { d2 = e2; qx = ex; qz = ez; }
                e2 = SegDist2(px, pz, s.R1x, s.R1z, s.R0x, s.R0z, out ex, out ez); if (e2 < d2) { d2 = e2; qx = ex; qz = ez; }
                e2 = SegDist2(px, pz, s.R0x, s.R0z, s.L0x, s.L0z, out ex, out ez); if (e2 < d2) { d2 = e2; qx = ex; qz = ez; }
            }
            // station parameter of the band point: its distances to the two across lines (k: L0-R0, k + 1: L1-R1), exact for parallel lines, the mitre fan between them otherwise
            float a0x = s.L0x - s.R0x, a0z = s.L0z - s.R0z, a1x = s.L1x - s.R1x, a1z = s.L1z - s.R1z;
            float l0 = (float)Math.Sqrt(a0x * a0x + a0z * a0z), l1 = (float)Math.Sqrt(a1x * a1x + a1z * a1z);
            float u = 0f;
            if (l0 > 1e-6f && l1 > 1e-6f)
            {
                float d0 = Math.Abs(a0x * (qz - s.R0z) - a0z * (qx - s.R0x)) / l0, d1 = Math.Abs(a1x * (qz - s.R1z) - a1z * (qx - s.R1x)) / l1;
                if (d0 + d1 > 1e-6f) u = d0 / (d0 + d1);
            }
            y = s.Ya + (s.Yb - s.Ya) * u;
            return (float)Math.Sqrt(d2);
        }

        /// <summary>RG-223: vertices OUTSIDE the band (visible ground) whose height the piece-plane rule set more than 2 cm below the projection height, their sum and maximum (metres).</summary>
        /// <summary>RG-223: the piece-plane rule lowers a vertex at most this far below its projection height (the per-vertex rule is conservative; measured need: chord over a band kink up to 0.21 m).</summary>
        public const float PlaneCapM = 0.30f;
        public struct BenchStats { public long PlaneLowered, Over10, Over30, Over100; public double PlaneLoweredSum; public float PlaneLoweredMax; }

        /// <summary>
        /// RG-223: height at (px, pz) of the band piece planes of a segment = the two drawn triangles (L0, R0, R1) and (L0, R1, L1) of BuildSector at the road's terrain level, the lower one.
        /// A triangle whose gradient is steeper than 1.5 x the segment grade + 3 % is folded (inner corner of a tight bend, L0 ~ L1): the segment's centreline plane replaces it.
        /// Short segments (&lt; 0.5 m): fallback.
        /// </summary>
        static float SegPlane(ref BandSeg s, float px, float pz, float fallback)
        {
            if (s.Tri) return TriPlane(s.L0x, s.L0z, s.Ya, s.L1x, s.L1z, s.Yb, s.R1x, s.R1z, s.Yc, px, pz, 0.35f, fallback);
            float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, l2 = dx * dx + dz * dz;
            if (l2 < 0.25f) return fallback;
            float grade = Math.Abs(s.Yb - s.Ya) / (float)Math.Sqrt(l2), lim = grade * 1.5f + 0.03f;
            float cl = s.Ya + (s.Yb - s.Ya) * (((px - s.Ax) * dx + (pz - s.Az) * dz) / l2);
            return Math.Min(TriPlane(s.L0x, s.L0z, s.Ya, s.R0x, s.R0z, s.Ya, s.R1x, s.R1z, s.Yb, px, pz, lim, cl), TriPlane(s.L0x, s.L0z, s.Ya, s.R1x, s.R1z, s.Yb, s.L1x, s.L1z, s.Yb, px, pz, lim, cl));
        }

        static float TriPlane(float ax, float az, float ha, float bx, float bz, float hb, float cx, float cz, float hc, float px, float pz, float gradLim, float fallback)
        {
            float ux = bx - ax, uz = bz - az, vx = cx - ax, vz = cz - az, det = ux * vz - vx * uz;
            if (Math.Abs(det) < 1e-3f) return fallback;
            float gx = ((hb - ha) * vz - (hc - ha) * uz) / det, gz = (ux * (hc - ha) - vx * (hb - ha)) / det;
            if (gx * gx + gz * gz > gradLim * gradLim) return fallback;
            return ha + gx * (px - ax) + gz * (pz - az);
        }

        /// <summary>
        /// RG-223: does one of the six SectorMesh triangles around lattice vertex i (lat x lat lattice, cells (a, c, b) + (b, c, d)) overlap the band quad of s? A vertex on the lattice border
        /// returns true (its other triangles belong to the neighbour sector, which evaluates the same border vertex with the same rule: the seam stays one height).
        /// </summary>
        static bool TouchesIncident(ref BandSeg s, double[] xs, double[] zs, int i, int lat)
        {
            int ci = i % lat, cj = i / lat;
            if (ci == 0 || cj == 0 || ci == lat - 1 || cj == lat - 1) return true;
            // cell (ci, cj): v = a -> (a, c, b); cell (ci-1, cj): v = b -> (a, c, b), (b, c, d); cell (ci, cj-1): v = c -> both; cell (ci-1, cj-1): v = d -> (b, c, d)
            for (int q = 0; q < 6; q++)
            {
                int ai, bi, cc, di; int cx = q == 0 ? ci : (q <= 2 ? ci - 1 : (q <= 4 ? ci : ci - 1)), cy = q == 0 ? cj : (q <= 2 ? cj : (q <= 4 ? cj - 1 : cj - 1));
                ai = cy * lat + cx; bi = ai + 1; cc = ai + lat; di = cc + 1;
                bool second = q == 2 || q == 4 || q == 5;
                int t0 = second ? bi : ai, t1 = cc, t2 = second ? di : bi;
                if (TriQuad(ref s, (float)xs[t0], (float)zs[t0], (float)xs[t1], (float)zs[t1], (float)xs[t2], (float)zs[t2])) return true;
            }
            return false;
        }

        static bool TriQuad(ref BandSeg s, float ax, float az, float bx, float bz, float cx, float cz)
        {
            float y;
            if (BandDist(ref s, ax, az, out y) <= 0f || BandDist(ref s, bx, bz, out y) <= 0f || BandDist(ref s, cx, cz, out y) <= 0f) return true;
            if (InTri(s.L0x, s.L0z, ax, az, bx, bz, cx, cz) || InTri(s.L1x, s.L1z, ax, az, bx, bz, cx, cz) || InTri(s.R0x, s.R0z, ax, az, bx, bz, cx, cz) || InTri(s.R1x, s.R1z, ax, az, bx, bz, cx, cz)) return true;
            float[] qx = { s.L0x, s.L1x, s.R1x, s.R0x }, qz = { s.L0z, s.L1z, s.R1z, s.R0z };
            for (int k = 0; k < 4; k++)
            {
                float px = qx[k], pz = qz[k], ex = qx[(k + 1) & 3], ez = qz[(k + 1) & 3];
                if (Cross(px, pz, ex, ez, ax, az, bx, bz) || Cross(px, pz, ex, ez, bx, bz, cx, cz) || Cross(px, pz, ex, ez, cx, cz, ax, az)) return true;
            }
            return false;
        }

        static bool InTri(float px, float pz, float ax, float az, float bx, float bz, float cx, float cz)
        {
            float d1 = (bx - ax) * (pz - az) - (bz - az) * (px - ax), d2 = (cx - bx) * (pz - bz) - (cz - bz) * (px - bx), d3 = (ax - cx) * (pz - cz) - (az - cz) * (px - cx);
            return (d1 >= 0 && d2 >= 0 && d3 >= 0) || (d1 <= 0 && d2 <= 0 && d3 <= 0);
        }

        static bool Cross(float ax, float az, float bx, float bz, float cx, float cz, float dx, float dz)
        {
            float o1 = (bx - ax) * (cz - az) - (bz - az) * (cx - ax), o2 = (bx - ax) * (dz - az) - (bz - az) * (dx - ax);
            float o3 = (dx - cx) * (az - cz) - (dz - cz) * (ax - cx), o4 = (dx - cx) * (bz - cz) - (dz - cz) * (bx - cx);
            return ((o1 > 0) != (o2 > 0)) && ((o3 > 0) != (o4 > 0));
        }

        /// <summary>The largest terrain triangle edge (sides and the drawn b-c diagonal of SectorMesh) of a v x v lattice of chart points, metres.</summary>
        public static float MaxCellEdge(double[] xs, double[] zs, int v)
        {
            double m2 = 0;
            for (int j = 0; j < v - 1; j++)
                for (int i = 0; i < v - 1; i++)
                {
                    int a = j * v + i, b = a + 1, c = a + v, d = c + 1;
                    m2 = Math.Max(m2, D2(xs, zs, a, b)); m2 = Math.Max(m2, D2(xs, zs, a, c)); m2 = Math.Max(m2, D2(xs, zs, b, c));
                    m2 = Math.Max(m2, D2(xs, zs, b, d)); m2 = Math.Max(m2, D2(xs, zs, c, d));
                }
            return (float)Math.Sqrt(m2);
        }
        static double D2(double[] xs, double[] zs, int a, int b) { double dx = xs[a] - xs[b], dz = zs[a] - zs[b]; return dx * dx + dz * dz; }

        /// <summary>
        /// The road bench at n points (map chart metres xs / zs): bench[i] = terrain height the WorldGen rule wants (NaN: no ground road in reach), cap[i] = a bridge deck's terrain ceiling (+inf: none),
        /// eff[i] = distance to the nearest road outline minus nothing, i.e. (distance to the centreline - road half width) of the nearest ground road (1e9: none in reach). All arrays hold at least n entries and are overwritten.
        /// RG-223 (ADR-041 V1): reachM = how far beyond the drawn band (road + shoulder) a point is benched; the caller passes the largest terrain triangle edge + 0.3 m
        /// (invariant I2: every vertex of a triangle that touches the band is in reach). The height is the road's terrain level at the band point nearest to the point
        /// (projection onto the drawn band) - 3 cm, per road the nearest band point, the lowest road wins. The band = ribbon segments (road + shoulders) + the drawn junction
        /// patch triangles + the node discs. Invariant I4 where the band is not one plane (sag, steep bend, sloped junction): the vertex is also kept under the plane of every
        /// band piece that one of its own lattice triangles touches (lat = lattice width; lattice border vertices: every piece in reach, so both sectors of a seam agree),
        /// at most PlaneCapM below the projection height. Caps, the tunnel veto and eff keep the FlatMarginM rule.
        /// </summary>
        public void BenchPoints(double[] xs, double[] zs, int n, float[] bench, float[] cap, float[] eff, float reachM, int lat, ref BenchStats st)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
            for (int i = 0; i < n; i++) { x0 = Math.Min(x0, xs[i]); x1 = Math.Max(x1, xs[i]); z0 = Math.Min(z0, zs[i]); z1 = Math.Max(z1, zs[i]); bench[i] = float.NaN; cap[i] = float.PositiveInfinity; eff[i] = 1e9f; }
            if (n == 0) return;
            float cs = CellSize;
            int cx0 = (int)Math.Floor(x0 / cs) - 1, cx1 = (int)Math.Floor(x1 / cs) + 1, cz0 = (int)Math.Floor(z0 / cs) - 1, cz1 = (int)Math.Floor(z1 / cs) + 1;
            var bs = new List<BandSeg>(); var caps = new List<FlatSeg>(); var tun = new List<TunSeg>();
            for (int cz = cz0; cz <= cz1; cz += 3)
                for (int cx = cx0; cx <= cx1; cx += 3)
                {
                    bool any = false;
                    for (int dz = -1; dz <= 1 && !any; dz++) for (int dx = -1; dx <= 1 && !any; dx++) any = HasContent(new GSectorId(cx + 1 + dx, cz + 1 + dz));
                    if (any) CollectBand(new GSectorId(cx + 1, cz + 1), bs, caps, tun);
                }
            double pad = Math.Max(FlatMarginM, reachM) + 30.0;
            bs.RemoveAll(s => Math.Max(s.Ax, s.Bx) < x0 - pad || Math.Min(s.Ax, s.Bx) > x1 + pad || Math.Max(s.Az, s.Bz) < z0 - pad || Math.Min(s.Az, s.Bz) > z1 + pad);
            caps.RemoveAll(s => Math.Max(s.Ax, s.Bx) < x0 - pad || Math.Min(s.Ax, s.Bx) > x1 + pad || Math.Max(s.Az, s.Bz) < z0 - pad || Math.Min(s.Az, s.Bz) > z1 + pad);
            tun.RemoveAll(s => Math.Max(s.Ax, s.Bx) < x0 - pad || Math.Min(s.Ax, s.Bx) > x1 + pad || Math.Max(s.Az, s.Bz) < z0 - pad || Math.Min(s.Az, s.Bz) > z1 + pad);
            if (bs.Count == 0 && caps.Count == 0) return;
            bs.Sort((a, b) => a.Grp.CompareTo(b.Grp));
            // a 16 m bucket grid over the points: each piece is listed (in group order) in the buckets its outline + reach touches
            const float BC = 16f; float bm = Math.Max(reachM, FlatMarginM) + 0.5f;
            int gnx = (int)((x1 - x0) / BC) + 1, gnz = (int)((z1 - z0) / BC) + 1; var cells = new List<int>[gnx * gnz];
            for (int q = 0; q < bs.Count; q++)
            {
                BandSeg s = bs[q]; float mnx, mxx, mnz, mxz;
                if (s.Node) { mnx = s.Ax - s.R; mxx = s.Ax + s.R; mnz = s.Az - s.R; mxz = s.Az + s.R; }
                else
                {
                    mnx = Math.Min(Math.Min(Math.Min(s.Ax, s.Bx), Math.Min(s.L0x, s.R0x)), Math.Min(s.L1x, s.R1x)); mxx = Math.Max(Math.Max(Math.Max(s.Ax, s.Bx), Math.Max(s.L0x, s.R0x)), Math.Max(s.L1x, s.R1x));
                    mnz = Math.Min(Math.Min(Math.Min(s.Az, s.Bz), Math.Min(s.L0z, s.R0z)), Math.Min(s.L1z, s.R1z)); mxz = Math.Max(Math.Max(Math.Max(s.Az, s.Bz), Math.Max(s.L0z, s.R0z)), Math.Max(s.L1z, s.R1z));
                }
                int gx0 = Math.Max(0, (int)Math.Floor((mnx - bm - x0) / BC)), gx1 = Math.Min(gnx - 1, (int)Math.Floor((mxx + bm - x0) / BC));
                int gz0 = Math.Max(0, (int)Math.Floor((mnz - bm - z0) / BC)), gz1 = Math.Min(gnz - 1, (int)Math.Floor((mxz + bm - z0) / BC));
                for (int gz = gz0; gz <= gz1; gz++) for (int gx = gx0; gx <= gx1; gx++) { int ci = gz * gnx + gx; if (cells[ci] == null) cells[ci] = new List<int>(); cells[ci].Add(q); }
            }
            for (int i = 0; i < n; i++)
            {
                float px = (float)xs[i], pz = (float)zs[i];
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
                float capY = float.MaxValue, effMin = 1e9f;
                for (int q = 0; q < caps.Count; q++)
                {
                    FlatSeg s = caps[q]; float reach = s.R + FlatMarginM, qx, qz;
                    if (px < Math.Min(s.Ax, s.Bx) - reach || px > Math.Max(s.Ax, s.Bx) + reach || pz < Math.Min(s.Az, s.Bz) - reach || pz > Math.Max(s.Az, s.Bz) + reach) continue;
                    if (SegDist2(px, pz, s.Ax, s.Az, s.Bx, s.Bz, out qx, out qz) >= reach * reach) continue;
                    float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, l2 = dx * dx + dz * dz;
                    float t = l2 > 1e-6f ? Mathf.Clamp01(((px - s.Ax) * dx + (pz - s.Az) * dz) / l2) : 0f;
                    float y = s.Ya + (s.Yb - s.Ya) * t; if (y < capY) capY = y;
                }
                float bestY = float.MaxValue, grpD = float.MaxValue, grpY = 0, planeY = float.MaxValue, bandD = float.MaxValue; int grp = int.MinValue; bool have = false;
                var cl = cells[Math.Min(gnz - 1, Math.Max(0, (int)((pz - z0) / BC))) * gnx + Math.Min(gnx - 1, Math.Max(0, (int)((px - x0) / BC)))]; int cn = cl == null ? 0 : cl.Count;
                for (int k = 0; k <= cn; k++)
                {
                    if (k == cn || (grp != int.MinValue && bs[cl[k]].Grp != grp))
                    {
                        if (grpD != float.MaxValue) { if (!have || grpY < bestY) bestY = grpY; have = true; }
                        grpD = float.MaxValue;
                        if (k == cn) break;
                    }
                    BandSeg s = bs[cl[k]]; grp = s.Grp;
                    float box = s.R * 1.5f + Math.Max(reachM, FlatMarginM);   // mitre corners reach up to ~1.4 x the band half width from the station
                    if (px < Math.Min(s.Ax, s.Bx) - box || px > Math.Max(s.Ax, s.Bx) + box || pz < Math.Min(s.Az, s.Bz) - box || pz > Math.Max(s.Az, s.Bz) + box) continue;
                    // eff: the pre-RG-223 rule (centreline distance - half width, within half + shoulder + FlatMarginM), the scatter keeps its look
                    float cqx, cqz, c2 = s.Tri ? float.MaxValue : SegDist2(px, pz, s.Ax, s.Az, s.Bx, s.Bz, out cqx, out cqz), er = s.R + FlatMarginM;
                    if (c2 < er * er) { float e = (float)Math.Sqrt(c2) - (s.R - ShoulderM); if (e < effMin) effMin = e; }
                    float y, d = BandDist(ref s, px, pz, out y);
                    if (d >= reachM) continue;
                    if (d < bandD) bandD = d;
                    if (d < grpD - 1e-3f || (d < grpD + 1e-3f && y < grpY)) { grpD = d; grpY = y; }   // nearest band point per road; overlapping quads (inner side of a bend): the lower
                    // invariant I4 on a band that is not one plane (a sag, a steep bend, a junction leg): the piece's own plane evaluated at the point. Every terrain vertex of a triangle
                    // that holds a band point P of this piece is in reach, so with all of them at or below the piece plane the triangle is at or below the band at P (planes are linear)
                    float pl = s.Node ? s.Ya : SegPlane(ref s, px, pz, y);
                    if (pl < y - 0.005f && lat > 0 && !TouchesIncident(ref s, xs, zs, i, lat)) pl = y;   // the piece plane binds only through a lattice triangle of this vertex that touches the piece
                    if (pl < planeY) planeY = pl;
                }
                if (have)
                {
                    float pb = Math.Max(Math.Min(bestY, planeY), bestY - PlaneCapM); bench[i] = pb - FlatBiasM;
                    float low = bestY - pb; if (low > 0.02f && bandD > 0f) { st.PlaneLowered++; if (low > 0.1f) st.Over10++; if (low > 0.3f) st.Over30++; if (low > 1f) st.Over100++; st.PlaneLoweredSum += low; if (low > st.PlaneLoweredMax) st.PlaneLoweredMax = low; }
                }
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
