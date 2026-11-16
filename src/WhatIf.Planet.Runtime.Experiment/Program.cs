using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WhatIf.Planet;
using WhatIf.Planet.FarLayer;
using WhatIf.Planet.Runtime;
using WhatIf.Planet.Runtime.Experiment;
using WhatIf.Planet.WorldGen;

// RG-172: What If planet streaming runtime experiment. Modes (the runner starts each in its own process, one after another, under the measurement lock):
//   drive <out>     drive-4x: 120 m/s ground vehicle for 300 s on a great circle across the cube edge, real threads, 60 Hz pacing -> rows-drive.txt, drive-frames.csv, samples.txt
//   verify <out>    fresh process: 200 sampled sectors of the drive rebuilt directly with SectorBuild.Build, bit compare (row t8) -> rows-verify.txt
//   cold <out>      cold spawn: empty caches, teleport to a new region, time until the 600 m near set is complete (t5) -> rows-cold.txt
//   flight <out>    250 m/s at 5 km altitude for 60 s (t1, t7, far-layer coverage) -> rows-flight.txt
//   report <out> <md> <csv> --sha <sha> --hw "<..>" --wall <s> [--design <file>]
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture; CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length < 2) { Console.Error.WriteLine("usage: drive|verify|cold|flight|report <outdir> ..."); return 2; }
string mode = args[0], dir = args[1]; Directory.CreateDirectory(dir);
string Opt(string name, string def) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
string F(double v, string f = "F3") => Stats.F(v, f);
void WriteRows(string name, List<Row> rows) { File.WriteAllLines(System.IO.Path.Combine(dir, "rows-" + name + ".txt"), rows.Select(r => r.Line())); foreach (var r in rows) Console.WriteLine($"{r.Result,-6} {r.Id,-12} {r.Value} [{r.Threshold}] {r.Note}"); }
Scenarios.HighResTimer();
System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;   // lever 1 for main-thread pauses while region builds churn the heap

switch (mode)
{
    case "drive": return Drive();
    case "verify": return Verify();
    case "cold": return Cold();
    case "flight": return Flight();
    case "report": return Report();
    case "profile": return Profile();
    case "adrive": return AnchorDrive.Run(dir, Opt("--variant", "B"), double.Parse(Opt("--seconds", "300")), 120.0);
    case "cpath": case "cdrive": case "cverify": case "ccold": case "cflight": case "ct9": return AnchorRun.Run(mode, dir, Opt);   // RG-184 B5
    case "creport": return AnchorRun.Report(dir, args[2], args[3], Opt("--sha", "?"), Opt("--hw", "?"), Opt("--wall", "?"));
}
Console.Error.WriteLine("unknown mode " + mode); return 2;

