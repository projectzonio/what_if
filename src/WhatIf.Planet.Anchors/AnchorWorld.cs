using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using Generator = NightRacer.WorldGen.Generator;
using WorldRules = NightRacer.WorldGen.WorldRules;
using WorldSpec = NightRacer.WorldGen.WorldSpec;
using TerrainSpec = NightRacer.WorldGen.TerrainSpec;
using TerrainModel = NightRacer.WorldGen.TerrainModel;

namespace WhatIf.Planet.Anchors
{
    /// <summary>A routed corridor with its lazily profiled segments (thread safe: segments are pure functions, a race computes one twice).</summary>
    public sealed class RoutedLink
    {
        public readonly Corridor C; public readonly double HalfWidthM; readonly Segment[] segs; readonly object gate = new object();
        public readonly double MinX, MaxX, MinZ, MaxZ;   // chart bounding box of the centreline
        public readonly AnchorWorld World;
        /// <summary>RG-187: slot of the viewer (the WorldGenMap of this corridor as a road graph); the library never reads it.</summary>
        public object ViewCache;
        public RoutedLink(Corridor c, AnchorWorld world = null)
        {
            C = c; World = world; HalfWidthM = 0.5 * NightRacer.WorldGen.RoadClass.Width(c.Link.RoadClass);
            segs = new Segment[c.Joints.Length - 1];
            MinX = MinZ = double.MaxValue; MaxX = MaxZ = double.MinValue;
            for (int i = 0; i < c.X.Length; i++) { MinX = Math.Min(MinX, c.X[i]); MaxX = Math.Max(MaxX, c.X[i]); MinZ = Math.Min(MinZ, c.Z[i]); MaxZ = Math.Max(MaxZ, c.Z[i]); }
        }
        public Segment Seg(int k)
        {
            var s = segs[k]; if (s != null) return s;
            s = World != null && !C.Legacy ? World.ProfileSegment(this, k) : CorridorBuilder.Profile(C, k);
            lock (gate) { if (segs[k] == null) segs[k] = s; return segs[k]; }
        }
        public int SegmentCount => segs.Length;
        /// <summary>Segment index that owns the station interval [i, i+1].</summary>
        public int SegOf(int i) { int k = 0; while (k + 1 < segs.Length && C.Joints[k + 1] <= i) k++; return k; }
        /// <summary>Slowest profiled segment so far (s) and its stall flag (diagnostics of the cold first touch).</summary>
        public double MaxSegmentSeconds { get { double m = 0; lock (gate) foreach (var s in segs) if (s != null) m = Math.Max(m, s.Seconds); return m; } }
        public Segment SlowestSegment { get { Segment m = null; lock (gate) foreach (var s in segs) if (s != null && (m == null || s.Seconds > m.Seconds)) m = s; return m; } }
        public int ProfiledSegments { get { int n = 0; lock (gate) foreach (var s in segs) if (s != null) n++; return n; } }
    }

    /// <summary>
    /// RG-184: the ground streets of a settlement world in compact form (what AnchorSector reads besides the terrain model): per segment of every ground edge
    /// ax, az, bx, bz, ya, yb, half width (floats, settlement chart metres). The graph and its samples are dropped after the build.
    /// </summary>
    public sealed class StreetSet
    {
        public const int Stride = 7;
        public readonly float[] D; public int Count => D.Length / Stride;
        public StreetSet(NightRacer.WorldGen.RoadGraph g)
        {
            int n = 0; foreach (var e in g.Edges) if (e.Span == "ground" && e.Pts != null) n += Math.Max(0, e.Pts.Length - 1);
            D = new float[n * Stride]; int o = 0;
            foreach (var e in g.Edges)
            {
                if (e.Span != "ground" || e.Pts == null) continue;
                float hw = (float)(0.5 * e.WidthM);
                for (int k = 0; k + 1 < e.Pts.Length; k++)
                {
                    D[o++] = (float)e.Pts[k].X; D[o++] = (float)e.Pts[k].Z; D[o++] = (float)e.Pts[k + 1].X; D[o++] = (float)e.Pts[k + 1].Z;
                    D[o++] = (float)e.H[k]; D[o++] = (float)e.H[k + 1]; D[o++] = hw;
                }
            }
        }
    }

