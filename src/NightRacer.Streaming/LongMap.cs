using System;
using System.Collections.Generic;

namespace NightRacer.Streaming
{
    // Original procedural long map (RG-044, user decision 2026-10-12): a 20-30 km snaking road over low hills with buildings and trees as instances.
    // Deterministic from LongMapSettings (seed included): the road polyline is generated once; the content of a sector (ground, road ribbon, instances) is a
    // PURE function of (settings, sector id), independent of the order in which sectors are requested, so it can be built lazily and on any thread.
    // Plain arrays only: the Unity layer turns them into meshes / colliders / instance batches. Nothing here is derived from third-party content.
    public sealed class LongMapSettings
    {
        public ulong Seed = 1;
        public float LengthM = 25000f;
        public float CellSize = 256f;          // sector edge; must be a multiple of GroundStep
        public float GroundStep = 4f;          // ground grid resolution in metres (the collider uses the same mesh)
        public float PointSpacing = 5f;        // road polyline spacing
        public float RoadWidth = 9f;
        public int CorridorCells = 2;          // sectors exist for the road cells and this many cells to each side
        public int BuildingsPerCell = 10, TreesPerCell = 120;
        public float MaxHeadingDeg = 55f;      // the road never turns more than this away from +z, so it cannot cross itself

        public void Validate()
        {
            if (!(LengthM >= 500f)) throw new ArgumentException("LengthM must be at least 500");
            if (!(GroundStep > 0f) || !(CellSize >= GroundStep)) throw new ArgumentException("bad CellSize / GroundStep");
            float n = CellSize / GroundStep;
            if (Math.Abs(n - Math.Round(n)) > 1e-4f) throw new ArgumentException("CellSize must be a multiple of GroundStep");
            if ((int)Math.Round(n) + 1 > 255) throw new ArgumentException("ground grid too fine for 16-bit indices");
            if (!(PointSpacing > 0f) || !(RoadWidth > 0f) || CorridorCells < 0) throw new ArgumentException("bad road settings");
            if (!(MaxHeadingDeg > 5f && MaxHeadingDeg < 80f)) throw new ArgumentException("MaxHeadingDeg must be within 5..80");
        }
    }

    public struct LongMapInstance
    {
        public const byte BigBuilding = 0, SmallBuilding = 1, Tree = 2;
        public byte Kind;
        public float X, Y, Z, Yaw, Scale;
    }

    public sealed class SectorContent
    {
        public SectorId Id;
        public int GroundSide;                         // vertices per side
        public float[] GroundPos, GroundNormal, GroundUv;   // x,y,z / nx,ny,nz / u,v per vertex
        public ushort[] GroundIdx;
        public float[] RoadPos, RoadUv;                // 4 vertices per owned road segment: L0, R0, L1, R1
        public ushort[] RoadIdx;
        public LongMapInstance[] Instances;

        public ulong Hash()
        {
            ulong h = 14695981039346656037UL;
            h = Fold(h, Id.X); h = Fold(h, Id.Z);
            h = FoldFloats(h, GroundPos); h = FoldFloats(h, RoadPos);
            h = FoldInts(h, GroundIdx); h = FoldInts(h, RoadIdx);
            foreach (LongMapInstance i in Instances) { h = Fold(h, i.Kind); h = FoldF(h, i.X); h = FoldF(h, i.Y); h = FoldF(h, i.Z); h = FoldF(h, i.Yaw); h = FoldF(h, i.Scale); }
            return h;
        }

        internal static ulong Fold(ulong h, long v) { unchecked { return (h ^ (ulong)v) * 1099511628211UL; } }
        internal static ulong FoldF(ulong h, float v) { return Fold(h, (long)Math.Round(v * 1000.0)); }   // millimetres: immune to last-bit differences between runtimes
        static ulong FoldFloats(ulong h, float[] a) { foreach (float f in a) h = FoldF(h, f); return h; }
        static ulong FoldInts(ulong h, ushort[] a) { foreach (ushort u in a) h = Fold(h, u); return h; }
    }

    public sealed class LongMap
    {
        public readonly LongMapSettings Settings;
        public readonly float[] RoadX, RoadY, RoadZ, RoadCum;   // polyline points (y = road surface), cumulative length
        public readonly SectorMap Map;
        readonly Dictionary<SectorId, List<int>> owned = new Dictionary<SectorId, List<int>>();
        readonly Dictionary<SectorId, List<int>> near = new Dictionary<SectorId, List<int>>();
        readonly SectorGrid grid;
        readonly double halfWidth;
        const double NearMargin = 26.0, RoadLift = 0.05, Depress = 0.4;