int Drive()
{
    double Seconds = double.Parse(Opt("--seconds", "300")); const double Speed = 120.0, Warm = 10.0;
    var rows = new List<Row>(); bool land = Opt("--path", "ocean") == "land"; string sfx = land ? "-land" : ""; var path = land ? GreatCircle.DriveLand(Speed) : GreatCircle.Drive(Speed);
    Console.WriteLine("path " + (land ? "land" : "ocean (RG-172)") + ": " + Scenarios.PathKinds(path, Seconds)); rows.Add(Row.Report("b1-path" + sfx, land ? "land drive" : "RG-172 drive", Scenarios.PathKinds(path, Seconds)));
    Scenarios.CrossingCount(path, Seconds, out int regionChanges, out int faceChanges, out var regionList);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); long gc0 = GC.GetTotalMemory(true);
    var hs = Scenarios.HeightFunc();       // ground height for the camera path (main thread only, own PlanetSurface, separate from the streamer's)
    using (var s = new PlanetStreamer(Scenarios.Factory, Scenarios.HeightFunc()))
    {
        var samples = new ConcurrentQueue<string>(); int cnt = 0;
        s.OnSectorBuilt = (id, d) => { if (Interlocked.Increment(ref cnt) % 3 == 0 && samples.Count < 300) samples.Enqueue($"{id.Face} {id.Row} {id.Col} {SectorHash.Of(d)}"); };
        var sw0 = Stopwatch.StartNew(); int pre = s.PrebuildFar(3); double preS = sw0.Elapsed.TotalSeconds;
        double settleS = Scenarios.Settle(s, path.Dir(0), 0.0, 180, true);
        Console.WriteLine($"far prebuild {pre} nodes {preS:F1} s; settled (start region world + 600 m near set + far layer) after {settleS:F1} s; regions ready {s.ReadyRegionCount}");
        var r = Scenarios.Run(s, t => path.Dir(t), 0.0, Seconds, Warm, true, true, hs);
        long gcEnd = GC.GetTotalMemory(true); long cacheEnd = s.CacheBytes;
        File.WriteAllText(System.IO.Path.Combine(dir, "drive-frames" + sfx + ".csv"), Scenarios.Csv(r, "drive"));
        File.WriteAllLines(System.IO.Path.Combine(dir, "samples" + sfx + ".txt"), samples.Take(260));

        // t1
        double p95 = Stats.Pct(r.FrameMs, 0.95), max = r.FrameMs.Max(), p50 = Stats.Pct(r.FrameMs, 0.5), p95n = Stats.Pct(r.FrameMsNoFar, 0.95), maxn = r.FrameMsNoFar.Max();
        rows.Add(Row.Proto("t1-drive" + sfx, $"P95 {F(p95)} ms / P99.9 {F(Stats.Pct(r.FrameMs, 0.999))} ms / max {F(max)} ms, {r.FrameMs.Count(x => x > 4.0)} frames > 4 ms", "P95 <= 1.0 ms, P99.9 <= 2.0 ms (frames > 4 ms reported)", p95 <= 1.0 && Stats.Pct(r.FrameMs, 0.999) <= 2.0, $"{r.Frames} frames, Update + wanted sets + integration + NearSet + far selection + far node builds (budget {s.P.FarBuildBudgetMs} ms/frame); median {F(p50)} ms, P99 {F(Stats.Pct(r.FrameMs, 0.99))} ms, P99.9 {F(Stats.Pct(r.FrameMs, 0.999))} ms, {r.FrameMs.Count(x => x > 4.0)} frames > 4 ms ({string.Join("; ", r.SlowFrames.Where(l => l.Contains("farBuilt=0")).Take(6).Select(l => l.Replace(" integrated=0", "")))}); GC during the run gen0/1/2 {r.GcC0}/{r.GcC1}/{r.GcC2} (gen0 {F(r.GcC0 / r.WallS, "F2")}/s), pause {F(r.GcPauseMs, "F0")} ms; without frames that built far nodes: P95 {F(p95n)} / max {F(maxn)} ms ({r.FrameMsNoFar.Count} frames); the coverage check runs outside the timed part"));
        File.WriteAllLines(System.IO.Path.Combine(dir, "drive-slow-frames" + sfx + ".txt"), r.SlowFrames); File.WriteAllLines(System.IO.Path.Combine(dir, "drive-coverage-violations" + sfx + ".txt"), r.ViolDetail);
        foreach (var l in r.ViolDetail.Take(10)) Console.WriteLine("  viol " + l);
        Console.WriteLine($"slow frames (>= 2 ms): {r.SlowFrames.Count}; GC during run gen0/1/2 {r.GcC0}/{r.GcC1}/{r.GcC2}, total pause {r.GcPauseMs:F0} ms; coverage: random {r.BadRandom}, near vertices {r.BadNear}, checks with violation {r.ChecksWithViolation} (t {r.FirstViolT:F1}..{r.LastViolT:F1} s)");
        foreach (var l in r.SlowFrames.Take(12)) Console.WriteLine("  " + l);
        foreach (var b in s.RegionBuilds) Console.WriteLine($"region world {b.Id}: started {b.StartS:F1} s, ready {b.ReadyS:F1} s ({b.ReadyS - b.StartS:F1} s)");
        var rb = s.RegionBuilds.Select(b => b.ReadyS - b.StartS).ToList();
        rows.Add(Row.Report("b3-regionbuild" + sfx, rb.Count > 0 ? $"P95 {F(Stats.Pct(rb, 0.95), "F1")} s, median {F(Stats.Pct(rb, 0.5), "F1")} s, max {F(rb.Max(), "F1")} s" : "none", $"{rb.Count} region builds in the streamer (2 workers, BelowNormal) over the run; gen0 {F(r.GcC0 / r.WallS, "F2")}/s, GC pause {F(r.GcPauseMs, "F0")} ms; path: {Scenarios.PathKinds(path, Seconds)}"));
        // t2
        rows.Add(Row.Proto("t2-holes" + sfx, $"{r.NotReady300AfterWarm} frames", "= 0", r.NotReady300AfterWarm == 0, $"frames after the first {Warm:F0} s with a wanted sector inside 300 m that is not ready"));
        rows.Add(Row.Proto("t2-coverage" + sfx, $"{r.CoverageViolationsAfterWarm} violations", "= 0", r.CoverageViolationsAfterWarm == 0, $"far coverage exactly once, every 10th frame after {Warm:F0} s: {r.CoverageChecksAfterWarm} checks x 3000 random directions + every 8th vertex of all near sectors ({r.NearVerticesChecked} vertices in total); all {r.CoverageChecks} checks incl. the first {Warm:F0} s: {r.CoverageViolations} violations"));
        rows.Add(Row.Report("t2-waiting" + sfx, $"max {r.MaxWaiting600} sectors, max wait {F(s.RegionWaitS.Count > 0 ? s.RegionWaitS.Max() : 0, "F2")} s", $"sectors inside 600 m that waited for a region world: {s.RegionWaitS.Count} sectors in total; most not ready inside 600 m in one frame: {r.MaxNotReady600}"));
        // t3
        var leads = r.Entries.Where(e => !double.IsNaN(e.ReadyS)).Select(e => e.EnterS - e.ReadyS).ToList(); int notReady = r.Entries.Count(e => double.IsNaN(e.ReadyS) || e.ReadyS > e.EnterS);
        double minLead = leads.Count > 0 ? leads.Min() : double.NaN;
        rows.Add(Row.Proto("t3-lead" + sfx, $"min lead {F(minLead, "F1")} s, {notReady} entries without a ready region", "lead >= 5 s, 0 without", notReady == 0 && minLead >= 5.0, $"{r.Entries.Count} region entries ({string.Join("; ", r.Entries.Select(e => e.Id + " lead " + F(e.EnterS - e.ReadyS, "F1") + " s"))}); path crosses {regionChanges} region borders, {faceChanges} cube edge(s): {string.Join(" > ", regionList)}"));
        // t4
        double wall = r.WallS; var A = s.StatsA; var B = s.StatsB; var lat = s.LatencyS; var latn = s.LatencyNoRegionS;
        rows.Add(Row.Report("t4-throughput" + sfx, $"B {F(B.SectorsBuilt / wall, "F1")} sectors/s, A {F(A.SectorsBuilt / wall, "F2")} sectors/s", $"over {wall:F0} s wall: B {B.SectorsBuilt} sectors (max {F(B.MaxSectorMs, "F1")} ms each), A {A.SectorsBuilt} sectors + {A.RegionsBuilt} region worlds (longest {F(A.MaxRegionS, "F1")} s)"));
        rows.Add(Row.Report("t4-queue" + sfx, $"max {s.MaxQueue} jobs", $"pending sector jobs; request-to-ready P95 {F(Stats.Pct(lat, 0.95))} s (max {F(lat.Count > 0 ? lat.Max() : 0)} s) incl. waits for region worlds, {F(Stats.Pct(latn, 0.95))} s without; {lat.Count} sectors"));
        rows.Add(Row.Report("t4-cpu" + sfx, $"A busy {F(100.0 * A.BusyTicks / Stopwatch.Frequency / wall, "F1")} %, B busy {F(100.0 * B.BusyTicks / Stopwatch.Frequency / wall, "F1")} %", $"worker wall busy share; process CPU {F(r.ProcCpuS / wall * 100, "F0")} % of one core over {wall:F0} s ({Environment.ProcessorCount} logical CPUs), main thread Update {F(r.FrameMs.Sum() / 1000 / wall * 100, "F1")} % of a core"));
        // t6
        double slopeA = Stats.Slope(r.MemT.Where(t => t >= Seconds - 100).ToList(), r.MemMiB.Where((m, i) => r.MemT[i] >= Seconds - 100).ToList()), slopeGc = (gcEnd - r.Gc200) / 1048576.0 / (Seconds - 100.0);
        double dMiB = (gcEnd - gc0) / 1048576.0;
        rows.Add(Row.Proto("t6-memory" + sfx, $"{F(dMiB, "F1")} MiB managed after the drive", "<= 150 MiB", dMiB <= 150.0, $"GC.GetTotalMemory(true) after the run minus before the streamer existed (caches, far layer, region worlds, sector pool); accounted cache bytes at the end {F(cacheEnd / 1048576.0, "F1")} MiB (sectors {s.ReadySectorCount} x {PlanetStreamer.SectorBytes / 1024} KiB, regions {s.ReadyRegionCount} x est. {s.P.RegionBytesEstimate >> 20} MiB, far nodes {s.Far.BuiltCount})"));
        rows.Add(Row.Proto("t6-slope" + sfx, $"{F(slopeGc, "F3")} MiB/s (GC), {F(slopeA, "F3")} MiB/s (accounted)", "<= 0.1 MiB/s", slopeGc <= 0.1 && slopeA <= 0.1, $"last 100 s: GC.GetTotalMemory(true) at {Seconds - 100:F0} s and at the end ({(r.Gc200 - gc0) / 1048576.0:F1} -> {dMiB:F1} MiB); accounted bytes regressed over 1 Hz samples"));
        Console.WriteLine($"drive done: wall {wall:F1} s, frames {r.Frames}, region worlds built {A.RegionsBuilt}, sectors A {A.SectorsBuilt} B {B.SectorsBuilt}, far nodes built {s.FarBuiltTotal}, nodes cached {s.Far.NodeCount}");
    }
    WriteRows("drive" + sfx, rows);
    return 0;
}

