using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NightRacer.Racing;
using NightRacer.WorldGen;

// RG-060 CLI. Exit 0 = ok / route valid, 1 = the route is invalid, 2 = usage or input error.
//   build     --spec <spec.json> (--rules <world-rules.json> | --synthetic) [--seed N] --type sprint|circuit [--from <sel>] [--to <sel>]
//             [--min-m N --max-m N] [--laps N] [--gate-spacing N] [--ramps] --out route.json [--net-out <dir>]
//   validate  route.json
//   from-mod  --index <map index.json> --out route.json [--laps N]
// <sel> = node id, node:N, portal:k, junction:k, end:k, interchange:k, boundary:k. A circuit without --from tries every node in id order.
if (args.Length == 0) { Console.Error.WriteLine("usage: build | validate | from-mod (see tools/racing/cli/Program.cs header)"); return 2; }
string cmd = args[0];
var opt = new Dictionary<string, string>();
var flags = new HashSet<string>();
var positional = new List<string>();
for (int i = 1; i < args.Length; i++)
{
    string a = args[i];
    if (!a.StartsWith("--")) { positional.Add(a); continue; }
    if (a == "--synthetic" || a == "--ramps") { flags.Add(a); continue; }
    if (i + 1 >= args.Length) { Console.Error.WriteLine("missing value after " + a); return 2; }
    opt[a] = args[++i];
}
double Num(string k, double d) => opt.TryGetValue(k, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : d;
var utf8 = new UTF8Encoding(false);

try
{
    switch (cmd)
    {
        case "validate":
            {
                if (positional.Count != 1) { Console.Error.WriteLine("usage: validate route.json"); return 2; }
                var route = RaceRoute.FromJson(File.ReadAllText(positional[0], utf8));
                return Report(route);
            }
        case "build":
            {
                if (!opt.ContainsKey("--spec") || !opt.ContainsKey("--out") || !opt.ContainsKey("--type") || (!opt.ContainsKey("--rules") && !flags.Contains("--synthetic")))
                { Console.Error.WriteLine("usage: build --spec <file> (--rules <file>|--synthetic) --type sprint|circuit [--from sel] [--to sel] [--seed N] --out route.json"); return 2; }
                WorldRules wr;
                if (flags.Contains("--synthetic")) wr = WorldRules.Synthetic();
                else
                {
                    string sha;
                    using (var h = SHA256.Create()) sha = string.Concat(h.ComputeHash(File.ReadAllBytes(opt["--rules"])).Select(b => b.ToString("x2")));
                    wr = WorldRules.FromJson(File.ReadAllText(opt["--rules"], utf8), sha);
                }
                var ws = WorldSpec.FromJson(File.ReadAllText(opt["--spec"], utf8));
                if (opt.ContainsKey("--seed")) ws.Seed = long.Parse(opt["--seed"], CultureInfo.InvariantCulture);
                var res = Generator.Run(ws, wr);
                var g = res.Graph;
                var bo = new BuildOptions
                {
                    MinM = Num("--min-m", 2000),
                    MaxM = Num("--max-m", 6000),
                    Laps = (int)Num("--laps", 1),
                    GateSpacingM = Num("--gate-spacing", 200),
                    AllowRamps = flags.Contains("--ramps"),
                    SourceNote = $"spec {Path.GetFileName(opt["--spec"])} seed {ws.Seed} rules {(flags.Contains("--synthetic") ? "synthetic" : wr.Sha256.Substring(0, 12))} type {opt["--type"]} from {opt.GetValueOrDefault("--from", "auto")} to {opt.GetValueOrDefault("--to", "-")}",
                };
                RaceRoute route;
                if (opt["--type"] == RouteType.Sprint)
                {
                    if (!opt.ContainsKey("--from") || !opt.ContainsKey("--to")) { Console.Error.WriteLine("sprint needs --from and --to"); return 2; }
                    route = RouteBuilder.BuildSprint(g, RouteBuilder.ResolveNode(g, opt["--from"]), RouteBuilder.ResolveNode(g, opt["--to"]), bo);
                }
                else if (opt["--type"] == RouteType.Circuit)
                    route = RouteBuilder.BuildCircuit(g, opt.ContainsKey("--from") ? RouteBuilder.ResolveNode(g, opt["--from"]) : -1, bo);
                else { Console.Error.WriteLine("--type must be sprint or circuit"); return 2; }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(opt["--out"]))!);
                File.WriteAllText(opt["--out"], route.ToJson(), utf8);
                if (opt.ContainsKey("--net-out"))
                {
                    var files = Export.Build(g, ws, wr, null, out string hash);
                    Directory.CreateDirectory(opt["--net-out"]);
                    foreach (var kv in files) File.WriteAllText(Path.Combine(opt["--net-out"], kv.Key + ".json"), kv.Value, utf8);
                }
                Console.WriteLine($"graph: {g.Nodes.Count} nodes, {g.Edges.Count} edges");
                return Report(route);
            }
        case "from-mod":
            {
                if (!opt.ContainsKey("--index") || !opt.ContainsKey("--out")) { Console.Error.WriteLine("usage: from-mod --index <index.json> --out route.json"); return 2; }
                var root = Json.Parse(File.ReadAllText(opt["--index"], utf8)) as JObj;
                var rt = root?.Get("route") as JObj;
                if (rt == null) { Console.Error.WriteLine("the index has no 'route' (game data 1.1)"); return 2; }
                bool closed = rt.Get("closed") is bool cb && cb;
                double[] Vec(object o) => new[] { Json.Num(o, 0, "x"), Json.Num(o, 0, "y"), Json.Num(o, 0, "z") };
                var pts = ((List<object>)rt.Get("points")!).Select(Vec).ToList();
                var bo = new BuildOptions { Laps = (int)Num("--laps", 1), SourceNote = "map index " + Path.GetFileName(opt["--index"]) };
                var route = RouteBuilder.FromPolyline(pts, closed, bo);
                if (root!.Get("checkpoints") is List<object> cps && cps.Count > 0)
                    RouteBuilder.ReplaceCheckpoints(route, cps.Select(c => new[] { Json.Num(c, 0, "position", "x"), Json.Num(c, 0, "position", "z"), Json.Num(c, 12, "radiusM") }).ToList(), bo);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(opt["--out"]))!);
                File.WriteAllText(opt["--out"], route.ToJson(), utf8);
                return Report(route);
            }
        default:
            Console.Error.WriteLine("unknown command " + cmd);
            return 2;
    }
}
catch (Exception ex) when (ex is IOException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is RouteBuildException)
{
    Console.Error.WriteLine("error: " + ex.Message);
    return 2;
}

static int Report(RaceRoute r)
{
    var f = RouteValidator.Validate(r);
    Console.WriteLine($"{r.Type}: {r.LengthM:0} m, {r.Segments.Count} segments, {r.Points.Length} points, {r.Checkpoints.Count} checkpoints, {r.Sectors.Count} sectors, {r.BrakePoints.Count} brake points, source {r.SourceKind}");
    Console.WriteLine($"validator: {f.Count} finding(s)");
    foreach (var x in f.Take(40)) Console.WriteLine("  FAIL " + x);
    return f.Count == 0 ? 0 : 1;
}
