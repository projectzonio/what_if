using NightRacer.Racing;
using NightRacer.WorldGen;

// Dependency-free tests for NightRacer.Racing (RG-060): exit 0 = ALL PASSED, 1 = a check failed. No Unity, no world-rules.json (WorldRules.Synthetic).
// Every validator code has a crafted bad route that must fail with that code and a good control that must pass.
var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 && !ok ? " :: " + detail : "")}");
    if (!ok) failures++;
}
bool Has(List<RouteFinding> l, string code) => l.Any(f => f.Code == code);
string Codes(List<RouteFinding> l) => string.Join(",", l.Select(f => f.Code).Distinct());

// ---- a hand-made graph: ring 700 x 500 m (nodes 0..3), an optional chord 0-2 (diagonal, edge 5), edge 0 optionally one-way 0->1, a spur 3-4 (edge 4) ----
V2[] Line(V2 a, V2 b, double step = 10)
{
    int n = Math.Max(1, (int)Math.Ceiling(V2.Dist(a, b) / step));
    var p = new V2[n + 1];
    for (int i = 0; i <= n; i++) p[i] = new V2(a.X + (b.X - a.X) * i / n, a.Z + (b.Z - a.Z) * i / n);
    return p;
}
RoadGraph Ring(bool oneway01, bool chord)
{
    var g = new RoadGraph();
    g.AddNode(new V2(0, 0), 0, NodeKind.Junction); g.AddNode(new V2(700, 0), 0, NodeKind.Junction);
    g.AddNode(new V2(700, 500), 0, NodeKind.Junction); g.AddNode(new V2(0, 500), 0, NodeKind.Junction);
    g.AddNode(new V2(-300, 500), 0, NodeKind.End);
    void E(int a, int b, string cls, bool one = false)
    {
        var pts = Line(g.Nodes[a].P, g.Nodes[b].P);
        var e = g.AddEdge(a, b, cls, pts, pts.Select(_ => 0.0).ToArray(), pts.Select(_ => 0.0).ToArray());
        e.Oneway = one;
    }
    E(0, 1, RoadClass.Secondary, oneway01); E(1, 2, RoadClass.Secondary); E(2, 3, RoadClass.Secondary); E(3, 0, RoadClass.Secondary);
    E(3, 4, RoadClass.Local);
    if (chord) E(0, 2, RoadClass.Local);
    return g;
}
var opts = new BuildOptions { MinM = 1500, MaxM = 3000 };

// ---- sprint ----
{
    var g = Ring(false, true);
    var r = RouteBuilder.BuildSprint(g, 0, 2, opts);
    Check("sprint 0->2 takes the chord (shortest)", r.Segments.Count == 1 && r.Segments[0].Edge == 5, string.Join(",", r.Segments.Select(s => s.Edge)));
    Check("sprint length = chord length", Math.Abs(r.LengthM - Math.Sqrt(700 * 700 + 500 * 500)) < 0.5, r.LengthM.ToString());
    var f = RouteValidator.Validate(r);
    Check("good control: sprint validates", f.Count == 0, Codes(f));
    Check("sprint has start at 0 and finish at the length", r.Start.S == 0 && Math.Abs(r.Finish.S - r.LengthM) < 1e-6);
    Check("sprint starts from standing: v(0) <= vStart", r.Points[0].V <= 1e-6);

    var one = Ring(true, false);
    var o2 = RouteBuilder.BuildSprint(one, 0, 4, new BuildOptions());
    Check("sprint 0->4 follows the spur", o2.Segments.Last().Edge == 4);
    // edge 0 is one-way 0->1, so 1->0 must go round (1-2-3-0)
    var back = RouteBuilder.BuildSprint(one, 1, 0, new BuildOptions { MinM = 1 });
    Check("oneway respected: 1->0 goes round, never against edge 0", back.Segments.All(s => !(s.Edge == 0 && !s.Forward)) && back.Segments.Count == 3, string.Join(",", back.Segments.Select(s => s.Edge + (s.Forward ? "f" : "r"))));
    Check("oneway: good route passes the validator", RouteValidator.Validate(back).Count == 0);
    bool threw = false; try { RouteBuilder.BuildSprint(one, 4, 4, opts); } catch (RouteBuildException) { threw = true; }
    Check("sprint with equal ends is refused", threw);
    Check("node selectors", RouteBuilder.ResolveNode(g, "2") == 2 && RouteBuilder.ResolveNode(g, "node:3") == 3 && RouteBuilder.ResolveNode(g, "end:0") == 4 && RouteBuilder.ResolveNode(g, "junction:1") == 1);
    threw = false; try { RouteBuilder.ResolveNode(g, "junction:9"); } catch (RouteBuildException) { threw = true; }
    Check("selector beyond the graph is an error", threw);
}

