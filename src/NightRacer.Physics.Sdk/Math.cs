using System;

namespace NightRacer.Physics
{
    /// <summary>3-vector in the SDK frame (see physics-sdk-v1.md: left-handed, +X right, +Y up, +Z forward). Units depend on use.</summary>
    public struct Vec3
    {
        public float X;
        public float Y;
        public float Z;

        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }

        public static Vec3 Zero => default;

        public bool IsFinite => Finite.Is(X) && Finite.Is(Y) && Finite.Is(Z);

        public float Length => MathF.Sqrt(X * X + Y * Y + Z * Z);

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
    }

    /// <summary>Unit quaternion (x, y, z, w), rotating body-frame vectors to world frame.</summary>
    public struct Quat
    {
        public float X;
        public float Y;
        public float Z;
        public float W;

        public Quat(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }

        public static Quat Identity => new Quat(0f, 0f, 0f, 1f);

        public bool IsFinite => Finite.Is(X) && Finite.Is(Y) && Finite.Is(Z) && Finite.Is(W);
    }

    internal static class Finite
    {
        public static bool Is(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
