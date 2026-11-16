using System;
using System.Collections.Generic;
using System.Diagnostics;
using NightRacer.Streaming;
using UnityEngine;
using UnityEngine.Rendering;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-119 (W5b-1): the ground follows the generator's carved terrain T(x, z) (WG.TerrainModel.Height, the only height to draw and collide).
    //  * near tile: 65 x 65 vertices per 256 m sector (4 m), holes (tunnel portals) left out, normals by central differences from a one-sample ring around the tile
    //    (seam-continuous), a 2 m skirt along the tile edges. All of it is pure data (BuildGround) and runs on a worker thread; the main thread only uploads the mesh.
    //  * road bench: a 4 m grid cannot follow the 1:1.5 cut / fill slope that starts 1.5 m outside the road (the chord of the cell straddling the kink lies up to ~0.6 m ABOVE
    //    the road edge in a cut = ground over the road). Every grid vertex within (half width + shoulder + 5.7 m) of a ground road is therefore set to the road height - 3 cm (the lowest one if several roads are in reach).
    //    Bridges (viaducts, crossings) and tunnels are skipped: there the terrain is natural / the road is far above or below it.
    //  * far ring (FarRing): 32 m chunks per sector over the spec square around the camera, a chunk is hidden while its near sector is loaded.
    public sealed partial class WorldGenMap
    {
        public const float TileStep = 4f, SkirtM = 2f, FlatMarginM = 5.7f, FlatBiasM = 0.03f, CapTaperM = 1.5f;
        public WG.TerrainModel Terrain;   // read-only after Generator.Run; null / disabled = the flat quad of RG-115..117
        public bool TerrainOn { get { return Terrain != null && Terrain.Enabled; } }
        public float GroundY(double x, double z) { return TerrainOn ? (float)Terrain.Height(x, z) : 0f; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct GVert { public Vector3 P, N; public Vector2 Uv; }

        public sealed class GroundData
        {
            public Vector3[] Pos, Nor;
            public Vector2[] Uv;
            public int[] Idx;
            public GVert[] Verts; public ushort[] Idx16; public Bounds Box;   // ready for Mesh.SetVertexBufferData / SetIndexBufferData (no per-array conversion, no bounds recalculation on the main thread)
            public bool[] Omit;   // RG-120: per grid vertex, a tile triangle with this vertex is left out (portal pit)
            public int Tris, HoleVerts, FlatVerts, PitTris, PitWalls;   // RG-120: pit floor triangles / wall column quads at the portals
            public double Ms;
        }

        struct FlatSeg { public float Ax, Az, Bx, Bz, Ya, Yb, R; public bool Cap; public int Grp; }   // Grp: the road edge id (a node patch disc: -1 - node); RG-180: a vertex takes the NEAREST segment's height per group, then the lowest group   // Cap: a bridge span, the terrain is only kept below the deck underside

        // RG-119 rework 2: a tunnel segment; a grid vertex whose nearest point on the tunnel polyline is inside the tunnel (not the portal end point) is never benched (the bench would lift the tile over the descending tunnel road).
        struct TunSeg { public float Ax, Az, Bx, Bz, R, Ya, Yb, Half; public bool FirstOfEdge, LastOfEdge, Portal; }   // RG-120: Ya / Yb = ribbon centre y (Lift included), Half = road half width

        void CollectFlat(SectorId id, List<FlatSeg> l, List<TunSeg> tun)
        {
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var n = new SectorId(id.X + dx, id.Z + dz);
                    List<long> sl;
                    if (segs.TryGetValue(n, out sl))
                        foreach (long p in sl)
                        {
                            Geo g = geo[(int)(p >> 20)]; int k = (int)(p & 0xFFFFF);
                            if (Graph.Edges[g.Edge].Span == "tunnel")
                            {
                                tun.Add(new TunSeg { Ax = (float)g.X[k], Az = (float)g.Z[k], Bx = (float)g.X[k + 1], Bz = (float)g.Z[k + 1], R = (float)g.Half + ShoulderM + FlatMarginM, Ya = (float)g.Y[k], Yb = (float)g.Y[k + 1], Half = (float)g.Half, FirstOfEdge = k == 0, LastOfEdge = k + 2 >= g.X.Length, Portal = (k == 0 && g.PortalA) || (k + 2 >= g.X.Length && g.PortalB) });
                                continue;
                            }
                            bool bridge = g.Bridge;
                            l.Add(new FlatSeg { Ax = (float)g.X[k], Az = (float)g.Z[k], Bx = (float)g.X[k + 1], Bz = (float)g.Z[k + 1], Ya = (float)g.Y[k] - Lift - (bridge ? DeckThickM + 0.1f : 0f), Yb = (float)g.Y[k + 1] - Lift - (bridge ? DeckThickM + 0.1f : 0f), R = (float)g.Half + (bridge ? 0.6f : ShoulderM), Cap = bridge, Grp = g.Edge });
                        }
                    List<int> pl;
                    if (patches.TryGetValue(n, out pl))
                        foreach (int node in pl)
                        {
                            bool ground = false; double half = 0;   // a node where a bridge meets a ground road is flattened too (the abutment: the green wedge of the first shots)
                            foreach (int ei in incident[node]) { if (Graph.Edges[ei].Span == "ground") ground = true; half = Math.Max(half, Graph.Edges[ei].WidthM * 0.5); }
                            if (!ground) continue;
                            WG.GNode gn = Graph.Nodes[node];
                            l.Add(new FlatSeg { Ax = (float)gn.P.X, Az = (float)gn.P.Z, Bx = (float)gn.P.X, Bz = (float)gn.P.Z, Ya = (float)gn.Y, Yb = (float)gn.Y, R = (float)half + 2f + ShoulderM, Grp = -1 - node });
                        }
                }
        }

        // heights h of a w x w grid with origin (ox, oz) and spacing TileStep; returns the number of vertices changed
        static int Flatten(float[] h, int w, double ox, double oz, List<FlatSeg> segList, List<TunSeg> tun)
        {
            var bestD = new float[w * w]; var bestY = new float[w * w]; var capY = new float[w * w]; var capIn = new bool[w * w];   // RG-180: the cap's own footprint + CapTaperM
            for (int i = 0; i < bestD.Length; i++) { bestD[i] = float.MaxValue; capY[i] = float.MaxValue; }
            // vertices on the tunnel side of a portal keep the carved height: nearest point on the WHOLE tunnel polyline (all segments), not a portal end point and deeper than one cell
            var tunD2 = new float[w * w]; var tunR2 = new float[w * w]; var tunEnd = new bool[w * w];
            for (int i = 0; i < tunD2.Length; i++) tunD2[i] = float.MaxValue;
            foreach (TunSeg s in tun)
            {
                float reach = s.R;
                int ix0 = Math.Max(0, (int)Math.Floor((Math.Min(s.Ax, s.Bx) - reach - ox) / TileStep)), ix1 = Math.Min(w - 1, (int)Math.Ceiling((Math.Max(s.Ax, s.Bx) + reach - ox) / TileStep));
                int iz0 = Math.Max(0, (int)Math.Floor((Math.Min(s.Az, s.Bz) - reach - oz) / TileStep)), iz1 = Math.Min(w - 1, (int)Math.Ceiling((Math.Max(s.Az, s.Bz) + reach - oz) / TileStep));
                float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, l2 = dx * dx + dz * dz, len = (float)Math.Sqrt(l2);
                for (int iz = iz0; iz <= iz1; iz++)
                    for (int ix = ix0; ix <= ix1; ix++)
                    {
                        float px = (float)(ox + ix * TileStep), pz = (float)(oz + iz * TileStep);
                        float raw = l2 > 1e-6f ? ((px - s.Ax) * dx + (pz - s.Az) * dz) / l2 : 0f;
                        float t = Mathf.Clamp01(raw);
                        float ex = px - (s.Ax + dx * t), ez = pz - (s.Az + dz * t), d2 = ex * ex + ez * ez;
                        int i = iz * w + ix;
                        if (d2 >= tunD2[i]) continue;
                        tunD2[i] = d2; tunR2[i] = s.R * s.R;
                        // portal end point, or the first cell inside the portal (a vetoed vertex right at the plane leaves a chord ramp across the road corner of the approach road)
                        tunEnd[i] = (s.FirstOfEdge && raw * len < TileStep) || (s.LastOfEdge && (1f - raw) * len < TileStep);
                    }
            }
            var inTunnel = new bool[w * w];
            for (int i = 0; i < inTunnel.Length; i++) inTunnel[i] = tunD2[i] < tunR2[i] && !tunEnd[i];
            // RG-180: the bench height at a vertex is the height of the NEAREST point of each road (edge), then the lowest road wins (ramps side by side). Before, the lowest of ALL segments in reach won:
            // on a 5.7 % grade a vertex took the road height 10 m downhill (reach = outline + 5.7 m) = a ground plateau 15-60 cm below the shoulder, a head-on kerb (edge_step).
            segList.Sort((a, b) => a.Grp.CompareTo(b.Grp));
            var grpD = new float[w * w]; var grpY = new float[w * w]; var touched = new List<int>();
            for (int i = 0; i < grpD.Length; i++) grpD[i] = float.MaxValue;
            for (int si = 0; si <= segList.Count; si++)
            {
                if (touched.Count > 0 && (si == segList.Count || segList[si].Grp != segList[si - 1].Grp))
                {
                    foreach (int i in touched) { if (bestD[i] == float.MaxValue || grpY[i] < bestY[i]) bestY[i] = grpY[i]; bestD[i] = 0f; grpD[i] = float.MaxValue; }
                    touched.Clear();
                }
                if (si == segList.Count) break;
                FlatSeg s = segList[si];
                float reach = s.R + FlatMarginM, r2 = reach * reach;
                int ix0 = Math.Max(0, (int)Math.Floor((Math.Min(s.Ax, s.Bx) - reach - ox) / TileStep)), ix1 = Math.Min(w - 1, (int)Math.Ceiling((Math.Max(s.Ax, s.Bx) + reach - ox) / TileStep));
                int iz0 = Math.Max(0, (int)Math.Floor((Math.Min(s.Az, s.Bz) - reach - oz) / TileStep)), iz1 = Math.Min(w - 1, (int)Math.Ceiling((Math.Max(s.Az, s.Bz) + reach - oz) / TileStep));
                float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, l2 = dx * dx + dz * dz;
                for (int iz = iz0; iz <= iz1; iz++)
                    for (int ix = ix0; ix <= ix1; ix++)
                    {
                        float px = (float)(ox + ix * TileStep), pz = (float)(oz + iz * TileStep);
                        float t = l2 > 1e-6f ? Mathf.Clamp01(((px - s.Ax) * dx + (pz - s.Az) * dz) / l2) : 0f;
                        float ex = px - (s.Ax + dx * t), ez = pz - (s.Az + dz * t), d2 = ex * ex + ez * ez;
                        int i = iz * w + ix;
                        if (inTunnel[i]) continue;
                        if (d2 < r2)
                        {
                            float y = s.Ya + (s.Yb - s.Ya) * t;
                            if (s.Cap) { if (y < capY[i]) { capY[i] = y; capIn[i] = d2 <= (s.R + CapTaperM) * (s.R + CapTaperM); } }
                            else { if (grpD[i] == float.MaxValue) touched.Add(i); if (d2 < grpD[i]) { grpD[i] = d2; grpY[i] = y; } }   // nearest point per road; the LOWEST road in reach wins: where two ground roads at different heights run side by side (interchange ramps) the tile stays under both
                        }
                    }
            }
            int changed = 0;
            for (int i = 0; i < h.Length; i++)
            {
                if (bestD[i] != float.MaxValue) { h[i] = bestY[i] - FlatBiasM; changed++; }
                if (capY[i] < h[i] && (capIn[i] || bestD[i] == float.MaxValue)) { h[i] = capY[i]; changed++; }   // RG-180: a vertex of a ground road's bench outside the deck footprint keeps the bench: the cap's drop beside the approach road was a 0.3-1.0 m ledge
            }
            return changed;
        }

        // pure data, thread-safe (reads only immutable state); one worker call per sector
        public GroundData BuildGround(SectorId id)
        {
            long t0 = Stopwatch.GetTimestamp();
            float x0 = Grid.MinX(id), z0 = Grid.MinZ(id);
            int n = (int)(CellSize / TileStep), w = n + 1, rw = n + 3;   // 64 cells, 65 vertices; the sampled ring tile has 67
            WG.TerrainTile tile = Terrain.SampleTile(x0 - TileStep, z0 - TileStep, CellSize + 2 * TileStep, TileStep);
            float[] h = tile.Heights;
            var fs = new List<FlatSeg>();
            var tun = new List<TunSeg>();
            CollectFlat(id, fs, tun);
            var gd = new GroundData();
            gd.FlatVerts = fs.Count > 0 ? Flatten(h, rw, x0 - TileStep, z0 - TileStep, fs, tun) : 0;
            bool[] holes = tile.Holes;
            if (!LegacyGeometry && PortalNear(tun, x0, z0)) holes = DilateHoles(holes, rw, x0 - TileStep, z0 - TileStep);   // RG-120: one vertex wider, so no kept triangle covers a sliver of the mouth footprint
            gd.Omit = new bool[w * w];
            for (int j = 0; j < w; j++) for (int i = 0; i < w; i++) gd.Omit[j * w + i] = holes[(j + 1) * rw + i + 1];
            int omitted = 0;
            if (tun.Count > 0) for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { if (TriOmitted(holes, rw, i, j, 0)) omitted++; if (TriOmitted(holes, rw, i, j, 1)) omitted++; }
            int nv = w * w + 4 * w;
            int nvCap = nv + omitted * 120;   // RG-120: room for the portal pit (floor corners + wall strips); RG-130: + door-boundary pairs and roof-bend columns per wall edge (trimmed to nv below)
            gd.Pos = new Vector3[nvCap]; gd.Nor = new Vector3[nvCap]; gd.Uv = new Vector2[nvCap];
            for (int j = 0; j < w; j++)
                for (int i = 0; i < w; i++)
                {
                    int v = j * w + i, q = (j + 1) * rw + i + 1;
                    float x = x0 + i * TileStep, z = z0 + j * TileStep;
                    gd.Pos[v] = new Vector3(x, h[q], z);
                    gd.Nor[v] = new Vector3((h[q - 1] - h[q + 1]) / (2f * TileStep), 1f, (h[q - rw] - h[q + rw]) / (2f * TileStep)).normalized;
                    gd.Uv[v] = new Vector2(x / 4f, z / 4f);
                    if (holes[q]) gd.HoleVerts++;
                }
            var idx = new List<int>(n * n * 6 + 4 * n * 6);
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = j * w + i, b = (j + 1) * w + i, c = (j + 1) * w + i + 1, d = j * w + i + 1;
                    int q = (j + 1) * rw + i + 1;
                    bool ha = holes[q], hb = holes[q + rw], hc = holes[q + rw + 1], hd = holes[q + 1];
                    if (!(ha || hb || hc)) { idx.Add(a); idx.Add(b); idx.Add(c); }   // clockwise seen from above: front face up
                    if (!(ha || hc || hd)) { idx.Add(a); idx.Add(c); idx.Add(d); }
                }
            // skirt: a copy of every edge vertex 2 m lower, a strip facing outwards
            int next = w * w;
            for (int side = 0; side < 4; side++)
            {
                Vector3 outward = side == 0 ? new Vector3(0, 0, -1) : side == 1 ? new Vector3(0, 0, 1) : side == 2 ? new Vector3(-1, 0, 0) : new Vector3(1, 0, 0);
                int first = next;
                for (int k = 0; k < w; k++)
                {
                    int top = side == 0 ? k : side == 1 ? n * w + k : side == 2 ? k * w : k * w + n;
                    gd.Pos[next] = gd.Pos[top] + Vector3.down * SkirtM; gd.Nor[next] = gd.Nor[top]; gd.Uv[next] = gd.Uv[top];
                    next++;
                }
                for (int k = 0; k < n; k++)
                {
                    int t0i = side == 0 ? k : side == 1 ? n * w + k : side == 2 ? k * w : k * w + n;
                    int t1i = side == 0 ? k + 1 : side == 1 ? n * w + k + 1 : side == 2 ? (k + 1) * w : (k + 1) * w + n;
                    int b0 = first + k, b1 = first + k + 1;
                    AddOutward(gd, idx, t0i, t1i, b1, outward);
                    AddOutward(gd, idx, t0i, b1, b0, outward);
                }
            }
            if (omitted > 0 && !LegacyGeometry) { PortalPit(gd, idx, holes, h, rw, n, x0, z0, tun, ref next); nv = next; }
            gd.Idx = idx.ToArray(); gd.Tris = gd.Idx.Length / 3;
            gd.Idx16 = new ushort[gd.Idx.Length];
            for (int i = 0; i < gd.Idx.Length; i++) gd.Idx16[i] = (ushort)gd.Idx[i];
            gd.Verts = new GVert[nv];
            Vector3 lo = gd.Pos[0], hi = gd.Pos[0];
            for (int i = 0; i < nv; i++)
            {
                gd.Verts[i] = new GVert { P = gd.Pos[i], N = gd.Nor[i], Uv = gd.Uv[i] };
                lo = Vector3.Min(lo, gd.Pos[i]); hi = Vector3.Max(hi, gd.Pos[i]);
            }
            gd.Box = new Bounds((lo + hi) * 0.5f, hi - lo);
            gd.Ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            return gd;
        }

        // RG-119 acceptance check ("no ground over the road"): road ribbon samples (centre and both edges, every ~2 m) of the sector against the near tile (triangle interpolation).
        // A ground road must be >= the tile; a bridge deck underside must be >= the tile. Pure data, no Unity objects.
        public sealed class GroundCheckResult { public int Samples, OverGround, OverBridge; public float MaxOver; public string Worst = ""; }

        public GroundCheckResult CheckGround(SectorId id, GroundData gd)
        {
            var r = new GroundCheckResult();
            if (gd == null) return r;
            float x0 = Grid.MinX(id), z0 = Grid.MinZ(id);
            int n = (int)(CellSize / TileStep), w = n + 1;
            var all = new List<long>();
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    List<long> sl;
                    if (segs.TryGetValue(new SectorId(id.X + dx, id.Z + dz), out sl)) all.AddRange(sl);   // a segment belongs to the sector of its start but may reach into this tile
                }
            foreach (long p in all)
            {
                Geo g = geo[(int)(p >> 20)]; int k = (int)(p & 0xFFFFF);
                if (Graph.Edges[g.Edge].Span == "tunnel") continue;
                double len = Math.Sqrt((g.X[k + 1] - g.X[k]) * (g.X[k + 1] - g.X[k]) + (g.Z[k + 1] - g.Z[k]) * (g.Z[k + 1] - g.Z[k]));
                int steps = Math.Max(1, (int)Math.Ceiling(len / 2.0));
                for (int si = 0; si <= steps; si++)
                {
                    double t = (double)si / steps;
                    for (int lat = -1; lat <= 1; lat++)
                    {
                        double off = lat * g.Half;
                        double x = g.X[k] + (g.X[k + 1] - g.X[k]) * t + (g.Nx[k] * (1 - t) + g.Nx[k + 1] * t) * off;
                        double z = g.Z[k] + (g.Z[k + 1] - g.Z[k]) * t + (g.Nz[k] * (1 - t) + g.Nz[k + 1] * t) * off;
                        float fx = (float)(x - x0) / TileStep, fz = (float)(z - z0) / TileStep;
                        int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
                        if (i < 0 || j < 0 || i >= n || j >= n) continue;
                        float u = fx - i, v = fz - j;
                        float ha = gd.Pos[j * w + i].y, hb = gd.Pos[(j + 1) * w + i].y, hc = gd.Pos[(j + 1) * w + i + 1].y, hd = gd.Pos[j * w + i + 1].y;
                        float th = u <= v ? ha + (hb - ha) * v + (hc - hb) * u : ha + (hd - ha) * u + (hc - hd) * v;   // triangles (a,b,c) and (a,c,d)
                        float ry = (float)(g.Y[k] + (g.Y[k + 1] - g.Y[k]) * t) - (g.Bridge ? DeckThickM : 0f);
                        r.Samples++;
                        float over = th - ry;
                        if (over > 0.005f)
                        {
                            if (g.Bridge) r.OverBridge++; else r.OverGround++;
                            if (over > r.MaxOver) { r.MaxOver = over; r.Worst = (g.Bridge ? "bridge" : "ground") + " edge " + g.Edge + " at (" + x.ToString("F0") + ", " + z.ToString("F0") + ") tile " + th.ToString("F2") + " road " + ry.ToString("F2"); }
                        }
                    }
                }
            }
            return r;
        }

        static void AddOutward(GroundData gd, List<int> idx, int a, int b, int c, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(gd.Pos[b] - gd.Pos[a], gd.Pos[c] - gd.Pos[a]), outward) < 0f) { int t = b; b = c; c = t; }
            idx.Add(a); idx.Add(b); idx.Add(c);
        }
    }

    // Coarse ground for the horizon: one 256 m chunk per sector at 32 m, built lazily around the camera on the main thread (121 height samples + a small mesh each).
    public sealed class FarRing
    {
        public const float Step = 32f, FarStep = 64f, FarFromM = 1500f, SkirtM = 6f;   // 32 m chunks up to 1.5 km, 64 m beyond (fewer triangles)
        sealed class Chunk { public GameObject go; public Mesh mesh; }
        readonly WorldGenMap world; readonly Transform parent; readonly Material mat; readonly Func<SectorId, bool> isLoaded;
        readonly Dictionary<SectorId, Chunk> chunks = new Dictionary<SectorId, Chunk>();
        readonly List<SectorId> pending = new List<SectorId>(), drop = new List<SectorId>();
        Vector3 planFrom = new Vector3(1e9f, 0, 1e9f);
        public float RadiusM;
        public int Created, Active, Triangles;
        public double BuildMsTotal, BuildMsMax;

        public FarRing(WorldGenMap world, Transform parent, Material mat, float radiusM, Func<SectorId, bool> isLoaded)
        {
            this.world = world; this.parent = parent; this.mat = mat; RadiusM = radiusM; this.isLoaded = isLoaded;
        }

        public int Count { get { return chunks.Count; } }

        // budget = chunks created at most per call (int.MaxValue: build everything in range, shots)
        public void Update(Vector3 cam, int budget)
        {
            float mx = cam.x - planFrom.x, mz = cam.z - planFrom.z;
            if (mx * mx + mz * mz > 96f * 96f) Replan(cam);
            int made = 0; long t0 = Stopwatch.GetTimestamp();
            while (pending.Count > 0 && made < budget)
            {
                if (budget != int.MaxValue && made > 0 && (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency > 0.8) break;   // at most ~1 ms of chunk building per frame
                SectorId id = pending[pending.Count - 1]; pending.RemoveAt(pending.Count - 1);
                if (!chunks.ContainsKey(id)) { Create(id); made++; }
            }
            int active = 0;
            foreach (KeyValuePair<SectorId, Chunk> kv in chunks)
            {
                bool want = !isLoaded(kv.Key);
                if (kv.Value.go.activeSelf != want) kv.Value.go.SetActive(want);
                if (want) active++;
            }
            Active = active;
        }

        void Replan(Vector3 cam)
        {
            planFrom = cam;
            float cs = WorldGenMap.CellSize, lim = (float)world.Spec.Half + cs;
            int x0 = Mathf.FloorToInt((cam.x - RadiusM) / cs), x1 = Mathf.FloorToInt((cam.x + RadiusM) / cs), z0 = Mathf.FloorToInt((cam.z - RadiusM) / cs), z1 = Mathf.FloorToInt((cam.z + RadiusM) / cs);
            pending.Clear();
            var dist = new Dictionary<SectorId, float>();
            for (int iz = z0; iz <= z1; iz++)
                for (int ix = x0; ix <= x1; ix++)
                {
                    float cx = (ix + 0.5f) * cs, cz = (iz + 0.5f) * cs;
                    if (Mathf.Abs(cx) > lim || Mathf.Abs(cz) > lim) continue;
                    float d = Mathf.Sqrt((cx - cam.x) * (cx - cam.x) + (cz - cam.z) * (cz - cam.z));
                    if (d > RadiusM) continue;
                    var id = new SectorId(ix, iz);
                    if (!chunks.ContainsKey(id)) { pending.Add(id); dist[id] = d; }
                }
            pending.Sort((a, b) => dist[b].CompareTo(dist[a]));   // nearest last = created first
            drop.Clear();
            foreach (KeyValuePair<SectorId, Chunk> kv in chunks)
            {
                float cx = (kv.Key.X + 0.5f) * cs, cz = (kv.Key.Z + 0.5f) * cs;
                if (Mathf.Sqrt((cx - cam.x) * (cx - cam.x) + (cz - cam.z) * (cz - cam.z)) > RadiusM + 600f) drop.Add(kv.Key);
            }
            foreach (SectorId id in drop) { UnityEngine.Object.Destroy(chunks[id].go); UnityEngine.Object.Destroy(chunks[id].mesh); chunks.Remove(id); }
        }

        void Create(SectorId id)
        {
            long t0 = Stopwatch.GetTimestamp();
            float x0 = world.Grid.MinX(id), z0 = world.Grid.MinZ(id);
            float cdx = x0 + WorldGenMap.CellSize * 0.5f - planFrom.x, cdz = z0 + WorldGenMap.CellSize * 0.5f - planFrom.z;
            float Step = cdx * cdx + cdz * cdz > FarFromM * FarFromM ? FarStep : FarRing.Step;
            int n = (int)(WorldGenMap.CellSize / Step), w = n + 1, rw = n + 3;
            var h = new float[rw * rw];
            for (int j = 0; j < rw; j++) for (int i = 0; i < rw; i++) h[j * rw + i] = world.GroundY(x0 + (i - 1) * Step, z0 + (j - 1) * Step);
            int nv = w * w + 4 * w;
            var pos = new Vector3[nv]; var nor = new Vector3[nv]; var uv = new Vector2[nv];
            var idx = new List<int>(n * n * 6 + 4 * n * 6);
            for (int j = 0; j < w; j++)
                for (int i = 0; i < w; i++)
                {
                    int v = j * w + i;
                    float x = x0 + i * Step, z = z0 + j * Step;
                    pos[v] = new Vector3(x, h[(j + 1) * rw + i + 1], z);
                    nor[v] = new Vector3((h[(j + 1) * rw + i] - h[(j + 1) * rw + i + 2]) / (2f * Step), 1f, (h[j * rw + i + 1] - h[(j + 2) * rw + i + 1]) / (2f * Step)).normalized;
                    uv[v] = new Vector2(x / Step, z / Step);
                }
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = j * w + i, b = (j + 1) * w + i, c = (j + 1) * w + i + 1, d = j * w + i + 1;
                    idx.Add(a); idx.Add(b); idx.Add(c); idx.Add(a); idx.Add(c); idx.Add(d);
                }
            int next = w * w;
            for (int side = 0; side < 4; side++)
            {
                Vector3 outward = side == 0 ? new Vector3(0, 0, -1) : side == 1 ? new Vector3(0, 0, 1) : side == 2 ? new Vector3(-1, 0, 0) : new Vector3(1, 0, 0);
                int first = next;
                for (int k = 0; k < w; k++)
                {
                    int top = side == 0 ? k : side == 1 ? n * w + k : side == 2 ? k * w : k * w + n;
                    pos[next] = pos[top] + Vector3.down * SkirtM; nor[next] = nor[top]; uv[next] = uv[top]; next++;
                }
                for (int k = 0; k < n; k++)
                {
                    int ta = side == 0 ? k : side == 1 ? n * w + k : side == 2 ? k * w : k * w + n;
                    int tb = side == 0 ? k + 1 : side == 1 ? n * w + k + 1 : side == 2 ? (k + 1) * w : (k + 1) * w + n;
                    Out(pos, idx, ta, tb, first + k + 1, outward); Out(pos, idx, ta, first + k + 1, first + k, outward);
                }
            }
            var mesh = new Mesh { name = "far " + id };
            mesh.SetVertices(pos); mesh.SetNormals(nor); mesh.SetUVs(0, uv); mesh.SetIndices(idx, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            var go = new GameObject("Far " + id); go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat; mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            chunks[id] = new Chunk { go = go, mesh = mesh };
            Created++; Triangles += idx.Count / 3;
            double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            BuildMsTotal += ms; if (ms > BuildMsMax) BuildMsMax = ms;
        }

        static void Out(Vector3[] pos, List<int> idx, int a, int b, int c, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]), outward) < 0f) { int t = b; b = c; c = t; }
            idx.Add(a); idx.Add(b); idx.Add(c);
        }
    }
}
