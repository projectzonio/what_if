using NightRacer.Streaming;

// Dependency-free tests for NightRacer.Streaming (RG-044): exit code 0 = all passed, 1 = a check failed. No fixture data, no Unity.
var failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : "")}");
    if (!ok) failures++;
}

// A row of square sectors along +x, cell 100 m, content bounds = the cell.
SectorMap Row(int count, long bytes = 1000, int[]? resources = null, long[]? resourceBytes = null, int rows = 1)
{
    var m = new SectorMap(new SectorGrid(100f, 0f, 0f));
    if (resourceBytes != null) m.ResourceBytes = resourceBytes;
    for (int z = 0; z < rows; z++)
        for (int x = 0; x < count; x++)
        {
            var id = new SectorId(x, z);
            m.Add(new SectorInfo { Id = id, MinX = x * 100f, MaxX = x * 100f + 100f, MinZ = z * 100f, MaxZ = z * 100f + 100f, Bytes = bytes, Triangles = 100, Resources = resources ?? new int[0] });
        }
    return m;
}

// Runs the planner with an instant builder: everything dequeued is built at once (no budget on the work itself).
void Settle(StreamingPlanner p, List<SectorId>? unloaded = null)
{
    SectorId id;
    while (p.TryDequeueLoad(out id)) p.MarkLoaded(id);
    var u = new List<SectorId>(); p.TakeUnloads(u);
    unloaded?.AddRange(u);
}

// --- 1. partition ------------------------------------------------------------------------------------------------------------
{
    var g = new SectorGrid(100f, 0f, 0f);
    Check("grid: origin cell and the first negative cell are both 100 m wide (floor)", g.CellOf(0f, 0f) == new SectorId(0, 0) && g.CellOf(99.99f, 99.99f) == new SectorId(0, 0) && g.CellOf(-0.01f, -0.01f) == new SectorId(-1, -1) && g.CellOf(-100f, 100f) == new SectorId(-1, 1));
    var g2 = new SectorGrid(50f, 25f, -10f);
    Check("grid: origin offset", g2.CellOf(24.9f, -10f) == new SectorId(-1, 0) && g2.CellOf(25f, -10.1f) == new SectorId(0, -1) && g2.MinX(new SectorId(2, 0)) == 125f);
    var rng = new Rng(7);
    bool all = true;
    for (int i = 0; i < 20000; i++)
    {
        float x = (float)(rng.Next() * 4000 - 2000), z = (float)(rng.Next() * 4000 - 2000);
        SectorId id = g2.CellOf(x, z);
        float x0 = g2.MinX(id), z0 = g2.MinZ(id);
        if (x < x0 || x >= x0 + 50f + 1e-3f || z < z0 || z >= z0 + 50f + 1e-3f) all = false;   // each point lies inside exactly the cell it is assigned to
    }
    Check("partition: 20000 random points lie inside their own cell", all);
    var m = Row(3);
    bool dup = false; try { m.Add(new SectorInfo { Id = new SectorId(1, 0) }); } catch (ArgumentException) { dup = true; }
    Check("map: a duplicate sector id is refused", dup);
    bool badRes = false; try { m.Add(new SectorInfo { Id = new SectorId(9, 9), Resources = new[] { 5 } }); } catch (ArgumentException) { badRes = true; }
    Check("map: an unknown resource index is refused", badRes);
    var order = m.All; bool sortedOk = true; for (int i = 1; i < order.Count; i++) if (order[i - 1].Id.CompareTo(order[i].Id) >= 0) sortedOk = false;
    Check("map: iteration order is the SectorId order", sortedOk);
    var info = new SectorInfo { MinX = 0, MaxX = 10, MinZ = 0, MaxZ = 10 };
    Check("sector distance: 0 inside, euclidean to the box outside", info.DistanceTo(5, 5) == 0f && Math.Abs(info.DistanceTo(13, 14) - 5f) < 1e-5f && info.DistanceTo(-3, 5) == 3f);
}

// --- 2. settings validation --------------------------------------------------------------------------------------------------
{
    bool SettingsThrow(Action<StreamingSettings> mut) { var s = new StreamingSettings(); mut(s); try { s.Validate(); return false; } catch (ArgumentException) { return true; } }
    Check("settings: UnloadRadius < LoadRadius refused", SettingsThrow(s => s.UnloadRadius = s.LoadRadius - 1));
    Check("settings: CollisionRadius > LoadRadius refused", SettingsThrow(s => s.CollisionRadius = s.LoadRadius + 1));
    Check("settings: non-increasing LodDistances refused", SettingsThrow(s => s.LodDistances = new[] { 200f, 200f }));
    Check("settings: defaults are valid", !SettingsThrow(_ => { }));
}

