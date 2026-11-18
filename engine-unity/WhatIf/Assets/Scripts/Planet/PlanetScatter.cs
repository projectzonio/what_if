using System;
using System.Collections.Generic;
using WhatIf.Planet;

namespace NightRacer.PlanetViewer
{
    /// <summary>One planet scatter instance in the sector's own frame (x east, y up, z north, metres from the sector centre). Yaw = heading of the width axis, atan2(z, x) (the NightRacer.WorldGen.Instance convention).</summary>
    public struct PInst { public byte Kind, Variant; public float X, Y, Z, Yaw, Scale; }

    /// <summary>
    /// RG-186 What If demo 1: trees, bushes, houses, street trees and rocks for one anchor sector. A pure function of (planet seed, sector id, the sector's 65 x 65 lattice, its
    /// RG-183 surface code, absolute height and forest density): no Unity types, no shared state, so a worker thread runs it right after the sector bake and the same input gives
    /// the same list. Kinds 0..3 reuse the NightRacer.WorldGen.ScatterKind values (tree, bush, house, street tree) without referencing the library; rocks are viewer-only (kind 10 + variant).
    /// Road / street clearance comes from the surface code lattice (code 1 corridor, 2 street, 3 shoulder) with a one-cell margin for the lattice discretisation; the test checks it against the real street graph.
    /// </summary>
    public static class PlanetScatter
    {
        public const byte Tree = 0, Bush = 1, House = 2, StreetTree = 3, Rock = 10;
        public const int RockVariants = 3, V = 65, Cap = 1800, TreeCap = 1750, BushCap = 2200;
        // clearances (m) from the nearest road / street lattice vertex, measured on top of one cell for the discretisation
        public const float ClearTreeM = 5.5f, ClearBushM = 2.5f, ClearRockM = 6f, ClearHouseM = 12f, StreetTreeMinM = 2.2f, StreetTreeMaxM = 5.5f, TreeLineSlope = 0.8660254f /* cos 30 deg */, HouseSlope = 0.9945219f /* cos 6 deg */, RockSlope = 0.9063078f /* cos 25 deg */;
        // RG-193: raised forest tree & understorey density on a 1-cell (~4 m) lattice so forest crowns close at the forest edge
        public const float ForestTreeDensity = 0.28f, ForestBushDensity = 0.24f;
        const int Win = 4;   // search window (cells) of the road distance field

        sealed class Scratch { public float[] DAny = new float[V * V], DStreet = new float[V * V], Ny = new float[V * V]; public sbyte[] Sx = new sbyte[V * V], Sz = new sbyte[V * V]; }
        [ThreadStatic] static Scratch tls;

        static ulong Mix(ulong z) { unchecked { z += 0x9E3779B97F4A7C15UL; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; return z ^ (z >> 31); } }
        static ulong Key(ulong seed, SectorId id, int kind, int i, int j) { unchecked { return Mix(seed ^ Mix((ulong)(id.Face * 0x9E3779B1L) ^ ((ulong)id.Row << 20) ^ ((ulong)id.Col << 40) ^ ((ulong)kind << 58)) ^ Mix(((ulong)(uint)i << 32) | (uint)j)); } }
        static float U01(ulong h) { return (h >> 40) * (1f / 16777216f); }
        static float Bil(float[] a, float fi, float fj) { int i = Math.Min(V - 2, (int)fi), j = Math.Min(V - 2, (int)fj); float tx = fi - i, ty = fj - j; int n = j * V + i; float a0 = a[n] + (a[n + 1] - a[n]) * tx, a1 = a[n + V] + (a[n + V + 1] - a[n + V]) * tx; return a0 + (a1 - a0) * ty; }

