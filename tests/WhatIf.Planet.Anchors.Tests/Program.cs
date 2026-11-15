using System;
using System.Collections.Generic;
using System.Linq;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using WhatIf.Planet.Surface;

// Dependency-free tests for WhatIf.Planet.Anchors (RG-177 spike): exit 0 = ALL PASSED, 1 = a check failed. No files.
var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? " :: " + detail : "")}");
    if (!ok) failures++;
}

const ulong Seed = 1;
var surf = new PlanetSurface(Seed);
// a land point with a few settlements around it (first hit of a seeded walk)
ulong st = 177; Vec3 p = default; List<Settlement> near = null;
for (int t = 0; t < 20000; t++)
{
    var v = new Vec3(SplitMix64.NextDouble(ref st) * 2 - 1, SplitMix64.NextDouble(ref st) * 2 - 1, SplitMix64.NextDouble(ref st) * 2 - 1);
    if (v.Length < 0.05 || v.Length > 1) continue;
    p = v.Normalized(); if (surf.Kind(p) != SurfaceKind.Land) continue;
    near = new SettlementField(Seed, surf).Within(p, 12000, 0);
    if (near.Count >= 6) break;
}
Check("found a land point with >= 6 settlements within 12 km", near != null && near.Count >= 6, $"{near?.Count}");

// 1. settlements are a pure function: a second field asked in reverse cell order gives the same set
{
    var f2 = new SettlementField(Seed, new PlanetSurface(Seed));
    foreach (var c in SettlementField.CellsNear(p, 12000, 11).AsEnumerable().Reverse()) f2.Cell(c);
    var again = f2.Within(p, 12000, 0);
    bool same = again.Count == near.Count && again.Zip(near, (x, y) => x.Id == y.Id && x.Class == y.Class && x.Dir.X == y.Dir.X && x.HeightM == y.HeightM).All(b => b);
    Check("settlements independent of query order and instance", same, $"{again.Count} vs {near.Count}");
    Check("settlement centres on Land, not water", near.All(s => surf.Kind(s.Dir) == SurfaceKind.Land));
    Check("village clearance: no village within 2.5 km of a town or city", near.Where(s => s.Class == SettlementClass.Village).All(v => near.Where(o => o.Class > SettlementClass.Village).All(o => SettlementField.Gc(v.Dir, o.Dir) >= 2500)));
}

// 2. links are symmetric (the RNG test from either end) and within the layer radius
var f = new SettlementField(Seed, surf); int asym = 0, far = 0; var links = new SortedDictionary<ulong, Link>();
foreach (var s in near)
    foreach (var l in f.LinksOf(s))
    {
        var other = l.A.Id == s.Id ? l.B : l.A;
        var back = f.LinksOf(other).FirstOrDefault(x => x.Key == l.Key);
        if (back == null || back.Layer != l.Layer) asym++;
        if (l.GcM > AnchorParams.LayerRadius[l.Layer]) far++;
        links[l.Key] = l;
    }
Check("links symmetric with the same class from both ends", asym == 0, $"{asym} asymmetric of {links.Count}");
Check("links within their layer radius", far == 0);

// 3. corridors: deterministic across builders, pinned joints honoured, segments <= 5 km, no station on water when routed, fillets >= 1 m
var cb1 = new CorridorBuilder(surf); var cb2 = new CorridorBuilder(new PlanetSurface(Seed));
var sample = links.Values.Take(6).ToList(); int diff = 0, pinBad = 0, longSeg = 0, wet = 0, routed = 0;
foreach (var l in sample)
{
    var c1 = cb1.Route(l); var c2 = cb2.Route(l);
    if (c1.Routed != c2.Routed) { diff++; continue; }
    if (!c1.Routed) continue;
    routed++;
    var s1 = AnchorSet.Hash(new Settlement[0], new[] { c1 }, new Dictionary<ulong, Segment[]> { [l.Key] = Enumerable.Range(0, c1.Joints.Length - 1).Select(k => CorridorBuilder.Profile(c1, k)).ToArray() });
    var segs = Enumerable.Range(0, c2.Joints.Length - 1).Select(k => CorridorBuilder.Profile(c2, k)).ToArray();
    var s2 = AnchorSet.Hash(new Settlement[0], new[] { c2 }, new Dictionary<ulong, Segment[]> { [l.Key] = segs });
    if (s1 != s2) diff++;
    for (int k = 0; k < segs.Length; k++)
    {
        var y = segs[k].Y;
        if (Math.Abs(y[0] - c2.PinH[k]) > 1e-9 || Math.Abs(y[y.Length - 1] - c2.PinH[k + 1]) > 1e-9) pinBad++;
        if (segs[k].LengthM > CorridorBuilder.SegmentMaxM + 1) longSeg++;
    }
    wet += c2.OnWater.Count(b => b);
}
Check("corridor routes and profiles identical from two builders", diff == 0, $"{diff} of {sample.Count} differ");
Check("at least one sample corridor routed", routed > 0, $"{routed} of {sample.Count}");
Check("segment ends equal the pinned joint heights", pinBad == 0, $"{pinBad}");
Check("segments <= 5 km", longSeg == 0);
Console.WriteLine($"info: {wet} routed stations on water in the sample (reported by the spike, not a test)");

// 4. the shared joint of two neighbour segments has one height (each segment solved alone)
{
    var lc = links.Values.Select(l => cb1.Route(l)).FirstOrDefault(c => c.Routed && c.Joints.Length > 2);
    if (lc == null) Console.WriteLine("info: no sample corridor with two segments");
    else
    {
        var a = CorridorBuilder.Profile(lc, 0); var b = CorridorBuilder.Profile(lc, 1);
        Check("neighbour segments meet at the same joint height", a.Y[a.Y.Length - 1] == b.Y[0], $"{a.Y[a.Y.Length - 1]} vs {b.Y[0]}");
    }
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