        public int GroundSide { get { return (int)Math.Round(Settings.CellSize / Settings.GroundStep) + 1; } }
        public float LengthM { get { return RoadCum[RoadCum.Length - 1]; } }
        public SectorGrid Grid { get { return grid; } }

        LongMap(LongMapSettings s, List<double> xs, List<double> zs)
        {
            Settings = s; halfWidth = s.RoadWidth * 0.5; grid = new SectorGrid(s.CellSize, 0f, 0f);
            int n = xs.Count;
            RoadX = new float[n]; RoadY = new float[n]; RoadZ = new float[n]; RoadCum = new float[n];
            for (int i = 0; i < n; i++)
            {
                RoadX[i] = (float)xs[i]; RoadZ[i] = (float)zs[i];
                RoadY[i] = (float)(Height(xs[i], zs[i]) + RoadLift);
                if (i > 0) RoadCum[i] = RoadCum[i - 1] + (float)Math.Sqrt((xs[i] - xs[i - 1]) * (xs[i] - xs[i - 1]) + (zs[i] - zs[i - 1]) * (zs[i] - zs[i - 1]));
            }
            Map = new SectorMap(grid);
            Index();
        }

        // ------------------------------------------------------------------------------------------------------------------------------ generation
        public static LongMap Generate(LongMapSettings s)
        {
            s.Validate();
            var rng = new Rng(s.Seed ^ 0x524F4144UL);
            int count = (int)Math.Floor(s.LengthM / s.PointSpacing) + 1;
            var xs = new List<double>(count); var zs = new List<double>(count);
            double x = 0, z = 0, theta = 0;   // direction = (sin theta, cos theta): theta 0 = +z
            double maxH = s.MaxHeadingDeg * Math.PI / 180.0;
            xs.Add(x); zs.Add(z);
            while (xs.Count < count)
            {
                bool straight = rng.Next() < 0.35;
                double len = straight ? 40 + rng.Next() * 260 : 0, radius = 0, sign = 0;
                if (!straight)
                {
                    radius = 50 + rng.Next() * 400;
                    double angle = (15 + rng.Next() * 75) * Math.PI / 180.0;
                    sign = rng.Next() < 0.5 ? -1 : 1;
                    double room = maxH - sign * theta;                          // angle left before the heading leaves the corridor on this side
                    if (room < 15.0 * Math.PI / 180.0) { sign = -sign; room = maxH - sign * theta; }   // too close to the edge: turn back toward +z
                    angle = Math.Min(angle, room);
                    len = angle * radius;
                }
                int steps = Math.Max(1, (int)Math.Round(len / s.PointSpacing));
                double dTheta = straight ? 0 : sign * (len / radius) / steps;
                for (int k = 0; k < steps && xs.Count < count; k++)
                {
                    theta += dTheta * 0.5;
                    x += Math.Sin(theta) * s.PointSpacing; z += Math.Cos(theta) * s.PointSpacing;
                    theta += dTheta * 0.5;
                    xs.Add(x); zs.Add(z);
                }
            }
            return new LongMap(s, xs, zs);
        }

        // terrain height (low hills); the road lies RoadLift above it
        public double Height(double x, double z)
        {
            return 6.0 * ValueNoise(Settings.Seed ^ 0x11UL, x / 520.0, z / 520.0) + 2.5 * ValueNoise(Settings.Seed ^ 0x22UL, x / 130.0, z / 130.0) + 0.4 * ValueNoise(Settings.Seed ^ 0x33UL, x / 31.0, z / 31.0);
        }

        static double ValueNoise(ulong seed, double x, double z)
        {
            double fx = Math.Floor(x), fz = Math.Floor(z);
            int ix = (int)fx, iz = (int)fz;
            double tx = x - fx, tz = z - fz;
            tx = tx * tx * (3 - 2 * tx); tz = tz * tz * (3 - 2 * tz);
            double a = Lattice(seed, ix, iz), b = Lattice(seed, ix + 1, iz), c = Lattice(seed, ix, iz + 1), d = Lattice(seed, ix + 1, iz + 1);
            return (a + (b - a) * tx) * (1 - tz) + (c + (d - c) * tx) * tz;
        }