int Profile()
{
    string label = Opt("--label", "run"), cmp = Opt("--compare", null);
    RegionProfile.Run(out var seq, out var par, out var worlds, out int gcSeq, out int gcPar, out double wallSeq, out double wallPar);
    var sectors = RegionProfile.SectorHashes(worlds);
    var lines = new List<string> { $"# RG-173 region build profile, label {label}: 9 regions of block B (F0.L10.r159..161.c1022..1023, F2.L10.r1023.c159..161), surface base, seed {Scenarios.Seed}", $"sequential wall {F(wallSeq, "F1")} s, gen0 {gcSeq}; 2 threads wall {F(wallPar, "F1")} s, gen0 {gcPar}; parallel/sequential time ratio {F(wallPar / wallSeq, "F2")}" };
    lines.AddRange(RegionProfile.StageTable("## sequential", seq)); lines.AddRange(RegionProfile.StageTable("## 2 threads", par));
    lines.Add("## per region: sequential ms | MB | 2-thread ms | MB | roads | nodes | hash");
    for (int i = 0; i < seq.Count; i++) lines.Add($"{seq[i].Id}|{F(seq[i].Ms, "F0")}|{F(seq[i].Bytes / 1048576.0, "F1")}|{F(par[i].Ms, "F0")}|{F(par[i].Bytes / 1048576.0, "F1")}|{seq[i].Roads}|{seq[i].Nodes}|{seq[i].Hash}");
    lines.Add("## quality (RG-175): region | stations | beyond limit x1.02 | roads with any | smallest vertical radius m");
    int qSt = 0, qBd = 0, qRd = 0; double qMin = double.MaxValue;
    for (int i = 0; i < worlds.Count; i++)
    {
        RegionProfile.Quality(worlds[i], out int st, out int bd, out int rd, out double mr); qSt += st; qBd += bd; qRd += rd; qMin = Math.Min(qMin, mr);
        lines.Add($"{seq[i].Id}|{st}|{bd}|{rd}|{F(mr, "F0")}");
    }
    lines.Add($"QUALITY TOTAL|{qSt}|{qBd}|{qRd}|{F(qMin, "F0")}");
    File.WriteAllLines(System.IO.Path.Combine(dir, "profile-" + label + ".txt"), lines); foreach (var l in lines) Console.WriteLine(l);
    File.WriteAllLines(System.IO.Path.Combine(dir, "hashes-" + label + ".txt"), seq.Select(r => r.Id + " " + r.Hash));
    File.WriteAllLines(System.IO.Path.Combine(dir, "sectors-" + label + ".txt"), sectors);
    var rows = new List<Row>();
    int parSame = Enumerable.Range(0, seq.Count).Count(i => seq[i].Hash == par[i].Hash);
    rows.Add(Row.Report("b2-profile-" + label, $"seq median {F(RegionProfile.MedianMs(seq), "F0")} ms / {F(RegionProfile.MedianMB(seq), "F1")} MB, 2 threads median {F(RegionProfile.MedianMs(par), "F0")} ms / {F(RegionProfile.MedianMB(par), "F1")} MB", $"9 regions; parallel/sequential wall ratio {F(wallPar / wallSeq, "F2")}; gen0 seq {gcSeq}, 2 threads {gcPar}; sequential and 2-thread hashes identical {parSame}/9; stage table in profile-{label}.txt"));
    if (cmp != null)
    {
        string hb = System.IO.Path.Combine(cmp, "hashes-before.txt"), sb = System.IO.Path.Combine(cmp, "sectors-before.txt");
        var hBefore = File.ReadAllLines(hb); var hNow = seq.Select(r => r.Id + " " + r.Hash).ToArray(); int hs = hBefore.Zip(hNow, (a, b) => a == b).Count(x => x);
        var sBefore = File.ReadAllLines(sb); int ss = sBefore.Zip(sectors, (a, b) => a == b).Count(x => x);
        rows.Add(Row.Proto("b4-genresult", $"{hs}/{hNow.Length} identical", "= 9/9", hs == hNow.Length && hBefore.Length == hNow.Length, "SHA-256 of every GenResult (nodes, edges with centreline / heights / curvature, spans, settlements, log, terrain height on a 64 m grid) vs the baseline run"));
        rows.Add(Row.Proto("b4-sectors", $"{ss}/{sectors.Count} bit-identical", "= 200/200", ss == sectors.Count && sBefore.Length == sectors.Count && sectors.Count == 200, "SectorBuild.Build + SectorHash.Of of 200 sampled sectors of the 9 regions vs the baseline run"));
    }
    WriteRows("profile-" + label, rows);
    return 0;
}

