using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace NightRacer.WorldGen
{
    public sealed class GenResult
    {
        public RoadGraph Graph;
        public readonly List<string> Log = new List<string>();
        public double Seconds;
        public int Unconnected;
    }

    /// <summary>Road graph generator on flat terrain (RG-110, W3). Stages: settlements, motorway corridor, local street sets, diamond interchange
    /// with its primary spine, primary MST + loops, secondary roads, then assembly (bridges, vertical profile, nodes, edges).
    /// One RNG stream per stage (and per routing attempt), so a change in one stage never reshuffles the others.</summary>
    public sealed class Generator
    {
        sealed class Cut { public double S; public int Node; }

        sealed class Road
        {
            public int Id;
            public string Class, Tag;
            public Centreline C;
            public List<Cut> Cuts = new List<Cut>();
            public int StartNode, EndNode;
            public bool NoCross;
            public double ZoneA = 1, ZoneB = 0; // protected station range (crossing roads rejected), empty when ZoneA > ZoneB
        }

        sealed class Settlement
        {
            public string Name;
            public V2 C;
            public double Radius;
            public bool IsCity;
            public List<Road> Streets = new List<Road>();
        }

        struct Crossing { public double SNew, SR, Angle; public Road R; public V2 P; }

        sealed class Attach { public Road R; public double S; public bool IsEnd; public V2 Q, N; public double Score; public int Node = -1; }

        const int Shift = 20;
        // interchange dimensions (design values, metres)
        const double GoreD = 380, RampLead = 110, RampEBefore = 90, RampEAfter = 140;
        const double RampLen = 200, DeckHeight = 5.0;

        readonly WorldSpec _spec;
        readonly WorldRules _rules;
        readonly RoadGraph _g = new RoadGraph();
        readonly List<Road> _roads = new List<Road>();
        readonly SegIndex _idx = new SegIndex(100);
        readonly List<Settlement> _set = new List<Settlement>();
        readonly HashSet<int> _usedEnds = new HashSet<int>();
        readonly GenResult _res = new GenResult();
        Road _motorway;
        double _sP;                       // motorway station of the interchange
        V2 _pInter, _vNear;               // interchange centre, unit vector from it toward the city
        readonly List<double> _mxCross = new List<double>();
        List<KeyValuePair<double, double>> _bridges = new List<KeyValuePair<double, double>>();

        Generator(WorldSpec spec, WorldRules rules)
        {
            _spec = spec; _rules = rules;
            foreach (var s in spec.AllowProvisional) rules.AllowProvisional.Add(s);
        }

        public static GenResult Run(WorldSpec spec, WorldRules rules)
        {
            var sw = Stopwatch.StartNew();
            var gen = new Generator(spec, rules);
            gen.Execute();
            gen._res.Graph = gen._g;
            gen._res.Seconds = sw.Elapsed.TotalSeconds;
            return gen._res;
        }

        void Log(string m) { _res.Log.Add(m); }
        Rng Stage(string name) { return Rng.ForStage(_spec.Seed, name); }
        double Floor(string cls) { return _rules.SpacingFloor(cls); }

        void Execute()
        {
            Log("spec: " + _spec.Describe());
            PlaceSettlements();
            BuildMotorway();
            foreach (var s in _set) BuildStreets(s);
            BuildInterchange();
            ConnectPrimary();
            ConnectSecondary();
            Assemble();
        }

        // ---------------------------------------------------------------- road registry

        Road AddRoad(string cls, string tag, Centreline c, int startNode, int endNode, List<Cut> inner)
        {
            var r = new Road { Id = _roads.Count, Class = cls, Tag = tag, C = c };
            if (startNode < 0) startNode = _g.AddNode(c.P[0], 0, NodeKind.Joint).Id;
            if (endNode < 0) endNode = _g.AddNode(c.P[c.P.Length - 1], 0, NodeKind.Joint).Id;
            r.StartNode = startNode; r.EndNode = endNode;
            r.Cuts.Add(new Cut { S = 0, Node = startNode });
            if (inner != null) r.Cuts.AddRange(inner);
            r.Cuts.Add(new Cut { S = c.Length, Node = endNode });
            _roads.Add(r);
            for (int i = 0; i < c.P.Length - 1; i++) _idx.Add(c.P[i], c.P[i + 1], (r.Id << Shift) | i);
            return r;
        }

        int NodeOn(Road r, double s)
        {
            foreach (var c in r.Cuts) if (Math.Abs(c.S - s) < 1.0) return c.Node;
            var n = _g.AddNode(r.C.At(s), 0, NodeKind.Joint);
            r.Cuts.Add(new Cut { S = s, Node = n.Id });
            return n.Id;
        }

        bool CutClear(Road r, double s, double clear)
        {
            foreach (var c in r.Cuts) if (Math.Abs(c.S - s) < clear) return false;
            return true;
        }

        static Centreline Line(V2 a, V2 b)
        {
            double len = V2.Dist(a, b);
            int n = Math.Max(1, (int)Math.Ceiling(len / AlignmentBuilder.DenseStepM));
            var p = new V2[n + 1];
            for (int i = 0; i <= n; i++) p[i] = a + (b - a) * ((double)i / n);
            return new Centreline(p, new double[n + 1]);
        }

        // ---------------------------------------------------------------- stage 1: settlements

        void PlaceSettlements()
        {
            var rng = Stage("settlements");
            double half = _spec.Half;
            _set.Add(new Settlement { Name = "city", C = _spec.City, Radius = _spec.CityRadiusM, IsCity = true });
            double margin = 900;
            var corridor = CorridorFrame();
            int placed = 0;
            for (int tries = 0; tries < 4000 && placed < _spec.Villages; tries++)
            {
                var p = new V2(rng.Range(-half + margin, half - margin), rng.Range(-half + margin, half - margin));
                bool ok = true;
                foreach (var s in _set)
                    if (V2.Dist(p, s.C) < _spec.VillageMinKm * 1000 + (s.IsCity ? _spec.CityRadiusM * 0.5 : 0)) { ok = false; break; }
                if (!ok) continue;
                if (DistToCorridor(p, corridor) < 1500) continue;
                _set.Add(new Settlement { Name = "village" + (placed + 1), C = p, Radius = 350 });
                placed++;
            }
            if (placed < _spec.Villages) Log("WARNING: placed " + placed + " of " + _spec.Villages + " villages (spacing/corridor constraints)");
            Log("settlements: city + " + placed + " villages");
        }

        // corridor waypoints E, S0, S1, X (nominal motorway chord) and the interchange frame
        V2[] CorridorFrame()
        {
            V2 e = _spec.MotorwayEntry, x = _spec.MotorwayExit;
            V2 u = (x - e).Unit, n = u.Left;
            double l = V2.Dot(_spec.City - e, n);
            double sg = l >= 0 ? 1.0 : -1.0;
            double d = _spec.CityRadiusM + 2000;
            _pInter = _spec.City - n * (sg * d);
            _vNear = n * sg;
            double d1 = 800;
            return new[] { e, _pInter - u * d1, _pInter + u * d1, x };
        }

        static double DistToCorridor(V2 p, V2[] c)
        {
            double best = double.MaxValue;
            for (int i = 0; i < c.Length - 1; i++)
            {
                V2 ab = c[i + 1] - c[i];
                double t = Math.Max(0, Math.Min(1, V2.Dot(p - c[i], ab) / V2.Dot(ab, ab)));
                best = Math.Min(best, V2.Dist(p, c[i] + ab * t));
            }
            return best;
        }

        // ---------------------------------------------------------------- random-walk waypoints (PIs)

        List<V2> Walk(Rng rng, string cls, V2 start, double heading, V2 target)
        {
            var cr = _rules.Of(cls);
            double v = RoadClass.DesignSpeedMs(cls), ls = 1.5 * v, lim = _spec.Half - 250;
            var pis = new List<V2> { start };
            V2 pos = start; double h = heading;
            for (int guard = 0; guard < 400; guard++)
            {
                double r = Math.Min(2000, Math.Max(cr.MinRadiusM, cr.CurveRadius.Present ? cr.CurveRadius.Sample(rng) : cr.MinRadiusM * 2));
                double c = Math.Max(cr.CurveRun.Present ? cr.CurveRun.Sample(rng) : 60, _rules.ArcSeconds * v + ls);
                double delta = Math.Min(1.0, Math.Max(0.05, c / r));
                double t = AlignmentBuilder.TangentLength(delta, Math.Max(r, (_rules.ArcSeconds * v + ls) / delta), ls);
                double straight = Math.Max(cr.StraightRun.Present ? cr.StraightRun.Sample(rng) : 60, 2.4 * t + 20);
                double dist = V2.Dist(pos, target);
                if (dist < straight + 2.2 * t) break;
                pos = pos + V2.FromHeading(h) * straight;
                V2 aim = (Math.Abs(pos.X) > lim || Math.Abs(pos.Z) > lim) ? new V2(0, 0) : target;
                double err = V2.AngDiff((aim - pos).Heading, h);
                double sg = (Math.Abs(err) > delta || Math.Abs(err) > 0.45) ? Math.Sign(err) : (rng.Chance(0.55) ? Math.Sign(err == 0 ? 1 : err) : -Math.Sign(err == 0 ? 1 : err));
                h += sg * delta;
                pis.Add(pos);
            }
            pis.Add(target);
            return pis;
        }

        // ---------------------------------------------------------------- stage 2: motorway

        void BuildMotorway()
        {
            var corridor = CorridorFrame();
            V2 e = corridor[0], s0 = corridor[1], s1 = corridor[2], x = corridor[3];
            string cls = RoadClass.Motorway;
            for (int attempt = 0; attempt < 200; attempt++)
            {
                var rng = Stage("motorway/" + attempt);
                var w0 = Walk(rng, cls, e, (s0 - e).Heading, s0);
                var w1 = Walk(rng, cls, s1, (x - s1).Heading, x);
                var pis = new List<V2>(w0); pis.AddRange(w1);
                var fx = new bool[pis.Count];
                fx[w0.Count - 1] = true; fx[w0.Count] = true;
                Centreline cl; string err;
                var rr = Stage("motorway-radius/" + attempt);
                var cr = _rules.Of(cls);
                if (!AlignmentBuilder.Build(pis.ToArray(), fx, cls, _rules, () => cr.CurveRadius.Present ? cr.CurveRadius.Sample(rr) : 800, out cl, out err)) continue;
                if (!InsideWorld(cl, 20) || Selfcross(cl)) continue;
                bool nearSettlement = false;
                foreach (var s in _set) if (DistToPolyline(cl, s.C) < s.Radius + (s.IsCity ? 1200 : 700)) nearSettlement = true;
                if (nearSettlement) continue;
                _motorway = AddRoad(cls, "motorway", cl, -1, -1, null);
                _g.Nodes[_motorway.StartNode].Boundary = true;
                _g.Nodes[_motorway.EndNode].Boundary = true;
                // interchange station = nearest point of the built centreline to the nominal P
                double best = double.MaxValue;
                for (int i = 0; i < cl.P.Length; i++)
                {
                    double d = V2.Dist(cl.P[i], _pInter);
                    if (d < best) { best = d; _sP = cl.S[i]; }
                }
                _pInter = cl.At(_sP);
                _motorway.ZoneA = _sP - 700; _motorway.ZoneB = _sP + 700;
                Log("motorway: attempt " + attempt + ", " + (cl.Length / 1000).ToString("0.00", CultureInfo.InvariantCulture) + " km, interchange at station " + _sP.ToString("0", CultureInfo.InvariantCulture));
                return;
            }
            throw new InvalidOperationException("motorway: no valid alignment in 200 attempts");
        }

        bool InsideWorld(Centreline c, double inset)
        {
            double lim = _spec.Half - inset;
            foreach (var p in c.P) if (Math.Abs(p.X) > _spec.Half + 1 || Math.Abs(p.Z) > _spec.Half + 1) return false;
            // interior points must stay clear of the border band except the first/last 300 m
            for (int i = 0; i < c.P.Length; i++)
                if (c.S[i] > 300 && c.S[i] < c.Length - 300 && (Math.Abs(c.P[i].X) > lim || Math.Abs(c.P[i].Z) > lim)) return false;
            return true;
        }

        static double DistToPolyline(Centreline c, V2 p)
        {
            double best = double.MaxValue;
            for (int i = 0; i < c.P.Length; i += 2) best = Math.Min(best, V2.Dist(c.P[i], p));
            return best;
        }

        static bool Selfcross(Centreline c)
        {
            var idx = new SegIndex(100);
            var hits = new List<int>();
            for (int i = 0; i < c.P.Length - 1; i++)
            {
                idx.Query(c.P[i], c.P[i + 1], hits);
                foreach (int h in hits)
                {
                    double t, u;
                    if (Geo.SegCross(c.P[i], c.P[i + 1], idx.A[h], idx.B[h], out t, out u)) return true;
                }
                idx.Add(c.P[i], c.P[i + 1], i);
            }
            return false;
        }

        // ---------------------------------------------------------------- stage 3: street sets

        int NewNode(V2 p) { return _g.AddNode(p, 0, NodeKind.Joint).Id; }

        void BuildStreets(Settlement s)
        {
            var rng = Stage("streets/" + s.Name);
            string cls = RoadClass.Local;
            if (s.IsCity)
            {
                double theta = rng.Range(0, Math.PI / 2);
                V2 dA = V2.FromHeading(theta), dB = dA.Left;
                double a = rng.Range(100, 125), R = s.Radius;
                var tA = Offsets(rng, a, R); var tB = Offsets(rng, a, R);
                var nodeAt = new Dictionary<long, int>();
                // family A lines run along dA at offset tA[i] along dB; family B lines run along dB at offset tB[j] along dA
                var linesA = new List<Road>(); var linesB = new List<Road>();
                var crossA = new List<List<KeyValuePair<double, int>>>(); // per A line: (u, j)
                var crossB = new List<List<KeyValuePair<double, int>>>();
                for (int i = 0; i < tA.Count; i++) crossA.Add(new List<KeyValuePair<double, int>>());
                for (int j = 0; j < tB.Count; j++) crossB.Add(new List<KeyValuePair<double, int>>());
                for (int i = 0; i < tA.Count; i++)
                    for (int j = 0; j < tB.Count; j++)
                        if (tA[i] * tA[i] + tB[j] * tB[j] < R * R)
                        {
                            crossA[i].Add(new KeyValuePair<double, int>(tB[j], j));
                            crossB[j].Add(new KeyValuePair<double, int>(tA[i], i));
                        }
                var nodeOf = new Dictionary<int, int>(); // i*10000+j -> node
                Func<int, int, int> NodeFor = (i, j) =>
                {
                    int key = i * 10000 + j; int nid;
                    if (!nodeOf.TryGetValue(key, out nid)) { nid = NewNode(s.C + dB * tA[i] + dA * tB[j]); nodeOf[key] = nid; }
                    return nid;
                };
                var made = new List<Road>();
                for (int fam = 0; fam < 2; fam++)
                {
                    var cross = fam == 0 ? crossA : crossB; var off = fam == 0 ? tA : tB;
                    V2 along = fam == 0 ? dA : dB, perp = fam == 0 ? dB : dA;
                    for (int k = 0; k < off.Count; k++)
                    {
                        var list = cross[k];
                        if (list.Count < 2) continue;
                        list.Sort((p, q) => p.Key.CompareTo(q.Key));
                        double u0 = list[0].Key - rng.Range(40, 75), u1 = list[list.Count - 1].Key + rng.Range(40, 75);
                        V2 pa = s.C + perp * off[k] + along * u0, pb = s.C + perp * off[k] + along * u1;
                        var inner = new List<Cut>();
                        foreach (var kv in list)
                        {
                            int nid = fam == 0 ? NodeFor(k, kv.Value) : NodeFor(kv.Value, k);
                            inner.Add(new Cut { S = kv.Key - u0, Node = nid });
                        }
                        var road = AddRoad(cls, "city-street", Line(pa, pb), -1, -1, inner);
                        s.Streets.Add(road);
                    }
                }
            }
            else
            {
                double th = rng.Range(0, Math.PI);
                V2 d = V2.FromHeading(th), nrm = d.Left;
                double lm = rng.Range(320, 520);
                V2 ma = s.C - d * (lm / 2), mb = s.C + d * (lm / 2);
                int k = 1 + rng.Int(3);
                var stations = new List<double>();
                double slot = (lm * 0.6) / k;
                for (int i = 0; i < k; i++) stations.Add(lm * 0.2 + slot * (i + 0.5) + rng.Range(-slot * 0.2, slot * 0.2));
                var mainInner = new List<Cut>();
                var crossings = new List<KeyValuePair<int, Road>>();
                var side = new List<Tuple<double, int, double, bool>>();
                foreach (double st in stations)
                {
                    int nid = NewNode(ma + d * st);
                    mainInner.Add(new Cut { S = st, Node = nid });
                    double h = rng.Range(90, 150);
                    bool full = rng.Chance(0.5);
                    int sg = rng.Chance(0.5) ? 1 : -1;
                    V2 c0 = ma + d * st;
                    Centreline cl = full ? Line(c0 - nrm * h, c0 + nrm * h) : Line(c0, c0 + nrm * (h * sg));
                    var inner = new List<Cut>();
                    if (full) inner.Add(new Cut { S = h, Node = nid });
                    var cross = AddRoad(cls, "village-street", cl, full ? -1 : nid, -1, inner);
                    s.Streets.Add(cross);
                }
                var main = AddRoad(cls, "village-street", Line(ma, mb), -1, -1, mainInner);
                s.Streets.Add(main);
            }
            Log("streets " + s.Name + ": " + s.Streets.Count + " roads");
        }

        static List<double> Offsets(Rng rng, double a, double r)
        {
            var l = new List<double>();
            double t = -r + rng.Range(0, a);
            while (t < r) { l.Add(t); t += a * rng.Range(0.85, 1.2); }
            return l;
        }

        // ---------------------------------------------------------------- crossings and routing

        List<Crossing> FindCrossings(Centreline c)
        {
            var list = new List<Crossing>();
            var hits = new List<int>();
            for (int i = 0; i < c.P.Length - 1; i++)
            {
                _idx.Query(c.P[i], c.P[i + 1], hits);
                foreach (int h in hits)
                {
                    double t, u;
                    if (!Geo.SegCross(c.P[i], c.P[i + 1], _idx.A[h], _idx.B[h], out t, out u, true)) continue;
                    int own = _idx.Owner[h];
                    var r = _roads[own >> Shift]; int li = own & ((1 << Shift) - 1);
                    double sNew = c.S[i] + t * (c.S[i + 1] - c.S[i]);
                    if (sNew < 1.5 || sNew > c.Length - 1.5) continue;
                    double sR = r.C.S[li] + u * (r.C.S[li + 1] - r.C.S[li]);
                    double ang = Math.Abs(V2.AngDiff((c.P[i + 1] - c.P[i]).Heading, (_idx.B[h] - _idx.A[h]).Heading)) * 180 / Math.PI;
                    list.Add(new Crossing { SNew = sNew, SR = sR, Angle = Math.Min(ang, 180 - ang), R = r, P = c.P[i] + (c.P[i + 1] - c.P[i]) * t });
                }
            }
            list.Sort((p, q) => p.SNew.CompareTo(q.SNew));
            var outl = new List<Crossing>();
            foreach (var x in list)
                if (outl.Count == 0 || outl[outl.Count - 1].R != x.R || Math.Abs(outl[outl.Count - 1].SNew - x.SNew) > 3) outl.Add(x);
            return outl;
        }

        /// <summary>Accepts or rejects the crossings of a candidate road. On success lists the X junctions to create and the motorway bridge stations.</summary>
        bool Evaluate(Centreline c, string cls, bool allowZone, out List<Crossing> junctions, out List<double> bridges)
        {
            junctions = new List<Crossing>(); bridges = new List<double>();
            if (!InsideWorld(c, 60) || Selfcross(c)) return false;
            double fl = Floor(cls);
            foreach (var x in FindCrossings(c))
            {
                if (x.R.NoCross) return false;
                if (x.R.Class == RoadClass.Motorway)
                {
                    if (x.Angle < 30) return false;
                    if (x.SR < 300 || x.SR > x.R.C.Length - 300) return false;
                    if (!allowZone && x.SR >= x.R.ZoneA && x.SR <= x.R.ZoneB) return false;
                    bridges.Add(x.SR);
                    continue;
                }
                if (x.Angle < _rules.LegAngleMinDeg) return false;
                if (x.SNew < fl || x.SNew > c.Length - fl) return false;
                if (!CutClear(x.R, x.SR, Floor(x.R.Class))) return false;
                foreach (var j in junctions)
                {
                    if (Math.Abs(j.SNew - x.SNew) < fl) return false;
                    if (j.R == x.R && Math.Abs(j.SR - x.SR) < Floor(x.R.Class)) return false;
                }
                junctions.Add(x);
            }
            return true;
        }

        List<Attach> Candidates(Settlement s, V2 toward, int max)
        {
            var list = new List<Attach>();
            double fl = Floor(RoadClass.Local) * 1.5;
            foreach (var r in s.Streets)
            {
                for (int endSel = 0; endSel < 2; endSel++)
                {
                    int node = endSel == 0 ? r.StartNode : r.EndNode;
                    if (_usedEnds.Contains(node)) continue;
                    double st = endSel == 0 ? 0 : r.C.Length;
                    V2 q = r.C.At(st);
                    V2 n = endSel == 0 ? r.C.Tangent(0) * -1 : r.C.Tangent(st);
                    if (!DegreeOne(node)) continue;
                    if (V2.Dot((toward - q).Unit, n) > 0.3) list.Add(new Attach { R = r, S = st, IsEnd = true, Q = q, N = n, Node = node, Score = V2.Dist(q, toward) - 150 });
                }
                for (double st = fl; st <= r.C.Length - fl; st += 8)
                {
                    V2 q = r.C.At(st), t = r.C.Tangent(st);
                    for (int sd = -1; sd <= 1; sd += 2)
                    {
                        V2 n = t.Left * sd;
                        if (V2.Dot((toward - q).Unit, n) > 0.35 && CutClear(r, st, fl)) list.Add(new Attach { R = r, S = st, Q = q, N = n, Score = V2.Dist(q, toward) });
                    }
                }
            }
            list.Sort((p, q) => p.Score.CompareTo(q.Score));
            var pick = new List<Attach>();
            foreach (var a in list)
            {
                bool dup = false;
                foreach (var b in pick) if (V2.Dist(a.Q, b.Q) < 45) { dup = true; break; }
                if (!dup) pick.Add(a);
                if (pick.Count >= max) break;
            }
            return pick;
        }

        bool DegreeOne(int node)
        {
            int d = 0;
            foreach (var r in _roads) foreach (var c in r.Cuts) if (c.Node == node) d++;
            return d == 1;
        }

        void Commit(string cls, string tag, Centreline c, Attach a, Attach b, List<Crossing> junctions, List<double> bridges, bool free2 = false)
        {
            var inner = new List<Cut>();
            foreach (var x in junctions)
            {
                var n = _g.AddNode(x.P, 0, NodeKind.Junction);
                x.R.Cuts.Add(new Cut { S = x.SR, Node = n.Id });
                inner.Add(new Cut { S = x.SNew, Node = n.Id });
            }
            int sn = a == null ? -1 : (a.IsEnd ? a.Node : NodeOn(a.R, a.S));
            int en = b == null ? -1 : (b.IsEnd ? b.Node : NodeOn(b.R, b.S));
            if (a != null && a.IsEnd) _usedEnds.Add(a.Node);
            if (b != null && b.IsEnd) _usedEnds.Add(b.Node);
            AddRoad(cls, tag, c, sn, en, inner);
            _mxCross.AddRange(bridges);
        }

        bool TryRoute(string cls, Settlement a, Settlement b, int attempt, string tag)
        {
            var ca = Candidates(a, b.C, 10); var cb = Candidates(b, a.C, 10);
            if (ca.Count == 0 || cb.Count == 0) return false;
            var A = ca[attempt % ca.Count]; var B = cb[(attempt / ca.Count) % cb.Count];
            double stub = Math.Min(300, Math.Max(60, 2.5 * _rules.Of(cls).MinRadiusM));
            V2 s1 = A.Q + A.N * stub, t2 = B.Q + B.N * stub;
            if (V2.Dist(s1, t2) < 3 * stub) return false;
            var rng = Stage("route/" + tag + "/" + attempt);
            var walk = Walk(rng, cls, s1, A.N.Heading, t2);
            var pis = new List<V2> { A.Q }; pis.AddRange(walk); pis.Add(B.Q);
            var fx = new bool[pis.Count];
            fx[1] = true; fx[pis.Count - 2] = true;
            var cr = _rules.Of(cls);
            Centreline cl; string err;
            if (!AlignmentBuilder.Build(pis.ToArray(), fx, cls, _rules, () => cr.CurveRadius.Present ? cr.CurveRadius.Sample(rng) : cr.MinRadiusM * 2, out cl, out err)) return false;
            List<Crossing> js; List<double> bs;
            if (!Evaluate(cl, cls, false, out js, out bs)) return false;
            Commit(cls, tag, cl, A, B, js, bs);
            return true;
        }

        void Connect(string cls, Settlement a, Settlement b, string tag)
        {
            for (int attempt = 0; attempt < 160; attempt++)
                if (TryRoute(cls, a, b, attempt, tag)) { Log(tag + ": connected after " + (attempt + 1) + " attempt(s)"); return; }
            Log("WARNING: " + tag + " could not be routed in 160 attempts");
            _res.Unconnected++;
        }

        // ---------------------------------------------------------------- stage 4: interchange

        void BuildInterchange()
        {
            string cls = RoadClass.Primary;
            var city = _set[0];
            V2 u = _motorway.C.Tangent(_sP), vNear = _vNear;
            // keep the spine exactly perpendicular to the motorway
            vNear = (V2.Dot(u.Left, vNear) >= 0 ? u.Left : u.Left * -1);
            double eMax = RampEAfter;
            V2 w0b = _pInter + vNear * (eMax + 350), f = _pInter - vNear * (eMax + 250);
            double stub = Math.Min(300, Math.Max(60, 2.5 * _rules.Of(cls).MinRadiusM));
            var why = new Dictionary<string, int>();
            Action<string> Why = k => { int c; why.TryGetValue(k, out c); why[k] = c + 1; };
            for (int attempt = 0; attempt < 160; attempt++)
            {
                var ca = Candidates(city, _pInter, 10);
                if (ca.Count == 0) { Why("no-candidates"); break; }
                var A = ca[attempt % ca.Count];
                V2 s1 = A.Q + A.N * stub;
                if (V2.Dist(s1, w0b) < 2.5 * stub) { Why("too-close"); continue; }
                var rng = Stage("spine/" + attempt);
                var walk = Walk(rng, cls, s1, A.N.Heading, w0b);
                var pis = new List<V2> { A.Q }; pis.AddRange(walk); pis.Add(f);
                var fx = new bool[pis.Count];
                fx[1] = true; fx[pis.Count - 2] = true;
                var cr = _rules.Of(cls);
                Centreline cl; string err;
                if (!AlignmentBuilder.Build(pis.ToArray(), fx, cls, _rules, () => cr.CurveRadius.Present ? cr.CurveRadius.Sample(rng) : cr.MinRadiusM * 2, out cl, out err)) { Why("build:" + err); continue; }
                List<Crossing> js; List<double> bs;
                if (!Evaluate(cl, cls, true, out js, out bs)) { Why("evaluate"); continue; }
                // the only motorway crossing must be the one at the interchange
                if (bs.Count != 1 || Math.Abs(bs[0] - _sP) > 10) { Why("motorway-crossings:" + bs.Count); continue; }
                Commit(cls, "interchange-spine", cl, A, null, js, bs);
                var spine = _roads[_roads.Count - 1];
                spine.ZoneA = 0; spine.ZoneB = 0;
                MakeRamps(spine, u);
                Log("interchange: spine attempt " + attempt + ", length " + cl.Length.ToString("0", CultureInfo.InvariantCulture) + " m");
                return;
            }
            throw new InvalidOperationException("interchange: no valid spine in 160 attempts: " + string.Join("; ", why.Select(kv => kv.Key + " x" + kv.Value)));
        }

        void MakeRamps(Road spine, V2 u)
        {
            // station of P on the spine
            double best = double.MaxValue, sSp = 0;
            for (int i = 0; i < spine.C.P.Length; i++)
            {
                double d = V2.Dist(spine.C.P[i], _pInter);
                if (d < best) { best = d; sSp = spine.C.S[i]; }
            }
            spine.ZoneA = sSp - 250; spine.ZoneB = spine.C.Length; // roads may not cross the interchange part of the spine
            int ramp = 0;
            foreach (int su in new[] { -1, 1 })
            {
                double sGore = _sP + su * GoreD;
                int gore = NodeOn(_motorway, sGore);
                _g.Nodes[gore].InterchangeKind = "diamond";
                V2 g = _motorway.C.At(sGore);
                foreach (int sv in new[] { -1, 1 })   // -1 toward the city (spine station decreases), +1 away
                {
                    double e = su < 0 ? RampEBefore : RampEAfter;
                    double sR = sSp + sv * e;
                    V2 q = spine.C.At(sR);
                    V2 uq = u * (1.0 / 1.0);
                    V2 b = q + uq * (su * RampLead);
                    var cr = _rules.Of(RoadClass.Link);
                    int idx = ramp++;
                    var rr = Stage("ramp/" + idx);
                    Centreline cl; string err;
                    if (!AlignmentBuilder.Build(new[] { g, b, q }, new[] { false, true, false }, RoadClass.Link, _rules, () => cr.CurveRadius.Present ? cr.CurveRadius.Sample(rr) : 120, out cl, out err))
                        throw new InvalidOperationException("interchange ramp " + idx + ": " + err);
                    int rn = NodeOn(spine, sR);
                    var road = AddRoad(RoadClass.Link, "interchange-ramp", cl, gore, rn, null);
                    road.NoCross = true;
                }
            }
        }

        // ---------------------------------------------------------------- stages 5/6: primary and secondary

        void ConnectPrimary()
        {
            int nv = _set.Count - 1;
            if (nv < 1) return;
            int k = Math.Max(1, nv - Math.Max(1, nv / 4));
            var city = _set[0];
            var prim = new List<Settlement> { city };
            var vil = _set.Skip(1).OrderBy(s => V2.Dist(s.C, city.C)).ToList();
            for (int i = 0; i < k; i++) prim.Add(vil[i]);
            // Prim's MST over the primary set
            var inTree = new List<int> { 0 };
            var pairs = new List<Tuple<int, int>>();
            while (inTree.Count < prim.Count)
            {
                double best = double.MaxValue; int bi = -1, bj = -1;
                foreach (int i in inTree)
                    for (int j = 0; j < prim.Count; j++)
                        if (!inTree.Contains(j))
                        {
                            double d = V2.Dist(prim[i].C, prim[j].C);
                            if (d < best) { best = d; bi = i; bj = j; }
                        }
                inTree.Add(bj); pairs.Add(Tuple.Create(bi, bj));
            }
            foreach (var p in pairs) Connect(RoadClass.Primary, prim[p.Item1], prim[p.Item2], "primary-" + prim[p.Item1].Name + "-" + prim[p.Item2].Name);
            // loop edges: shortest non-tree pairs
            var extra = new List<Tuple<double, int, int>>();
            for (int i = 0; i < prim.Count; i++)
                for (int j = i + 1; j < prim.Count; j++)
                    if (!pairs.Any(p => (p.Item1 == i && p.Item2 == j) || (p.Item1 == j && p.Item2 == i)))
                        extra.Add(Tuple.Create(V2.Dist(prim[i].C, prim[j].C), i, j));
            extra.Sort((p, q) => p.Item1.CompareTo(q.Item1));
            int loops = Math.Min(extra.Count, 1 + Stage("loops").Int(2));
            for (int i = 0; i < loops; i++)
                Connect(RoadClass.Primary, prim[extra[i].Item2], prim[extra[i].Item3], "primary-loop-" + prim[extra[i].Item2].Name + "-" + prim[extra[i].Item3].Name);
            _primarySet = prim;
        }

        List<Settlement> _primarySet;

        void ConnectSecondary()
        {
            var done = new List<Settlement>(_primarySet ?? new List<Settlement> { _set[0] });
            var rest = _set.Where(s => !done.Contains(s)).OrderBy(s => V2.Dist(s.C, _set[0].C)).ToList();
            foreach (var v in rest)
            {
                var order = done.OrderBy(s => V2.Dist(s.C, v.C)).ToList();
                bool ok = false;
                foreach (var target in order)
                {
                    int before = _res.Unconnected;
                    for (int attempt = 0; attempt < 100 && !ok; attempt++) ok = TryRoute(RoadClass.Secondary, v, target, attempt, "secondary-" + v.Name + "-" + target.Name);
                    if (ok) { Log("secondary-" + v.Name + "-" + target.Name + ": connected"); break; }
                }
                if (!ok) { Log("WARNING: secondary road to " + v.Name + " could not be routed"); _res.Unconnected++; }
                done.Add(v);
            }
        }

        // ---------------------------------------------------------------- stage 7: assembly

        double MotorwayY(double s)
        {
            double y = 0;
            foreach (var b in _bridges)
            {
                double d = s < b.Key ? b.Key - s : (s > b.Value ? s - b.Value : 0);
                double f = d >= RampLen ? 0 : (1 - d / RampLen);
                f = f * f * (3 - 2 * f);
                y = Math.Max(y, DeckHeight * f);
            }
            return y;
        }

        bool InBridge(double s0, double s1)
        {
            double m = 0.5 * (s0 + s1);
            foreach (var b in _bridges) if (m > b.Key && m < b.Value) return true;
            return false;
        }

        void PlanBridges()
        {
            var rng = Stage("bridges");
            var cr = _rules.Of(RoadClass.Motorway);
            var spans = new List<KeyValuePair<double, double>>();
            foreach (double s in _mxCross.Distinct().OrderBy(x => x))
            {
                double len = Math.Max(80.0, Math.Min(160.0, cr.BridgeLength.Present ? cr.BridgeLength.Sample(rng) : 80.0));
                spans.Add(new KeyValuePair<double, double>(s - len / 2, s + len / 2));
            }
            var merged = new List<KeyValuePair<double, double>>();
            foreach (var sp in spans)
            {
                if (merged.Count > 0 && sp.Key - merged[merged.Count - 1].Value < 2 * RampLen + 40)
                    merged[merged.Count - 1] = new KeyValuePair<double, double>(merged[merged.Count - 1].Key, sp.Value);
                else merged.Add(sp);
            }
            _bridges = merged;
            foreach (var b in _bridges)
            {
                NodeOn(_motorway, b.Key); NodeOn(_motorway, b.Value);
            }
        }

        void Assemble()
        {
            PlanBridges();
            var motorNodes = new HashSet<int>();
            var portalNodes = new HashSet<int>();
            foreach (var b in _bridges) { portalNodes.Add(NodeOn(_motorway, b.Key)); portalNodes.Add(NodeOn(_motorway, b.Value)); }
            foreach (var r in _roads)
            {
                r.Cuts.Sort((p, q) => p.S.CompareTo(q.S));
                for (int i = 0; i + 1 < r.Cuts.Count; i++)
                {
                    var a = r.Cuts[i]; var b = r.Cuts[i + 1];
                    if (b.S - a.S < 1.0) throw new InvalidOperationException("road " + r.Tag + ": cuts closer than 1 m at station " + a.S);
                    bool motor = r == _motorway;
                    int n = Math.Max(1, (int)Math.Round((b.S - a.S) / _rules.StepM));
                    var pts = new V2[n + 1]; var h = new double[n + 1]; var k = new double[n + 1];
                    for (int j = 0; j <= n; j++)
                    {
                        double s = a.S + (b.S - a.S) * j / n;
                        pts[j] = r.C.At(s); k[j] = r.C.KAt(s); h[j] = motor ? MotorwayY(s) : 0;
                    }
                    // exact node positions
                    pts[0] = _g.Nodes[a.Node].P; pts[n] = _g.Nodes[b.Node].P;
                    bool bridge = motor && InBridge(a.S, b.S);
                    var e = _g.AddEdge(a.Node, b.Node, r.Class, pts, h, k, bridge ? 1 : 0, bridge ? "bridge" : "ground");
                    if (bridge)
                    {
                        _g.Spans.Add(new GSpan
                        {
                            Id = _g.Spans.Count,
                            Kind = "bridge",
                            Class = r.Class,
                            StartNode = a.Node,
                            EndNode = b.Node,
                            LengthM = e.LengthM,
                            ClearanceM = DeckHeight,
                            Layer = 1,
                        });
                        _g.Spans[_g.Spans.Count - 1].Edges.Add(e.Id);
                    }
                    if (motor)
                    {
                        _g.Nodes[a.Node].Y = MotorwayY(a.S); _g.Nodes[b.Node].Y = MotorwayY(b.S);
                    }
                }
            }
            foreach (int n in portalNodes) _g.Nodes[n].Layer = 1;
            // node kinds from degree, spans and flags
            var deg = _g.Degrees();
            var inc = _g.Incident();
            foreach (var n in _g.Nodes)
            {
                int d = deg[n.Id];
                if (d == 1) n.Kind = NodeKind.End;
                else if (d >= 3) n.Kind = n.InterchangeKind != null ? NodeKind.Interchange : NodeKind.Junction;
                else
                {
                    var e0 = _g.Edges[inc[n.Id][0]]; var e1 = _g.Edges[inc[n.Id][1]];
                    n.Kind = e0.Span != e1.Span ? NodeKind.Portal : NodeKind.Joint;
                }
            }
            Log("graph: " + _g.Nodes.Count + " nodes, " + _g.Edges.Count + " edges, " + _g.Spans.Count + " bridge spans");
        }
    }
}