        static double Lattice(ulong seed, int ix, int iz)
        {
            unchecked
            {
                ulong h = Rng.Mix(seed ^ ((ulong)(uint)ix * 0x9E3779B97F4A7C15UL) ^ ((ulong)(uint)iz * 0xC2B2AE3D27D4EB4FUL));
                return (h >> 11) * (2.0 / 9007199254740992.0) - 1.0;
            }
        }

        // ------------------------------------------------------------------------------------------------------------------------------ index
        // owned[cell] = road segments whose midpoint lies in the cell (a segment is built by exactly one sector); near[cell] = segments within NearMargin of the cell
        // box (used for the distance-to-road queries of ground vertices and instance placement).
        void Index()
        {
            int segs = RoadX.Length - 1;
            for (int i = 0; i < segs; i++)
            {
                SectorId c = grid.CellOf((RoadX[i] + RoadX[i + 1]) * 0.5f, (RoadZ[i] + RoadZ[i + 1]) * 0.5f);
                List<int> l; if (!owned.TryGetValue(c, out l)) { l = new List<int>(); owned[c] = l; }
                l.Add(i);
            }
            var cells = new HashSet<SectorId>();
            foreach (SectorId c in owned.Keys)
                for (int dz = -Settings.CorridorCells; dz <= Settings.CorridorCells; dz++)
                    for (int dx = -Settings.CorridorCells; dx <= Settings.CorridorCells; dx++) cells.Add(new SectorId(c.X + dx, c.Z + dz));
            for (int i = 0; i < segs; i++)
            {
                float minX = Math.Min(RoadX[i], RoadX[i + 1]) - (float)NearMargin, maxX = Math.Max(RoadX[i], RoadX[i + 1]) + (float)NearMargin;
                float minZ = Math.Min(RoadZ[i], RoadZ[i + 1]) - (float)NearMargin, maxZ = Math.Max(RoadZ[i], RoadZ[i + 1]) + (float)NearMargin;
                SectorId lo = grid.CellOf(minX, minZ), hi = grid.CellOf(maxX, maxZ);
                for (int cz = lo.Z; cz <= hi.Z; cz++)
                    for (int cx = lo.X; cx <= hi.X; cx++)
                    {
                        var id = new SectorId(cx, cz);
                        List<int> l; if (!near.TryGetValue(id, out l)) { l = new List<int>(); near[id] = l; }
                        l.Add(i);
                    }
            }
            int side = GroundSide;
            foreach (SectorId id in cells)
            {
                int own = owned.ContainsKey(id) ? owned[id].Count : 0;
                int trisG = 2 * (side - 1) * (side - 1);
                var info = new SectorInfo
                {
                    Id = id,
                    MinX = grid.MinX(id),
                    MinZ = grid.MinZ(id),
                    MaxX = grid.MinX(id) + Settings.CellSize,
                    MaxZ = grid.MinZ(id) + Settings.CellSize,
                    Triangles = trisG + 2 * own,
                    // visual vertices (32 B) + indices + cooked collider (estimate 40 B / triangle, replaced by measurements in the RG-044 report) + road ribbon + instance matrices
                    Bytes = (long)side * side * 32 + trisG * 6L + trisG * 40L + own * (4L * 32 + 6 * 2 + 6 * 40) + (long)(Settings.BuildingsPerCell + Settings.TreesPerCell) * 64
                };
                Map.Add(info);
            }
        }

        public bool HasSector(SectorId id) { SectorInfo i; return Map.TryGet(id, out i); }

        // horizontal distance from (x, z) to the road centre line, looking only at the segments near the sector (>= NearMargin means "far")
        double RoadDistance(SectorId cell, double x, double z)
        {
            List<int> l;
            if (!near.TryGetValue(cell, out l)) return 1e9;
            double best = 1e18;
            foreach (int i in l)
            {
                double ax = RoadX[i], az = RoadZ[i], bx = RoadX[i + 1], bz = RoadZ[i + 1];
                double dx = bx - ax, dz = bz - az, len2 = dx * dx + dz * dz;
                double t = len2 > 0 ? ((x - ax) * dx + (z - az) * dz) / len2 : 0;
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                double px = ax + dx * t - x, pz = az + dz * t - z;
                double d2 = px * px + pz * pz;
                if (d2 < best) best = d2;
            }
            return Math.Sqrt(best);
        }