    /// <summary>The WorldGen world of one settlement (Motorway = false, one centre), generated in the gnomonic chart at the settlement centre. TerrainModel is serialised by a lock.
    /// RG-184: keeps only what AnchorSector reads (terrain model, StreetSet, entrances); Gen (graph, samples, log) only with keepGraph (experiments, tests).</summary>
    public sealed class SettlementWorld
    {
        public readonly Settlement S; public readonly Chart Chart; public readonly double ReachM;
        public NightRacer.WorldGen.GenResult Gen; public double Seconds; public string Failed;
        public TerrainModel Terrain; public StreetSet Streets; public int GraphNodes; public double StreetKm;
        /// <summary>RG-187 (keepRoads): the road graph + spec of the settlement world, for a viewer that builds the WorldGen road meshes (ribbon, junction patches, bridges, tunnels) from it. Null by default.</summary>
        public NightRacer.WorldGen.RoadGraph Roads; public NightRacer.WorldGen.WorldSpec Spec; public object ViewCache;
        public bool Ok => Terrain != null;
        public readonly object Gate = new object();
        public double EntranceSeconds; public int EntranceCount;
        public List<NightRacer.WorldGen.Entrance> Ents = new List<NightRacer.WorldGen.Entrance>();
        /// <param name="before">the RG-181 world (village street budget for every class, no entrances) for the before columns of the RG-182 measurement</param>
        /// <param name="keepGraph">keep the full GenResult (graph, samples, log) after the build; the sectors do not need it</param>
        public SettlementWorld(AnchorWorld w, Settlement s, bool before = false, bool keepGraph = false, bool keepRoads = false)
        {
            S = s; Chart = new Chart(s.Dir); ReachM = s.RadiusM + AnchorParams.BlendM; ulong seed = w.Seed;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ents = before ? new List<NightRacer.WorldGen.Entrance>() : w.EntrancesOf(s, Chart); Ents = ents; EntranceSeconds = sw.Elapsed.TotalSeconds; EntranceCount = ents.Count; sw.Restart();
            var spec = new WorldSpec { Seed = (long)SplitMix64.Mix(seed ^ s.Id), VcStallOuter = 300, Motorway = false, Villages = 0, CentreIsCity = before ? (bool?)null : s.Class != SettlementClass.Village, Entrances = ents };
            spec.Terrain = new TerrainSpec { ReliefM = 60, BaseWavelengthM = 1400, Octaves = 5 };
            spec.SizeKm = Math.Ceiling(2 * (s.RadiusM + AnchorParams.BlendM + 300) / 100.0) / 10.0;
            spec.City = new NightRacer.WorldGen.V2(0, 0); spec.CityRadiusM = s.RadiusM;
            try
            {
                Gen = Generator.Run(spec, w.Rules, (x, z) => AnchorWorld.ThreadSurface(seed, w.Profile).Height(Chart.ToDir(x, z)), (x, z) => { var k = AnchorWorld.ThreadSurface(seed, w.Profile).Kind(Chart.ToDir(x, z)); return k == SurfaceKind.Ocean || k == SurfaceKind.Sea || k == SurfaceKind.Lake; });
            }
            catch (InvalidOperationException e) { Failed = e.Message; }
            if (Gen != null)
            {
                Terrain = Gen.Terrain; Streets = new StreetSet(Gen.Graph); GraphNodes = Gen.Graph.Nodes.Count;
                foreach (var e in Gen.Graph.Edges) StreetKm += e.LengthM / 1000;
                if (keepRoads) { Roads = Gen.Graph; Spec = spec; }
                if (!keepGraph) Gen = null;
            }
            Seconds = sw.Elapsed.TotalSeconds;
        }
    }

    /// <summary>
    /// RG-178 variant B content source: every level-15 sector is a pure function of (seed, vertex directions): the ground (surface + global detail) with the settlement
    /// WorldGen terrain blended in inside radius + BlendM and the corridor carve (WorldGen rule: road height inside half width + 1.5 m, then cut / fill 1 : 1.5)
    /// of the nearest corridor. No region, no border taper. Thread safe: shared caches are concurrent; field, builder and surface are per thread.
    /// </summary>
    public sealed class AnchorWorld
    {
        public readonly ulong Seed;
        public readonly PlanetTerrainProfile Profile;
        public readonly WorldRules Rules;
        public AnchorWorld(ulong seed) : this(seed, PlanetTerrainProfile.V1) { }
        public AnchorWorld(ulong seed, PlanetTerrainProfile profile)
        {
            Seed = seed;
            Profile = profile;
            Rules = profile == PlanetTerrainProfile.V2 ? LoadV2Rules() : WorldRules.Synthetic();
        }

