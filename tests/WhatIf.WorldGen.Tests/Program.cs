using NightRacer.WorldGen;

// Dependency-free tests for NightRacer.WorldGen (RG-110): exit 0 = ALL PASSED, 1 = a check failed. No Unity, no OSM data, no world-rules.json:
// every rule is synthetic (WorldRules.Synthetic). Each validator has a crafted bad graph that must fail and a good control that must pass.
var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : "")}");
    if (!ok) failures++;
}
bool Has(List<Finding> l, string check) => l.Any(f => f.Check == check);

var rules = WorldRules.Synthetic();

// ---- RNG ----
{
    var r = new Rng(0);
    Check("rng splitmix64 seed 0 first value", r.NextU64() == 0xE220A8397B1DCDAFUL);
    Check("rng splitmix64 seed 0 second value", r.NextU64() == 0x6E789E6AA1B965F4UL);
    var a = Rng.ForStage(5, "motorway"); var b = Rng.ForStage(5, "motorway"); var c = Rng.ForStage(5, "streets");
    Check("rng stage stream is reproducible", a.NextU64() == b.NextU64());
    Check("rng stages are independent streams", Rng.ForStage(5, "motorway").NextU64() != c.NextU64());
    var d = new Rng(42); bool inRange = true;
    for (int i = 0; i < 1000; i++) { double x = d.NextDouble(); if (x < 0 || x >= 1) inRange = false; }
    Check("rng NextDouble in [0,1)", inRange);
}

// ---- clothoid ----
{
    double ls = 60, rad = 300;
    double x, y, th;
    Clothoid.Point(ls, rad, ls, out x, out y, out th);
    Check("clothoid end heading = Ls/(2R)", Math.Abs(th - ls / (2 * rad)) < 1e-12, th.ToString());
    // sampled spiral: length by chords and end curvature by circumradius
    var pts = new List<V2>();
    for (int i = 0; i <= 120; i++) { Clothoid.Point(ls, rad, ls * i / 120.0, out x, out y, out th); pts.Add(new V2(x, y)); }
    double len = 0; for (int i = 1; i < pts.Count; i++) len += V2.Dist(pts[i], pts[i - 1]);
    Check("clothoid length = Ls", Math.Abs(len - ls) < 0.01, len.ToString());
    V2 p0 = pts[118], p1 = pts[119], p2 = pts[120];
    double area2 = Math.Abs(V2.Cross(p1 - p0, p2 - p0));
    double circum = V2.Dist(p0, p1) * V2.Dist(p1, p2) * V2.Dist(p2, p0) / (2 * area2);
    Check("clothoid end radius = R (circumradius of the last samples)", Math.Abs(circum - rad) / rad < 0.03, circum.ToString());
}

// ---- alignment: known arc radius, 3 s rule, class minimum ----
{
    string cls = RoadClass.Primary;
    double v = RoadClass.DesignSpeedMs(cls);
    var pis = new[] { new V2(0, 0), new V2(1000, 0), new V2(1000 + 1000 * Math.Cos(0.5), 1000 * Math.Sin(0.5)) };
    Centreline cl; string err;
    bool ok = AlignmentBuilder.Build(pis, new[] { false, false, false }, cls, rules, () => 600.0, out cl, out err);
    Check("alignment builds a single bend", ok, err ?? "");
    if (ok)
    {
        double kmax = cl.K.Max(k => Math.Abs(k));
        Check("alignment arc radius = drawn radius 600 m", Math.Abs(1.0 / kmax - 600) < 1.0, (1.0 / kmax).ToString());
        double arc = 0;
        for (int i = 1; i < cl.P.Length; i++) if (Math.Abs(cl.K[i]) > 0.999 * kmax && Math.Abs(cl.K[i - 1]) > 0.999 * kmax) arc += cl.S[i] - cl.S[i - 1];
        Check("alignment arc >= 3 s at design speed", arc >= 3 * v - 1, arc.ToString());
        // geometric radius of the arc from three dense points near the middle
        int m = Array.FindIndex(cl.K, k => Math.Abs(k) > 0.999 * kmax) + 20;
        double a2 = Math.Abs(V2.Cross(cl.P[m + 5] - cl.P[m], cl.P[m + 10] - cl.P[m]));
        double circ = V2.Dist(cl.P[m], cl.P[m + 5]) * V2.Dist(cl.P[m + 5], cl.P[m + 10]) * V2.Dist(cl.P[m], cl.P[m + 10]) / (2 * a2);
        Check("alignment geometry agrees with analytic curvature", Math.Abs(circ - 600) / 600 < 0.02, circ.ToString());
        Check("alignment ends exactly on the first and last waypoint", V2.Dist(cl.P[0], pis[0]) < 1e-9 && V2.Dist(cl.P[cl.P.Length - 1], pis[2]) < 1e-9);
        Check("alignment keeps the last 30 m straight", Math.Abs(cl.KAt(cl.Length - 15)) < 1e-12 && Math.Abs(cl.KAt(15)) < 1e-12);
    }
    var tight = new[] { new V2(0, 0), new V2(100, 0), new V2(100, 100) };
    bool okTight = AlignmentBuilder.Build(tight, new[] { false, true, false }, RoadClass.Motorway, rules, () => 345.0, out cl, out err);
    Check("alignment refuses a bend that does not fit (fixed PI)", !okTight && !string.IsNullOrEmpty(err), err ?? "");
}