        // ------------------------------------------------------------------------------------------------------------------------------ sector content
        public SectorContent BuildSector(SectorId id)
        {
            if (!HasSector(id)) throw new ArgumentException("no sector " + id);
            var c = new SectorContent { Id = id };
            BuildGround(id, c);
            BuildRoad(id, c);
            BuildInstances(id, c);
            return c;
        }

        void BuildGround(SectorId id, SectorContent c)
        {
            int side = GroundSide;
            float step = Settings.GroundStep, ox = grid.MinX(id), oz = grid.MinZ(id);
            c.GroundSide = side;
            c.GroundPos = new float[side * side * 3]; c.GroundNormal = new float[side * side * 3]; c.GroundUv = new float[side * side * 2];
            const double e = 0.5;
            for (int iz = 0; iz < side; iz++)
                for (int ix = 0; ix < side; ix++)
                {
                    int v = iz * side + ix;
                    double x = ox + ix * (double)step, z = oz + iz * (double)step;
                    double h = Height(x, z);
                    double d = RoadDistance(id, x, z);
                    double t = (d - (halfWidth + 6.0)) / 8.0; t = t < 0 ? 0 : t > 1 ? 1 : t;
                    double dep = Depress * (1.0 - t * t * (3 - 2 * t));   // sunk below the road ribbon near the road, flush with the terrain far away
                    c.GroundPos[3 * v] = (float)x; c.GroundPos[3 * v + 1] = (float)(h - dep); c.GroundPos[3 * v + 2] = (float)z;
                    double gx = (Height(x + e, z) - Height(x - e, z)) / (2 * e), gz = (Height(x, z + e) - Height(x, z - e)) / (2 * e);
                    double inv = 1.0 / Math.Sqrt(gx * gx + 1 + gz * gz);
                    c.GroundNormal[3 * v] = (float)(-gx * inv); c.GroundNormal[3 * v + 1] = (float)inv; c.GroundNormal[3 * v + 2] = (float)(-gz * inv);
                    c.GroundUv[2 * v] = (float)(x / 8.0); c.GroundUv[2 * v + 1] = (float)(z / 8.0);
                }
            var idx = new ushort[(side - 1) * (side - 1) * 6];
            int k = 0;
            for (int iz = 0; iz < side - 1; iz++)
                for (int ix = 0; ix < side - 1; ix++)
                {
                    ushort a = (ushort)(iz * side + ix), b = (ushort)((iz + 1) * side + ix), cc = (ushort)(iz * side + ix + 1), d = (ushort)((iz + 1) * side + ix + 1);
                    idx[k++] = a; idx[k++] = b; idx[k++] = cc;   // cross(b - a, c - a) points up: front face seen from above
                    idx[k++] = cc; idx[k++] = b; idx[k++] = d;
                }
            c.GroundIdx = idx;
        }

        void Tangent(int i, out double tx, out double tz)
        {
            int a = Math.Max(0, i - 1), b = Math.Min(RoadX.Length - 1, i + 1);
            double dx = RoadX[b] - RoadX[a], dz = RoadZ[b] - RoadZ[a], l = Math.Sqrt(dx * dx + dz * dz);
            tx = dx / l; tz = dz / l;
        }

        void Edge(int i, double side, out float x, out float y, out float z)
        {
            double tx, tz; Tangent(i, out tx, out tz);
            double px = RoadX[i] + side * tz * halfWidth, pz = RoadZ[i] - side * tx * halfWidth;   // right = (tz, -tx)
            x = (float)px; z = (float)pz; y = (float)(Height(px, pz) + RoadLift);
        }

        void BuildRoad(SectorId id, SectorContent c)
        {
            List<int> segs;
            if (!owned.TryGetValue(id, out segs)) segs = new List<int>();
            c.RoadPos = new float[segs.Count * 4 * 3]; c.RoadUv = new float[segs.Count * 4 * 2]; c.RoadIdx = new ushort[segs.Count * 6];
            for (int s = 0; s < segs.Count; s++)
            {
                int i = segs[s];
                int v = s * 4;
                float x, y, z;
                for (int k = 0; k < 4; k++)
                {
                    int pt = i + (k >> 1);            // 0,1 -> point i ; 2,3 -> point i + 1
                    Edge(pt, (k & 1) == 0 ? -1.0 : 1.0, out x, out y, out z);   // even = left, odd = right
                    c.RoadPos[3 * (v + k)] = x; c.RoadPos[3 * (v + k) + 1] = y; c.RoadPos[3 * (v + k) + 2] = z;
                    c.RoadUv[2 * (v + k)] = (k & 1) == 0 ? 0f : 1f; c.RoadUv[2 * (v + k) + 1] = RoadCum[pt] / 8f;
                }
                int o = s * 6;
                c.RoadIdx[o] = (ushort)v; c.RoadIdx[o + 1] = (ushort)(v + 2); c.RoadIdx[o + 2] = (ushort)(v + 1);   // L0, L1, R0
                c.RoadIdx[o + 3] = (ushort)(v + 1); c.RoadIdx[o + 4] = (ushort)(v + 2); c.RoadIdx[o + 5] = (ushort)(v + 3);   // R0, L1, R1
            }
        }