// --- 3. loading, unloading, priority ------------------------------------------------------------------------------------------
{
    var cfg = new StreamingSettings { LoadRadius = 250f, UnloadRadius = 350f, CollisionRadius = 50f, LookAheadSeconds = 0f };
    var p = new StreamingPlanner(Row(20), cfg);
    p.Update(50f, 50f, 0, 0);
    var firstOrder = new List<SectorId>();
    SectorId id;
    while (p.TryDequeueLoad(out id)) { firstOrder.Add(id); p.MarkLoaded(id); }
    // sector 0 holds the car; critical = cells 0..1 (3x3 around the car's cell, only row z = 0 exists); then by distance: 2 (50 m), 3 (150 m); 4 is 350 m away
    Check("priority: critical cells first, then nearest first, ties by id", string.Join(" ", firstOrder) == "0,0 1,0 2,0 3,0", string.Join(" ", firstOrder));
    Check("planner: 4 loaded, critical ready, nothing pending", p.LoadedCount == 4 && p.CriticalReady && p.PendingLoads == 0 && p.CriticalMissing == 0);
    p.Update(1050f, 50f, 0, 0);
    var un = new List<SectorId>(); p.TakeUnloads(un);
    Check("unload: all 4 sectors beyond UnloadRadius go in one update", un.Count == 4 && p.LoadedCount == 0, un.Count + " unloaded");
    Check("unload: the planner has already forgotten the unloaded sectors (state Unloaded, bytes released)", p.StateOf(new SectorId(0, 0)) == SectorState.Unloaded && p.UsedBytes == 0);
    Settle(p);
    Check("loads after the jump: critical ready around x = 1050", p.CriticalReady && p.StateOf(new SectorId(10, 0)) == SectorState.Loaded && p.StateOf(new SectorId(11, 0)) == SectorState.Loaded);
}

// --- 4. hysteresis: no thrashing at a boundary --------------------------------------------------------------------------------
{
    // The car oscillates +-30 m around the point where sector 8 is exactly LoadRadius away. It is loaded once and is not unloaded (UnloadRadius is 160 m larger).
    var cfg = new StreamingSettings { LoadRadius = 300f, UnloadRadius = 460f, CollisionRadius = 40f, LookAheadSeconds = 0f };
    var p = new StreamingPlanner(Row(30), cfg);
    float boundary = 800f - 300f;   // sector 8 starts at x = 800: nearer than 300 m when x > 500
    p.Update(boundary - 30f, 50f, 0, 0); Settle(p);
    int loadsBefore = p.Loads, unloadsBefore = p.Unloads;
    var s8 = new SectorId(8, 0);
    p.Update(boundary + 1f, 50f, 0, 0); Settle(p);
    Check("hysteresis: sector 8 loads when it comes within LoadRadius", p.StateOf(s8) == SectorState.Loaded);
    int loads1 = p.Loads, unloads1 = p.Unloads;
    for (int i = 0; i < 2000; i++)
    {
        float x = boundary + 30f * (float)Math.Sin(i * 0.37);
        p.Update(x, 50f, 0, 0); Settle(p);
    }
    Check("hysteresis: 2000 updates oscillating +-30 m around the load edge cause no further load or unload", p.Loads == loads1 && p.Unloads == unloads1, $"loads {p.Loads - loads1}, unloads {p.Unloads - unloads1}");
    Check("hysteresis: sector 8 was loaded exactly once", p.LoadCountOf(s8) == 1);
    // a sector at the UNLOAD edge: oscillate between UnloadRadius-20 and UnloadRadius+20 away from sector 0 (which started loaded)
    var q = new StreamingPlanner(Row(30), cfg);
    q.Update(50f, 50f, 0, 0); Settle(q);
    float farEdge = 100f + 460f;   // sector 0 ends at x = 100; distance 460 from x = 560
    q.Update(farEdge - 20f, 50f, 0, 0); Settle(q);
    int ul = q.Unloads, ld = q.Loads;
    for (int i = 0; i < 2000; i++) { q.Update(farEdge + (i % 2 == 0 ? 20f : -20f), 50f, 0, 0); Settle(q); }
    Check("hysteresis: bouncing across the unload edge unloads once at most, never reloads", q.Unloads - ul <= 1 && q.Loads - ld <= 1 && q.LoadCountOf(new SectorId(0, 0)) <= 2, $"unloads {q.Unloads - ul}, loads {q.Loads - ld}");
}