// ---- validators: helper graph builders ----
GEdge Line(RoadGraph g, int a, int b, string cls, int layer = 0, double h0 = 0, double h1 = 0, string span = "ground")
{
    V2 pa = g.Nodes[a].P, pb = g.Nodes[b].P;
    int n = Math.Max(1, (int)Math.Round(V2.Dist(pa, pb) / 10));
    var pts = new V2[n + 1]; var h = new double[n + 1]; var k = new double[n + 1];
    for (int i = 0; i <= n; i++) { pts[i] = pa + (pb - pa) * ((double)i / n); h[i] = h0 + (h1 - h0) * i / n; }
    return g.AddEdge(a, b, cls, pts, h, k, layer, span);
}
GNode N(RoadGraph g, double x, double z, string kind = NodeKind.Joint) => g.AddNode(new V2(x, z), 0, kind);

// ---- validators: good control ----
{
    var g = new RoadGraph();
    var a = N(g, 0, 0, NodeKind.End); var b = N(g, 500, 0, NodeKind.Junction); var c = N(g, 1000, 0, NodeKind.End); var d = N(g, 500, 400, NodeKind.End);
    Line(g, a.Id, b.Id, RoadClass.Local); Line(g, b.Id, c.Id, RoadClass.Local); Line(g, b.Id, d.Id, RoadClass.Local);
    var f = Validators.All(g, rules);
    Check("validators pass a clean T junction", f.Count == 0, string.Join("; ", f));
}
// ---- radius ----
{
    var g = new RoadGraph(); var a = N(g, 0, 0, NodeKind.End); var b = N(g, 200, 0, NodeKind.End);
    var e = Line(g, a.Id, b.Id, RoadClass.Motorway);
    e.Curv[3] = 1.0 / 100.0;
    Check("validator radius fails a 100 m radius on a motorway", Has(Validators.Radius(g, rules), "radius"));
    e.Curv[3] = 1.0 / 400.0;
    Check("validator radius passes 400 m on a motorway", Validators.Radius(g, rules).Count == 0);
}
// ---- grade ----
{
    var g = new RoadGraph(); var a = N(g, 0, 0, NodeKind.End); var b = N(g, 200, 0, NodeKind.End);
    Line(g, a.Id, b.Id, RoadClass.Motorway, 0, 0, 40);
    Check("validator grade fails 20 % on a motorway", Has(Validators.Grade(g, rules), "grade"));
    var g2 = new RoadGraph(); var a2 = N(g2, 0, 0, NodeKind.End); var b2 = N(g2, 200, 0, NodeKind.End);
    Line(g2, a2.Id, b2.Id, RoadClass.Motorway, 0, 0, 6);
    Check("validator grade passes 3 % on a motorway", Validators.Grade(g2, rules).Count == 0);
}
// ---- curvature jump at a join ----
{
    var g = new RoadGraph(); var a = N(g, 0, 0, NodeKind.End); var b = N(g, 200, 0); var c = N(g, 400, 0, NodeKind.End);
    var e0 = Line(g, a.Id, b.Id, RoadClass.Primary); var e1 = Line(g, b.Id, c.Id, RoadClass.Primary);
    Check("validator curvature-join passes continuous curvature", Validators.CurvatureJoins(g, rules).Count == 0);
    e0.Curv[e0.Curv.Length - 1] = 0.008; e1.Curv[0] = 0.0;
    Check("validator curvature-join fails a jump of 0.008 1/m", Has(Validators.CurvatureJoins(g, rules), "curvature-join"));
}
// ---- crossing without a node, clearance ----
{
    var g = new RoadGraph();
    var a = N(g, -200, 0, NodeKind.End); var b = N(g, 200, 0, NodeKind.End); var c = N(g, 0, -200, NodeKind.End); var d = N(g, 0, 200, NodeKind.End);
    Line(g, a.Id, b.Id, RoadClass.Local); Line(g, c.Id, d.Id, RoadClass.Local);
    Check("validator crossing fails two local roads crossing on one layer without a node", Has(Validators.Crossings(g, rules), "crossing"));
}
{
    var g = new RoadGraph();
    var a = N(g, -200, 0, NodeKind.End); var b = N(g, 200, 0, NodeKind.End); var c = N(g, 0, -200, NodeKind.End); var d = N(g, 0, 200, NodeKind.End);
    Line(g, a.Id, b.Id, RoadClass.Motorway, 1, 5, 5, "bridge"); Line(g, c.Id, d.Id, RoadClass.Local);
    Check("validator crossing passes a deck 5 m above on layer 1", Validators.Crossings(g, rules).Count == 0);
    var g2 = new RoadGraph();
    var a2 = N(g2, -200, 0, NodeKind.End); var b2 = N(g2, 200, 0, NodeKind.End); var c2 = N(g2, 0, -200, NodeKind.End); var d2 = N(g2, 0, 200, NodeKind.End);
    Line(g2, a2.Id, b2.Id, RoadClass.Motorway, 1, 3, 3, "bridge"); Line(g2, c2.Id, d2.Id, RoadClass.Local);
    Check("validator crossing fails a deck only 3 m above", Has(Validators.Crossings(g2, rules), "clearance"));
}
{
    var g = new RoadGraph();   // a real X: both roads cut at a shared node
    var a = N(g, -200, 0, NodeKind.End); var b = N(g, 200, 0, NodeKind.End); var c = N(g, 0, -200, NodeKind.End); var d = N(g, 0, 200, NodeKind.End); var x = N(g, 0, 0, NodeKind.Junction);
    Line(g, a.Id, x.Id, RoadClass.Local); Line(g, x.Id, b.Id, RoadClass.Local); Line(g, c.Id, x.Id, RoadClass.Local); Line(g, x.Id, d.Id, RoadClass.Local);
    Check("validator crossing passes an X with a junction node", Validators.Crossings(g, rules).Count == 0);
}
// ---- leg angle ----
{
    var g = new RoadGraph();
    var x = N(g, 0, 0, NodeKind.Junction); var a = N(g, -300, 0, NodeKind.End); var b = N(g, 300, 0, NodeKind.End);
    var c = N(g, 300 * Math.Cos(40 * Math.PI / 180), 300 * Math.Sin(40 * Math.PI / 180), NodeKind.End);
    Line(g, a.Id, x.Id, RoadClass.Local); Line(g, x.Id, b.Id, RoadClass.Local); Line(g, x.Id, c.Id, RoadClass.Local);
    Check("validator leg-angle fails a 40 degree T", Has(Validators.LegAngles(g, rules), "leg-angle"));
    var g2 = new RoadGraph();
    var x2 = N(g2, 0, 0, NodeKind.Junction); var a2 = N(g2, -300, 0, NodeKind.End); var b2 = N(g2, 300, 0, NodeKind.End); var c2 = N(g2, 0, 300, NodeKind.End);
    Line(g2, a2.Id, x2.Id, RoadClass.Local); Line(g2, x2.Id, b2.Id, RoadClass.Local); Line(g2, x2.Id, c2.Id, RoadClass.Local);
    Check("validator leg-angle passes a 90 degree T", Validators.LegAngles(g2, rules).Count == 0);
}
// ---- connectivity ----
{
    var g = new RoadGraph();
    var a = N(g, 0, 0, NodeKind.End); var b = N(g, 100, 0, NodeKind.End); var c = N(g, 0, 500, NodeKind.End); var d = N(g, 100, 500, NodeKind.End);
    Line(g, a.Id, b.Id, RoadClass.Local); Line(g, c.Id, d.Id, RoadClass.Local);
    Check("validator connected fails two components", Has(Validators.Connected(g), "connected"));
}
// ---- spacing ----
{
    var g = new RoadGraph();
    var j1 = N(g, 0, 0, NodeKind.Junction); var j2 = N(g, 10, 0, NodeKind.Junction);
    foreach (var (x, z) in new[] { (-200.0, 0.0), (0.0, 200.0) }) { var e = N(g, x, z, NodeKind.End); Line(g, e.Id, j1.Id, RoadClass.Local); }
    foreach (var (x, z) in new[] { (210.0, 0.0), (10.0, 200.0) }) { var e = N(g, x, z, NodeKind.End); Line(g, j2.Id, e.Id, RoadClass.Local); }
    Line(g, j1.Id, j2.Id, RoadClass.Local);
    Check("validator spacing fails junctions 10 m apart on a local road", Has(Validators.Spacing(g, rules), "spacing"));
}
// ---- spans ----
{
    var g = new RoadGraph();
    g.Spans.Add(new GSpan { Id = 0, Kind = "bridge", Class = RoadClass.Motorway, LengthM = 40, ClearanceM = 5 });
    g.Spans.Add(new GSpan { Id = 1, Kind = "bridge", Class = RoadClass.Motorway, LengthM = 80, ClearanceM = 3 });
    g.Spans.Add(new GSpan { Id = 2, Kind = "tunnel", Class = RoadClass.Motorway, LengthM = 100 });
    var f = Validators.Spans(g, rules);
    Check("validator spans fails a 40 m motorway bridge", f.Any(x => x.Check == "bridge-length" && x.Message.Contains("span 0")));
    Check("validator spans fails 3 m clearance", f.Any(x => x.Check == "bridge-clearance"));
    Check("validator spans fails a 100 m motorway tunnel", Has(f, "tunnel-length"));
    var g2 = new RoadGraph();
    g2.Spans.Add(new GSpan { Id = 0, Kind = "bridge", Class = RoadClass.Motorway, LengthM = 80, ClearanceM = 5 });
    g2.Spans.Add(new GSpan { Id = 1, Kind = "tunnel", Class = RoadClass.Motorway, LengthM = 400 });
    Check("validator spans passes 80 m bridge / 5 m / 400 m tunnel", Validators.Spans(g2, rules).Count == 0);
}

