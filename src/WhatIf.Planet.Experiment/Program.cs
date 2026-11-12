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
//   checks <outdir>            checks (a), (b), (c), r1-r5, deformation -> abc.csv, deform.md (single thread; r5 is timed, so run under the measurement lock)
//   cost <outdir> <n>          check (d) once -> d_run<n>.csv (run under the measurement lock, one process per repetition)
//   report <outdir> <md> <csv> --sha <sha> --hw "<cpu; power>" --wall <s>   reads abc.csv + d_run*.csv, writes result table + verdicts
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
    File.WriteAllText(Path.Combine(dir, "deform.md"), Deform.Report()); Console.WriteLine($"deformation report done {sw.Elapsed.TotalSeconds:F1}s");
    File.WriteAllLines(Path.Combine(dir, "abc.csv"), rows.Select(r => r.Csv()));
    Console.WriteLine($"abc.csv: {rows.Count} rows, {sw.Elapsed.TotalSeconds:F1} s");
    return 0;
}
if (mode == "roads")
{
    foreach (var r in RoadChecks.R1R2R3()) Console.WriteLine(r.Csv());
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
    return 0;
}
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
    };
    var sb = new StringBuilder();
    sb.AppendLine("# What If planet experiment (RG-162, WI-ADR-001 row 3: per-face quadtree leaf sectors; replaces the RG-161 table)\n");
    sb.AppendLine($"- Hardware: {hw}\n- Commit: {sha}\n- Wall time of the whole experiment: {wall} s\n- Library `src/WhatIf.Planet` (netstandard2.1; QuadSector, Lattice, Border, Portal, CorridorGraph), console `src/WhatIf.Planet.Experiment`; terrain height = `PlanetNoise.Height` (3D value noise, 4 octaves, 150 m, cells 4096..512 m); no NightRacer.WorldGen reference.");
    sb.AppendLine($"- Check (d): {runs.Count} separate processes under the measurement lock, single thread, Release, warm; max spread of the medians {maxSpread * 100:F1} %.");
    sb.AppendLine("- Row kinds: `protocol` rows decide the verdict; `diag` rows are extra evidence and never turn a FAIL into a PASS.\n");
    bool all = true;
    sb.AppendLine("## Verdict per check (decision rule of what-if-planet-adr-draft.md §4)\n\n| check | verdict | protocol rows failing | meaning for WI-ADR-001 |\n|---|---|---|---|");
    foreach (var r in rule)
    {
        string c = r.Split('|')[0]; var pr = rows.Where(x => x.Check == c && !x.Diag).ToList(); int bad = pr.Count(x => !x.Pass); all &= bad == 0;
        sb.AppendLine($"| {c} | {(bad == 0 ? "PASS" : "FAIL")} | {bad} of {pr.Count} | {(bad == 0 ? "check passed" : r.Split('|')[1])} |");
    }
    sb.AppendLine($"\n**Overall: {(all ? "all of (a)-(d) and r1-r5 PASS -> the orchestrator may set WI-ADR-001 Accepted." : "NOT all checks pass -> WI-ADR-001 stays Proposed; apply the decision rule of each failing check.")}**\n");
    sb.AppendLine("## Deformation report (report only, no threshold)\n");
    string defPath = Path.Combine(dir, "deform.md"); sb.AppendLine(File.Exists(defPath) ? File.ReadAllText(defPath) : "deform.md missing -> FAIL of the protocol");
    sb.AppendLine("## Result table\n\n| check | region | seed | metric | measured | threshold | pass | kind |\n|---|---|---|---|---|---|---|---|");
    foreach (var r in rows) sb.AppendLine($"| {r.Check} | {r.Region} | {r.Seed} | {r.Metric.Replace("|", "/")} | {r.Measured} | {r.Threshold} | {(r.Pass ? "PASS" : "FAIL")} | {(r.Diag ? "diag" : "protocol")} |");
    sb.AppendLine("\nSeed `all` = the metric does not depend on the seed (geometry only). Same table as CSV: `what-if-planet-experiment.csv`.");
    File.WriteAllText(md, sb.ToString(), new UTF8Encoding(false));
    Console.WriteLine($"verdict {(all ? "ALL PASS" : "NOT ALL PASS")}; rows {rows.Count}; max spread {maxSpread * 100:F1} %");
    return 0;
}

static double Median(List<double> v) { var s = v.OrderBy(x => x).ToList(); return s[s.Count / 2]; }