int Cold()
{
    var rows = new List<Row>(); Vec3 spawn = CubeSphere.FromFaceAB(4, 0.1, -0.2);
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    using (var s = new PlanetStreamer(Scenarios.Factory, Scenarios.HeightFunc()))
    {
        var sw0 = Stopwatch.StartNew(); s.PrebuildFar(3); double preS = sw0.Elapsed.TotalSeconds;
        var sw = Stopwatch.StartNew(); double tRegion = double.NaN, tFirst = double.NaN, tDone = double.NaN; var ms = new List<double>(); double last = 0; double t0 = s.NowS;
        while (sw.Elapsed.TotalSeconds < 120)
        {
            double now = sw.Elapsed.TotalSeconds; long a = Stopwatch.GetTimestamp(); s.Update(spawn, 0.0, Math.Max(1e-3, now - last)); ms.Add((Stopwatch.GetTimestamp() - a) * 1000.0 / Stopwatch.Frequency); last = now;
            if (double.IsNaN(tRegion) && s.IsRegionReady(CubeSphere.RegionOf(spawn, SectorId.RegionLevel))) tRegion = now;
            if (double.IsNaN(tFirst) && s.Info.Ready > 0) tFirst = now;
            if (s.NearComplete(600)) { tDone = now; break; }
            Thread.Sleep(10);
        }
        bool ok = !double.IsNaN(tDone);
        rows.Add(Row.Proto("t5-cold", ok ? $"{F(tDone, "F1")} s" : "not complete in 120 s", "<= 30 s (report)", ok && tDone <= 30.0, $"empty caches, teleport to {CubeSphere.RegionOf(spawn, SectorId.RegionLevel)}: region world ready after {F(tRegion, "F1")} s, first sector {F(tFirst, "F1")} s, 600 m near set ({s.Info.WantedIn600} sectors) complete {F(tDone, "F1")} s; far layer coarse prebuild (levels 0-3) {F(preS, "F1")} s before the clock; main thread Update P95 {F(Stats.Pct(ms, 0.95))} ms / max {F(ms.Max())} ms over {ms.Count} frames; request-to-ready sector P95 {F(Stats.Pct(s.LatencyNoRegionS, 0.95))} s without the region wait"));
    }
    WriteRows("cold", rows);
    return 0;
}