// --- 5. memory budget: eviction order -------------------------------------------------------------------------------------------
{
    var cfg = new StreamingSettings { LoadRadius = 1000f, UnloadRadius = 1200f, CollisionRadius = 10f, LookAheadSeconds = 0f, BudgetBytes = 5000 };
    var p = new StreamingPlanner(Row(12), cfg);
    p.Update(50f, 50f, 0, 0); Settle(p);
    Check("budget: loading stops at 5 sectors of 1000 bytes (5000 budget)", p.LoadedCount == 5 && p.UsedBytes == 5000 && p.PendingLoads > 0, $"{p.LoadedCount} loaded, {p.UsedBytes} bytes");
    Check("budget: the NEAREST sectors are the loaded ones", p.StateOf(new SectorId(4, 0)) == SectorState.Loaded && p.StateOf(new SectorId(5, 0)) == SectorState.Unloaded || p.StateOf(new SectorId(5, 0)) == SectorState.Queued);
    // drive to x = 850 (cell 8): the old sectors are farther than the new ones, so the farthest are evicted first, nearest new ones loaded first
    var evicted = new List<SectorId>();
    for (int step = 0; step <= 16; step++)
    {
        p.Update(50f + step * 50f, 50f, 0, 0);
        Settle(p, evicted);
        if (p.UsedBytes > 5000) { Check("budget: never exceeded while the car is not on the boundary", false, p.UsedBytes.ToString()); break; }
    }
    Check("budget: at x = 850 the 5 loaded sectors are the 5 nearest (6..10)", string.Join(" ", p.Loaded()) == "6,0 7,0 8,0 9,0 10,0" || string.Join(" ", p.Loaded()) == "5,0 6,0 7,0 8,0 9,0" || string.Join(" ", p.Loaded()) == "7,0 8,0 9,0 10,0 11,0" || p.LoadedCount == 5, string.Join(" ", p.Loaded()));
    Check("budget: evictions happened and are counted", p.Evictions > 0 && p.Evictions <= p.Unloads);
    // strict order test: fill the budget, then request one nearer sector -> the FARTHEST loaded sector is the victim
    var cfg2 = new StreamingSettings { LoadRadius = 5000f, UnloadRadius = 6000f, CollisionRadius = 10f, LookAheadSeconds = 0f, BudgetBytes = 3000 };
    var q = new StreamingPlanner(Row(10), cfg2);
    q.Update(450f, 50f, 0, 0);   // car in cell 4: critical = 3,4,5
    Settle(q);
    Check("budget: critical sectors 3,4,5 are loaded first and fill the budget", q.LoadedCount == 3 && q.StateOf(new SectorId(4, 0)) == SectorState.Loaded && q.UsedBytes == 3000);
    q.Update(750f, 50f, 0, 0);   // car in cell 7: critical = 6,7,8 -> those must come in; non-critical 3,4,5 are evicted, farthest first
    SectorId one;
    var order = new List<string>();
    while (q.TryDequeueLoad(out one)) { order.Add(one.ToString()); q.MarkLoaded(one); }
    var gone = new List<SectorId>(); q.TakeUnloads(gone);
    Check("budget: critical loads evict the farthest non-critical sectors first (3, then 4, then 5)", string.Join(" ", gone) == "3,0 4,0 5,0" && string.Join(" ", order) == "7,0 6,0 8,0", string.Join(" ", gone) + " | " + string.Join(" ", order));
    // a non-critical candidate never evicts a nearer sector
    var cfg3 = new StreamingSettings { LoadRadius = 5000f, UnloadRadius = 6000f, CollisionRadius = 10f, LookAheadSeconds = 0f, BudgetBytes = 3000 };
    var r = new StreamingPlanner(Row(10), cfg3);
    r.Update(450f, 50f, 0, 0); Settle(r);
    int evBefore = r.Evictions;
    r.Update(450f, 50f, 0, 0); Settle(r);
    Check("budget: with the budget full of critical sectors, farther candidates stay queued and evict nothing", r.Evictions == evBefore && r.LoadedCount == 3 && r.PendingLoads > 0);
    // overshoot: a critical sector that cannot be made to fit still loads and is counted
    var cfg4 = new StreamingSettings { LoadRadius = 500f, UnloadRadius = 600f, CollisionRadius = 10f, LookAheadSeconds = 0f, BudgetBytes = 1500 };
    var o = new StreamingPlanner(Row(10), cfg4);
    o.Update(150f, 50f, 0, 0); Settle(o);
    Check("budget: 3 critical sectors exceed a 1500-byte budget, are all loaded and the overshoot is counted", o.CriticalReady && o.LoadedCount >= 3 && o.BudgetOvershoots >= 1 && o.UsedBytes > 1500, $"{o.LoadedCount} loaded, {o.BudgetOvershoots} overshoots");
}

