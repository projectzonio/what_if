using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using NightRacer.WorldGen;

// RG-110 CLI. Exit 0 = generated and every validator passed, 1 = a validator failed, 2 = usage / input error.
// --seed overrides the seed of the spec; --source-provenance carries the OSM/DEM licence and sources of the rules into provenance.json.
string? spec = null, rules = null, outDir = null, srcProv = null; long? seed = null;
for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("missing value after " + a);
    try
    {
        switch (a)
        {
            case "--spec": spec = Next(); break;
            case "--rules": rules = Next(); break;
            case "--out": outDir = Next(); break;
            case "--seed": seed = long.Parse(Next()); break;
            case "--source-provenance": srcProv = Next(); break;
            default: Console.Error.WriteLine("unknown argument " + a); return 2;
        }
    }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 2; }
}
if (spec == null || rules == null || outDir == null)
{
    Console.Error.WriteLine("usage: --spec <spec.json> --rules <world-rules.json> --out <dir> [--seed N] [--source-provenance <provenance.json>]");
    return 2;
}
try
{
    var rulesText = File.ReadAllText(rules, Encoding.UTF8);
    string sha;
    using (var h = SHA256.Create()) sha = string.Concat(h.ComputeHash(File.ReadAllBytes(rules)).Select(b => b.ToString("x2")));
    var wr = WorldRules.FromJson(rulesText, sha);
    var ws = WorldSpec.FromJson(File.ReadAllText(spec, Encoding.UTF8));
    if (seed.HasValue) ws.Seed = seed.Value;
    var res = Generator.Run(ws, wr);
    foreach (var l in res.Log) Console.WriteLine("  " + l);
    var findings = Validators.All(res.Graph, wr);
    JObj? prov = srcProv != null ? Json.Parse(File.ReadAllText(srcProv, Encoding.UTF8)) as JObj : null;
    var files = Export.Build(res.Graph, ws, wr, prov, out string hash);
    Directory.CreateDirectory(outDir);
    foreach (var kv in files) File.WriteAllText(Path.Combine(outDir, kv.Key + ".json"), kv.Value, new UTF8Encoding(false));
    File.WriteAllText(Path.Combine(outDir, "hash.txt"), hash + "\n", new UTF8Encoding(false));
    Console.WriteLine($"seed {ws.Seed}: {res.Graph.Nodes.Count} nodes, {res.Graph.Edges.Count} edges, {res.Graph.Spans.Count} spans, generation {res.Seconds:0.00} s, hash {hash}");
    Console.WriteLine($"validators: {findings.Count} finding(s)");
    foreach (var f in findings.Take(40)) Console.WriteLine("  FAIL " + f);
    return findings.Count == 0 && res.Unconnected == 0 ? 0 : 1;
}
catch (Exception ex) when (ex is IOException || ex is FormatException || ex is InvalidOperationException || ex is ArgumentException)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 2;
}