// ---- circuit ----
{
    var g = Ring(false, false);
    var r = RouteBuilder.BuildCircuit(g, 0, opts);
    var edges = r.Segments.Select(s => s.Edge).ToList();
    var nodes = new List<int> { r.Segments[0].From }; nodes.AddRange(r.Segments.Select(s => s.To));
    Check("circuit closes (end node = start node)", nodes.First() == nodes.Last());
    Check("circuit: no repeated edge", edges.Distinct().Count() == edges.Count, string.Join(",", edges));
    Check("circuit: no repeated node (except the closing one)", nodes.Take(nodes.Count - 1).Distinct().Count() == nodes.Count - 1);
    Check("circuit length in window", r.LengthM >= opts.MinM && r.LengthM <= opts.MaxM, r.LengthM.ToString());
    var f = RouteValidator.Validate(r);
    Check("good control: circuit validates", f.Count == 0, Codes(f));
    Check("circuit end point = start point", Math.Abs(r.Points[0].X - r.Points[r.Points.Length - 1].X) < 1e-9 && Math.Abs(r.Points[0].Z - r.Points[r.Points.Length - 1].Z) < 1e-9);
    Check("circuit finish line = start line (same direction)", r.Finish.Dx == r.Start.Dx && r.Finish.Dz == r.Start.Dz);
    // with the chord the shortest return closes a triangle (2060 m): the search must ban its edges and find the ring (2400 m)
    var gc = Ring(false, true);
    var viaBan = RouteBuilder.BuildCircuit(gc, 0, new BuildOptions { MinM = 2300, MaxM = 3000 });
    Check("circuit search avoids the short triangle and finds the ring", Math.Abs(viaBan.LengthM - 2400) < 1 && !viaBan.Segments.Any(x => x.Edge == 5), viaBan.LengthM.ToString());
    var again = RouteBuilder.BuildCircuit(g, 0, opts);
    Check("circuit is deterministic (byte-identical JSON)", again.ToJson() == r.ToJson());
    var any = RouteBuilder.BuildCircuit(g, -1, opts);
    Check("circuit without a start node is found too", RouteValidator.Validate(any).Count == 0);
    bool threw = false; try { RouteBuilder.BuildCircuit(g, 0, new BuildOptions { MinM = 9000, MaxM = 9500 }); } catch (RouteBuildException) { threw = true; }
    Check("no cycle in the window -> error, no invented route", threw);
    // the spur (node 4) must never be part of a cycle
    Check("the spur is not in the circuit", !edges.Contains(4));
    // ramps and boundary nodes are excluded
    var rg = Ring(false, false); rg.Edges[0].Class = RoadClass.Link; rg.Edges[2].Class = RoadClass.Link; rg.Edges[3].Class = RoadClass.Link;
    threw = false; try { RouteBuilder.BuildCircuit(rg, -1, opts); } catch (RouteBuildException) { threw = true; }
    Check("link (ramp) edges are excluded unless asked", threw);
    Check("... and allowed with AllowRamps", RouteBuilder.BuildCircuit(rg, 0, new BuildOptions { MinM = 1500, MaxM = 3000, AllowRamps = true }).Segments.Count >= 3);
}

