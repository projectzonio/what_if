using System;
using System.Collections.Generic;

namespace NightRacer.Streaming
{
    // A sector = one cell of a square grid in the ground plane (x, z). Y is up (Unity convention); the planner never looks at y.
    public readonly struct SectorId : IEquatable<SectorId>, IComparable<SectorId>
    {
        public readonly int X, Z;
        public SectorId(int x, int z) { X = x; Z = z; }
        public bool Equals(SectorId o) { return X == o.X && Z == o.Z; }
        public override bool Equals(object obj) { return obj is SectorId && Equals((SectorId)obj); }
        public override int GetHashCode() { unchecked { return X * 73856093 ^ Z * 19349663; } }
        public int CompareTo(SectorId o) { int c = Z.CompareTo(o.Z); return c != 0 ? c : X.CompareTo(o.X); }   // total order: the tie-break of every decision
        public override string ToString() { return X + "," + Z; }
        public static bool operator ==(SectorId a, SectorId b) { return a.Equals(b); }
        public static bool operator !=(SectorId a, SectorId b) { return !a.Equals(b); }
    }

    public readonly struct SectorGrid
    {
        public readonly float CellSize, OriginX, OriginZ;
        public SectorGrid(float cellSize, float originX, float originZ)
        {
            if (!(cellSize > 0f) || float.IsInfinity(cellSize)) throw new ArgumentOutOfRangeException(nameof(cellSize));
            CellSize = cellSize; OriginX = originX; OriginZ = originZ;
        }
        // floor, so negative coordinates fall into negative cells (no cell is twice as wide around zero)
        public SectorId CellOf(float x, float z) { return new SectorId((int)Math.Floor((x - OriginX) / CellSize), (int)Math.Floor((z - OriginZ) / CellSize)); }
        public float MinX(SectorId id) { return OriginX + id.X * CellSize; }
        public float MinZ(SectorId id) { return OriginZ + id.Z * CellSize; }
    }

    // What the planner needs to know about one sector. Bounds are the CONTENT bounds (tighter than the cell), Bytes the estimated resident cost of the sector's
    // own meshes / colliders (shared textures are accounted through Resources), Resources are indices into SectorMap.ResourceBytes (refcounted).
    public sealed class SectorInfo
    {
        public SectorId Id;
        public float MinX, MinZ, MaxX, MaxZ;
        public long Bytes;
        public int Triangles;
        public int[] Resources = new int[0];

        public float DistanceTo(float x, float z)
        {
            float dx = Math.Max(0f, Math.Max(MinX - x, x - MaxX)), dz = Math.Max(0f, Math.Max(MinZ - z, z - MaxZ));
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }
    }

    public sealed class SectorMap
    {
        public readonly SectorGrid Grid;
        readonly Dictionary<SectorId, SectorInfo> byId = new Dictionary<SectorId, SectorInfo>();
        readonly List<SectorInfo> ordered = new List<SectorInfo>();
        bool sorted = true;
        public long[] ResourceBytes = new long[0];
        // how far the content bounds of any sector reach beyond its own cell (large triangles); the planner widens its cell search by this
        public float MaxOverhang { get; private set; }

        public SectorMap(SectorGrid grid) { Grid = grid; }

        public void Add(SectorInfo info)
        {
            if (byId.ContainsKey(info.Id)) throw new ArgumentException("duplicate sector " + info.Id);
            foreach (int r in info.Resources) if (r < 0 || r >= ResourceBytes.Length) throw new ArgumentException("sector " + info.Id + " names unknown resource " + r);
            float ox = Grid.MinX(info.Id), oz = Grid.MinZ(info.Id), cs = Grid.CellSize;
            MaxOverhang = Math.Max(MaxOverhang, Math.Max(Math.Max(ox - info.MinX, info.MaxX - (ox + cs)), Math.Max(oz - info.MinZ, info.MaxZ - (oz + cs))));
            byId.Add(info.Id, info); ordered.Add(info); sorted = false;
        }

        public int Count { get { return byId.Count; } }
        public bool TryGet(SectorId id, out SectorInfo info) { return byId.TryGetValue(id, out info); }

        // all sectors in SectorId order (deterministic iteration)
        public IReadOnlyList<SectorInfo> All
        {
            get
            {
                if (!sorted) { ordered.Sort((a, b) => a.Id.CompareTo(b.Id)); sorted = true; }
                return ordered;
            }
        }
    }
}
