using System.Collections.Generic;
using NightRacer.Streaming;
using UnityEngine;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-122 flood pass: what a car can reach from the road. Seeds every 2 m along every road edge of the centre sector (lane centre and both lane edges),
    // breadth-first over a 2 m grid (8 neighbours) up to ReachM from the nearest road edge, inside the centre sector + 64 m (the rest of the 3 x 3 is loaded).
    // A cell is (ix, iz, level): bridges, the road under them and a tunnel under its lid are different cells of the same column.
    // Move c -> n when n has ground (a ray down from c's height + 2.5 m), n's slope <= 35 deg, the car-sized clearance above n is free (sphere r 0.3 m up to 1.6 m),
    // and the height change departs from the local grade by at most +0.3 m (up) / -1.0 m (down: a car can drop off a kerb-sized ledge, not climb it).
    // Defects (only for cells of the centre sector, so each place is reported once over the walk):
    //   fall_off       a reached cell whose neighbour has no ground within 20 m below (portal hole edge: known, RG-120; deck edge of a bridge: bridge_edge)
    //   wall_in_lane   a non-road face with normal.y < 0.7 inside the lane width, hit by a 0.3 m sphere at 0.8 / 1.2 m above the road (RG-099 probe logic)
    //   low_clearance  a ray up from the road hits something below 4.5 m
    //   step           consecutive lane-centre hits (2 m apart) depart from the profile grade by more than 5 cm
    //   trap           count of reached off-road cells with no way back to the road
    //   road_missing   a tunnel-road seed finds no road within 0.3 m of the profile (the rain only sees the lid there)
    //   ground_in_tunnel  a tunnel-road seed hits terrain above the profile (the portal mouth's tile on the lane; RG-120)
    public sealed class WorldGenSweepFlood
    {
        public const float Cell = 2f, MaxUp = 0.3f, MaxDown = 1.0f, MinNy = 0.8191f, ReachM = 60f, ClearM = 1.6f, Radius = 0.3f, LowClearM = 4.5f, StepTol = 0.05f, FallM = 20f, Above = 2.5f, Margin = 64f;
        struct C { public int Ix, Iz, Next; public float Y; public Vector3 N; public bool Road, Blocked, Reached, Back, Fell; }
        readonly List<C> cells = new List<C>();
        readonly Dictionary<long, int> head = new Dictionary<long, int>();
        readonly List<int> eFrom = new List<int>(), eTo = new List<int>(), queue = new List<int>();
        readonly List<SweepRoads.Hit> hits = new List<SweepRoads.Hit>();
        readonly Vector3[] dirs = new Vector3[8];
        public long Seeds, SeedsOffRoad, Cells, Reached, RoadCells, OffCells, Traps, RejectSlope, RejectUp, RejectDown, RejectClear, Walls, StepSamples, MaxCellsPerStep;
        float wx0, wz0, wx1, wz1, sx0, sz0, sx1, sz1;
        // RG-180 edge pass: histogram of the climb height at 0.5 m outside the road outline per (class|kind); bins: <=2 cm, <=8 cm, <=20 cm, <=50 cm, >50 cm, plus ground lower than the edge by <= 2 cm (flush) is bin 0
        public readonly SortedDictionary<string, long[]> EdgeHist = new SortedDictionary<string, long[]>();
        public readonly List<string> EdgeRows = new List<string>();
        public long EdgeStations, EdgeOver, EdgeSkipped, EdgeSteep;

        public WorldGenSweepFlood()
        {
            for (int i = 0; i < 8; i++) { float a = i * Mathf.PI / 4f; dirs[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); }
        }

        bool InCentre(float x, float z) { return x >= sx0 && x < sx1 && z >= sz0 && z < sz1; }

        public void Run(SweepCtx c)
        {
            cells.Clear(); head.Clear(); eFrom.Clear(); eTo.Clear(); queue.Clear();
            sx0 = c.World.Grid.MinX(c.Centre); sz0 = c.World.Grid.MinZ(c.Centre); sx1 = sx0 + WorldGenMap.CellSize; sz1 = sz0 + WorldGenMap.CellSize;
            wx0 = sx0 - Margin; wz0 = sz0 - Margin; wx1 = sx1 + Margin; wz1 = sz1 + Margin;
            SeedRoads(c);
            EdgeSteps(c);
            for (int qi = 0; qi < queue.Count; qi++)
            {
                int ci = queue[qi];
                C cc = cells[ci];
                float cx = cc.Ix * Cell + Cell * 0.5f, cz = cc.Iz * Cell + Cell * 0.5f;
                bool centre = InCentre(cx, cz);
                for (int d = 0; d < 8; d++)
                {
                    int dx = d == 0 || d == 1 || d == 7 ? 1 : d == 3 || d == 4 || d == 5 ? -1 : 0;
                    int dz = d >= 1 && d <= 3 ? 1 : d >= 5 ? -1 : 0;
                    int nix = cc.Ix + dx, niz = cc.Iz + dz;
                    float nx = nix * Cell + Cell * 0.5f, nz = niz * Cell + Cell * 0.5f;
                    if (nx < wx0 || nx > wx1 || nz < wz0 || nz > wz1) continue;
                    if (c.Roads.EdgeDist(nx, nz) > ReachM) continue;
                    int ni = Probe(c, nix, niz, cc.Y);
                    // ground far above the neighbour: a wall (not reachable from here) - unless c itself lies under the terrain (a tunnel): then that ground is the lid and below is void
                    if (ni == -2 && !Covered(c, cx, cc.Y, cz)) continue;
                    if (ni < 0)
                    {
                        if (Barrier(c, cx, cc.Y, cz, nx, nz)) continue;   // RG-120: tube wall / railing between the cells: a car cannot leave that way
                        if (centre && !cc.Fell)
                        {
                            cc.Fell = true; cells[ci] = cc;
                            FallOff(c, cx, cc.Y, cz, nx, nz);
                        }
                        continue;
                    }
                    C n = cells[ni];
                    // RG-139 step-down: a valid neighbour lower than the local grade allows (beyond MaxUp) is a ledge: a barrier between the cells blocks it like the empty-neighbour branch
                    if (StepDown(cc, n, dx * Cell, dz * Cell) && Barrier(c, cx, cc.Y, cz, nx, nz)) continue;
                    if (!Allowed(cc, n, dx * Cell, dz * Cell)) continue;
                    eFrom.Add(ci); eTo.Add(ni);
                    if (!n.Reached) { n.Reached = true; cells[ni] = n; queue.Add(ni); }
                }
            }
            // way back: reverse breadth-first from every reached road cell
            var rev = new Dictionary<int, List<int>>();
            for (int i = 0; i < eFrom.Count; i++) { List<int> l; if (!rev.TryGetValue(eTo[i], out l)) rev[eTo[i]] = l = new List<int>(2); l.Add(eFrom[i]); }
            var back = new List<int>();
            for (int i = 0; i < cells.Count; i++) if (cells[i].Reached && cells[i].Road) { C x = cells[i]; x.Back = true; cells[i] = x; back.Add(i); }
            for (int bi = 0; bi < back.Count; bi++)
            {
                List<int> l;
                if (!rev.TryGetValue(back[bi], out l)) continue;
                foreach (int p in l) if (!cells[p].Back) { C x = cells[p]; x.Back = true; cells[p] = x; back.Add(p); }
            }
            for (int i = 0; i < cells.Count; i++)
            {
                C x = cells[i];
                Cells++;
                if (!x.Reached) continue;
                float px = x.Ix * Cell + Cell * 0.5f, pz = x.Iz * Cell + Cell * 0.5f;
                if (!InCentre(px, pz)) continue;
                Reached++;
                if (x.Road) RoadCells++; else OffCells++;
                if (!x.Road && !x.Back) { Traps++; c.Sink.Add("trap", c, px, x.Y, pz, -1, -1f, 0f, "reached off-road cell with no way back to the road"); }   // RG-139: positioned (the gate and the inject can name the place)
            }
            if (cells.Count > MaxCellsPerStep) MaxCellsPerStep = cells.Count;
        }

        // RG-120: a tunnel wall or a viaduct barrier at the empty neighbour cell: a ray from the cell centre towards the neighbour (0.6 m past its centre) or a 0.8 m ray in any of the 8 directions
        // hits a structure face (the wall is only centimetres from the cell centre when the cell sits on the deck / shoulder edge; Physics.Overlap* and sphere casts do not see such a barrier).
        static bool Barrier(SweepCtx c, float cx, float cy, float cz, float nx, float nz)
        {
            Vector3 o = new Vector3(cx, cy + 0.5f, cz), d = new Vector3(nx - cx, 0f, nz - cz);
            RaycastHit h;
            if (UnityEngine.Physics.Raycast(o, d.normalized, out h, d.magnitude + 0.6f, c.Mask, QueryTriggerInteraction.Ignore) && WorldGenSweepRain.IsStructure(h.collider) && Mathf.Abs(h.normal.y) < 0.7f) return true;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f;
                if (UnityEngine.Physics.Raycast(o, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)), out h, 0.8f, c.Mask, QueryTriggerInteraction.Ignore) && WorldGenSweepRain.IsStructure(h.collider) && Mathf.Abs(h.normal.y) < 0.7f) return true;
            }
            return false;
        }

        static bool Covered(SweepCtx c, float x, float y, float z) { return c.World.TerrainOn && c.World.Terrain.Height(x, z) > y + 3f && UnityEngine.Physics.Raycast(new Vector3(x, y + 1f, z), Vector3.up, 120f, c.Mask, QueryTriggerInteraction.Ignore); }   // RG-120: the model says terrain above, and something is really there (not the open portal pit)

        void FallOff(SweepCtx c, float cx, float cy, float cz, float nx, float nz)
        {
            if (Covered(c, cx, cy, cz)) { c.Roads.Query(cx, cz, 0.5f, hits); int te = -1; float ts = -1f; foreach (SweepRoads.Hit h in hits) if (h.Tunnel) { te = h.Edge; ts = h.S; }
                c.Sink.Add("tunnel_edge", c, cx, cy, cz, te, ts, -99f, "under the terrain (tunnel without tube): nothing within 20 m below the neighbour (" + nx.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ", " + nz.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + "), terrain " + (c.World.Terrain.Height(cx, cz) - cy).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " m above", true, "RG-120"); return; }
            bool portal = c.World.TerrainOn && (c.World.Terrain.Hole(nx, nz) || c.World.Terrain.Hole(cx, cz) || NearHole(c, nx, nz));
            c.Roads.Query(cx, cz, 0.5f, hits);
            bool deck = false; int edge = -1; float s = -1f;
            foreach (SweepRoads.Hit h in hits) { edge = h.Edge; s = h.S; if (h.Bridge) deck = true; }
            if (portal) c.Sink.Add("fall_off", c, cx, cy, cz, edge, s, -99f, "portal hole edge towards (" + nx.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ", " + nz.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ")", true, "RG-120");
            else if (deck) c.Sink.Add("bridge_edge", c, cx, cy, cz, edge, s, -99f, "deck edge without railing, nothing within 20 m below (" + nx.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ", " + nz.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ")", false, "RG-120");
            else c.Sink.Add("fall_off", c, cx, cy, cz, edge, s, -99f, "no ground within 20 m below the neighbour (" + nx.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ", " + nz.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + ")");
        }

        // the portal hole of the tile is up to one 4 m cell wider than Hole(): a corner of the tile cell is in the hole
        static bool NearHole(SweepCtx c, float x, float z)
        {
            float x0 = Mathf.Floor(x / WorldGenMap.TileStep) * WorldGenMap.TileStep, z0 = Mathf.Floor(z / WorldGenMap.TileStep) * WorldGenMap.TileStep;
            WG.TerrainModel t = c.World.Terrain;
            return t.Hole(x0, z0) || t.Hole(x0 + WorldGenMap.TileStep, z0) || t.Hole(x0, z0 + WorldGenMap.TileStep) || t.Hole(x0 + WorldGenMap.TileStep, z0 + WorldGenMap.TileStep);
        }

        static bool StepDown(C a, C b, float dx, float dz)
        {
            Vector3 n = (a.N + b.N) * 0.5f;
            float pred = n.y > 1e-3f ? -(n.x * dx + n.z * dz) / n.y : 0f;
            return (b.Y - a.Y) - pred < -MaxUp;
        }

        bool Allowed(C a, C b, float dx, float dz)
        {
            if (b.N.y < MinNy) { RejectSlope++; return false; }
            if (b.Blocked) { RejectClear++; return false; }
            Vector3 n = (a.N + b.N) * 0.5f;
            float pred = n.y > 1e-3f ? -(n.x * dx + n.z * dz) / n.y : 0f;
            float dev = (b.Y - a.Y) - pred;
            if (dev > MaxUp) { RejectUp++; return false; }
            if (dev < -MaxDown) { RejectDown++; return false; }
            return true;
        }

        // the cell of column (ix, iz) at the level reachable from height yFrom; -1 = no ground within FallM below, -2 = the ground there is above yFrom + Above (a wall)
        int Probe(SweepCtx c, int ix, int iz, float yFrom)
        {
            long key = ((long)ix << 32) ^ (uint)iz;
            int best = -1; float bd = float.MaxValue;
            int hd;
            if (head.TryGetValue(key, out hd))
                for (int k = hd; k >= 0; k = cells[k].Next)
                {
                    float d = cells[k].Y - yFrom;
                    if (Mathf.Abs(d) <= Above && Mathf.Abs(d) < bd) { bd = Mathf.Abs(d); best = k; }
                }
            if (best >= 0) return best;
            float x = ix * Cell + Cell * 0.5f, z = iz * Cell + Cell * 0.5f;
            RaycastHit h;
            if (!UnityEngine.Physics.Raycast(new Vector3(x, yFrom + Above, z), Vector3.down, out h, Above + FallM + 2f, c.Mask, QueryTriggerInteraction.Ignore))
            {
                RaycastHit sky;
                if (UnityEngine.Physics.Raycast(new Vector3(x, yFrom + 80f, z), Vector3.down, out sky, 80f - Above, c.Mask, QueryTriggerInteraction.Ignore)) return -2;
                return -1;
            }
            return Add(c, key, ix, iz, h);
        }

        int Add(SweepCtx c, long key, int ix, int iz, RaycastHit h)
        {
            int hd;
            if (head.TryGetValue(key, out hd))
                for (int k = hd; k >= 0; k = cells[k].Next) if (Mathf.Abs(cells[k].Y - h.point.y) < 0.5f) return k;
            var x = new C { Ix = ix, Iz = iz, Y = h.point.y, N = h.normal, Road = c.Src.IsRoad(h.collider), Next = head.TryGetValue(key, out hd) ? hd : -1 };
            RaycastHit up;
            x.Blocked = UnityEngine.Physics.SphereCast(h.point + h.normal * (Radius + 0.05f), Radius, Vector3.up, out up, ClearM - 2f * Radius - 0.05f, c.Mask, QueryTriggerInteraction.Ignore);
            cells.Add(x);
            head[key] = cells.Count - 1;
            return cells.Count - 1;
        }

        static float[] LaneOffsets(float half)
        {
            if (half <= 1f) return new[] { 0f };
            float edge = half - 0.5f;
            int n = Mathf.CeilToInt(edge / 2f);
            var o = new float[1 + 2 * n];
            for (int k = 1; k <= n; k++) { o[2 * k - 1] = edge * k / n; o[2 * k] = -edge * k / n; }
            return o;
        }

        // ---------------------------------------------------------------------------------------------------- seeds + road checks
        void SeedRoads(SweepCtx c)
        {
            foreach (int ei in c.Roads.WindowEdges)
            {
                WG.GEdge e = c.Graph.Edges[ei];
                double len = c.Roads.LengthOf(ei);
                float half = (float)e.WidthM * 0.5f;
                // lane centre first (the step profile), then every <= 2 m across the width out to both edges - 0.5 m: with only centre + edges a
                // wall in the middle lane of a wide road stood between the probes (i5, 2026-11-03)
                float[] offs = LaneOffsets(half);
                bool blind = e.Span == "tunnel";   // the rain from above lands on the terrain lid: only the flood seed sees a missing tunnel road
                bool prevOk = false; float prevR = 0f;
                for (double s = 1.0; s < len - 0.5; s += Cell)
                {
                    Vector3 p, left;
                    c.Roads.At(ei, s, out p, out left);
                    if (!InCentre(p.x, p.z)) { prevOk = false; continue; }
                    for (int oi = 0; oi < offs.Length; oi++)
                    {
                        Vector3 q = p + left * offs[oi];
                        Seeds++;
                        RaycastHit h;
                        bool got = UnityEngine.Physics.Raycast(new Vector3(q.x, p.y + 2f, q.z), Vector3.down, out h, 4f, c.Mask, QueryTriggerInteraction.Ignore);
                        if (!got || !c.Src.IsRoad(h.collider) || Mathf.Abs(h.point.y - p.y) > WorldGenSweepRain.Tol)
                        {
                            SeedsOffRoad++;
                            // terrain above the profile inside the tunnel (t1: all 23 clusters within 17 m of a tunnel end, 0.6-1.5 m high: the mouth's tile lies on
                            // the lane) is an obstacle for RG-120, not a missing road; no hit / a hit below the profile is a missing tunnel road
                            if (blind) c.Sink.Add(got && !c.Src.IsRoad(h.collider) && h.point.y > p.y ? "ground_in_tunnel" : "road_missing", c, q.x, got ? h.point.y : p.y, q.z, ei, (float)s, got ? h.point.y - p.y : -99f, "tunnel road: " + (got ? (c.Src.IsRoad(h.collider) ? "road " : "first hit " + h.collider.name + " ") + (h.point.y - p.y).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m off the profile" : "no collider within 2 m below the profile"));
                            if (oi == 0) prevOk = false;
                            continue;   // the rain reports what is there instead of the road
                        }
                        if (oi == 0)
                        {
                            StepSamples++;
                            float r = h.point.y - p.y;
                            if (prevOk && Mathf.Abs(r - prevR) > StepTol) c.Sink.Add("step", c, q.x, h.point.y, q.z, ei, (float)s, r - prevR, "lane centre departs from the profile grade by " + ((r - prevR) * 100f).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " cm over 2 m");
                            prevOk = true; prevR = r;
                        }
                        Lane(c, h.point, e, ei, (float)s);
                        int ix = Mathf.FloorToInt(q.x / Cell), iz = Mathf.FloorToInt(q.z / Cell);
                        int ci = Probe(c, ix, iz, h.point.y);
                        if (ci >= 0 && !cells[ci].Reached && cells[ci].Road) { C x = cells[ci]; x.Reached = true; cells[ci] = x; queue.Add(ci); }
                    }
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------- RG-180 edge_step
        // Head-on approach from the grass onto the road: at every 2 m station on both outlines of every road of the centre sector a ray down 0.3 m inside the outline
        // (the shoulder the car ends on) and at 0.5 / 1.0 / 2.0 m outside it. step = edge height - ground height outside; edge_step when the climb at 0.5 m exceeds EdgeThr
        // (8 cm: a 15 inch wheel climbs ~ 0.5 x its radius head-on without a visible hit; the user's oblique "kerb" is 10-15 cm, the flood's MaxUp of 30 cm never saw it).
        public const float EdgeThr = 0.08f;
        static readonly float[] EdgeK = { 0.5f, 1f, 2f };
        static readonly float[] EdgeBins = { 0.02f, 0.08f, 0.20f, 0.50f };

        string EdgeKind(SweepCtx c, WG.GEdge e, double s, double len)
        {
            if (e.Span == "bridge") return "deck";
            foreach (int node in new[] { e.A, e.B })
            {
                double d = node == e.A ? s : len - s;
                if (c.Roads.Degree[node] >= 3 && d <= c.Roads.Trim(node) + 6f) return "junction";
                foreach (int oi in c.Roads.Incident[node]) if (oi != e.Id && c.Graph.Edges[oi].Span == "bridge" && d <= 24.0) return "bridge_approach";
            }
            return e.Span == "tunnel" ? "tunnel" : "ground";
        }

        void EdgeSteps(SweepCtx c)
        {
            foreach (int ei in c.Roads.WindowEdges)
            {
                WG.GEdge e = c.Graph.Edges[ei];
                if (e.Span == "tunnel") continue;   // the lid is not walkable ground; the tunnel road has walls
                double len = c.Roads.LengthOf(ei);
                float ol = SweepRoads.OutlineOf(e);
                for (double s = 1.0; s < len - 0.5; s += Cell)
                {
                    Vector3 p, left;
                    c.Roads.At(ei, s, out p, out left);
                    if (!InCentre(p.x, p.z)) continue;
                    string kind = EdgeKind(c, e, s, len);
                    if (kind == "deck") { EdgeSkipped++; continue; }   // a deck edge is bridge_edge / the viaduct barrier, the ground is metres below
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Vector3 inn = p + left * (side * (ol - 0.3f));
                        RaycastHit h;
                        if (!UnityEngine.Physics.Raycast(new Vector3(inn.x, p.y + 1.5f, inn.z), Vector3.down, out h, 3f, c.Mask, QueryTriggerInteraction.Ignore) || !c.Src.IsRoad(h.collider)) { EdgeSkipped++; continue; }
                        float edgeY = h.point.y;
                        var g = new float[3]; float ny0 = 1f; bool ok = true;
                        for (int k = 0; k < 3 && ok; k++)
                        {
                            Vector3 q = p + left * (side * (ol + EdgeK[k]));
                            c.Roads.Query(q.x, q.z, 0.3f, hits);
                            if (hits.Count > 0) { ok = false; break; }   // another road's outline (a junction, a parallel road): not grass
                            if (!UnityEngine.Physics.Raycast(new Vector3(q.x, p.y + 6f, q.z), Vector3.down, out h, 14f, c.Mask, QueryTriggerInteraction.Ignore) || c.Src.IsRoad(h.collider)) { ok = false; break; }
                            g[k] = h.point.y; if (k == 0) ny0 = h.normal.y;
                        }
                        if (!ok) { EdgeSkipped++; continue; }
                        EdgeStations++;
                        float step = edgeY - g[0];
                        string key = e.Class + "|" + kind;
                        long[] bins;
                        if (!EdgeHist.TryGetValue(key, out bins)) EdgeHist[key] = bins = new long[6];
                        int b = 0; while (b < EdgeBins.Length && step > EdgeBins[b]) b++;
                        bins[b]++; bins[5]++;
                        if (ny0 < 0.7f) EdgeSteep++;
                        var ci = System.Globalization.CultureInfo.InvariantCulture;
                        EdgeRows.Add(ei + "," + e.Class + "," + kind + "," + s.ToString("F0", ci) + "," + side + "," + p.x.ToString("F1", ci) + "," + p.z.ToString("F1", ci) + "," + edgeY.ToString("F3", ci) + "," + (edgeY - g[0]).ToString("F3", ci) + "," + (edgeY - g[1]).ToString("F3", ci) + "," + (edgeY - g[2]).ToString("F3", ci) + "," + ny0.ToString("F2", ci) + "," + ol.ToString("F2", ci) + "," + (side * left.x).ToString("F4", ci) + "," + (side * left.z).ToString("F4", ci));
                        if (step > EdgeThr || ny0 < 0.7f && step > 0f)
                        {
                            EdgeOver++;
                            Vector3 at = p + left * (side * (ol + 0.5f));
                            c.Sink.Add("edge_step", c, at.x, g[0], at.z, ei, (float)s, step, e.Class + " " + kind + ", side " + side + ": edge " + edgeY.ToString("F2", ci) + " m, ground -" + (edgeY - g[0]).ToString("F2", ci) + " / -" + (edgeY - g[1]).ToString("F2", ci) + " / -" + (edgeY - g[2]).ToString("F2", ci) + " m at 0.5 / 1 / 2 m outside, normal.y " + ny0.ToString("F2", ci));
                        }
                    }
                }
            }
        }

        void Lane(SweepCtx c, Vector3 p, WG.GEdge e, int ei, float s)
        {
            RaycastHit h;
            if (UnityEngine.Physics.Raycast(p + Vector3.up * 0.1f, Vector3.up, out h, LowClearM - 0.1f, c.Mask, QueryTriggerInteraction.Ignore))
                c.Sink.Add("low_clearance", c, p.x, p.y, p.z, ei, s, h.point.y - p.y, (e.Span == "tunnel" ? "in the tunnel, " : "") + (c.Src.IsRoad(h.collider) ? "road / deck" : "terrain") + " " + (h.point.y - p.y).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m above the road");
            bool wall = false;
            foreach (float up in new[] { 0.8f, 1.2f })
                for (int d = 0; d < 8 && !wall; d++)
                {
                    if (!UnityEngine.Physics.SphereCast(p + Vector3.up * up, Radius, dirs[d], out h, 1.5f, c.Mask, QueryTriggerInteraction.Ignore)) continue;
                    if (h.normal.y >= 0.7f || h.distance <= 0f || c.Src.IsRoad(h.collider)) continue;
                    c.Roads.Query(h.point.x, h.point.z, 0f, hits);
                    bool inLane = false;
                    foreach (SweepRoads.Hit rh in hits) if (!rh.Tunnel && rh.Dist <= rh.Half && Mathf.Abs(rh.Y - p.y) <= WorldGenSweepRain.Tol) inLane = true;   // the road at the probe's level; a road under the deck is not this lane (RG-138)
                    if (!inLane) continue;
                    wall = true; Walls++;
                    c.Sink.Add("wall_in_lane", c, h.point.x, h.point.y, h.point.z, ei, s, h.point.y - p.y, "face normal.y " + h.normal.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " on " + h.collider.name + ", " + h.distance.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m from the probe");
                }
        }
    }
}