        static readonly object v2RulesGate = new object();
        static WorldRules cachedV2Rules;
        static WorldRules LoadV2Rules()
        {
            lock (v2RulesGate)
            {
                if (cachedV2Rules != null) return cachedV2Rules;
                try
                {
                    string[] starts = { Environment.CurrentDirectory, AppContext.BaseDirectory };
                    for (int s = 0; s < starts.Length; s++)
                    {
                        string dir = starts[s];
                        for (int k = 0; k < 8 && !string.IsNullOrEmpty(dir); k++)
                        {
                            string cand = System.IO.Path.Combine(dir, "artifacts", "worldgen", "world-rules-global-v2.json");
                            if (System.IO.File.Exists(cand))
                            {
                                byte[] bytes = System.IO.File.ReadAllBytes(cand);
                                string sha;
                                using (var hasher = System.Security.Cryptography.SHA256.Create())
                                {
                                    byte[] h = hasher.ComputeHash(bytes);
                                    sha = BitConverter.ToString(h).Replace("-", "").ToLowerInvariant();
                                }
                                cachedV2Rules = WorldRules.FromJson(System.Text.Encoding.UTF8.GetString(bytes), sha);
                                return cachedV2Rules;
                            }
                            dir = System.IO.Path.GetDirectoryName(dir);
                        }
                    }
                }
                catch { }
                cachedV2Rules = WorldRules.Synthetic();
                return cachedV2Rules;
            }
        }

        [ThreadStatic] static PlanetSurface tsSurf; [ThreadStatic] static PlanetTerrainProfile tsProfile; [ThreadStatic] static SettlementField tsField; [ThreadStatic] static CorridorBuilder tsBuilder;
        public static PlanetSurface ThreadSurface(ulong seed, PlanetTerrainProfile profile = PlanetTerrainProfile.V1)
        {
            var s = tsSurf;
            if (s == null || s.Seed != seed || tsProfile != profile)
            {
                tsSurf = s = new PlanetSurface(seed, profile);
                tsProfile = profile;
                tsField = null;
                tsBuilder = null;
            }
            return s;
        }
        public SettlementField Field { get { var s = ThreadSurface(Seed, Profile); return tsField ?? (tsField = new SettlementField(Seed, s)); } }
        public CorridorBuilder Builder { get { var s = ThreadSurface(Seed, Profile); return tsBuilder ?? (tsBuilder = new CorridorBuilder(s)); } }

        readonly ConcurrentDictionary<RegionId, Link[]> regionLinks = new ConcurrentDictionary<RegionId, Link[]>();
        readonly ConcurrentDictionary<ulong, RoutedLink> routed = new ConcurrentDictionary<ulong, RoutedLink>();   // null value = unroutable
        readonly ConcurrentDictionary<ulong, SettlementWorld> worlds = new ConcurrentDictionary<ulong, SettlementWorld>();
        readonly ConcurrentDictionary<RegionId, Settlement[]> regionSettlements = new ConcurrentDictionary<RegionId, Settlement[]>();
        public int RoutedCount => routed.Count; public int WorldCount => worlds.Count;
        public IEnumerable<RoutedLink> RoutedLinks => routed.Values.Where(r => r != null);
        public IEnumerable<SettlementWorld> Worlds => worlds.Values;

        /// <summary>Candidate links whose routing domain comes within reachM of the region (level 10): superset of every link that can touch a sector of the region.</summary>
        public Link[] LinksNear(RegionId region)
        {
            return regionLinks.GetOrAdd(region, r =>
            {
                var f = Field; var ctr = CubeSphere.RegionCentre(r); double rad = 0;
                for (int cu = 0; cu < 2; cu++) for (int cv = 0; cv < 2; cv++) rad = Math.Max(rad, SettlementField.Gc(ctr, CubeSphere.RegionCorner(r, cu, cv)));
                rad += AnchorParams.ReachM + 50;
                var links = new SortedDictionary<ulong, Link>(); var cb = Builder;
                for (int k = 0; k < 3; k++)
                {
                    double rk = AnchorParams.LayerRadius[k], dk = Math.Sqrt((rk + CorridorBuilder.MarginM) * (rk + CorridorBuilder.MarginM) + Math.Pow(Math.Max(CorridorBuilder.MinHalfWidthM, CorridorBuilder.HalfWidthShare * rk), 2)) + rad;
                    foreach (var s in f.Within(ctr, dk, k)) foreach (var l in f.LinksOf(s)) links[l.Key] = l;
                }
                var res = new List<Link>();
                foreach (var l in links.Values)
                {
                    var shell = cb.Domain(l); shell.Chart.ToLocal(ctr, out double px, out double pz);
                    if (shell.DomainDist(px, pz) <= rad) res.Add(l);
                }
                return res.ToArray();
            });
        }