// ---- checkpoints, sectors, JSON ----
{
    var g = Ring(false, false);
    var r = RouteBuilder.BuildCircuit(g, 0, opts);
    double len = r.LengthM, prev = 0; bool spaced = true;
    foreach (var c in r.Checkpoints) { double d = c.S - prev; if (d < 150 - 1e-6 || d > 250 + 1e-6) spaced = false; prev = c.S; }
    if (len - prev < 150 - 1e-6 || len - prev > 250 + 1e-6) spaced = false;
    Check("checkpoints every 150..250 m (incl. the gap to the finish)", spaced);
    Check("checkpoint gate width = road width + margin", Math.Abs(r.Checkpoints[0].WidthM - (RoadClass.Width(RoadClass.Secondary) + 4)) < 1e-6 || Math.Abs(r.Checkpoints[0].WidthM - (RoadClass.Width(RoadClass.Local) + 4)) < 1e-6, r.Checkpoints[0].WidthM.ToString());
    var d0 = r.Checkpoints[2]; double dd = Math.Sqrt(d0.Dx * d0.Dx + d0.Dz * d0.Dz);
    Check("gate normal is a unit vector along the route", Math.Abs(dd - 1) < 1e-6);
    Check("3 sectors cover the route without a gap", r.Sectors.Count == 3 && r.Sectors[0].S0 == 0 && r.Sectors[2].S1 == len && r.Sectors[0].S1 == r.Sectors[1].S0 && r.Sectors[1].S1 == r.Sectors[2].S0);
    Check("sector borders at junction nodes when one is near a third", r.Sectors[0].EndNode >= 0 || r.Sectors[1].EndNode >= 0);
    var json = r.ToJson();
    var rt = RaceRoute.FromJson(json);
    Check("JSON round trip is byte-identical", rt.ToJson() == json);
    Check("JSON carries the schema id", json.Contains("\"schema\":\"nightracer.race-route.v1\""));
    bool threw = false; try { RaceRoute.FromJson("{\"schema\":\"other\"}"); } catch (FormatException) { threw = true; }
    Check("a foreign schema is refused", threw);
}

// ---- speed profile ----
{
    // 400 m straight, 90 deg arc radius 50, 400 m straight: corner v = sqrt(7 / (1/50)) = 18.7 m/s
    var pts = new List<double[]>();
    for (int i = 0; i <= 40; i++) pts.Add(new[] { i * 10.0, 0.0, 0.0 });
    for (int i = 1; i <= 18; i++) { double a = i * 5 * Math.PI / 180; pts.Add(new[] { 400 + 50 * Math.Sin(a), 0.0, 50 - 50 * Math.Cos(a) }); }
    for (int i = 1; i <= 40; i++) pts.Add(new[] { 450.0, 0.0, 50 + i * 10.0 });
    var r = RouteBuilder.FromPolyline(pts, false, new BuildOptions());
    double vc = Math.Sqrt(7.0 * 50), vmin = r.Points.Where(p => p.S > 300).Min(p => p.V);
    Check("corner speed = sqrt(aLat / |curv|)", Math.Abs(vmin - vc) / vc < 0.08, vmin + " vs " + vc);
    Check("speed never above vMax", r.Points.All(p => p.V <= r.Profile.VMax + 1e-9));
    bool brakeOk = true, accelOk = true;
    for (int i = 0; i + 1 < r.Points.Length; i++)
    {
        double ds = r.Points[i + 1].S - r.Points[i].S, v0 = r.Points[i].V, v1 = r.Points[i + 1].V;
        if ((v0 * v0 - v1 * v1) / (2 * ds) > r.Profile.ABrake + 1e-6) brakeOk = false;
        if ((v1 * v1 - v0 * v0) / (2 * ds) > r.Profile.AAccel + 1e-6) accelOk = false;
    }
    Check("deceleration <= aBrake everywhere", brakeOk);
    Check("acceleration <= aAccel everywhere", accelOk);
    Check("one brake point before the corner", r.BrakePoints.Count == 1, r.BrakePoints.Count.ToString());
    if (r.BrakePoints.Count == 1)
    {
        var b = r.BrakePoints[0];
        Check("brake point: from fast to corner speed, before the corner", b.VFrom > b.VTo && b.S < b.CornerS && b.CornerS > 380 && b.CornerS < 470, $"s={b.S} corner={b.CornerS} {b.VFrom}->{b.VTo}");
        double need = (b.VFrom * b.VFrom - b.VTo * b.VTo) / (2 * r.Profile.ABrake);
        Check("brake distance matches v2 = v02 - 2 a s", Math.Abs((b.CornerS - b.S) - need) < 25, $"{b.CornerS - b.S} vs {need}");
    }
    Check("mod route curvature is signed (a turn towards +z while driving +x is left = positive)", r.Points.Any(p => p.Curv > 0.015) && !r.Points.Any(p => p.Curv < -0.015));
    // a closed circle, radius 80: constant corner speed, no brake point
    var circ = new List<double[]>();
    for (int i = 0; i < 72; i++) { double a = i * 5 * Math.PI / 180; circ.Add(new[] { 80 * Math.Cos(a), 0.0, 80 * Math.Sin(a) }); }
    var rc = RouteBuilder.FromPolyline(circ, true, new BuildOptions());
    Check("closed mod route -> circuit", rc.IsCircuit && RouteValidator.Validate(rc).Count == 0, Codes(RouteValidator.Validate(rc)));
    double vcirc = Math.Sqrt(7.0 * 80);
    Check("circle: constant speed sqrt(aLat * R), periodic", Math.Abs(rc.Points.Average(p => p.V) - vcirc) / vcirc < 0.05 && Math.Abs(rc.Points[0].V - rc.Points[rc.Points.Length - 1].V) < 1e-9);
    Check("open mod route -> sprint", r.Type == RouteType.Sprint && r.SourceKind == "mod" && r.Segments.All(s => s.Edge == -1));
    var mod = RouteBuilder.FromPolyline(circ, true, new BuildOptions());
    RouteBuilder.ReplaceCheckpoints(mod, new List<double[]> { new[] { 80.0, 0.0, 12.0 }, new[] { 0.0, 80.0, 12.0 }, new[] { -80.0, 0.0, 12.0 } }, new BuildOptions());
    Check("mod checkpoints are adopted in their order and validate", mod.Checkpoints.Count == 3 && RouteValidator.Validate(mod).Count == 0, Codes(RouteValidator.Validate(mod)));
}