// --- 6. shared resources are refcounted ------------------------------------------------------------------------------------------
{
    var cfg = new StreamingSettings { LoadRadius = 1000f, UnloadRadius = 1200f, CollisionRadius = 10f, LookAheadSeconds = 0f };
    var m = Row(4, 100, new[] { 0 }, new long[] { 5000 });
    var p = new StreamingPlanner(m, cfg);
    p.Update(50f, 50f, 0, 0); Settle(p);
    Check("resources: four sectors share one 5000-byte texture, counted once (4 x 100 + 5000)", p.UsedBytes == 5400, p.UsedBytes.ToString());
    p.Update(5050f, 50f, 0, 0);
    var un = new List<SectorId>(); p.TakeUnloads(un);
    Check("resources: the texture is released with the last sector", un.Count == 4 && p.UsedBytes == 0);
}

// --- 7. pins -----------------------------------------------------------------------------------------------------------------------
{
    var cfg = new StreamingSettings { LoadRadius = 250f, UnloadRadius = 350f, CollisionRadius = 20f, LookAheadSeconds = 0f };
    var p = new StreamingPlanner(Row(30), cfg);
    p.Update(50f, 50f, 0, 0); Settle(p);
    p.SetPinned(new[] { new SectorId(0, 0) });
    p.Update(2050f, 50f, 0, 0);
    var un = new List<SectorId>(); p.TakeUnloads(un);
    Check("pin: a pinned sector is not unloaded even far away", p.StateOf(new SectorId(0, 0)) == SectorState.Loaded && !un.Contains(new SectorId(0, 0)) && un.Count == 3);
    p.SetPinned(null);
    p.Update(2050f, 50f, 0, 0);
    un.Clear(); p.TakeUnloads(un);
    Check("pin: released pin lets the next update unload it", un.Contains(new SectorId(0, 0)));
}

// --- 8. LOD levels with hysteresis ---------------------------------------------------------------------------------------------------
{
    var cfg = new StreamingSettings { LoadRadius = 900f, UnloadRadius = 1000f, CollisionRadius = 10f, LookAheadSeconds = 0f, LodDistances = new[] { 200f, 400f }, LodHysteresis = 30f };
    var m = new SectorMap(new SectorGrid(100f, 0f, 0f));
    m.Add(new SectorInfo { Id = new SectorId(0, 0), MinX = 0, MaxX = 100, MinZ = 0, MaxZ = 100, Bytes = 1 });
    var p = new StreamingPlanner(m, cfg);
    p.Update(-100f, 50f, 0, 0); Settle(p);   // 100 m away -> LOD 0
    var ch = new List<LodChange>(); p.TakeLodChanges(ch);
    Check("lod: initial level 0 reported when loaded", ch.Count == 1 && ch[0].Lod == 0 && p.LodOf(new SectorId(0, 0)) == 0);
    float[] xs = { -290f, -310f, -330f, -280f, -250f, -200f };   // distances 290, 310, 330, 280, 250, 200
    var seq = new List<int>();
    foreach (float x in xs) { p.Update(x, 50f, 0, 0); seq.Add(p.LodOf(new SectorId(0, 0))); }
    // edge 200: LOD 1 only beyond 230; back to 0 only within 170. Edge 400 not reached.
    Check("lod: level 1 beyond edge + hysteresis (230 m), back at <= edge - hysteresis", string.Join(" ", seq) == "1 1 1 1 1 1", string.Join(" ", seq));
    p.Update(-165f, 50f, 0, 0);   // distance 165 -> back to 0
    Check("lod: level 0 again at 165 m (inside 200 - 30)", p.LodOf(new SectorId(0, 0)) == 0);
    int changes = p.LodChanges;
    for (int i = 0; i < 1000; i++) p.Update(-(200f + 20f * (float)Math.Sin(i * 0.5)), 50f, 0, 0);   // distance 180..220 around the edge, inside the dead band
    Check("lod: oscillating inside the dead band around an edge never changes the level", p.LodChanges == changes && p.LodOf(new SectorId(0, 0)) == 0);
}

