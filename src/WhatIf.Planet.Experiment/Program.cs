using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using WhatIf.Planet;
using WhatIf.Planet.Experiment;

// RG-162: WI-ADR-001 experiment runner (quadtree sectors, row 3 revised). Modes:
//   checks <outdir>            checks (a), (b), (c), r1-r5, w1-w4 (RG-165), e1-e4/e6/e8 + e10 region build (RG-167), deformation -> abc.csv, deform.md (single thread; r5 is timed, so run under the measurement lock)
//   cost <outdir> <n>          check (d) and w5 once -> d_run<n>.csv, w_run<n>.csv
//   ecost <outdir> <n>         e10 sector build once (RG-167; own process: its parallel region-world build must not heat the CPU before a (d) run) -> e_run<n>.csv (run under the measurement lock, one process per repetition)
//   report <outdir> <md> <csv> --sha <sha> --hw "<cpu; power>" --wall <s>   reads abc.csv + d_run*.csv + w_run*.csv, writes result table + verdicts
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture; CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length < 2) { Console.Error.WriteLine("usage: checks|cost|report <outdir> ..."); return 2; }
string mode = args[0], dir = args[1]; Directory.CreateDirectory(dir);
string Opt(string name, string def) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : def; }
var regions = RegionCase.All();

if (mode == "checks")
{
    var sw = Stopwatch.StartNew(); var rows = new List<Row>();
    foreach (var rc in regions) { rows.AddRange(Checks.CheckA(rc)); Console.WriteLine($"a {rc.Name} done {sw.Elapsed.TotalSeconds:F1}s"); }
    rows.AddRange(Checks.CheckACube()); Console.WriteLine($"a cube done {sw.Elapsed.TotalSeconds:F1}s");
    foreach (var rc in regions) { rows.AddRange(Checks.CheckB(rc)); Console.WriteLine($"b {rc.Name} done {sw.Elapsed.TotalSeconds:F1}s"); }
    foreach (var rc in regions) { rows.AddRange(Checks.CheckC(rc)); Console.WriteLine($"c {rc.Name} done {sw.Elapsed.TotalSeconds:F1}s"); }
    rows.AddRange(RoadChecks.R1R2R3()); Console.WriteLine($"r1-r3 done {sw.Elapsed.TotalSeconds:F1}s");
    rows.AddRange(RoadChecks.R4()); Console.WriteLine($"r4 done {sw.Elapsed.TotalSeconds:F1}s");
    rows.AddRange(RoadChecks.R5()); Console.WriteLine($"r5 done {sw.Elapsed.TotalSeconds:F1}s");
    rows.AddRange(WorldGenChecks.Run()); Console.WriteLine($"w1-w4 done {sw.Elapsed.TotalSeconds:F1}s");
    rows.AddRange(RegionChecks.Run()); Console.WriteLine($"e1-e8 done {sw.Elapsed.TotalSeconds:F1}s");
    File.WriteAllText(Path.Combine(dir, "deform.md"), Deform.Report()); Console.WriteLine($"deformation report done {sw.Elapsed.TotalSeconds:F1}s");
    File.WriteAllLines(Path.Combine(dir, "abc.csv"), rows.Select(r => r.Csv()));
    Peak(dir, "checks", sw.Elapsed.TotalSeconds);
    Console.WriteLine($"abc.csv: {rows.Count} rows, {sw.Elapsed.TotalSeconds:F1} s");
    return 0;
}
if (mode == "roads")
{
    foreach (var r in RoadChecks.R1R2R3()) Console.WriteLine(r.Csv());
    return 0;
}
if (mode == "worldgen")   // RG-165 quick look: w1-w4 rows + one w5 pass, no files
{
    foreach (var r in WorldGenChecks.Run()) Console.WriteLine(r.Csv());
    WorldGenChecks.CostRun();
    return 0;
}
if (mode == "regions")   // RG-167 quick look: e rows + one e10 pass, no files
{
    foreach (var r in RegionChecks.Run()) Console.WriteLine(r.Csv());
    RegionChecks.CostRun(new[] { Checks.Seeds[0] });
    return 0;
}
if (mode == "cost")
{
    string n = args[2]; var lines = new List<string> { "region,seed,median_ms,p95_ms" };
    foreach (var rc in regions) foreach (ulong seed in Checks.Seeds)
        {
            double med, p95; Checks.CostRun(rc, seed, out med, out p95);
            lines.Add($"{rc.Name},{seed},{med:F5},{p95:F5}"); Console.WriteLine($"d run {n} {rc.Name} seed {seed}: median {med:F4} ms, P95 {p95:F4} ms");
        }
    File.WriteAllLines(Path.Combine(dir, $"d_run{n}.csv"), lines);
    File.WriteAllLines(Path.Combine(dir, $"w_run{n}.csv"), WorldGenChecks.CostRun());
    Peak(dir, "cost" + n, -1);
    return 0;
}
if (mode == "split") { RegionChecks.SplitProbe(args.Skip(2).ToArray()); return 0; }   // RG-170: split <site:sector>... (run under the measurement lock)
if (mode == "ecost")
{
    string n = args[2];
    List<string> sweepLines;
    File.WriteAllLines(Path.Combine(dir, $"e_run{n}.csv"), RegionChecks.CostRun(new[] { Checks.Seeds[0] }, out sweepLines, dir, int.Parse(n)));
    if (n == "1") File.WriteAllLines(Path.Combine(dir, "e_sweep1.csv"), sweepLines);   // RG-169 rework: the sweep runs in process 1 only
    Peak(dir, "ecost" + n, -1);
    return 0;
}
if (mode == "block")   // RG-169: blocks A / B on the surface base: selection, builds, p1-p4, p7, images, p5 sweep (run under the measurement lock)
{
    var swb = Stopwatch.StartNew(); BlockChecks.Run(dir, int.Parse(Opt("--seq", "3"))); Peak(dir, "block", swb.Elapsed.TotalSeconds);
    return 0;
}
if (mode == "p4") { foreach (var r in BlockChecks.P4(new WhatIf.Planet.Surface.PlanetSurface(BlockChecks.Seed))) Console.WriteLine(r.Csv()); return 0; }
if (mode == "pworst") { BlockChecks.WorstOnly(dir, int.Parse(args[2])); return 0; }   // RG-169: the worst sectors of process 1 re-timed in a fresh process
if (mode == "report") return Report();
Console.Error.WriteLine("unknown mode " + mode); return 2;