        /// <summary>Builds the instance list. lx / ly / lz: sector-frame lattice (j * 65 + i); surf: RG-183 code; h: absolute height above sea level (m); forest: 0..1.</summary>
        public static List<PInst> Build(ulong seed, SectorId id, float[] lx, float[] ly, float[] lz, byte[] surf, float[] h, float[] forest)
        {
            var res = new List<PInst>(1024);
            var s = tls ?? (tls = new Scratch());
            // cell size (m) from the lattice span
            float cs = (float)Math.Sqrt((lx[V - 1] - lx[0]) * (lx[V - 1] - lx[0]) + (lz[V - 1] - lz[0]) * (lz[V - 1] - lz[0]) + (ly[V - 1] - ly[0]) * (ly[V - 1] - ly[0])) / ((V - 1) * 1.41421356f);
            // road distance field (nearest code vertex, Euclid in cells, window +-Win) and the nearest street vertex offset; slope from the height gradient
            bool anyRoad = false;
            for (int n = 0; n < V * V; n++) { s.DAny[n] = 99f; s.DStreet[n] = 99f; s.Sx[n] = 0; s.Sz[n] = 0; if (surf[n] != 0) anyRoad = true; }
            if (anyRoad)
                for (int j = 0; j < V; j++)
                    for (int i = 0; i < V; i++)
                    {
                        byte c = surf[j * V + i]; if (c == 0) continue;
                        for (int dj = -Win; dj <= Win; dj++)
                        {
                            int jj = j + dj; if (jj < 0 || jj >= V) continue;
                            for (int di = -Win; di <= Win; di++)
                            {
                                int ii = i + di; if (ii < 0 || ii >= V) continue;
                                float d = (float)Math.Sqrt(di * di + dj * dj); int m = jj * V + ii;
                                if (d < s.DAny[m]) s.DAny[m] = d;
                                if (c == 2 && d < s.DStreet[m]) { s.DStreet[m] = d; s.Sx[m] = (sbyte)(-di); s.Sz[m] = (sbyte)(-dj); }   // offset from the cell m to the street vertex (i, j) is (i - ii, j - jj) = (-di, -dj)
                            }
                        }
                    }
            for (int j = 0; j < V; j++)
                for (int i = 0; i < V; i++)
                {
                    int i0 = Math.Max(0, i - 1), i1 = Math.Min(V - 1, i + 1), j0 = Math.Max(0, j - 1), j1 = Math.Min(V - 1, j + 1);
                    float gx = (ly[j * V + i1] - ly[j * V + i0]) / ((i1 - i0) * cs), gz = (ly[j1 * V + i] - ly[j0 * V + i]) / ((j1 - j0) * cs);
                    s.Ny[j * V + i] = 1f / (float)Math.Sqrt(1f + gx * gx + gz * gz);
                }

            // houses on street lots: a lattice of 5 x 5 cells (~23 m), jittered, street 9..20 m away, no road nearer than ClearHouseM, flat
            var houses = new List<PInst>();
            if (anyRoad)
                for (int gj = 0; gj + 1 < V / 5 + 1; gj++)
                    for (int gi = 0; gi + 1 < V / 5 + 1; gi++)
                    {
                        ulong hk = Key(seed, id, House, gi, gj);
                        float fi = gi * 5 + 1f + U01(hk) * 2f, fj = gj * 5 + 1f + U01(Mix(hk)) * 2f;
                        if (fi > V - 3 || fj > V - 3) continue;
                        if (U01(Mix(Mix(hk))) > 0.95f) continue;
                        int ci = (int)(fi + 0.5f), cj = (int)(fj + 0.5f), cn = cj * V + ci;
                        float ds = s.DStreet[cn] * cs, da = s.DAny[cn] * cs;
                        if (ds < 4f + cs || ds > 32f || da < ClearHouseM * 0.7f + cs * 0.5f) continue;
                        if (ds > 98f) continue;
                        if (s.Ny[cn] < HouseSlope || h[cn] < 1.5f) continue;
                        bool ok = true; for (int q = 0; q < 4 && ok; q++) { int n2 = (cj + (q >> 1) * 2 - 1) * V + (ci + (q & 1) * 2 - 1); if (s.Ny[n2] < HouseSlope || h[n2] < 1.0f || surf[n2] != 0) ok = false; }
                        if (!ok) continue;
                        // width axis along the street: perpendicular to the direction to the nearest street vertex (in lattice space, mapped to the sector frame via the lattice vectors)
                        int sx = s.Sx[cn], sz = s.Sz[cn]; int ti = Math.Max(0, Math.Min(V - 1, ci + sx)), tj = Math.Max(0, Math.Min(V - 1, cj + sz)); int tn = tj * V + ti;
                        float vx = lx[tn] - lx[cn], vz = lz[tn] - lz[cn]; float yaw = (float)Math.Atan2(vx, -vz);   // perpendicular of (vx, vz) is (-vz, vx): atan2(z, x) = atan2(vx, -vz)
                        if (Math.Abs(vx) + Math.Abs(vz) < 1e-3f) continue;
                        var it = new PInst { Kind = House, Variant = 0, X = Bil(lx, fi, fj), Y = Bil(ly, fi, fj), Z = Bil(lz, fi, fj), Yaw = yaw, Scale = 0.9f + U01(Mix(hk ^ 77UL)) * 0.3f };
                        // two houses of the lattice never overlap (23 m spacing, jitter <= 14 m together); keep the list short
                        houses.Add(it);
                    }
            res.AddRange(houses);

            // street trees: lattice vertices a street vertex away 3.2..5.5 m (outside the half width), every ~18 m by hash
            if (anyRoad)
                for (int j = 1; j < V - 1; j++)
                    for (int i = 1; i < V - 1; i++)
                    {
                        int n = j * V + i; if (surf[n] != 0) continue;
                        float ds = s.DStreet[n] * cs; if (ds < StreetTreeMinM + cs * 0.5f || ds > StreetTreeMaxM + cs) continue;
                        ulong k = Key(seed, id, StreetTree, i, j); if (U01(k) > 0.28f) continue;
                        if (s.DAny[n] * cs < StreetTreeMinM + cs * 0.5f || h[n] < 1.0f || s.Ny[n] < TreeLineSlope) continue;
                        float fi = i + (U01(Mix(k)) - 0.5f) * 0.3f, fj = j + (U01(Mix(Mix(k))) - 0.5f) * 0.3f;
                        if (Bil(h, fi, fj) < 1.0f) continue;
                        res.Add(new PInst { Kind = StreetTree, Variant = 0, X = Bil(lx, fi, fj), Y = Bil(ly, fi, fj), Z = Bil(lz, fi, fj), Yaw = U01(Mix(k ^ 5UL)) * 6.2831853f, Scale = 0.7f + U01(Mix(k ^ 9UL)) * 0.25f });
                    }

            // forest trees: 1-cell lattice (~4 m), density = forest * ForestTreeDensity, not on / next to a road, not in water, slope < 30 deg, not within 12 m of a house
            int trees = 0;
            for (int gj = 0; gj < V - 1 && trees < TreeCap; gj++)
                for (int gi = 0; gi < V - 1 && trees < TreeCap; gi++)
                {
                    ulong k = Key(seed, id, Tree, gi, gj);
                    float fi = gi + 0.12f + U01(k) * 0.76f, fj = gj + 0.12f + U01(Mix(k)) * 0.76f;
                    int ci = (int)(fi + 0.5f), cj = (int)(fj + 0.5f), cn = cj * V + ci;
                    float f = Bil(forest, fi, fj); if (f <= 0.02f) continue;
                    if (U01(Mix(Mix(k))) > f * ForestTreeDensity) continue;
                    if (!Free(s, surf, h, cn, ci, cj, cs, ClearTreeM, 2.0f)) continue;
                    if (s.Ny[cn] < TreeLineSlope) continue;
                    float x = Bil(lx, fi, fj), z = Bil(lz, fi, fj);
                    if (NearHouse(houses, x, z, 12f)) continue;
                    trees++;
                    res.Add(new PInst { Kind = Tree, Variant = 0, X = x, Y = Bil(ly, fi, fj), Z = z, Yaw = U01(Mix(k ^ 3UL)) * 6.2831853f, Scale = 0.75f + U01(Mix(k ^ 11UL)) * 0.6f });
                }

            // bushes / understorey: 1-cell lattice (~4 m) in forest & forest edges, ClearBushM from a road
            int bushes = 0;
            for (int gj = 0; gj < V - 1 && bushes < BushCap; gj++)
                for (int gi = 0; gi < V - 1 && bushes < BushCap; gi++)
                {
                    ulong k = Key(seed, id, Bush, gi, gj);
                    float fi = gi + 0.12f + U01(k) * 0.76f, fj = gj + 0.12f + U01(Mix(k)) * 0.76f;
                    int ci = (int)(fi + 0.5f), cj = (int)(fj + 0.5f), cn = cj * V + ci;
                    float f = Bil(forest, fi, fj); float p = f * ForestBushDensity + (f > 0.02f ? 0.05f : 0f); if (p <= 0f) continue;
                    if (U01(Mix(Mix(k))) > p) continue;
                    if (!Free(s, surf, h, cn, ci, cj, cs, ClearBushM, 1.5f)) continue;
                    if (s.Ny[cn] < TreeLineSlope) continue;
                    float x = Bil(lx, fi, fj), z = Bil(lz, fi, fj); if (NearHouse(houses, x, z, 9f)) continue;
                    bushes++;
                    res.Add(new PInst { Kind = Bush, Variant = 0, X = x, Y = Bil(ly, fi, fj), Z = z, Yaw = U01(Mix(k ^ 3UL)) * 6.2831853f, Scale = 0.7f + U01(Mix(k ^ 13UL)) * 0.8f });
                }

            // rocks (viewer only): steep ground > 25 deg, high bare ground (no forest) and beaches / coast
            int rocks = 0;
            for (int gj = 0; gj < (V - 1) / 3; gj++)
                for (int gi = 0; gi < (V - 1) / 3; gi++)
                {
                    ulong k = Key(seed, id, Rock, gi, gj);
                    float fi = gi * 3f + 0.5f + U01(k) * 2.2f, fj = gj * 3f + 0.5f + U01(Mix(k)) * 2.2f;
                    int ci = (int)(fi + 0.5f), cj = (int)(fj + 0.5f), cn = cj * V + ci;
                    float ny = s.Ny[cn], hh = Bil(h, fi, fj), f = Bil(forest, fi, fj); float p;
                    if (ny < RockSlope) p = 0.30f;                                   // steep
                    else if (hh < 4.5f) p = 0.10f;                                    // beach / coast
                    else if (f < 0.03f && ny < 0.966f) p = 0.10f;                    // bare rough ground (> 15 deg, no trees)
                    else continue;
                    if (U01(Mix(Mix(k))) > p) continue;
                    if (hh < 0.6f || !Free(s, surf, h, cn, ci, cj, cs, ClearRockM, 0.3f)) continue;
                    float x = Bil(lx, fi, fj), z = Bil(lz, fi, fj); if (NearHouse(houses, x, z, 10f)) continue;
                    if (++rocks > 300) break;
                    res.Add(new PInst { Kind = Rock, Variant = (byte)(U01(Mix(k ^ 21UL)) * RockVariants % RockVariants), X = x, Y = Bil(ly, fi, fj) - 0.15f, Z = z, Yaw = U01(Mix(k ^ 3UL)) * 6.2831853f, Scale = 0.6f + U01(Mix(k ^ 17UL)) * U01(Mix(k ^ 19UL)) * 3.2f });
                }
            return res;
        }