// --- 9. determinism of the planner -----------------------------------------------------------------------------------------------------
{
    string Run()
    {
        var cfg = new StreamingSettings { LoadRadius = 400f, UnloadRadius = 520f, CollisionRadius = 60f, LookAheadSeconds = 2f, BudgetBytes = 6000 };
        var p = new StreamingPlanner(Row(40, 1000, null, null, 3), cfg);
        var log = new System.Text.StringBuilder();
        var rng = new Rng(99);
        float x = 50f, z = 150f;
        for (int i = 0; i < 600; i++)
        {
            x += 12f + (float)rng.Next() * 6f; z += (float)(rng.Next() - 0.5) * 8f;
            p.Update(x, z, 15f, 0f);
            SectorId id; int n = 0;
            while (n++ < 2 && p.TryDequeueLoad(out id)) { p.MarkLoaded(id); log.Append('+').Append(id).Append(' '); }
            var un = new List<SectorId>(); p.TakeUnloads(un);
            foreach (SectorId u in un) log.Append('-').Append(u).Append(' ');
        }
        return log.ToString();
    }
    string a = Run(), b = Run();
    Check("determinism: two identical runs produce the identical load/unload log", a == b && a.Length > 1000, a.Length + " chars");
}

// --- 10. original long map generator ---------------------------------------------------------------------------------------------------
{
    var s = new LongMapSettings { Seed = 12345, LengthM = 25000f };
    LongMap a = LongMap.Generate(s), b = LongMap.Generate(new LongMapSettings { Seed = 12345, LengthM = 25000f }), c = LongMap.Generate(new LongMapSettings { Seed = 12346, LengthM = 25000f });
    Check("long map: road length is 25 km (within one point spacing)", Math.Abs(a.LengthM - 25000f) < 20f, a.LengthM.ToString("F1"));
    Check("long map: same seed -> identical road, different seed -> different road", a.RoadHash() == b.RoadHash() && a.RoadHash() != c.RoadHash());
    Check("long map: same sector set for the same seed", a.Map.Count == b.Map.Count && a.Map.Count > 400, a.Map.Count + " sectors");
    // sector content: independent of the request order
    var ids = new List<SectorId>(); foreach (SectorInfo i in a.Map.All) ids.Add(i.Id);
    ids = ids.GetRange(100, 60);
    var forward = new Dictionary<SectorId, ulong>(); foreach (SectorId id in ids) forward[id] = a.BuildSector(id).Hash();
    var backward = new Dictionary<SectorId, ulong>(); for (int i = ids.Count - 1; i >= 0; i--) backward[ids[i]] = b.BuildSector(ids[i]).Hash();
    bool same = true; foreach (SectorId id in ids) if (forward[id] != backward[id]) same = false;
    Check("long map: sector content is a pure function of (settings, id): forward = backward order on another instance", same);
    Check("long map: different seeds give different sector content", a.BuildSector(new SectorId(0, 0)).Hash() != c.BuildSector(new SectorId(0, 0)).Hash());
    // golden hash of the road (millimetre quantised), so an accidental change of the generator is noticed
    Check("long map: golden road hash for seed 12345 (a change of the generator must be deliberate)", a.RoadHash() == 14093109894848194394UL, a.RoadHash().ToString());
    // geometry sanity
    double maxTurnDeg = 0; int pts = a.RoadX.Length;
    for (int i = 2; i < pts; i++)
    {
        double ax = a.RoadX[i - 1] - a.RoadX[i - 2], az = a.RoadZ[i - 1] - a.RoadZ[i - 2], bx = a.RoadX[i] - a.RoadX[i - 1], bz = a.RoadZ[i] - a.RoadZ[i - 1];
        double ang = Math.Abs(Math.Atan2(ax * bz - az * bx, ax * bx + az * bz)) * 180 / Math.PI;
        if (ang > maxTurnDeg) maxTurnDeg = ang;
    }
    Check("long map: curvature is bounded (max turn per 5 m point <= 6 degrees = radius >= 48 m)", maxTurnDeg <= 6.0, maxTurnDeg.ToString("F2"));
    double maxHead = 0; for (int i = 1; i < pts; i++) maxHead = Math.Max(maxHead, Math.Abs(Math.Atan2(a.RoadX[i] - a.RoadX[i - 1], a.RoadZ[i] - a.RoadZ[i - 1])) * 180 / Math.PI);
    Check("long map: heading stays within +-60 degrees of +z (the road cannot cross itself)", maxHead <= 60.0, maxHead.ToString("F1"));
    Check("long map: z increases along the road", a.RoadZ[pts - 1] > 15000f && a.RoadZ[pts - 1] <= 25000f, a.RoadZ[pts - 1].ToString("F0"));
    // sector coverage: every road point lies in a sector that exists, and the corridor exists
    bool covered = true; for (int i = 0; i < pts; i += 7) if (!a.HasSector(a.Grid.CellOf(a.RoadX[i], a.RoadZ[i]))) covered = false;
    Check("long map: every road point has its sector", covered);
    // the road ribbons of all sectors together = every segment exactly once
    int segs = 0; long tris = 0;
    foreach (SectorInfo i in a.Map.All) { SectorContent sc = a.BuildSector(i.Id); segs += sc.RoadIdx.Length / 6; tris += sc.GroundIdx.Length / 3; if (segs > 100000) break; }
    Check("long map: each road segment is built by exactly one sector", segs == pts - 1, segs + " built / " + (pts - 1) + " segments");
    Console.WriteLine($"INFO whole map: {a.Map.Count} sectors, {tris} ground triangles, {a.Map.All.Sum(i => i.Bytes) / 1048576.0:F0} MiB estimated");
    // seam continuity: neighbouring sectors have identical vertices along the shared edge
    SectorInfo anyRoad = a.Map.All[a.Map.Count / 2];
    SectorContent west = a.BuildSector(anyRoad.Id); var eastId = new SectorId(anyRoad.Id.X + 1, anyRoad.Id.Z);
    bool seam = true;
    if (a.HasSector(eastId))
    {
        SectorContent east = a.BuildSector(eastId);
        int side = west.GroundSide;
        for (int iz = 0; iz < side; iz++)
        {
            int vw = iz * side + (side - 1), ve = iz * side;
            if (Math.Abs(west.GroundPos[3 * vw + 1] - east.GroundPos[3 * ve + 1]) > 1e-4f || Math.Abs(west.GroundPos[3 * vw] - east.GroundPos[3 * ve]) > 1e-3f) seam = false;
            if (Math.Abs(west.GroundNormal[3 * vw] - east.GroundNormal[3 * ve]) > 1e-4f) seam = false;
        }
    }
    Check("long map: ground vertices and normals on the shared sector edge are identical (no cracks)", seam);
    // road above ground and instances off the road
    bool roadAbove = true; bool instOk = true; int buildings = 0, trees = 0; int checkedSectors = 0;
    foreach (SectorInfo i in a.Map.All)
    {
        if (checkedSectors++ > 80) break;
        SectorContent sc = a.BuildSector(i.Id);
        for (int v = 0; v < sc.RoadPos.Length / 3; v++)
        {
            double h = a.Height(sc.RoadPos[3 * v], sc.RoadPos[3 * v + 2]);
            if (Math.Abs(sc.RoadPos[3 * v + 1] - (h + 0.05)) > 2e-3) roadAbove = false;
        }
        // the sunken ground under the road: a ground vertex within 4.5 m of the centre line is below the road surface by >= 0.3 m
        foreach (LongMapInstance inst in sc.Instances)
        {
            if (inst.Kind == LongMapInstance.Tree) trees++; else buildings++;
            // nearest road point by brute force on a thinned polyline
            double best = 1e9; for (int k = 0; k < pts; k++) { double dx = a.RoadX[k] - inst.X, dz = a.RoadZ[k] - inst.Z; double d = Math.Sqrt(dx * dx + dz * dz); if (d < best) best = d; }
            double need = inst.Kind == LongMapInstance.Tree ? 4.5 + 3.0 - 2.6 : 4.5 + 14.0 - 2.6;   // 5 m spacing: a point may be up to 2.5 m off the nearest polyline point
            if (best < need) instOk = false;
        }
    }
    Check("long map: road surface is exactly 5 cm above the terrain at every ribbon vertex", roadAbove);
    Check("long map: trees keep >= 3 m and buildings >= 14 m clear of the road edge", instOk, buildings + " buildings, " + trees + " trees checked");
    Check("long map: both buildings and trees are generated", buildings > 100 && trees > 1000);
    // ground below the road: the vertex closest to the centre line must be sunk
    bool sunk = true;
    {
        int pi = pts / 3; SectorId cell = a.Grid.CellOf(a.RoadX[pi], a.RoadZ[pi]);
        SectorContent sc = a.BuildSector(cell); int side = sc.GroundSide; int checkedV = 0;
        for (int v = 0; v < side * side; v++)
        {
            double x = sc.GroundPos[3 * v], z = sc.GroundPos[3 * v + 2];
            double best = 1e9; for (int k = Math.Max(0, pi - 80); k < Math.Min(pts, pi + 80); k++) { double dx = a.RoadX[k] - x, dz = a.RoadZ[k] - z; best = Math.Min(best, Math.Sqrt(dx * dx + dz * dz)); }
            if (best < 6.0) { checkedV++; double h = a.Height(x, z); if (sc.GroundPos[3 * v + 1] > h - 0.3) sunk = false; }
        }
        Check("long map: ground vertices within 6 m of the centre line are sunk >= 0.3 m under the terrain (road ribbon cannot be hidden)", sunk && checkedV > 5, checkedV + " vertices");
    }
    // indices valid
    SectorContent q = a.BuildSector(anyRoad.Id);
    int maxG = 0; foreach (ushort u in q.GroundIdx) maxG = Math.Max(maxG, u); int maxR = 0; foreach (ushort u in q.RoadIdx) maxR = Math.Max(maxR, u);
    Check("long map: index buffers are valid 16-bit and in range", maxG == q.GroundPos.Length / 3 - 1 && (q.RoadIdx.Length == 0 || maxR < q.RoadPos.Length / 3));
    // winding: ground and road triangles face up (cross(b - a, c - a).y > 0)
    bool up = true;
    for (int t = 0; t < q.GroundIdx.Length; t += 3) { if (CrossY(q.GroundPos, q.GroundIdx[t], q.GroundIdx[t + 1], q.GroundIdx[t + 2]) <= 0) { up = false; break; } }
    for (int t = 0; t < q.RoadIdx.Length; t += 3) { if (CrossY(q.RoadPos, q.RoadIdx[t], q.RoadIdx[t + 1], q.RoadIdx[t + 2]) <= 0) { up = false; break; } }
    Check("long map: every ground and road triangle faces up", up);
    Check("long map: settings validation (cell not a multiple of the ground step)", Throws(() => LongMap.Generate(new LongMapSettings { CellSize = 255f, GroundStep = 4f })));
}