int Flight()
{
    const double Speed = 250.0, Seconds = 60.0, Alt = 5000.0; var rows = new List<Row>(); var path = GreatCircle.Flight(Speed);
    using (var s = new PlanetStreamer(Scenarios.Factory, Scenarios.HeightFunc()))
    {
        var sw0 = Stopwatch.StartNew(); s.PrebuildFar(3); double settle = Scenarios.Settle(s, path.Dir(0), Alt, 120, false);
        Console.WriteLine($"flight: far prebuild + settle {sw0.Elapsed.TotalSeconds:F1} s");
        int built0 = s.FarBuiltTotal; var r = Scenarios.Run(s, t => path.Dir(t), Alt, Seconds, 10.0, true, false, Scenarios.HeightFunc());
        double p95 = Stats.Pct(r.FrameMs, 0.95), max = r.FrameMs.Max();
        rows.Add(Row.Proto("t1-flight", $"P95 {F(p95)} ms / max {F(max)} ms", "P95 <= 1.0 ms, P99.9 <= 2.0 ms (frames > 4 ms reported)", p95 <= 1.0 && Stats.Pct(r.FrameMs, 0.999) <= 2.0, $"{r.FrameMs.Count(x => x > 4.0)} frames > 4 ms, P99.9 {F(Stats.Pct(r.FrameMs, 0.999))} ms; {r.Frames} frames at {Speed} m/s, {Alt} m above ground, {s.FarBuiltTotal - built0} far nodes built, far selection {s.Selection.Nodes.Count} nodes / {s.Selection.Triangles} triangles in the last frame, {s.Far.NodeCount} nodes cached"));
        int regionsBuilt = (int)s.StatsA.RegionsBuilt;
        rows.Add(Row.Proto("t7-flight", $"{s.SectorRequests} near sectors requested, {regionsBuilt} region worlds built", "= 0 above 1500 m", s.SectorRequests == 0 && s.SectorRequestsAboveCut == 0, "no near set, no region prefetch above the clearance cut"));
        rows.Add(Row.Proto("t2-flight-coverage", $"{r.CoverageViolationsAfterWarm} violations", "= 0", r.CoverageViolationsAfterWarm == 0, $"far coverage exactly once, {r.CoverageChecksAfterWarm} checks x 3000 random directions after 10 s (all {r.CoverageChecks} checks: {r.CoverageViolations})"));
        File.WriteAllText(System.IO.Path.Combine(dir, "flight-frames.csv"), Scenarios.Csv(r, "flight"));
    }
    WriteRows("flight", rows);
    return 0;
}

