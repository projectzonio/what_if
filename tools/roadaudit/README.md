# roadaudit — terrain vs road gate for the planet (RG-221 probe, RG-222 gate, ADR-041)

Headless `dotnet`, no Unity process, no notebook slot. It calls the **real** `AnchorSector.Build` -> `PlanetRoad.Bake` (the game scripts compiled by
`tools/game-unity/compile-check.ps1` into `check.dll`, plus the first-party plugins) and measures what the planet viewer would draw: the terrain mesh
(same triangulation as `SectorMesh.BuildIndices`, vertex heights after the bench) against the WorldGen road ribbon.

## Run the gate

```
powershell -NoProfile -ExecutionPolicy Bypass -File tools/roadaudit/gate.ps1 [-Region 2:1021:1022 ...] [-Seed 1] [-Reach 5.7] [-Wait 40] [-Log file]
```

`gate.ps1` (1) checks the notebook is free, (2) **always** runs `compile-check.ps1` (rebuilds `check.dll` and the plugins from the current sources) and rebuilds
`roadaudit` against them (the csproj target `EnsureCompileCheck` is unconditional now; a cached `check.dll` used to be reused), (3) runs `roadaudit --gate`.
Output: stdout summary, `-Log` (default `artifacts/tmp/gate-<stamp>.log`), JSON `artifacts/roadaudit/gate-<stamp>.json`.

| Exit | Meaning |
|---|---|
| 0 | green: no defect > 2 cm |
| 1 | red: defects; verdict, counts and the top 10 places are printed and in the JSON |
| 2 | usage / compile-check or build failure |
| 3 | notebook busy (NightRacerKn5.exe or WhatIf.exe running, `nightracer-measure.lock`, < 1.5 GB free RAM; `-Wait N` waits N min first) or out of memory inside the run — no verdict |

Without `-Region` the gate covers the block: 3 x 3 level-10 regions around p1 (`F2.r605.c683`) and `F2.r605.c684`, p2 (`F0.r1023.c1023`), p2road (`F0.r1023.c1022`) — neighbours
across cube edges are followed with `CubeSphere.Neighbour` — plus the RG-220 snapshot regions `2:1022:1023`, `2:1021:1022`: 27 regions. `-Region face:row:col` (repeatable) replaces that by explicit regions (quick check).
Memory/time: one batch per region, the bake cache is dropped between batches. Measured on main (RG-222, notebook i3-1215U): ~4-8 min, peak working set ~0.7 GB.

## What it measures (defect = terrain more than 2 cm above the road)

For every sector that holds street or corridor geometry in a gate region (sectors are enumerated from the street graphs and the corridor stations, 30 m steps, +-20 m offsets):

| Mark | Check |
|---|---|
| **A** | every up-facing road triangle, sampled ~1 m: terrain height at that point minus ribbon height |
| **T** | every vertex of a terrain triangle that holds a ribbon sample (invariant I4: a triangle that touches the road is entirely at road height) vs the nearest ribbon sample of the WHOLE region (any sector, 16 m planet-space grid); sectors without their own ribbon that are touched by a neighbour's ribbon are measured too. Touched vertices without a reference within 16 m are counted (must be 0). Top places print the reference distance and height. This is where a reach shorter than the cell diagonal (7.8 m) shows up |
| **V** | every terrain vertex within `-Reach` (default 5.7 m = `FlatMarginM`, the bench reach today) of a ribbon sample |
| **B** | every across-row of every WorldGen map cell in the gate regions: terrain at 0.5 m steps up to `-Reach` beyond the row end vs the row height (defect); beyond: the outward rise per metre (1-6 m) as a histogram (carve rule 1:1.5 = 0.67 m/m) |
| **C** | seam at every pinned entrance: the entrance point is projected onto the axis of the settlement map and of the corridor map (1 m axis polyline), `Y` is interpolated at that same point, `|dY|` > 2 cm = defect. An entrance whose projection is > 1 m away on either map is listed as `seam NOT evaluated` (by name), never dropped silently. Self-test: `ROADAUDIT_SEAM_TEST_SHIFT_M=0.05` lifts the corridor map by 5 cm in this check, every seam must then be reported |

Verdict = A + T + V + B + C defects. Raise `-Reach` when RG-223 raises the bench reach, so V and B follow the fix; T needs no tuning.

## Coverage numbers (stdout `== COVERAGE`)

Inside the gate regions: street km / corridor km / junction nodes (deg >= 3) whose sector was baked and measured vs all of them; entrances compared; measured sectors. Out of scope and counted separately:
street/corridor km outside the block (settlements and links reach beyond it); **bridges and tunnels** (triangles counted, deck/tube vs terrain has no "terrain above road" meaning; `bridge rows` skipped in B);
ribbon samples without a terrain mesh (should be 0).

## Known limits

- No Unity collider: assumes the collider mesh equals the drawn terrain mesh (`UpdateColliders` not read).
- Vertices are compared with the ribbon of their own sector only; a vertex within the reach of a ribbon in the neighbouring sector (a few metres at a sector border) is covered only through A/B.
- Heading is the approximate road axis (degrees from north, mod 180) of the ribbon triangle / nearest ribbon sample; B rows use the along-road direction of the row; seam places have none.
- The top 10 is clustered per ~25 m and ranked by the height difference; it is a list of places to spawn at (`dir` = planet unit vector), not a list of causes.
- Without `--gate` the older probe modes still run (`--region`, `--max-entrances`, `--coverage` for the network totals of the 3 x 3 blocks); they always exit 0. Its seam line "max |dY|" in RG-221 stayed 0 because the variable was never assigned.