        public static bool HigherPriority(Link a, Link b) => a.Layer < b.Layer || (a.Layer == b.Layer && a.Key < b.Key);

        public RoutedLink Route(Link l)
        {
            if (routed.TryGetValue(l.Key, out var r)) return r;
            var c = Builder.Route(l);
            if (c.Routed && !Builder.Legacy) TrimSharedEntranceCrossings(c, l);
            r = c.Routed ? new RoutedLink(c, this) : null;
            return routed.GetOrAdd(l.Key, r);
        }

        static NightRacer.WorldGen.V2[] MakeQuad(double x0, double z0, double x1, double z1, double hw)
        {
            double dx = x1 - x0, dz = z1 - z0, len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-4) return null;
            double nx = -dz / len * hw, nz = dx / len * hw;
            return new[]
            {
                new NightRacer.WorldGen.V2(x0 - nx, z0 - nz),
                new NightRacer.WorldGen.V2(x1 - nx, z1 - nz),
                new NightRacer.WorldGen.V2(x1 + nx, z1 + nz),
                new NightRacer.WorldGen.V2(x0 + nx, z0 + nz)
            };
        }

        static double PointSegDist(double px, double pz, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            double t = l2 > 1e-9 ? Math.Max(0.0, Math.Min(1.0, ((px - ax) * dx + (pz - az) * dz) / l2)) : 0.0;
            double ex = ax + dx * t - px, ez = az + dz * t - pz;
            return Math.Sqrt(ex * ex + ez * ez);
        }

        /// <summary>RG-206: when two corridors sharing an endpoint settlement S cross within 180 m outside S's radius (too close to the pinned entrance for an overpass bridge),
        /// advances the lower-priority corridor's entrance trim past the crossing (still within S's settlement world reach) so the two corridors enter S without crossing outside.</summary>
        void TrimSharedEntranceCrossings(Corridor c, Link l)
        {
            int ns = c.X.Length; if (ns < 30) return;
            double hwA = 0.5 * NightRacer.WorldGen.RoadClass.Width(l.RoadClass) + NightRacer.WorldGen.Validators.ShoulderM;
            int addStart = 0, addEnd = 0;
            for (int end = 0; end < 2; end++)
            {
                Settlement s = end == 0 ? l.A : l.B, otherEnd = end == 0 ? l.B : l.A;
                c.Chart.ToLocal(s.Dir, out double sx, out double sz);
                c.Chart.ToLocal(otherEnd.Dir, out double ox, out double oz);
                double ux = ox - sx, uz = oz - sz, ul = Math.Sqrt(ux * ux + uz * uz);
                if (ul > 0) { ux /= ul; uz /= ul; }
                foreach (var inc in Field.LinksOf(s))
                {
                    if (!HigherPriority(inc, l)) continue;
                    Settlement incOther = inc.A.Id == s.Id ? inc.B : inc.A;
                    c.Chart.ToLocal(incOther.Dir, out double ix, out double iz);
                    double vx = ix - sx, vz = iz - sz, vl = Math.Sqrt(vx * vx + vz * vz);
                    if (vl > 0) { vx /= vl; vz /= vl; }
                    if (ux * vx + uz * vz < 0.25) continue;
                    var major = Route(inc); if (major == null) continue;
                    var mc = major.C; int mns = mc.X.Length;
                    bool majAtA = inc.A.Id == s.Id;
                    int mCheck = Math.Min(25, mns - 1);
                    var mx = new double[mCheck + 1]; var mz = new double[mCheck + 1];
                    for (int q = 0; q <= mCheck; q++)
                    {
                        int mi = majAtA ? q : (mns - 1 - mCheck + q);
                        c.Chart.ToLocal(mc.Chart.ToDir(mc.X[mi], mc.Z[mi]), out mx[q], out mz[q]);
                    }
                    double hwB = major.HalfWidthM + NightRacer.WorldGen.Validators.ShoulderM;
                    int cCheck = Math.Min(18, ns - 1);
                    bool overlaps = false;
                    for (int p = 0; p < cCheck && !overlaps; p++)
                    {
                        int ci = end == 0 ? p : (ns - 2 - p);
                        var qa = MakeQuad(c.X[ci], c.Z[ci], c.X[ci + 1], c.Z[ci + 1], hwA);
                        if (qa == null) continue;
                        for (int q = 0; q < mCheck; q++)
                        {
                            var qb = MakeQuad(mx[q], mz[q], mx[q + 1], mz[q + 1], hwB);
                            if (qb == null) continue;
                            var poly = NightRacer.WorldGen.Validators.ClipConvexQuads(qa, qb);
                            if (NightRacer.WorldGen.Validators.PolygonArea(poly, out _, out _) >= NightRacer.WorldGen.Validators.FootprintMinAreaM2) { overlaps = true; break; }
                        }
                    }
                    if (!overlaps) continue;
                    double clearDist = hwA + hwB + 3.0, maxReach = s.RadiusM + AnchorParams.BlendM - 15.0;
                    int lastBad = 0;
                    for (int p = 0; p <= cCheck; p++)
                    {
                        int ci = end == 0 ? p : (ns - 1 - p);
                        double ds = Math.Sqrt((c.X[ci] - sx) * (c.X[ci] - sx) + (c.Z[ci] - sz) * (c.Z[ci] - sz));
                        if (ds > maxReach) break;
                        double minD = double.MaxValue;
                        for (int q = 0; q < mCheck; q++) minD = Math.Min(minD, PointSegDist(c.X[ci], c.Z[ci], mx[q], mz[q], mx[q + 1], mz[q + 1]));
                        if (minD < clearDist) lastBad = p + 1;
                    }
                    if (end == 0) addStart = Math.Max(addStart, lastBad);
                    else addEnd = Math.Max(addEnd, lastBad);
                }
            }
            if (addStart > 0 || addEnd > 0) Builder.TrimFurther(c, addStart, addEnd);
        }