int Verify()
{
    string sfxV = Opt("--path", "ocean") == "land" ? "-land" : ""; string file = System.IO.Path.Combine(dir, "samples" + sfxV + ".txt"); var rows = new List<Row>();
    if (!File.Exists(file)) { Console.Error.WriteLine("no samples.txt (run drive first)"); return 2; }
    var all = File.ReadAllLines(file).Where(l => l.Length > 0).Select(l => l.Split(' ')).Select(p => (Id: new SectorId(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2])), Hash: p[3])).Take(200).ToList();
    var regionIds = all.Select(x => x.Id.Region).Distinct().ToList(); var worlds = new RegionWorld[regionIds.Count];
    var sw = Stopwatch.StartNew(); Parallel.For(0, regionIds.Count, i => worlds[i] = Scenarios.Factory(regionIds[i]));
    int same = 0; var diff = new List<string>();
    foreach (var x in all)
    {
        var w = worlds[regionIds.IndexOf(x.Id.Region)]; var o = new AdaptedSector(); SectorBuild.Build(w, new QuadSector(x.Id), o);
        if (SectorHash.Of(o) == x.Hash) same++; else diff.Add(x.Id.ToString());
    }
    rows.Add(Row.Proto("t8-determinism" + sfxV, $"{same}/{all.Count} bit-identical", "= 200/200", all.Count >= 200 && same == all.Count, $"sectors sampled from the drive streamer (every 3rd build, hashed on the worker right after the build: all X, Z, PlanetBase, Contribution, Taper, EdgeDistM, World, Lx, Ly, Lz) vs a direct SectorBuild.Build in this fresh process ({regionIds.Count} region worlds rebuilt in {sw.Elapsed.TotalSeconds:F0} s){(diff.Count > 0 ? "; differing: " + string.Join(", ", diff.Take(5)) : "")}"));
    WriteRows("verify" + sfxV, rows);
    return 0;
}

