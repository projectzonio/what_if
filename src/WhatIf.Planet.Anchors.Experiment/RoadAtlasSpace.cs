using System;
using System.Collections.Generic;
using WhatIf.Planet;

namespace WhatIf.Planet.Anchors.Experiment
{
    /// <summary>Intersect each source centreline chord with closed cube-sphere cells in homogeneous coordinates.</summary>
    static class RoadAtlasSpace
    {
        public const int Level = 8;
        const int Side = 1 << Level;
        const double Tolerance = 1e-12;
        static readonly double[] Edges = MakeEdges();

        static double[] MakeEdges()
        {
            var edges = new double[Side + 1];
            for (int i = 0; i <= Side; i++) edges[i] = CubeSphere.Unwarp(2.0 * i / Side - 1);
            return edges;
        }

        internal readonly record struct AtlasFrame(Vec3 C, Vec3 E, Vec3 N)
        {
            public Vec3 Direction(Sample point) => C + E * (point.X / CubeSphere.Radius) + N * (point.Z / CubeSphere.Radius);
        }

        internal readonly record struct Sample(double X, double Z, double Y);

        public static int Number(RegionId id)
        {
            int n = 1 << id.Level;
            return (id.Face * n + id.Row) * n + id.Col;
        }

        public static RegionId Address(int level, int number)
        {
            int n = 1 << level;
            return new RegionId(number / (n * n), level, number / n % n, number % n);
        }

        // Coordinates on a cube face before perspective division. The wedge inequalities
        // are linear in the same interpolation parameter as a source chart segment.
        static Vec3 Project(Vec3 p, int face) => new Vec3(
            Vec3.Dot(p, CubeSphere.AxisU(face)), Vec3.Dot(p, CubeSphere.AxisV(face)), Vec3.Dot(p, CubeSphere.Normal(face)));

        static bool HalfPlane(double a, double b, ref double t0, ref double t1)
        {
            a += Tolerance;
            b += Tolerance;
            if (a < 0 && b < 0) return false;
            if (a < 0) t0 = Math.Max(t0, a / (a - b));
            if (b < 0) t1 = Math.Min(t1, a / (a - b));
            return t0 <= t1;
        }

        static bool Clip(Vec3 a, Vec3 b, double u0, double u1, double v0, double v1, out double t0, out double t1)
        {
            t0 = 0;
            t1 = 1;
            return HalfPlane(a.Z, b.Z, ref t0, ref t1)
                && HalfPlane(a.X - u0 * a.Z, b.X - u0 * b.Z, ref t0, ref t1)
                && HalfPlane(u1 * a.Z - a.X, u1 * b.Z - b.X, ref t0, ref t1)
                && HalfPlane(a.Y - v0 * a.Z, b.Y - v0 * b.Z, ref t0, ref t1)
                && HalfPlane(v1 * a.Z - a.Y, v1 * b.Z - b.Y, ref t0, ref t1);
        }

        static bool Interior(Vec3 p, RegionId tile)
        {
            var a = Project(p, tile.Face);
            return a.Z > Tolerance
                && a.X - Edges[tile.Col] * a.Z > Tolerance && Edges[tile.Col + 1] * a.Z - a.X > Tolerance
                && a.Y - Edges[tile.Row] * a.Z > Tolerance && Edges[tile.Row + 1] * a.Z - a.Y > Tolerance;
        }

        static int Cell(double ratio) =>
            Math.Clamp((int)Math.Floor((CubeSphere.Warp(ratio) + 1) * (Side * 0.5)), 0, Side - 1);

        public static void AddTiles(AtlasFrame frame, Sample[] points, HashSet<int> tiles)
        {
            Vec3 a = frame.Direction(points[0]);
            var tile = CubeSphere.RegionOf(a, Level);
            bool inside = Interior(a, tile);
            for (int i = 1; i < points.Length; i++)
            {
                Vec3 b = frame.Direction(points[i]);
                if (inside && Interior(b, tile))
                {
                    tiles.Add(Number(tile));
                }
                else
                {
                    AddCrossings(a, b, tiles);
                    tile = CubeSphere.RegionOf(b, Level);
                    inside = Interior(b, tile);
                }
                a = b;
            }
        }

        static void AddCrossings(Vec3 a, Vec3 b, HashSet<int> tiles)
        {
            for (int face = 0; face < 6; face++)
            {
                Vec3 p = Project(a, face), q = Project(b, face);
                if (!Clip(p, q, -1, 1, -1, 1, out double lo, out double hi)) continue;
                Vec3 x = p + (q - p) * lo, y = p + (q - p) * hi;
                double u0 = x.X / x.Z, u1 = y.X / y.Z, v0 = x.Y / x.Z, v1 = y.Y / y.Z;
                const double padding = 8 * Tolerance;
                for (int r = Cell(Math.Min(v0, v1) - padding); r <= Cell(Math.Max(v0, v1) + padding); r++)
                    for (int c = Cell(Math.Min(u0, u1) - padding); c <= Cell(Math.Max(u0, u1) + padding); c++)
                        if (Clip(p, q, Edges[c], Edges[c + 1], Edges[r], Edges[r + 1], out _, out _))
                            tiles.Add(Number(new RegionId(face, Level, r, c)));
            }
        }

        public static bool Touches(AtlasFrame frame, Sample[] points, RegionId tile)
        {
            Vec3 a = Project(frame.Direction(points[0]), tile.Face);
            for (int i = 1; i < points.Length; i++)
            {
                Vec3 b = Project(frame.Direction(points[i]), tile.Face);
                if (Clip(a, b, Edges[tile.Col], Edges[tile.Col + 1], Edges[tile.Row], Edges[tile.Row + 1], out _, out _))
                    return true;
                a = b;
            }
            return false;
        }
    }
}