        void BuildInstances(SectorId id, SectorContent c)
        {
            var rng = new Rng(Settings.Seed ^ Rng.Mix((ulong)(uint)id.X * 0x9E3779B1UL + (ulong)(uint)id.Z * 0x85EBCA77UL + 0x1234UL));
            var list = new List<LongMapInstance>(Settings.BuildingsPerCell + Settings.TreesPerCell);
            double ox = grid.MinX(id), oz = grid.MinZ(id), cs = Settings.CellSize;
            for (int i = 0; i < Settings.BuildingsPerCell; i++)
            {
                double x = ox + rng.Next() * cs, z = oz + rng.Next() * cs, yaw = rng.Next() * Math.PI * 2, big = rng.Next(), scale = rng.Next();
                if (RoadDistance(id, x, z) < halfWidth + 14.0) continue;
                bool isBig = big < 0.3;
                list.Add(new LongMapInstance { Kind = isBig ? LongMapInstance.BigBuilding : LongMapInstance.SmallBuilding, X = (float)x, Y = (float)Height(x, z), Z = (float)z, Yaw = (float)yaw, Scale = (float)(isBig ? 1.4 + scale * 0.8 : 0.8 + scale * 0.5) });
            }
            for (int i = 0; i < Settings.TreesPerCell; i++)
            {
                double x = ox + rng.Next() * cs, z = oz + rng.Next() * cs, yaw = rng.Next() * Math.PI * 2, scale = rng.Next();
                if (RoadDistance(id, x, z) < halfWidth + 3.0) continue;
                list.Add(new LongMapInstance { Kind = LongMapInstance.Tree, X = (float)x, Y = (float)Height(x, z), Z = (float)z, Yaw = (float)yaw, Scale = (float)(0.8 + scale * 0.8) });
            }
            c.Instances = list.ToArray();
        }

        // ------------------------------------------------------------------------------------------------------------------------------ route helpers
        // position and horizontal unit direction at distance s along the road (clamped to the ends)
        public void Sample(float s, out float x, out float y, out float z, out float dirX, out float dirZ)
        {
            s = Math.Max(0f, Math.Min(LengthM, s));
            int lo = 0, hi = RoadCum.Length - 1;
            while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (RoadCum[mid] <= s) lo = mid; else hi = mid; }
            float seg = Math.Max(1e-4f, RoadCum[hi] - RoadCum[lo]), f = Math.Max(0f, Math.Min(1f, (s - RoadCum[lo]) / seg));
            x = RoadX[lo] + (RoadX[hi] - RoadX[lo]) * f; y = RoadY[lo] + (RoadY[hi] - RoadY[lo]) * f; z = RoadZ[lo] + (RoadZ[hi] - RoadZ[lo]) * f;
            double tx, tz; Tangent(lo, out tx, out tz);
            dirX = (float)tx; dirZ = (float)tz;
        }

        public ulong RoadHash()
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < RoadX.Length; i++) { h = SectorContent.FoldF(h, RoadX[i]); h = SectorContent.FoldF(h, RoadY[i]); h = SectorContent.FoldF(h, RoadZ[i]); }
            return h;
        }
    }

    // SplitMix64: own, fully specified generator (System.Random is not specified bit for bit across runtimes)
    public sealed class Rng
    {
        ulong state;
        public Rng(ulong seed) { state = seed; }
        public static ulong Mix(ulong z)
        {
            unchecked
            {
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
        public ulong NextU64() { unchecked { state += 0x9E3779B97F4A7C15UL; } return Mix(state); }
        public double Next() { return (NextU64() >> 11) * (1.0 / 9007199254740992.0); }   // [0, 1)
    }
}