int Report()
{
    string md = args[2], csv = args[3], sha = Opt("--sha", "unknown"), hw = Opt("--hw", "unknown"), wall = Opt("--wall", "unknown");
    var rows = new List<Row>();
    foreach (var line in File.ReadAllLines(Path.Combine(dir, "abc.csv")))
    {
        var p = line.Split(','); rows.Add(new Row { Check = p[0], Region = p[1], Seed = p[2], Metric = p[3], Measured = p[4], Threshold = p[5], Pass = p[6] == "PASS", Diag = p[7] == "diag" });
    }
    var runs = Directory.GetFiles(dir, "d_run*.csv").OrderBy(f => f).Select(f => File.ReadAllLines(f).Skip(1).Select(l => l.Split(',')).ToList()).ToList();
    double maxSpread = 0;
    foreach (var rc in regions) foreach (ulong seed in Checks.Seeds)
        {
            var meds = runs.Select(r => double.Parse(r.First(x => x[0] == rc.Name && x[1] == seed.ToString())[2])).ToList();
            var p95s = runs.Select(r => double.Parse(r.First(x => x[0] == rc.Name && x[1] == seed.ToString())[3])).ToList();
            double med = Median(meds), p95 = Median(p95s), spread = (meds.Max() - meds.Min()) / med; maxSpread = Math.Max(maxSpread, spread);
            double share = 38 * med / 10.0;      // sectors/s * ms/sector / 1000 ms/s * 100 %
            string s = seed.ToString(), n = runs.Count + " runs";
            rows.Add(new Row { Check = "d", Region = rc.Name, Seed = s, Metric = $"median ms/sector (median of {n} medians: {string.Join(" / ", meds.Select(m => m.ToString("F4")))}; spread {spread * 100:F1} %)", Measured = med.ToString("F4"), Threshold = "<= 0.5", Pass = med <= 0.5 });
            rows.Add(new Row { Check = "d", Region = rc.Name, Seed = s, Metric = $"P95 ms/sector (median of {n} P95s: {string.Join(" / ", p95s.Select(m => m.ToString("F4")))})", Measured = p95.ToString("F4"), Threshold = "<= 3", Pass = p95 <= 3 });
            rows.Add(new Row { Check = "d", Region = rc.Name, Seed = s, Metric = "CPU share of one core at 900 km/h / 5 km (38 sectors/s x median) %", Measured = share.ToString("F3"), Threshold = "< 2", Pass = share < 2 });
        }
    var wruns = Directory.GetFiles(dir, "w_run*.csv").OrderBy(f => f).Select(f => File.ReadAllLines(f).Skip(1).Select(l => l.Split(',')).ToList()).ToList();
    if (wruns.Count == 0) rows.Add(new Row { Check = "w5", Region = "all", Seed = "all", Metric = "w_run*.csv missing", Measured = "-", Threshold = "< 3", Pass = false });
    else foreach (var (cname, _) in WorldGenChecks.Cases()) foreach (ulong seed in Checks.Seeds)
            {
                string s = seed.ToString(); var x = wruns.Select(r => r.First(y => y[0] == cname && y[1] == s)).ToList();
                List<double> Col(int i) => x.Select(y => double.Parse(y[i])).ToList();
                double med = Median(Col(2)), p95 = Median(Col(3)); string n = wruns.Count + " runs";
                rows.Add(new Row { Check = "w5", Region = cname, Seed = s, Metric = $"adapter build of one sector (input + TerrainModel + 65 x 65 heights) median ms (median of {n} medians: {string.Join(" / ", Col(2).Select(m => m.ToString("F4")))})", Measured = med.ToString("F4"), Threshold = "< 3", Pass = med < 3 });
                rows.Add(new Row { Check = "w5", Region = cname, Seed = s, Metric = $"adapter build P95 ms (median of {n} P95s: {string.Join(" / ", Col(3).Select(m => m.ToString("F4")))})", Measured = p95.ToString("F4"), Threshold = "< 3", Pass = p95 < 3 });
                rows.Add(new Row { Check = "w5", Region = cname, Seed = s, Metric = "parts median ms: SectorPlanetInput / TerrainModel construction / 65 x 65 heights (median of the run medians)", Measured = $"{Median(Col(4)):F4} / {Median(Col(5)):F4} / {Median(Col(6)):F4}", Threshold = "report", Pass = true, Diag = true });
            }
    var eruns = Directory.GetFiles(dir, "e_run*.csv").OrderBy(f => f).Select(f => File.ReadAllLines(f).Skip(1).Select(l => l.Split(',')).ToList()).ToList();
    var esweeps = Directory.GetFiles(dir, "e_sweep*.csv").OrderBy(f => f).Select(f => File.ReadAllLines(f).Skip(1).Select(l => l.Split(',')).ToList()).ToList();
    if (eruns.Count == 0) rows.Add(new Row { Check = "e10", Region = "all", Seed = "all", Metric = "e_run*.csv missing", Measured = "-", Threshold = "<= 2.0", Pass = false });
    else foreach (var (sname, _, _) in RegionChecks.Sites()) foreach (ulong seed in new[] { Checks.Seeds[0] })
                foreach (string kind in new[] { "worst", "first" })
                {
                    string s = seed.ToString(); var x = eruns.Select(r => r.First(y => y[0] == sname && y[1] == s && y[6] == kind)).ToList();
                    List<double> Col(int i) => x.Select(y => double.Parse(y[i])).ToList();
                    double med = Median(Col(2)), p95 = Median(Col(3)); string n = eruns.Count + " runs";
                    string what = kind == "worst" ? "slowest sector of the region sweep" : "first road-crossing sector";
                    string sectors = string.Join(" / ", x.Select(y => y[4]).Distinct());
                    rows.Add(new Row { Check = "e10", Region = sname, Seed = s, Metric = $"sector build v2.1 of the {what} ({sectors}; 65 x 65: lattice direction, region chart, planet base, batch Height query, taper) median ms (median of {n} medians: {string.Join(" / ", Col(2).Select(m => m.ToString("F4")))})", Measured = med.ToString("F4"), Threshold = "<= 2.0", Pass = med <= 2.0 });
                    rows.Add(new Row { Check = "e10", Region = sname, Seed = s, Metric = $"sector build v2.1 of the {what} P95 ms (median of {n} P95s: {string.Join(" / ", Col(3).Select(m => m.ToString("F4")))})", Measured = p95.ToString("F4"), Threshold = "< 3", Pass = p95 < 3 });
                    if (kind == "first") rows.Add(new Row { Check = "e10", Region = sname, Seed = s, Metric = "index buffer with the shorter-diagonal split (8 192 triangles) median ms (median of the run medians)", Measured = Median(Col(5)).ToString("F4"), Threshold = "report", Pass = true, Diag = true });
                }
    if (esweeps.Count > 0) foreach (var (sname, _, _) in RegionChecks.Sites())
        {
            string s = Checks.Seeds[0].ToString(); var x = esweeps.Select(r => r.First(y => y[0] == sname && y[1] == s)).ToList();
            List<double> Col(int i) => x.Select(y => double.Parse(y[i])).ToList();
            string F(int i) => Median(Col(i)).ToString("F3");
            rows.Add(new Row { Check = "e10", Region = sname, Seed = s, Metric = $"sweep of all {x[0][2]} sectors of the region, one pass per process, median of {x.Count} processes: point query median / P95 / P99 / max ms", Measured = $"{F(3)} / {F(4)} / {F(5)} / {F(6)}", Threshold = "report", Pass = true, Diag = true });
            rows.Add(new Row { Check = "e10", Region = sname, Seed = s, Metric = $"sweep, batch query median / P95 / P99 / max ms; slowest sector per process: {string.Join(" / ", x.Select(y => y[11] + " " + double.Parse(y[12]).ToString("F3")))}", Measured = $"{F(7)} / {F(8)} / {F(9)} / {F(10)}", Threshold = "report", Pass = true, Diag = true });
            int mm = x.Sum(y => int.Parse(y[13]));
            rows.Add(new Row { Check = "e10", Region = sname, Seed = s, Metric = "sweep: sectors whose batch build differs from the point-query build (contribution, world y; sum over processes)", Measured = mm.ToString(), Threshold = "0", Pass = mm == 0 });
        }
    // RG-169 group p: block rows from the block process, p5 from its sweep and the pworst processes, p8 from the wall time
    string prows = Path.Combine(dir, "p_rows.csv");
    if (!File.Exists(prows)) rows.Add(new Row { Check = "p1", Region = "all", Seed = "all", Metric = "p_rows.csv missing (block mode did not run)", Measured = "-", Threshold = "-", Pass = false });
    else
    {
        foreach (var line in File.ReadAllLines(prows)) { var p = line.Split(','); rows.Add(new Row { Check = p[0], Region = p[1], Seed = p[2], Metric = p[3], Measured = p[4], Threshold = p[5], Pass = p[6] == "PASS", Diag = p[7] == "diag" }); }
        var pool = File.ReadAllLines(Path.Combine(dir, "p_pool.csv")).Skip(1).First().Split(',');
        double pm = double.Parse(pool[0]), pp95 = double.Parse(pool[1]);
        rows.Add(new Row { Check = "p5", Region = "blocks A + B", Seed = "1", Metric = $"sector build v3 (surface base + carve) over all {pool[4]} sectors of the {pool[5]} built regions, one pass, single thread: median ms", Measured = pm.ToString("F3"), Threshold = "<= 2.0", Pass = pm <= 2.0 });
        rows.Add(new Row { Check = "p5", Region = "blocks A + B", Seed = "1", Metric = "same sweep: P95 ms", Measured = pp95.ToString("F3"), Threshold = "<= 3.0", Pass = pp95 <= 3.0 });
        rows.Add(new Row { Check = "p5", Region = "blocks A + B", Seed = "1", Metric = "same sweep: P99 / max ms", Measured = $"{double.Parse(pool[2]):F3} / {double.Parse(pool[3]):F3}", Threshold = "report", Pass = true, Diag = true });
        var wfiles = Directory.GetFiles(dir, "p_worst*.csv").OrderBy(f => f).ToList();
        var wm = wfiles.Select(f => File.ReadAllLines(f).Skip(1).Select(l => double.Parse(l.Split(',')[1])).Max()).ToList();
        if (wm.Count > 0) rows.Add(new Row { Check = "p5", Region = "blocks A + B", Seed = "1", Metric = $"worst sector of the sweep (8 slowest of process 1 re-timed 11 x in each process): median of {wm.Count} processes ({string.Join(" / ", wm.Select(v => v.ToString("F3")))}) ms; target, a FAIL is reported not tuned", Measured = Median(wm).ToString("F3"), Threshold = "<= 3.5", Pass = Median(wm) <= 3.5 });
        foreach (var l in File.ReadAllLines(Path.Combine(dir, "p_sweep.csv")).Skip(1)) { var q = l.Split(','); rows.Add(new Row { Check = "p5", Region = q[0], Seed = "1", Metric = $"sweep of {q[1]} sectors: median / P95 / P99 / max ms; slowest {q[6]}", Measured = $"{double.Parse(q[2]):F3} / {double.Parse(q[3]):F3} / {double.Parse(q[4]):F3} / {double.Parse(q[5]):F3}", Threshold = "report", Pass = true, Diag = true }); }
        if (File.Exists(Path.Combine(dir, "p_images.txt"))) rows.Add(new Row { Check = "p1", Region = "images", Seed = "1", Metric = "top views (surface kind, tree density, roads, settlements, region borders), sha256", Measured = string.Join(" ; ", File.ReadAllLines(Path.Combine(dir, "p_images.txt")).Select(x => x.Replace("  ", " "))), Threshold = "report", Pass = true, Diag = true });
        if (int.TryParse(wall, out int wallS)) rows.Add(new Row { Check = "p8", Region = "all", Seed = "all", Metric = "wall time of the whole run-experiment.ps1 (build, checks, cost, ecost, block, pworst) s", Measured = wallS.ToString(), Threshold = "<= 450", Pass = wallS <= 450 });
    }
    var peaks = Directory.GetFiles(dir, "peak_*.txt").OrderBy(f => f).Select(f => File.ReadAllText(f).Trim()).ToList();
    rows.Add(new Row { Check = "e10", Region = "all", Seed = "all", Metric = "experiment processes (RG-167 notebook budget): peak working set MB; managed heap MB at the end; wall s (checks only)", Measured = peaks.Count == 0 ? "missing" : string.Join(" / ", peaks), Threshold = "report", Pass = true, Diag = true });
    File.WriteAllLines(csv, new[] { "check,region,seed,metric,measured,threshold,pass,kind" }.Concat(rows.Select(r => r.Csv())), new UTF8Encoding(false));
    File.WriteAllText(Path.Combine(dir, "spread.txt"), maxSpread.ToString("F4"));

    string[] rule =
    {
        "a|(a) fails -> the canonical-vertex rule is wrong: fix it inside RG-162 (a bug, not a re-decision).",
        "b|(b) fails -> the int64 lattice rule (row 4) is wrong.",
        "c|(c) fails at the corner -> add the missing cube-edge rotation.",
        "d|(d) fails -> keep the planet layer coarser and restrict fine sectors.",
        "r1|r1 fails -> portal s / position is not canonical; fix in Border.Between / Portal.Cross.",
        "r2|r2 fails -> the snap rule needs another distance or the threshold was a wrong O guess: report to the orchestrator.",
        "r3|r3 fails -> heading is not computed on a canonical tangent.",
        "r4|r4 fails -> the fillet / region-frame refinement needs another construction.",
        "r5|r5 fails -> the global graph exceeds its time or memory budget: report to the orchestrator.",
        "w1|w1 fails -> the planet base is not evaluated from the canonical vertex direction on both sides (adapter bug, RG-165).",
        "w2|w2 fails -> the adapted mesh opens a seam: the taper does not reach 0 on the rim or the frames disagree (adapter bug, RG-165).",
        "w3|w3 fails -> the WorldGen contribution is not 0 on the quad edge: fix the taper (RG-165).",
        "w4|w4 is report only (footprint of the deformed quad in the tangent plane).",
        "w5|w5 fails -> the adapter does not fit the streaming budget (BudgetMs 3 ms): report to the orchestrator.",
        "e1|e1 fails -> sectors of one region do not ask the region chart the same point (adapter v2 bug, RG-167).",
        "e2|e2 fails -> the region-border taper does not reach the pure planet base on the border, or the band is wider than planned (RG-167).",
        "e3|e3 fails -> the region chart is not accurate enough for WorldGen rules: smaller chart anchor (RG-166 section 6).",
        "e4|e4 fails -> WorldGen road rules do not survive the mapping to the sphere: report to the orchestrator.",
        "e6|e6 is report only (carve sampled at the lattice vs the 4 m grid); worse than the baseline = a finding.",
        "e8|e8 is report only (float emit into a floating-origin frame; GPU dropouts = e9, later).",
        "p1|p1 fails -> a region seam, the chart or a road rule breaks on the surface base (RG-169).",
        "p2|p2 fails -> roads, settlements or houses on water: the water mask does not reach every generator path (RG-169).",
        "p3|p3 fails -> trees on water or where the planet Forest is 0: the density multiplier is not applied (RG-169).",
        "p4|p4 fails -> the coast detail is too weak or too strong (median length / chord ratio < 1.3).",
        "p5|p5 fails -> the sector build v3 does not fit the background-thread budget: optimise (surface octaves, carve) or report to the orchestrator.",
        "p7|p7 fails -> a region world retains more than 32 MiB or builds in more than 60 s.",
        "p8|p8 fails -> the experiment run takes more than 450 s (RG-169 rework: was 300 s before the 18-region block).",
        "e10|e10 fails -> the v2.1 sector build of the worst sector does not fit 2.0 ms median / 3 ms P95 (streaming budget BudgetMs 3 ms; RG-169 needs >= 1 ms for the surface base): report to the orchestrator.",
    };
    var sb = new StringBuilder();
    sb.AppendLine("# What If planet experiment (RG-162, WI-ADR-001 row 3: per-face quadtree leaf sectors; replaces the RG-161 table; RG-165 adds group w = WorldGen adapter; RG-167 adds group e = adapter v2, region chart)\n");
    sb.AppendLine($"- Hardware: {hw}\n- Commit: {sha}\n- Wall time of the whole experiment: {wall} s\n- Library `src/WhatIf.Planet` (netstandard2.1; QuadSector, Lattice, Border, Portal, CorridorGraph), console `src/WhatIf.Planet.Experiment`; terrain height = `PlanetNoise.Height` (3D value noise, 4 octaves, 150 m, cells 4096..512 m); NightRacer.WorldGen is reached only through the adapter `src/WhatIf.Planet.WorldGen` (RG-165, group w; doc `what-if-planet-worldgen-adapter.md`).");
    sb.AppendLine($"- Check (d): {runs.Count} separate processes under the measurement lock, single thread, Release, warm; max spread of the medians {maxSpread * 100:F1} %.");
    sb.AppendLine("- Metric change (user 2026-11-12, RG-164): r2 road length is measured only on arcs whose both ends are >= 1 km (along the true arc) from the nearest shifted portal (a portal > 1 cm from its raw crossing); 8 of 3000 arcs (0.27 %) are excluded and reported as diag rows, the old all-arcs maximum 0.5236 % stays visible. The shift line is now: single-portal snap shift (candidate B, `Portal.Snap`) <= 256 m and 0 portals off the segment; candidate A's lateral offset and slide along a border are diag. Geometry unchanged (library not touched).");
    sb.AppendLine($"- Group w (RG-165): w5 timed in the same {wruns.Count} cost processes as check (d) (global warm-up >= 1 s, then 5 warm + 51 timed builds per case and seed); w1-w4 run once in the checks process; sectors: face centre F0.r16384.c16384, cube-edge midpoint F0.r16384.c32767, cube vertex F0.r32767.c32767, each with its 4 neighbours; seeds as (a)-(d); taper band {WhatIf.Planet.WorldGen.SectorAdapter.TaperM:F0} m.");
    sb.AppendLine($"- Group e (RG-167, adapter v2): one WorldGen world (terrain + roads) per level-10 region in the region chart (`RegionWorld`, `SectorBuild`), taper {WhatIf.Planet.WorldGen.RegionWorld.TaperM:F0} m on region borders only. Sites: {string.Join(", ", RegionChecks.Sites().Select(x => x.Name + " " + x.Region))}; e1, e3, e4 per seed; e2, e6, e8 and the e10 protocol rows on seed {Checks.Seeds[0]} only (run time: Generator.Run takes 3-21 s per region on the planet relief); e10 sector build timed in {eruns.Count} separate `ecost` processes after the (d) runs (region worlds built first in parallel, untimed; then global warm-up >= 1 s, 5 warm + 51 timed builds per site), plus one diag timing of every seed in the checks process; e10 region world build timed sequentially for the first seed, the other worlds are built in parallel (their time is an upper bound under load).");
    sb.AppendLine("- Row kinds: `protocol` rows decide the verdict; `diag` rows are extra evidence and never turn a FAIL into a PASS.\n");
    bool all = true;
    sb.AppendLine("## Verdict per check (decision rule of what-if-planet-adr-draft.md §4)\n\n| check | verdict | protocol rows failing | meaning for WI-ADR-001 |\n|---|---|---|---|");
    foreach (var r in rule)
    {
        string c = r.Split('|')[0]; var pr = rows.Where(x => x.Check == c && !x.Diag).ToList(); int bad = pr.Count(x => !x.Pass); all &= bad == 0;
        sb.AppendLine($"| {c} | {(bad == 0 ? "PASS" : "FAIL")} | {bad} of {pr.Count} | {(bad == 0 ? "check passed" : r.Split('|')[1])} |");
    }
    sb.AppendLine($"\n**Overall: {(all ? "all of (a)-(d), r1-r5, w1-w5 and the e rows PASS -> the orchestrator may set WI-ADR-001 Accepted." : "NOT all checks pass -> WI-ADR-001 stays Proposed; apply the decision rule of each failing check.")}**\n");
    sb.AppendLine("## Deformation report (report only, no threshold)\n");
    string defPath = Path.Combine(dir, "deform.md"); sb.AppendLine(File.Exists(defPath) ? File.ReadAllText(defPath) : "deform.md missing -> FAIL of the protocol");
    sb.AppendLine("## Result table\n\n| check | region | seed | metric | measured | threshold | pass | kind |\n|---|---|---|---|---|---|---|---|");
    foreach (var r in rows) sb.AppendLine($"| {r.Check} | {r.Region} | {r.Seed} | {r.Metric.Replace("|", "/")} | {r.Measured} | {r.Threshold} | {(r.Pass ? "PASS" : "FAIL")} | {(r.Diag ? "diag" : "protocol")} |");
    sb.AppendLine("\nSeed `all` = the metric does not depend on the seed (geometry only). Same table as CSV: `what-if-planet-experiment.csv`.");
    File.WriteAllText(md, sb.ToString(), new UTF8Encoding(false));
    Console.WriteLine($"verdict {(all ? "ALL PASS" : "NOT ALL PASS")}; rows {rows.Count}; max spread {maxSpread * 100:F1} %");
    return 0;
}

// RG-167: peak working set + managed heap of this process (the notebook is the budget: i3-1215U, shared with the user's rides)
static void Peak(string dir, string name, double wall)
{
    var p = Process.GetCurrentProcess(); p.Refresh();
    File.WriteAllText(Path.Combine(dir, $"peak_{name}.txt"), $"{name} {p.PeakWorkingSet64 / 1048576.0:F0} MB peak; {GC.GetTotalMemory(false) / 1048576.0:F0} MB managed" + (wall >= 0 ? $"; {wall:F0} s" : ""));
}

static double Median(List<double> v) { var s = v.OrderBy(x => x).ToList(); return s[s.Count / 2]; }