        /// <summary>RG-206: profiles segment k of rl; if it crosses any higher-priority corridor in 2D footprint, lifts rl onto a bridge span with >= 5.0 m + deck clearance over the lower corridor.</summary>
        internal Segment ProfileSegment(RoutedLink rl, int k)
        {
            var c = rl.C; int i0 = c.Joints[k], i1 = c.Joints[k + 1], m = i1 - i0 + 1;
            double minX = double.MaxValue, maxX = double.MinValue, minZ = double.MaxValue, maxZ = double.MinValue;
            for (int i = i0; i <= i1; i++) { minX = Math.Min(minX, c.X[i]); maxX = Math.Max(maxX, c.X[i]); minZ = Math.Min(minZ, c.Z[i]); maxZ = Math.Max(maxZ, c.Z[i]); }

            var candLinks = new Dictionary<ulong, Link>();
            foreach (int idx in new[] { i0, (i0 + i1) / 2, i1 })
            {
                var reg = CubeSphere.RegionOf(c.Chart.ToDir(c.X[idx], c.Z[idx]), SectorId.RegionLevel);
                foreach (var other in LinksNear(reg)) if (HigherPriority(other, c.Link)) candLinks[other.Key] = other;
            }
            if (candLinks.Count == 0) return CorridorBuilder.Profile(c, k);

            double hwA = rl.HalfWidthM + NightRacer.WorldGen.Validators.ShoulderM;
            double[] overY = null;
            List<double[]> underSegs = null;

            foreach (var other in candLinks.Values)
            {
                var major = Route(other); if (major == null) continue;
                var mc = major.C; int mns = mc.X.Length;
                double hwB = major.HalfWidthM + NightRacer.WorldGen.Validators.ShoulderM, pad = hwA + hwB + 25.0, coarsePad = pad + 160.0;
                int hLo = -1, hHi = -1;
                for (int h = 0; h < mns; h += 10)
                {
                    c.Chart.ToLocal(mc.Chart.ToDir(mc.X[h], mc.Z[h]), out double qx, out double qz);
                    if (qx >= minX - coarsePad && qx <= maxX + coarsePad && qz >= minZ - coarsePad && qz <= maxZ + coarsePad) { if (hLo < 0) hLo = Math.Max(0, h - 10); hHi = Math.Min(mns - 1, h + 10); }
                }
                if (hLo < 0)
                {
                    c.Chart.ToLocal(mc.Chart.ToDir(mc.X[mns - 1], mc.Z[mns - 1]), out double qx, out double qz);
                    if (qx >= minX - coarsePad && qx <= maxX + coarsePad && qz >= minZ - coarsePad && qz <= maxZ + coarsePad) { hLo = Math.Max(0, mns - 12); hHi = mns - 1; }
                }
                if (hLo < 0 || hHi <= hLo) continue;

                int spanN = hHi - hLo + 1;
                var mx = new double[spanN]; var mz = new double[spanN];
                bool anyInBox = false;
                for (int q = 0; q < spanN; q++)
                {
                    int h = hLo + q;
                    c.Chart.ToLocal(mc.Chart.ToDir(mc.X[h], mc.Z[h]), out mx[q], out mz[q]);
                    if (mx[q] >= minX - pad && mx[q] <= maxX + pad && mz[q] >= minZ - pad && mz[q] <= maxZ + pad) anyInBox = true;
                }
                if (!anyInBox) continue;

                for (int q = 0; q + 1 < spanN; q++)
                {
                    double bx0 = mx[q], bz0 = mz[q], bx1 = mx[q + 1], bz1 = mz[q + 1];
                    if (Math.Max(bx0, bx1) < minX - pad || Math.Min(bx0, bx1) > maxX + pad || Math.Max(bz0, bz1) < minZ - pad || Math.Min(bz0, bz1) > maxZ + pad) continue;
                    var qb = MakeQuad(bx0, bz0, bx1, bz1, hwB);
                    if (qb == null) continue;
                    int h = hLo + q;
                    for (int li = 0; li + 1 < m; li++)
                    {
                        int i = i0 + li;
                        if (Math.Abs(c.X[i] - bx0) > pad && Math.Abs(c.X[i + 1] - bx0) > pad) continue;
                        if (Math.Abs(c.Z[i] - bz0) > pad && Math.Abs(c.Z[i + 1] - bz0) > pad) continue;
                        var qa = MakeQuad(c.X[i], c.Z[i], c.X[i + 1], c.Z[i + 1], hwA);
                        if (qa == null) continue;
                        var poly = NightRacer.WorldGen.Validators.ClipConvexQuads(qa, qb);
                        if (NightRacer.WorldGen.Validators.PolygonArea(poly, out _, out _) < NightRacer.WorldGen.Validators.FootprintMinAreaM2) continue;

                        if (overY == null) { overY = new double[m]; for (int z = 0; z < m; z++) overY[z] = double.NegativeInfinity; underSegs = new List<double[]>(); }
                        var majSeg = major.Seg(major.SegOf(h));
                        double majY = Math.Max(majSeg.Y[h - majSeg.I0], majSeg.Y[h + 1 - majSeg.I0]);
                        if (majY > overY[li]) overY[li] = majY;
                        if (majY > overY[li + 1]) overY[li + 1] = majY;
                        for (int u = Math.Max(0, q - 2); u <= Math.Min(spanN - 2, q + 2); u++)
                            underSegs.Add(new[] { mx[u], mz[u], mx[u + 1], mz[u + 1], hwB + 2.0 });
                    }
                }
            }
            if (overY == null) return CorridorBuilder.Profile(c, k);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            CorridorBuilder.ProfileInputs(c, k, out var s, out var tg, out var lo, out var hi, out var gr, out var pin);
            var bridges = new List<int[]>();
            int idx0 = 0;
            while (idx0 < m)
            {
                while (idx0 < m && double.IsNegativeInfinity(overY[idx0])) idx0++;
                if (idx0 >= m) break;
                int c0 = idx0, c1 = idx0;
                while (true)
                {
                    int next = c1 + 1;
                    while (next < m && next <= c1 + 8 && double.IsNegativeInfinity(overY[next])) next++;
                    if (next < m && next <= c1 + 8 && !double.IsNegativeInfinity(overY[next])) c1 = next;
                    else break;
                }
                idx0 = c1 + 1;
                double maxMajY = double.NegativeInfinity;
                for (int j = c0; j <= c1; j++) if (overY[j] > maxMajY) maxMajY = overY[j];
                double reqY = maxMajY + 5.75;
                int b0 = Math.Max(1, c0 - 3), b1 = Math.Min(m - 2, c1 + 3);
                if (b1 - b0 < 6) { b0 = Math.Max(1, (c0 + c1) / 2 - 3); b1 = Math.Min(m - 2, b0 + 6); b0 = Math.Max(1, b1 - 6); }
                bridges.Add(new[] { b0, b1 });

                if (b0 < 35 && k > 0)
                {
                    pin[0] = pin[1] = false;
                    lo[0] = tg[0] - CorridorBuilder.CutM; hi[0] = Math.Max(tg[0] + CorridorBuilder.FillM, reqY + 4.0);
                    lo[1] = tg[1] - CorridorBuilder.CutM; hi[1] = Math.Max(tg[1] + CorridorBuilder.FillM, reqY + 4.0);
                }
                if (m - 1 - b1 < 35 && k + 1 < c.Joints.Length - 1)
                {
                    pin[m - 1] = pin[m - 2] = false;
                    lo[m - 1] = tg[m - 1] - CorridorBuilder.CutM; hi[m - 1] = Math.Max(tg[m - 1] + CorridorBuilder.FillM, reqY + 4.0);
                    lo[m - 2] = tg[m - 2] - CorridorBuilder.CutM; hi[m - 2] = Math.Max(tg[m - 2] + CorridorBuilder.FillM, reqY + 4.0);
                }
                for (int j = Math.Max(0, b0 - 65); j <= Math.Min(m - 1, b1 + 65); j++)
                    if (!pin[j]) hi[j] = Math.Max(hi[j], reqY + 4.0);
                for (int j = b0; j <= b1; j++)
                    if (!pin[j]) { lo[j] = Math.Max(lo[j], reqY); hi[j] = Math.Max(hi[j], lo[j] + 4.0); tg[j] = Math.Max(tg[j], reqY); }
            }

            var y = new double[m];
            int beyond = Generator.SolveVerticalProfile(s, tg, lo, hi, gr, pin, y, c.Link.RoadClass, 1.0, c.Legacy ? 300 : CorridorBuilder.StallOuter, out int infeasible);
            var seg = new Segment { Index = k, I0 = i0, I1 = i1, Y = y, BeyondCurve = beyond, Infeasible = infeasible, LengthM = s[m - 1], Bridges = bridges, UnderSegments = underSegs };
            for (int i = 1; i < m; i++) if (s[i] - s[i - 1] > 1e-6) seg.MaxGrade = Math.Max(seg.MaxGrade, Math.Abs(y[i] - y[i - 1]) / (s[i] - s[i - 1]));
            seg.Seconds = sw.Elapsed.TotalSeconds;
            return seg;
        }