        // free of roads (nearest code vertex farther than clear + one cell), dry (all four corners above minH) at the cell (ci, cj)
        static bool Free(Scratch s, byte[] surf, float[] h, int cn, int ci, int cj, float cs, float clear, float minH)
        {
            if (s.DAny[cn] * cs < clear + cs) return false;
            for (int q = 0; q < 4; q++) { int n2 = (cj + (q >> 1) - 0) * V + (ci + (q & 1)); if (n2 < V * V && h[n2] < minH) return false; }
            return h[cn] >= minH;
        }

        static bool NearHouse(List<PInst> houses, float x, float z, float r)
        {
            for (int q = 0; q < houses.Count; q++) { float dx = houses[q].X - x, dz = houses[q].Z - z; if (dx * dx + dz * dz < r * r) return true; }
            return false;
        }

        /// <summary>FNV hash of an instance list (kind, variant, 5 floats): the determinism test and the report compare it.</summary>
        public static ulong Hash(List<PInst> l)
        {
            ulong hsh = 14695981039346656037UL;
            unchecked
            {
                for (int i = 0; i < l.Count; i++)
                {
                    PInst p = l[i]; hsh = (hsh ^ p.Kind) * 1099511628211UL; hsh = (hsh ^ p.Variant) * 1099511628211UL;
                    hsh = (hsh ^ (uint)BitConverter.SingleToInt32Bits(p.X)) * 1099511628211UL; hsh = (hsh ^ (uint)BitConverter.SingleToInt32Bits(p.Y)) * 1099511628211UL; hsh = (hsh ^ (uint)BitConverter.SingleToInt32Bits(p.Z)) * 1099511628211UL;
                    hsh = (hsh ^ (uint)BitConverter.SingleToInt32Bits(p.Yaw)) * 1099511628211UL; hsh = (hsh ^ (uint)BitConverter.SingleToInt32Bits(p.Scale)) * 1099511628211UL;
                }
            }
            return hsh;
        }
    }
}