// ---- generator: valid output, determinism, seed sensitivity, export validity ----
{
    var spec = WorldSpec.FromJson("{\"seed\":7,\"size_km\":10,\"city\":{\"x\":0,\"z\":0,\"radius_m\":1400},\"villages\":3,\"motorway\":{\"entry_x\":-5000,\"entry_z\":-2200,\"exit_x\":5000,\"exit_z\":1600}}");
    var r1 = Generator.Run(spec, WorldRules.Synthetic());
    var f1 = Validators.All(r1.Graph, WorldRules.Synthetic());
    Check("generator output passes every validator", f1.Count == 0 && r1.Unconnected == 0, string.Join("; ", f1.Take(5)));
    string h1, h2, h3;
    var files1 = Export.Build(r1.Graph, spec, WorldRules.Synthetic(), null, out h1);
    var r2 = Generator.Run(WorldSpec.FromJson(spec.Raw), WorldRules.Synthetic());
    Export.Build(r2.Graph, spec, WorldRules.Synthetic(), null, out h2);
    Check("same seed gives the same hash", h1 == h2, h1 + " vs " + h2);
    var spec3 = WorldSpec.FromJson(spec.Raw); spec3.Seed = 8;
    var r3 = Generator.Run(spec3, WorldRules.Synthetic());
    Export.Build(r3.Graph, spec3, WorldRules.Synthetic(), null, out h3);
    Check("a different seed gives a different hash", h1 != h3);
    Check("export has the six schema v1 files", Export.FileNames.All(n => files1.ContainsKey(n) && files1[n].Contains("nightracer.worldgen.road-dataset.v1")));
    Check("generated graph has a diamond interchange (4 link edges)", r1.Graph.Edges.Count(e => e.Class == RoadClass.Link) == 4);
    Check("motorway has no at-grade junction", r1.Graph.Nodes.All(n => n.Kind != NodeKind.Junction || !r1.Graph.Edges.Any(e => (e.A == n.Id || e.B == n.Id) && e.Class == RoadClass.Motorway)));
    Check("every motorway crossing is a bridge at 5 m", r1.Graph.Spans.All(s => s.Kind == "bridge" && s.ClearanceM >= 5 && s.LengthM >= 60) && r1.Graph.Spans.Count >= 1);
    var json = Json.Parse(files1["nodes"]);
    Check("export parses back as JSON", json is JObj);
}