        /// <summary>Settlements whose centre lies within reach (radius + blend) of the region (level 10) disc.</summary>
        public Settlement[] SettlementsNear(RegionId region)
        {
            return regionSettlements.GetOrAdd(region, r =>
            {
                var ctr = CubeSphere.RegionCentre(r); double rad = 0;
                for (int cu = 0; cu < 2; cu++) for (int cv = 0; cv < 2; cv++) rad = Math.Max(rad, SettlementField.Gc(ctr, CubeSphere.RegionCorner(r, cu, cv)));
                return Field.Within(ctr, rad + AnchorParams.RadiusM[2] + AnchorParams.BlendM + 50, 0).Where(s => SettlementField.Gc(ctr, s.Dir) <= rad + s.RadiusM + AnchorParams.BlendM + 50).ToArray();
            });
        }

        /// <summary>
        /// The per-region preparation a streamer runs ahead of the camera (on a region worker): candidate links, their routes, the profiles of every segment that comes within the
        /// region disc, and the WorldGen worlds of the settlements that reach it. Afterwards the sectors of the region only read caches.
        /// </summary>
        public void Prepare(RegionId region)
        {
            var ctr = CubeSphere.RegionCentre(region); double rad = 0;
            for (int cu = 0; cu < 2; cu++) for (int cv = 0; cv < 2; cv++) rad = Math.Max(rad, SettlementField.Gc(ctr, CubeSphere.RegionCorner(region, cu, cv)));
            rad += AnchorParams.ReachM + 60;
            foreach (var l in LinksNear(region))
            {
                var rl = Route(l); if (rl == null) continue;
                rl.C.Chart.ToLocal(ctr, out double cx, out double cz);
                for (int k = 0; k < rl.SegmentCount; k++)
                {
                    bool hit = false;
                    for (int i = rl.C.Joints[k]; i <= rl.C.Joints[k + 1] && !hit; i++) { double dx = rl.C.X[i] - cx, dz = rl.C.Z[i] - cz; hit = dx * dx + dz * dz <= rad * rad; }
                    if (hit) rl.Seg(k);
                }
            }
            foreach (var s in SettlementsNear(region)) World(s);
        }

