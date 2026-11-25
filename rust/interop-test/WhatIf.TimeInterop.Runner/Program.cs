using System;
using WhatIf.TimeInterop;
using RawInstant = WhatIf.TimeInterop.WorldInstantNative.RawInstant;

static void Assert(bool cond, string msg)
{
    if (!cond) throw new InvalidOperationException(msg);
}

Assert(WorldInstantNative.QuantumPerSecond() == 1_440_000_000UL, "Quantum mismatch");

RawInstant[] vectors =
[
    new(0, 0),
    new(1, 1),
    new(-1, ulong.MaxValue),
    new(long.MaxValue, ulong.MaxValue),
    new(long.MinValue, 0),
];

foreach (var v in vectors)
{
    int rc = WorldInstantNative.RoundTrip(v, out var rt);
    Assert(rc == WorldInstantNative.Ok && rt == v, $"RoundTrip failed for {v}: rc={rc}, rt={rt}");
}

int carryRc = WorldInstantNative.AddQuanta(new(5, ulong.MaxValue), new(0, 1), out var carried);
Assert(carryRc == WorldInstantNative.Ok && carried == new RawInstant(6, 0), $"Carry failed: {carried}");

int ovfRc = WorldInstantNative.AddQuanta(new(long.MaxValue, ulong.MaxValue), new(0, 1), out _);
Assert(ovfRc == WorldInstantNative.ErrOverflow, $"Expected overflow, got {ovfRc}");

Console.WriteLine("WhatIf.TimeInterop P/Invoke test PASSED (5 vectors + carry + overflow).");