// ---- validator: every code has a bad route that fails and a control that passes ----
{
    var g = Ring(false, false);
    RaceRoute Good() => RaceRoute.FromJson(RouteBuilder.BuildCircuit(g, 0, opts).ToJson());
    RaceRoute GoodSprint() => RaceRoute.FromJson(RouteBuilder.BuildSprint(g, 0, 2, new BuildOptions()).ToJson());
    Check("control: good circuit", RouteValidator.Validate(Good()).Count == 0);
    Check("control: good sprint", RouteValidator.Validate(GoodSprint()).Count == 0);

    var r = Good(); r.Start = null;
    Check("no-start-finish: missing start", Has(RouteValidator.Validate(r), RouteCode.NoStartFinish));
    r = Good(); r.Finish = null;
    Check("no-start-finish: missing finish", Has(RouteValidator.Validate(r), RouteCode.NoStartFinish));
    r = Good(); r.Finish.S = r.LengthM - 50;
    Check("no-start-finish: finish not at the end", Has(RouteValidator.Validate(r), RouteCode.NoStartFinish));

    r = GoodSprint(); r.Points = r.Points.Take(8).ToArray(); r.Segments[0].S1 = r.Points[7].S; r.Finish.S = r.Points[7].S;
    var f = RouteValidator.Validate(r);
    Check("too-short: 70 m sprint", Has(f, RouteCode.TooShort), Codes(f));

    r = Good(); r.Segments.RemoveAt(1);
    f = RouteValidator.Validate(r);
    Check("discontinuity: a segment missing in the middle", Has(f, RouteCode.Discontinuity), Codes(f));
    r = Good(); r.Segments[1].From = 99;
    Check("discontinuity: segments do not share a node", Has(RouteValidator.Validate(r), RouteCode.Discontinuity));
    r = Good(); for (int i = r.Points.Length / 2; i < r.Points.Length; i++) { r.Points[i].X += 120; }
    f = RouteValidator.Validate(r);
    Check("discontinuity: a jump of 120 m between samples", Has(f, RouteCode.Discontinuity), Codes(f));
    var jump = f.First(x => x.Code == RouteCode.Discontinuity && x.Message.StartsWith("point gap"));
    Check("... reported with its S and position", jump.S > 0 && jump.S < r.LengthM && (jump.X != 0 || jump.Z != 0));

    r = Good(); var ow = r.Segments[0]; ow.Oneway = true; ow.Forward = false;
    f = RouteValidator.Validate(r);
    Check("wrong-direction: one-way segment driven backwards", Has(f, RouteCode.WrongDirection), Codes(f));
    r = Good(); int h = r.Points.Length / 2;
    // reverse a block of 4 points in place: the chords flip direction
    var blk = r.Points.Skip(h).Take(4).ToArray(); for (int i = 0; i < 4; i++) { var q = r.Points[h + i]; q.X = blk[3 - i].X; q.Z = blk[3 - i].Z; r.Points[h + i] = q; }
    f = RouteValidator.Validate(r);
    Check("wrong-direction: heading flip > 120 deg between samples", Has(f, RouteCode.WrongDirection), Codes(f));

    r = Good(); (r.Checkpoints[2], r.Checkpoints[3]) = (r.Checkpoints[3], r.Checkpoints[2]);
    f = RouteValidator.Validate(r);
    Check("checkpoint-order: two checkpoints swapped", Has(f, RouteCode.CheckpointOrder), Codes(f));
    r = Good(); r.Checkpoints.Add(new Gate { Id = "late", S = r.LengthM + 10, X = r.Points.Last().X, Z = r.Points.Last().Z, WidthM = 10 });
    Check("checkpoint-order: a checkpoint beyond the finish", Has(RouteValidator.Validate(r), RouteCode.CheckpointOrder));
    r = Good(); r.Checkpoints[1].S = r.Checkpoints[0].S;
    Check("checkpoint-order: equal S (not strictly increasing)", Has(RouteValidator.Validate(r), RouteCode.CheckpointOrder));
    r = Good(); r.Checkpoints[1].X += 300;
    Check("a hand-moved checkpoint far off the route is found", Has(RouteValidator.Validate(r), RouteCode.Discontinuity));

    r = Good(); var last = r.Points[r.Points.Length - 1]; last.X += 40; r.Points[r.Points.Length - 1] = last;
    f = RouteValidator.Validate(r);
    Check("not-closed: circuit end 40 m from its start", Has(f, RouteCode.NotClosed), Codes(f));
    r = GoodSprint(); r.Type = RouteType.Circuit;
    Check("not-closed: a sprint declared as circuit", Has(RouteValidator.Validate(r), RouteCode.NotClosed));

    r = Good(); r.Type = "loop";
    Check("malformed: unknown route type", Has(RouteValidator.Validate(r), RouteCode.Malformed));
    r = Good(); r.Points = new RoutePoint[1];
    Check("malformed: fewer than 2 points", Has(RouteValidator.Validate(r), RouteCode.Malformed));
}