        /// <summary>RG-182: the pinned entrances of a settlement: for every routed link that ends here, the corridor's end station in the settlement chart, the inward direction and the pinned height.</summary>
        public List<NightRacer.WorldGen.Entrance> EntrancesOf(Settlement s, Chart ch)
        {
            var res = new List<NightRacer.WorldGen.Entrance>();
            foreach (var l in Field.LinksOf(s))
            {
                var rl = Route(l); if (rl == null) continue;
                var c = rl.C; int n = c.X.Length; bool atA = l.A.Id == s.Id; int i = atA ? 0 : n - 1, j = atA ? 1 : n - 2;
                ch.ToLocal(c.Chart.ToDir(c.X[i], c.Z[i]), out double x0, out double z0); ch.ToLocal(c.Chart.ToDir(c.X[j], c.Z[j]), out double x1, out double z1);
                var d = new NightRacer.WorldGen.V2(x0 - x1, z0 - z1).Unit;
                res.Add(new NightRacer.WorldGen.Entrance { Point = new NightRacer.WorldGen.V2(x0, z0), Dir = d, Y = atA ? c.PinH[0] : c.PinH[c.PinH.Length - 1], Class = l.RoadClass });
            }
            return res;
        }

        /// <summary>RG-184: keep the full GenResult of the cached settlement worlds (experiments that read the street graph); default false = terrain model + StreetSet only.</summary>
        public bool KeepGraphs;
        /// <summary>RG-187: keep the road graph of every cached settlement world (viewer road meshes). Counted in the LRU with RoadGraphBytesPerSegment per street segment (estimate).</summary>
        public bool KeepRoadGraphs; public const int RoadGraphBytesPerSegment = 300;
        /// <summary>RG-184 k2: byte cap of the cached settlement worlds (0 = unlimited). Dropping the graph alone left the WorldGen terrain model (~180 B per street segment,
        /// measured: area A 12.8 of 14.9 MiB) above 3x the RG-181 cache, so the worlds are an LRU: estimated bytes = street segments x WorldBytesPerSegment (measured 207 B incl.
        /// the StreetSet); the least recently used worlds go first, never the one just asked for. A dropped world is rebuilt on its next use (bit-identical, see the tests).</summary>
        public long WorldByteCap = DefaultWorldByteCap;
        public const long DefaultWorldByteCap = 6L << 20; public const int WorldBytesPerSegment = 207;
        readonly object lruGate = new object(); readonly Dictionary<ulong, long> lastUse = new Dictionary<ulong, long>(); long useClock, cachedBytes;
        public int WorldsEvicted, WorldsBuilt;
        public long CachedWorldBytes { get { lock (lruGate) return cachedBytes; } }
        static long Bytes(SettlementWorld sw) => sw.Ok ? (long)sw.Streets.Count * (WorldBytesPerSegment + (sw.Roads != null ? RoadGraphBytesPerSegment : 0)) : 4096;