// ---- street growth (RG-116): the local constraints, one case each, on a hand-made street set ----
{
    var gspec = WorldSpec.FromJson("{\"seed\":1,\"size_km\":10,\"city\":{\"x\":0,\"z\":0,\"radius_m\":1000},\"villages\":0,\"motorway\":{\"entry_x\":-5000,\"entry_z\":-2200,\"exit_x\":5000,\"exit_z\":1600}}");
    var gen = Generator.ForTest(gspec, WorldRules.Synthetic());
    var city = gen.TestSettlement(new V2(0, 0), 1000);
    var small = gen.TestSettlement(new V2(0, 0), 150);
    int[] main = gen.TestStreet(city, new V2(-200, 0), new V2(200, 0));        // E-W street, free ends
    int[] stubY = gen.TestStreet(city, new V2(0, -300), new V2(0, -200));      // street ending at (0,-200)
    int[] stubY2 = gen.TestStreet(city, new V2(200, -300), new V2(200, -200)); // street ending at (200,-200)

    // crossing -> T: a proposal that would run through the E-W street is cut at the crossing and stops there
    var cross = gen.ProbeSegment(city, stubY[1], new V2(0, 100));
    Check("growth: crossing a street cuts the segment at the crossing", cross.Reject == null && cross.Kind == Generator.EndKind.Cross && V2.Dist(cross.Pt, new V2(0, 0)) < 0.5, cross.Reject + " " + cross.Kind);
    int roadsBefore = gen.TestRoadCount;
    int endN = gen.ApplySegment(city, stubY[1], cross, "city-street");
    Check("growth: the crossed street gets a T node (one cut more) and the new street ends there", gen.TestRoadCount == roadsBefore + 1 && V2.Dist(gen.TestGraph.Nodes[endN].P, new V2(0, 0)) < 0.5
        && cross.Target.Cuts.Count == 3 && cross.Target.Cuts.Any(c => c.Node == endN), "roads " + gen.TestRoadCount + ", cuts " + cross.Target.Cuts.Count);

    // snap: an end within 25 m of an existing node lands exactly on that node
    var snap = gen.ProbeSegment(city, stubY2[1], new V2(205, 10));
    Check("growth: an end within 25 m of a node snaps to it", snap.Reject == null && snap.Kind == Generator.EndKind.Snap && snap.Node == main[1] && V2.Dist(snap.Pt, new V2(200, 0)) < 1e-9, snap.Reject + " " + snap.Kind);

    // reject below 70 degrees: at the start node (50 degrees off its only leg) and at a crossing (45 degrees)
    var sharp = gen.ProbeSegment(city, stubY[0], new V2(0, -300) + new V2(Math.Sin(50 * Math.PI / 180), Math.Cos(50 * Math.PI / 180)) * 100);
    Check("growth: a leg angle below 70 degrees at the start node is rejected", sharp.Reject != null && sharp.Reject.Contains("leg angle"), sharp.Reject + " " + sharp.Kind);
    var diag = gen.ProbeSegment(city, gen.TestStreet(city, new V2(-250, -250), new V2(-350, -250))[0], new V2(103.6, 103.6));
    Check("growth: crossing a street at 45 degrees is rejected", diag.Reject != null && diag.Reject.Contains("angle"), diag.Reject + " " + diag.Kind);

    // radius: a free end beyond the settlement radius is rejected
    var out1 = gen.ProbeSegment(small, main[1], new V2(300, 0));
    Check("growth: an end outside the settlement radius is rejected", out1.Reject != null && out1.Reject.Contains("radius"), out1.Reject + " " + out1.Kind);
    var in1 = gen.ProbeSegment(city, main[1], new V2(300, 0));
    Check("growth: the same segment inside the radius is a free end", in1.Reject == null && in1.Kind == Generator.EndKind.Free);

    // whole routine: same seed -> same streets, mostly T junctions, no grid left
    var sp = WorldSpec.FromJson("{\"seed\":11,\"size_km\":10,\"city\":{\"x\":0,\"z\":0,\"radius_m\":1400},\"villages\":2,\"motorway\":{\"entry_x\":-5000,\"entry_z\":-2200,\"exit_x\":5000,\"exit_z\":1600}}");
    var ga = Generator.Run(sp, WorldRules.Synthetic()); var gb = Generator.Run(WorldSpec.FromJson(sp.Raw), WorldRules.Synthetic());
    Func<GenResult, string> sig = r => string.Join(";", r.Graph.Edges.Where(e => e.Class == RoadClass.Local).Select(e => e.A + ">" + e.B + ":" + e.LengthM.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));
    Check("growth: same seed gives identical streets", sig(ga) == sig(gb) && sig(ga).Length > 1000);
    var inc = ga.Graph.Incident(); var deg = ga.Graph.Degrees();
    var jn = ga.Graph.Nodes.Where(n => deg[n.Id] >= 3 && inc[n.Id].Any(ei => ga.Graph.Edges[ei].Class == RoadClass.Local)).ToList();
    double tShare = jn.Count == 0 ? 0 : jn.Count(n => deg[n.Id] == 3) / (double)jn.Count;
    Check("growth: at least 70 % of local junctions are T", tShare >= 0.7, tShare.ToString("0.00"));
    Check("growth: the streets pass every validator", Validators.All(ga.Graph, WorldRules.Synthetic()).Count == 0 && ga.Unconnected == 0);
}

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;
