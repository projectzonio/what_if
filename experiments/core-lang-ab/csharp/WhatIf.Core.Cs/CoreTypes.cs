using System;
using System.Collections.Generic;

namespace WhatIf.Core.Cs
{
    public readonly struct WorldInstant : IEquatable<WorldInstant>
    {
        public readonly long Hi;
        public readonly ulong Lo;
        public static readonly WorldInstant Epoch = new WorldInstant(0, 0);

        public WorldInstant(long hi, ulong lo) { Hi = hi; Lo = lo; }

        public WorldInstant CheckedAdd(WorldDuration delta)
        {
            ulong newLo = Lo + delta.Lo;
            long carry = newLo < Lo ? 1L : 0L;
            long newHi = checked(Hi + delta.Hi + carry);
            return new WorldInstant(newHi, newLo);
        }

        public bool Equals(WorldInstant other) => Hi == other.Hi && Lo == other.Lo;
        public override bool Equals(object obj) => obj is WorldInstant o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(Hi, Lo);
    }

    public readonly struct WorldDuration
    {
        public const long QuantumPerSecond = 1_440_000_000L;
        public readonly long Hi;
        public readonly ulong Lo;

        public WorldDuration(long hi, ulong lo) { Hi = hi; Lo = lo; }

        public static WorldDuration FromHzStep(ulong hz)
        {
            if (hz == 0 || (ulong)QuantumPerSecond % hz != 0)
                throw new ArgumentException("Invalid frequency");
            return new WorldDuration(0, (ulong)QuantumPerSecond / hz);
        }
    }

    public struct SpatialState
    {
        public const double DefaultCellSizeMeters = 32_768.0;
        public ulong FrameId;
        public ulong AnchorId;
        public long Cell0, Cell1, Cell2;
        public double Local0, Local1, Local2;

        public void Normalize(double cellSize)
        {
            if (double.IsNaN(cellSize) || double.IsInfinity(cellSize) || cellSize <= 0.0)
                throw new ArgumentException("InvalidCellSize");

            NormalizeAxis(ref Cell0, ref Local0, cellSize);
            NormalizeAxis(ref Cell1, ref Local1, cellSize);
            NormalizeAxis(ref Cell2, ref Local2, cellSize);
        }

        private static void NormalizeAxis(ref long cell, ref double local, double cellSize)
        {
            double x = local;
            if (double.IsNaN(x) || double.IsInfinity(x))
                throw new ArgumentException("NonFiniteCoordinate");
            if (x >= 0.0 && x < cellSize)
            {
                if (x == 0.0) local = 0.0;
                return;
            }
            double shift = Math.Floor(x / cellSize);
            double rem = x - shift * cellSize;
            if (rem >= cellSize)
            {
                shift += 1.0;
                rem = 0.0;
            }
            else if (rem < 0.0)
            {
                shift -= 1.0;
                rem += cellSize;
                if (rem >= cellSize)
                {
                    shift += 1.0;
                    rem = 0.0;
                }
            }
            cell = checked(cell + (long)shift);
            local = rem == 0.0 ? 0.0 : rem;
        }
    }

    public readonly struct StreamKey : IComparable<StreamKey>, IEquatable<StreamKey>
    {
        public readonly ulong WorldId;
        public readonly ulong BranchId;
        public readonly byte Kind;
        public readonly ulong AuthorityId;
        public readonly ulong Generation;

        public StreamKey(ulong worldId, ulong branchId, byte kind, ulong authorityId, ulong generation)
        {
            WorldId = worldId;
            BranchId = branchId;
            Kind = kind;
            AuthorityId = authorityId;
            Generation = generation;
        }

        public int CompareTo(StreamKey other)
        {
            int c = WorldId.CompareTo(other.WorldId);
            if (c != 0) return c;
            c = BranchId.CompareTo(other.BranchId);
            if (c != 0) return c;
            c = Kind.CompareTo(other.Kind);
            if (c != 0) return c;
            c = AuthorityId.CompareTo(other.AuthorityId);
            if (c != 0) return c;
            return Generation.CompareTo(other.Generation);
        }

        public bool Equals(StreamKey other) => CompareTo(other) == 0;
        public override bool Equals(object obj) => obj is StreamKey o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(WorldId, BranchId, Kind, AuthorityId, Generation);
    }