int Report()
{
    string md = args[2], csv = args[3], sha = Opt("--sha", "?"), hw = Opt("--hw", "?"), wall = Opt("--wall", "?"), design = Opt("--design", null), extra = Opt("--extra", null);
    var rows = new List<Row>(); foreach (var n in new[] { "drive", "verify", "drive-land", "verify-land", "cold", "flight", "profile-before", "profile-after" }) { string f = System.IO.Path.Combine(dir, "rows-" + n + ".txt"); if (File.Exists(f)) rows.AddRange(File.ReadAllLines(f).Where(l => l.Length > 0).Select(Row.Parse)); }
    string Q(string s) => s != null && (s.Contains(",") || s.Contains("\"")) ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    File.WriteAllLines(csv, new[] { "id,kind,value,threshold,result,note" }.Concat(rows.Select(r => string.Join(",", r.Id, r.Kind, Q(r.Value), Q(r.Threshold), r.Result, Q(r.Note)))));
    var sb = new StringBuilder();
    if (design != null && File.Exists(design)) sb.AppendLine(File.ReadAllText(design).TrimEnd());
    sb.AppendLine(); sb.AppendLine("## Result (generated by tools/whatif-runtime/run-runtime.ps1)").AppendLine();
    sb.AppendLine($"- Commit `{sha}`; machine: {hw}; wall time of the whole run {wall} s; seed {Scenarios.Seed}; height source for the far layer: planet base noise (`PlanetNoise.HeightSampler`).").AppendLine();
    sb.AppendLine("| id | kind | value | threshold | result | note |").AppendLine("|---|---|---|---|---|---|");
    foreach (var r in rows) sb.AppendLine($"| {r.Id} | {r.Kind} | {r.Value} | {r.Threshold} | **{r.Result}** | {r.Note.Replace("|", "/")} |");
    sb.AppendLine().AppendLine($"Protocol rows: {rows.Count(r => r.Kind == "protocol" && r.Result == "PASS")} PASS, {rows.Count(r => r.Kind == "protocol" && r.Result == "FAIL")} FAIL; report rows: {rows.Count(r => r.Kind == "report")}.");
    if (extra != null && File.Exists(extra)) { sb.AppendLine().AppendLine(File.ReadAllText(extra).TrimEnd()); }
    File.WriteAllText(md, sb.ToString());
    Console.WriteLine($"wrote {md} and {csv}");
    return 0;
}