        public SettlementWorld World(Settlement s)
        {
            bool added = false;
            var sw = worlds.GetOrAdd(s.Id, _ => { added = true; return new SettlementWorld(this, s, false, KeepGraphs, KeepRoadGraphs); });
            if (WorldByteCap <= 0) { if (added) Interlocked.Increment(ref WorldsBuilt); return sw; }
            lock (lruGate)
            {
                worlds.TryAdd(s.Id, sw);   // another thread may have evicted it between GetOrAdd and here: keep dictionary and LRU in step
                bool known = lastUse.ContainsKey(s.Id); lastUse[s.Id] = ++useClock;
                if (!known) { cachedBytes += Bytes(sw); WorldsBuilt++; }
                while (cachedBytes > WorldByteCap && lastUse.Count > 1)
                {
                    ulong victim = 0; long oldest = long.MaxValue;
                    foreach (var kv in lastUse) if (kv.Key != s.Id && (kv.Value < oldest || (kv.Value == oldest && kv.Key < victim))) { oldest = kv.Value; victim = kv.Key; }
                    if (worlds.TryRemove(victim, out var gone)) cachedBytes -= Bytes(gone);
                    lastUse.Remove(victim); WorldsEvicted++;
                }
            }
            return sw;
        }
        /// <summary>RG-184: drops a cached settlement world; the next World(s) rebuilds it (a pure function: bit-identical sectors).</summary>
        public bool Forget(ulong settlementId)
        {
            bool r = worlds.TryRemove(settlementId, out var gone);
            lock (lruGate) if (lastUse.Remove(settlementId) && gone != null) cachedBytes -= Bytes(gone);
            return r;
        }
    }
}