// ---- generated worlds: seeds 1..3, one sprint and one circuit each ----
foreach (long seed in new long[] { 1, 2, 3 })
{
    var spec = new WorldSpec { Seed = seed };
    var gen = Generator.Run(spec, WorldRules.Synthetic());
    var gr = gen.Graph;
    var sprint = RouteBuilder.BuildSprint(gr, RouteBuilder.ResolveNode(gr, "boundary:0"), RouteBuilder.ResolveNode(gr, "boundary:1"), new BuildOptions());
    var fs = RouteValidator.Validate(sprint);
    Check($"seed {seed}: generated sprint validates ({sprint.LengthM:0} m)", fs.Count == 0, Codes(fs));
    var circuit = RouteBuilder.BuildCircuit(gr, -1, new BuildOptions { MinM = 1500, MaxM = 6000 });
    var fc = RouteValidator.Validate(circuit);
    Check($"seed {seed}: generated circuit validates ({circuit.LengthM:0} m)", fc.Count == 0, Codes(fc));
    var circuit2 = RouteBuilder.BuildCircuit(gr, -1, new BuildOptions { MinM = 1500, MaxM = 6000 });
    Check($"seed {seed}: generated circuit is deterministic", circuit2.ToJson() == circuit.ToJson());
}

// ---- RG-061: AI driver on a bicycle model ----
AiTests.Run(Check);

Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
return failures == 0 ? 0 : 1;