    public sealed class SortedRevisionVector
    {
        private readonly List<(StreamKey Key, ulong Rev)> _entries = new List<(StreamKey, ulong)>(64);

        public ulong? Get(StreamKey k)
        {
            int idx = BinarySearch(k);
            return idx >= 0 ? _entries[idx].Rev : (ulong?)null;
        }

        public bool Advance(StreamKey k, ulong rev)
        {
            int idx = BinarySearch(k);
            if (idx >= 0)
            {
                if (rev < _entries[idx].Rev) return false;
                _entries[idx] = (k, rev);
                return true;
            }
            _entries.Insert(~idx, (k, rev));
            return true;
        }

        public bool Covers(SortedRevisionVector req)
        {
            int i = 0, j = 0;
            while (j < req._entries.Count)
            {
                var (rk, rv) = req._entries[j];
                while (i < _entries.Count && _entries[i].Key.CompareTo(rk) < 0) i++;
                if (i == _entries.Count || !_entries[i].Key.Equals(rk) || _entries[i].Rev < rv)
                    return false;
                j++;
            }
            return true;
        }

        public ulong FirstRev() => _entries.Count > 0 ? _entries[0].Rev : 0;

        private int BinarySearch(StreamKey k)
        {
            int lo = 0, hi = _entries.Count - 1;
            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                int cmp = _entries[mid].Key.CompareTo(k);
                if (cmp == 0) return mid;
                if (cmp < 0) lo = mid + 1;
                else hi = mid - 1;
            }
            return ~lo;
        }
    }

    public sealed class SectorData
    {
        public const int Verts = 65;
        public const int Count = Verts * Verts;
        public ulong Version;
        public ulong Hash;
        public double X0;
        public double Z0;
        public double InvDx;
        public double InvDz;
        public readonly double[] Heights = new double[Count];

        public static ulong ComputeHash(double[] heights)
        {
            ulong h = 0xcbf29ce484222325UL;
            for (int i = 0; i < heights.Length; i++)
            {
                ulong bits = (ulong)BitConverter.DoubleToInt64Bits(heights[i]);
                for (int b = 0; b < 8; b++)
                {
                    h ^= (bits >> (b * 8)) & 0xFFUL;
                    h *= 0x100000001b3UL;
                }
            }
            return h;
        }

        public bool VerifyHash() => Heights.Length == Count && ComputeHash(Heights) == Hash;

        public double SampleHeight(double x, double z)
        {
            double u = Clamp((x - X0) * InvDx, 0.0, 63.999999);
            double v = Clamp((z - Z0) * InvDz, 0.0, 63.999999);
            int ix = (int)u;
            int iz = (int)v;
            double fx = u - ix;
            double fz = v - iz;
            int row0 = iz * Verts + ix;
            int row1 = row0 + Verts;
            double h00 = Heights[row0];
            double h10 = Heights[row0 + 1];
            double h01 = Heights[row1];
            double h11 = Heights[row1 + 1];
            double hx0 = h00 + (h10 - h00) * fx;
            double hx1 = h01 + (h11 - h01) * fx;
            return hx0 + (hx1 - hx0) * fz;
        }

        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
    }

    public struct XorShift64Star
    {
        private ulong _state;

        public XorShift64Star(ulong seed)
        {
            _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        }

        public ulong NextU64()
        {
            ulong x = _state;
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            _state = x;
            return x * 0x2545F4914F6CDD1DUL;
        }

        public double NextF64() => (NextU64() >> 11) * (1.0 / 9007199254740992.0);
    }

    public struct SnapshotState
    {
        public float Px, Py, Pz, Rx, Ry, Rz, Rw;
    }

    public struct WorkloadStats
    {
        public int MaxCellOccupancy;
        public int OutOfSector;
        public int CollisionPairs;
    }

    public sealed class SimWorld
    {
        public const int SphereCount = 4096;
        public const int GridDim = 64;
        public const int GridCells = GridDim * GridDim;
        public const int ImpulseIters = 8;

        public readonly double[] Px = new double[SphereCount];
        public readonly double[] Py = new double[SphereCount];
        public readonly double[] Pz = new double[SphereCount];
        public readonly double[] Vx = new double[SphereCount];
        public readonly double[] Vy = new double[SphereCount];
        public readonly double[] Vz = new double[SphereCount];
        public readonly long[] CellX = new long[SphereCount];
        public readonly long[] CellY = new long[SphereCount];
        public readonly long[] CellZ = new long[SphereCount];
        public readonly double[] LocalX = new double[SphereCount];
        public readonly double[] LocalY = new double[SphereCount];
        public readonly double[] LocalZ = new double[SphereCount];
        public readonly double[] Rx = new double[SphereCount];
        public readonly double[] Ry = new double[SphereCount];
        public readonly double[] Rz = new double[SphereCount];
        public readonly double[] Rw = new double[SphereCount];
        public readonly double[] Radius = new double[SphereCount];
        public readonly int[] GridHead = new int[GridCells];
        public readonly int[] GridNext = new int[SphereCount];
        public readonly SnapshotState[] Snapshot = new SnapshotState[SphereCount];
        public WorldInstant Instant = WorldInstant.Epoch;
        public readonly WorldDuration StepDt = WorldDuration.FromHzStep(60);
        public readonly SortedRevisionVector Revision = new SortedRevisionVector();
        public readonly StreamKey Stream = new StreamKey(1, 0, 0, 1, 1);
        public ulong Tick;

        public SimWorld(ulong seed, SectorData sector)
        {
            var rng = new XorShift64Star(seed);
            double spanX = 64.0 / sector.InvDx;
            double spanZ = 64.0 / sector.InvDz;
            for (int i = 0; i < SphereCount; i++)
            {
                double x = sector.X0 + 2.0 + rng.NextF64() * (spanX - 4.0);
                double z = sector.Z0 + 2.0 + rng.NextF64() * (spanZ - 4.0);
                double h = sector.SampleHeight(x, z);
                Px[i] = x;
                Py[i] = h + 2.0 + rng.NextF64() * 8.0;
                Pz[i] = z;
                Vx[i] = (rng.NextF64() - 0.5) * 4.0;
                Vy[i] = 0.0;
                Vz[i] = (rng.NextF64() - 0.5) * 4.0;
                Rw[i] = 1.0;
                Radius[i] = 0.5 + rng.NextF64() * 0.5;
            }
            Revision.Advance(Stream, 0);
        }

        public void StepPhysics(SectorData sector)
        {
            const double dt = 1.0 / 60.0;
            const double gravity = 9.81;

            for (int i = 0; i < SphereCount; i++)
            {
                Vy[i] -= gravity * dt;
                Px[i] += Vx[i] * dt;
                Py[i] += Vy[i] * dt;
                Pz[i] += Vz[i] * dt;

                double h = sector.SampleHeight(Px[i], Pz[i]);
                double r = Radius[i];
                if (Py[i] - r < h)
                {
                    Py[i] = h + r;
                    if (Vy[i] < 0.0) Vy[i] = -0.35 * Vy[i];
                }
            }

            double cellInvX = sector.InvDx * ((double)GridDim / 64.0);
            double cellInvZ = sector.InvDz * ((double)GridDim / 64.0);

            Array.Fill(GridHead, -1);
            for (int i = 0; i < SphereCount; i++)
            {
                int cx = (int)SectorData.Clamp((Px[i] - sector.X0) * cellInvX, 0.0, GridDim - 1);
                int cz = (int)SectorData.Clamp((Pz[i] - sector.Z0) * cellInvZ, 0.0, GridDim - 1);
                int cell = cz * GridDim + cx;
                GridNext[i] = GridHead[cell];
                GridHead[cell] = i;
            }

            for (int iter = 0; iter < ImpulseIters; iter++)
            {
                for (int i = 0; i < SphereCount; i++)
                {
                    int cx = (int)SectorData.Clamp((Px[i] - sector.X0) * cellInvX, 0.0, GridDim - 1);
                    int cz = (int)SectorData.Clamp((Pz[i] - sector.Z0) * cellInvZ, 0.0, GridDim - 1);
                    int minCx = cx > 0 ? cx - 1 : 0;
                    int maxCx = cx < GridDim - 1 ? cx + 1 : GridDim - 1;
                    int minCz = cz > 0 ? cz - 1 : 0;
                    int maxCz = cz < GridDim - 1 ? cz + 1 : GridDim - 1;

                    for (int nz = minCz; nz <= maxCz; nz++)
                    {
                        for (int nx = minCx; nx <= maxCx; nx++)
                        {
                            int j = GridHead[nz * GridDim + nx];
                            while (j >= 0)
                            {
                                int nextJ = GridNext[j];
                                if (j > i)
                                {
                                    double dx = Px[j] - Px[i];
                                    double dy = Py[j] - Py[i];
                                    double dz = Pz[j] - Pz[i];
                                    double minD = Radius[i] + Radius[j];
                                    double distSq = dx * dx + dy * dy + dz * dz;
                                    if (distSq < minD * minD && distSq > 1e-18)
                                    {
                                        double dist = Math.Sqrt(distSq);
                                        double nxV = dx / dist;
                                        double nyV = dy / dist;
                                        double nzV = dz / dist;
                                        double pen = 0.5 * (minD - dist);
                                        Px[i] -= nxV * pen;
                                        Py[i] -= nyV * pen;
                                        Pz[i] -= nzV * pen;
                                        Px[j] += nxV * pen;
                                        Py[j] += nyV * pen;
                                        Pz[j] += nzV * pen;

                                        double rvx = Vx[j] - Vx[i];
                                        double rvy = Vy[j] - Vy[i];
                                        double rvz = Vz[j] - Vz[i];
                                        double vn = rvx * nxV + rvy * nyV + rvz * nzV;
                                        if (vn < 0.0)
                                        {
                                            double imp = -0.75 * vn;
                                            Vx[i] -= imp * nxV;
                                            Vy[i] -= imp * nyV;
                                            Vz[i] -= imp * nzV;
                                            Vx[j] += imp * nxV;
                                            Vy[j] += imp * nyV;
                                            Vz[j] += imp * nzV;
                                        }
                                    }
                                }
                                j = nextJ;
                            }
                        }
                    }
                }
            }
        }

        public void TickAuthority(SectorData sector, bool verifySector)
        {
            if (verifySector && !sector.VerifyHash())
                throw new InvalidOperationException("sector hash mismatch");

            StepPhysics(sector);
            Instant = Instant.CheckedAdd(StepDt);

            for (int i = 0; i < SphereCount; i++)
            {
                var st = new SpatialState
                {
                    FrameId = 1,
                    AnchorId = 1,
                    Cell0 = 0,
                    Cell1 = 0,
                    Cell2 = 0,
                    Local0 = Px[i],
                    Local1 = Py[i],
                    Local2 = Pz[i],
                };
                st.Normalize(SpatialState.DefaultCellSizeMeters);
                CellX[i] = st.Cell0;
                CellY[i] = st.Cell1;
                CellZ[i] = st.Cell2;
                LocalX[i] = st.Local0;
                LocalY[i] = st.Local1;
                LocalZ[i] = st.Local2;

                Snapshot[i] = new SnapshotState
                {
                    Px = (float)Px[i],
                    Py = (float)Py[i],
                    Pz = (float)Pz[i],
                    Rx = (float)Rx[i],
                    Ry = (float)Ry[i],
                    Rz = (float)Rz[i],
                    Rw = (float)Rw[i],
                };
            }

            Tick += 1;
            Revision.Advance(Stream, Tick);
        }

        public WorkloadStats ComputeWorkloadStats(SectorData sector)
        {
            double spanX = 64.0 / sector.InvDx, spanZ = 64.0 / sector.InvDz;
            double cellInvX = sector.InvDx * ((double)GridDim / 64.0), cellInvZ = sector.InvDz * ((double)GridDim / 64.0);
            Array.Fill(GridHead, -1);
            var counts = new int[GridCells];
            int outOfSector = 0, maxOcc = 0, pairs = 0;
            for (int i = 0; i < SphereCount; i++)
            {
                if (Px[i] < sector.X0 || Px[i] > sector.X0 + spanX || Pz[i] < sector.Z0 || Pz[i] > sector.Z0 + spanZ) outOfSector++;
                int cx = (int)SectorData.Clamp((Px[i] - sector.X0) * cellInvX, 0.0, GridDim - 1);
                int cz = (int)SectorData.Clamp((Pz[i] - sector.Z0) * cellInvZ, 0.0, GridDim - 1);
                int cell = cz * GridDim + cx;
                if (++counts[cell] > maxOcc) maxOcc = counts[cell];
                GridNext[i] = GridHead[cell];
                GridHead[cell] = i;
            }
            for (int i = 0; i < SphereCount; i++)
            {
                int cx = (int)SectorData.Clamp((Px[i] - sector.X0) * cellInvX, 0.0, GridDim - 1);
                int cz = (int)SectorData.Clamp((Pz[i] - sector.Z0) * cellInvZ, 0.0, GridDim - 1);
                for (int nz = cz > 0 ? cz - 1 : 0; nz <= (cz < GridDim - 1 ? cz + 1 : GridDim - 1); nz++)
                    for (int nx = cx > 0 ? cx - 1 : 0; nx <= (cx < GridDim - 1 ? cx + 1 : GridDim - 1); nx++)
                        for (int j = GridHead[nz * GridDim + nx]; j >= 0; j = GridNext[j])
                            if (j > i)
                            {
                                double dx = Px[j] - Px[i], dy = Py[j] - Py[i], dz = Pz[j] - Pz[i], minD = Radius[i] + Radius[j];
                                if (dx * dx + dy * dy + dz * dz < minD * minD) pairs++;
                            }
            }
            return new WorkloadStats { MaxCellOccupancy = maxOcc, OutOfSector = outOfSector, CollisionPairs = pairs };
        }

        public ulong Checksum()
        {
            ulong h = 0xcbf29ce484222325UL;
            for (int i = 0; i < SphereCount; i++)
            {
                h = MixDouble(h, Px[i]); h = MixDouble(h, Py[i]); h = MixDouble(h, Pz[i]);
                h = MixDouble(h, Vx[i]); h = MixDouble(h, Vy[i]); h = MixDouble(h, Vz[i]);
                h = MixDouble(h, LocalX[i]); h = MixDouble(h, LocalY[i]); h = MixDouble(h, LocalZ[i]);
                h = MixU64(h, (ulong)CellX[i]); h = MixU64(h, (ulong)CellY[i]); h = MixU64(h, (ulong)CellZ[i]);
                var s = Snapshot[i];
                h = MixDouble(h, s.Px); h = MixDouble(h, s.Py); h = MixDouble(h, s.Pz);
                h = MixDouble(h, s.Rx); h = MixDouble(h, s.Ry); h = MixDouble(h, s.Rz); h = MixDouble(h, s.Rw);
            }
            h = MixU64(h, (ulong)Instant.Hi); h = MixU64(h, Instant.Lo);
            return (h ^ (Revision.Get(Stream) ?? 0UL)) * 0x100000001b3UL;
        }

        private static ulong MixDouble(ulong h, double v) => MixU64(h, (ulong)BitConverter.DoubleToInt64Bits(v));

        private static ulong MixU64(ulong h, ulong bits)
        {
            for (int b = 0; b < 8; b++)
            {
                h ^= (bits >> (b * 8)) & 0xFFUL;
                h *= 0x100000001b3UL;
            }
            return h;
        }
    }

    public sealed class SnapshotBuffer
    {
        private readonly SnapshotState[] _states = new SnapshotState[SimWorld.SphereCount];

        public SnapshotBuffer(ulong seed)
        {
            var rng = new XorShift64Star(seed);
            for (int i = 0; i < _states.Length; i++)
            {
                _states[i] = new SnapshotState
                {
                    Px = (float)(rng.NextF64() * 300.0),
                    Py = (float)(rng.NextF64() * 50.0),
                    Pz = (float)(rng.NextF64() * 300.0),
                    Rx = (float)(rng.NextF64() - 0.5),
                    Ry = (float)(rng.NextF64() - 0.5),
                    Rz = (float)(rng.NextF64() - 0.5),
                    Rw = 1.0f,
                };
            }
        }

        public int ReadBatch(float[] outPos, float[] outRot, int count)
        {
            int n = count < _states.Length ? count : _states.Length;
            for (int i = 0; i < n; i++)
            {
                var s = _states[i];
                int p = i * 3;
                outPos[p] = s.Px;
                outPos[p + 1] = s.Py;
                outPos[p + 2] = s.Pz;
                int r = i * 4;
                outRot[r] = s.Rx;
                outRot[r + 1] = s.Ry;
                outRot[r + 2] = s.Rz;
                outRot[r + 3] = s.Rw;
            }
            return 0;
        }

        public int ReadOne(int index, out float px, out float py, out float pz, out float rx, out float ry, out float rz, out float rw)
        {
            var s = _states[index];
            px = s.Px; py = s.Py; pz = s.Pz;
            rx = s.Rx; ry = s.Ry; rz = s.Rz; rw = s.Rw;
            return 0;
        }
    }

    public static class Kernels
    {
        public static ulong K1Time()
        {
            var t = WorldInstant.Epoch;
            var dt = WorldDuration.FromHzStep(60);
            for (int i = 0; i < 10_000_000; i++)
                t = t.CheckedAdd(dt);
            return ((ulong)t.Hi) ^ t.Lo;
        }

        public static ulong K2Normalize()
        {
            var rng = new XorShift64Star(0x1234_5678_9ABC_DEF0UL);
            var states = new SpatialState[1024];
            for (int i = 0; i < 1024; i++)
            {
                states[i] = new SpatialState
                {
                    FrameId = 1,
                    AnchorId = 1,
                    Local0 = (rng.NextF64() - 0.5) * 80_000.0,
                    Local1 = (rng.NextF64() - 0.5) * 80_000.0,
                    Local2 = (rng.NextF64() - 0.5) * 80_000.0,
                };
            }
            ulong acc = 0;
            for (int i = 0; i < 10_000_000; i++)
            {
                int idx = i & 1023;
                var s = states[idx];
                s.Local0 += 123.5;
                s.Local1 -= 45.25;
                s.Normalize(SpatialState.DefaultCellSizeMeters);
                states[idx] = s;
                acc ^= (ulong)s.Cell0 + (ulong)BitConverter.DoubleToInt64Bits(s.Local0);
            }
            return acc;
        }

        public static ulong K3Revision64()
        {
            var streams = new StreamKey[64];
            for (ulong i = 0; i < 64; i++)
                streams[i] = new StreamKey(1, 0, 0, i, 1);

            var a = new SortedRevisionVector();
            var b = new SortedRevisionVector();
            for (int i = 0; i < 64; i++)
            {
                a.Advance(streams[i], (ulong)(i + 1));
                b.Advance(streams[i], (ulong)i);
            }
            ulong acc = 0;
            for (ulong iter = 0; iter < 200_000; iter++)
            {
                int idx = (int)(iter & 63);
                a.Advance(streams[idx], iter + 65);
                if ((iter & 1) == 0) b.Advance(streams[idx], iter + 64);
                if (a.Covers(b)) acc += 1;
            }
            return acc ^ a.FirstRev();
        }

        public static ulong K4Island(SectorData sector)
        {
            var world = new SimWorld(0xBEEF_CAFE_1234_5678UL, sector);
            for (int i = 0; i < 60; i++)
                world.StepPhysics(sector);
            return world.Checksum();
        }

        public static ulong K6Soa1M()
        {
            const int n = 1_000_000;
            var gen = new ulong[n];
            var val = new double[n];
            for (int i = 0; i < n; i++) { gen[i] = 1; val[i] = 1.0; }
            var rng = new XorShift64Star(0xFACE_B00C_0000_0001UL);
            ulong acc = 0;
            for (int step = 0; step < n; step++)
            {
                int idx = (int)(rng.NextU64() % (ulong)n);
                ulong expected = 1UL + (ulong)(step & 1);
                if (gen[idx] == expected)
                {
                    val[idx] += 0.25;
                    gen[idx] += 1;
                    acc += (ulong)BitConverter.DoubleToInt64Bits(val[idx]);
                }
            }
            return acc;
        }
    }
}
