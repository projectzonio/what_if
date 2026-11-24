using System;
using System.Runtime.InteropServices;

namespace WhatIf.TimeInterop;

/// <summary>P/Invoke bridge to whatif_ffi cdylib for WorldInstant (PE-002, D-021, WI-011).</summary>
public static class WorldInstantNative
{
    public const int Ok = 0;
    public const int ErrNullPtr = 1;
    public const int ErrOverflow = 2;

    public readonly struct RawInstant : IEquatable<RawInstant>
    {
        public long Hi { get; }
        public ulong Lo { get; }
        public RawInstant(long hi, ulong lo) { Hi = hi; Lo = lo; }
        public bool Equals(RawInstant other) => Hi == other.Hi && Lo == other.Lo;
        public override bool Equals(object? obj) => obj is RawInstant other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Hi, Lo);
        public static bool operator ==(RawInstant a, RawInstant b) => a.Equals(b);
        public static bool operator !=(RawInstant a, RawInstant b) => !a.Equals(b);
        public override string ToString() => $"({Hi}, {Lo})";
    }

    [DllImport("whatif_ffi", CallingConvention = CallingConvention.Cdecl)]
    private static extern ulong whatif_time_quantum_per_second();

    [DllImport("whatif_ffi", CallingConvention = CallingConvention.Cdecl)]
    private static extern int whatif_world_instant_roundtrip(long hi, ulong lo, out long outHi, out ulong outLo);

    [DllImport("whatif_ffi", CallingConvention = CallingConvention.Cdecl)]
    private static extern int whatif_world_instant_add_quanta(
        long hi, ulong lo, long deltaHi, ulong deltaLo, out long outHi, out ulong outLo);

    public static ulong QuantumPerSecond() => whatif_time_quantum_per_second();

    public static int RoundTrip(RawInstant input, out RawInstant output)
    {
        int rc = whatif_world_instant_roundtrip(input.Hi, input.Lo, out long hi, out ulong lo);
        output = new RawInstant(hi, lo);
        return rc;
    }

    public static int AddQuanta(RawInstant input, RawInstant delta, out RawInstant output)
    {
        int rc = whatif_world_instant_add_quanta(input.Hi, input.Lo, delta.Hi, delta.Lo, out long hi, out ulong lo);
        output = new RawInstant(hi, lo);
        return rc;
    }
}