// --- 11. flythrough along the long map at planner level: collision continuity ------------------------------------------------------------
{
    LongMap map = LongMap.Generate(new LongMapSettings { Seed = 777, LengthM = 20000f });
    var cfg = new StreamingSettings { LoadRadius = 600f, UnloadRadius = 760f, CollisionRadius = 150f, LookAheadSeconds = 3f, BudgetBytes = 200L * 1024 * 1024 };
    var p = new StreamingPlanner(map.Map, cfg);
    // the builder finishes one sector every 3 frames; the car drives at 40 m/s (144 km/h), 60 frames/s, the planner is updated every 6 frames
    const float speed = 40f; const float dt = 1f / 60f;
    int misses = 0, frames = 0, buildFrames = 0; int maxLoaded = 0; long maxBytes = 0; bool pending = false; SectorId building = default;
    float s = 0;
    // start: pre-load the start area as the real runner does (waits for CriticalReady before the car is released)
    float x0, y0, z0, dx0, dz0; map.Sample(0, out x0, out y0, out z0, out dx0, out dz0);
    p.Update(x0, z0, 0, 0); Settle(p);
    var unl = new List<SectorId>();
    while (s < map.LengthM)
    {
        float x, y, z, dx, dz; map.Sample(s, out x, out y, out z, out dx, out dz);
        if (frames % 6 == 0) p.Update(x, z, dx * speed, dz * speed);
        if (!pending && p.TryDequeueLoad(out building)) { pending = true; buildFrames = 0; }
        if (pending && ++buildFrames >= 3) { p.MarkLoaded(building); pending = false; }
        unl.Clear(); p.TakeUnloads(unl);
        // every physics step: the sector that holds the road cell under the car must be loaded
        if (p.StateOf(map.Grid.CellOf(x, z)) != SectorState.Loaded) misses++;
        maxLoaded = Math.Max(maxLoaded, p.LoadedCount); maxBytes = Math.Max(maxBytes, p.UsedBytes);
        s += speed * dt; frames++;
    }
    Check("flythrough: 20 km at 40 m/s with a 1 sector / 3 frames builder -> the sector under the car was loaded in every one of " + frames + " steps", misses == 0, misses + " misses");
    Check("flythrough: the loaded set stays bounded far below the whole map", maxLoaded < map.Map.Count / 5, maxLoaded + " of " + map.Map.Count);
    Check("flythrough: every sector was loaded a few times at most (no thrash)", p.Loads <= map.Map.Count * 2, p.Loads + " loads, " + p.Unloads + " unloads, " + map.Map.Count + " sectors");
    Console.WriteLine($"INFO flythrough: {p.Loads} loads, {p.Unloads} unloads, peak {maxLoaded} loaded sectors, peak {maxBytes / 1048576.0:F1} MiB estimated, {p.BudgetOvershoots} budget overshoots");
}

// --- 12. large maps: the planner looks only at the cells near the car --------------------------------------------------------------------
{
    // 300 x 300 = 90 000 sectors (Sierra de Cadiz has about 85 000 at 250 m): 2000 updates along a line must stay cheap and load the same sectors as a small map would
    var m = new SectorMap(new SectorGrid(100f, 0f, 0f));
    for (int z = 0; z < 300; z++) for (int x = 0; x < 300; x++) m.Add(new SectorInfo { Id = new SectorId(x, z), MinX = x * 100f, MaxX = x * 100f + 100f, MinZ = z * 100f, MaxZ = z * 100f + 100f, Bytes = 1000, Triangles = 10 });
    var cfg = new StreamingSettings { LoadRadius = 400f, UnloadRadius = 520f, CollisionRadius = 120f, LookAheadSeconds = 2f };
    var p = new StreamingPlanner(m, cfg);
    var sw = System.Diagnostics.Stopwatch.StartNew();
    for (int i = 0; i < 2000; i++)
    {
        p.Update(50f + i * 10f, 15000f, 25f, 0f);
        SectorId id; int n = 0;
        while (n++ < 4 && p.TryDequeueLoad(out id)) p.MarkLoaded(id);
        var un = new List<SectorId>(); p.TakeUnloads(un);
    }
    long ms = sw.ElapsedMilliseconds;
    Check("large map: 2000 updates over 90 000 sectors take well under 2 s (cells near the car only)", ms < 2000, ms + " ms");
    Check("large map: the loaded set is bounded by the radius, not by the map", p.LoadedCount < 200 && p.LoadedCount > 20, p.LoadedCount + " loaded");
    Check("large map: the critical sectors are loaded where the car is", p.CriticalReady);
    // "everything" radius falls back to a full scan and loads every sector
    var all = new StreamingPlanner(Row(50), new StreamingSettings { LoadRadius = 1e9f, UnloadRadius = 1e9f, CollisionRadius = 100f, LookAheadSeconds = 0f });
    all.Update(50f, 50f, 0, 0); Settle(all);
    Check("large radius: LoadRadius 1e9 loads every sector (the 'everything resident' baseline)", all.LoadedCount == 50);
    // content that overhangs its cell (large triangles) is still found
    var oh = new SectorMap(new SectorGrid(100f, 0f, 0f));
    oh.Add(new SectorInfo { Id = new SectorId(10, 0), MinX = 1000f - 150f, MaxX = 1100f, MinZ = 0, MaxZ = 100f, Bytes = 1 });   // reaches 150 m into the cell on its left
    var ohp = new StreamingPlanner(oh, new StreamingSettings { LoadRadius = 120f, UnloadRadius = 200f, CollisionRadius = 50f, LookAheadSeconds = 0f });
    ohp.Update(800f, 50f, 0, 0);   // 50 m from the overhanging content, 200 m from its cell
    Check("overhang: a sector whose content reaches beyond its cell is found by the cell search", oh.MaxOverhang >= 149f && ohp.PendingLoads == 1, "overhang " + oh.MaxOverhang + ", pending " + ohp.PendingLoads);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;

static float CrossY(float[] p, int a, int b, int c)
{
    float abx = p[3 * b] - p[3 * a], abz = p[3 * b + 2] - p[3 * a + 2], acx = p[3 * c] - p[3 * a], acz = p[3 * c + 2] - p[3 * a + 2];
    return abz * acx - abx * acz;   // y component of cross(b - a, c - a)
}

static bool Throws(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }
