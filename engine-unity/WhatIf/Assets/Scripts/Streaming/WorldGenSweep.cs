using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NightRacer.Streaming;
using UnityEngine;
using Debug = UnityEngine.Debug;
using WG = NightRacer.WorldGen;

namespace NightRacer.StreamingRuntime
{
    // RG-122 rain + flood test of the generated world, block by block (--stream-run sweep, worldgen only). See worldgen-drive.md "Rain + flood test".
    // The walk moves a virtual cursor over the sector map in a serpentine order; at each step SectorStreamer.Tick runs until the 3 x 3 ring around the cursor
    // is built, then only the CENTRE sector is tested (rain, seams, flood); its neighbours are loaded, so tile / sector seams are tested from both sides.
    public sealed class SweepCtx
    {
        public WorldGenMap World;
        public WG.RoadGraph Graph;
        public WorldGenSectorSource Src;
        public SweepRoads Roads;
        public SweepSink Sink;
        public SectorId Centre;
        public int Mask;
    }

    [Serializable] public class SweepDefect { public string type, owner, sector, detail; public bool known; public int edge = -1; public float s = -1f, x, y, z, worst; public int drops; public float along, lateral; }
    [Serializable] public class SweepTypeCount { public string type, owner; public bool known; public long drops; public int clusters; }
    [Serializable] public class SweepStep { public string sector; public int loaded, critical; public double buildMs, testMs; public double allocMiB, privateMiB; public int newDefects; }
    [Serializable] public class SweepInjectResult { public string kind, expect, sector, detail; public bool applied, found; public float x, z, radius, nearestM; public int matches, expectTypeTotal; }
    [Serializable] public class SweepProbe { public string name, counts; public float x, z; public List<SweepDefect> nearest = new List<SweepDefect>(); }

    [Serializable]
    public class SweepReport
    {
        public string series, spec, map, area, inject, summary;
        public long seed;
        public int mapSectors, walkedSectors, windowLimit = 9, peakLoadedSectors, peakCriticalSectors;
        public double wallSeconds, walkSeconds, buildMsP50, buildMsMax, testMsP50, testMsMax, peakAllocMiB, peakPrivateMiB, startAllocMiB;
        public long rainDrops, rainFineDrops, rainRoadDrops, rainBandDrops, rainOffDrops, rainPortalDrops, seamRays, seamNodes, seamJunctions, seamHairpins;
        public long devCells, devOver03, devOver03Bench; public float devMax; public string devWorst;
        public long floodSeeds, floodSeedsOffRoad, floodCells, floodReached, floodRoadCells, floodOffCells, floodTraps, rejectSlope, rejectUp, rejectDown, rejectClear, stepSamples, maxCellsPerStep;
        public double excludedShare, relaxedShare; public string excludedNote;
        public int unknownClusters, knownClusters; public long unknownDrops, knownDrops;
        public List<SweepTypeCount> counts = new List<SweepTypeCount>();
        public List<SweepInjectResult> injects = new List<SweepInjectResult>();
        public float spawnX, spawnZ, spawnHx, spawnHz; public string spawnRoute;
        public List<SweepDefect> behindSpawn = new List<SweepDefect>();
        public List<SweepProbe> probes = new List<SweepProbe>();
        public List<string> shots = new List<string>();
        public int defectsListed, defectsTotal;
        public List<SweepDefect> defects = new List<SweepDefect>();
        public List<SweepStep> steps = new List<SweepStep>();
    }

    // defects clustered per (type, 4 m cell, 5 m level); every drop / ray / cell counts
    public sealed class SweepSink
    {
        public readonly Dictionary<string, SweepDefect> Clusters = new Dictionary<string, SweepDefect>();
        public readonly Dictionary<string, SweepTypeCount> Types = new Dictionary<string, SweepTypeCount>();
        public int Added;

        public static string OwnerOf(string type)
        {
            switch (type)
            {
                case "portal_hole": case "portal_lid": case "bridge_edge": case "tunnel_edge": case "ground_in_tunnel": return "RG-120";
                case "low_clearance": return "RG-120 (structures)";
                default: return "RG-119";
            }
        }

        public void Count(string type)
        {
            SweepTypeCount tc;
            if (!Types.TryGetValue(type, out tc)) Types[type] = tc = new SweepTypeCount { type = type, owner = OwnerOf(type) };
            tc.drops++;
        }

        // RG-139 known class: the generator changes the road class (width 6 -> 7 m) at a degree-2 node without a taper. Both ribbons end exactly on the shared mitre line, the wider one
        // is 0.5 m wider on each side; the road model keeps the 5 cm joint cap behind the wider ribbon's first plane, so a rain column in that cap beside the narrower ribbon's shoulder
        // hits the ground (<= 10 cm under the modelled surface, first segment of the wider edge, within its half width + shoulder + 1 m of the node). Not an adapter gap: the mesh is exact.
        static bool WidthStepJoint(SweepCtx c, int edge, float x, float z, float value)
        {
            if (edge < 0 || c.Graph == null || value < -0.1f || value > 0.1f) return false;
            WG.GEdge e = c.Graph.Edges[edge];
            foreach (int n in new[] { e.A, e.B })
            {
                if (c.Roads.Degree[n] != 2) continue;
                WG.GNode gn = c.Graph.Nodes[n];
                double dx = gn.P.X - x, dz = gn.P.Z - z;
                if (dx * dx + dz * dz > Math.Pow(e.WidthM * 0.5 + 2.5, 2)) continue;
                foreach (int o in c.Roads.Incident[n]) if (o != edge && c.Graph.Edges[o].WidthM < e.WidthM - 0.01 && e.WidthM > 0) return true;
            }
            return false;
        }

        public void Add(string type, SweepCtx c, float x, float y, float z, int edge, float s, float value, string detail, bool known = false, string owner = null)
        {
            if (type == "portal_hole" || type == "portal_lid") known = true;
            if (type == "ground_over_road" && !known && WidthStepJoint(c, edge, x, z, value)) { known = true; owner = "RG-139 (generator: width step at a degree-2 node, ticket proposed RG-140)"; }
            owner = owner ?? OwnerOf(type);
            string key = type + "|" + Mathf.FloorToInt(x / 4f) + "|" + Mathf.FloorToInt(z / 4f) + "|" + Mathf.FloorToInt(y / 5f);
            SweepTypeCount tc;
            if (!Types.TryGetValue(type + (known ? "*" : ""), out tc)) Types[type + (known ? "*" : "")] = tc = new SweepTypeCount { type = type, owner = owner, known = known };
            tc.drops++;
            SweepDefect d;
            if (!Clusters.TryGetValue(key, out d))
            {
                Clusters[key] = d = new SweepDefect { type = type, owner = owner, known = known, sector = c.Centre.ToString(), x = x, y = y, z = z, edge = edge, s = s, worst = value, detail = detail };
                tc.clusters++; Added++;
            }
            d.drops++;
            if (Mathf.Abs(value) > Mathf.Abs(d.worst) && value > -90f) { d.worst = value; d.x = x; d.y = y; d.z = z; d.edge = edge; d.s = s; d.detail = detail; }
        }
    }

    public sealed class WorldGenSweep
    {
        public sealed class Setup
        {
            public WorldGenSectorSource Src; public SectorStreamer Streamer; public Transform Holder; public Camera Cam;
            public string ReportDir, Series, SpecPath; public string[] Args; public long Seed;
            public bool HasSpawn; public Vector3 SpawnPos, SpawnDir; public string SpawnRoute;
            public Func<double> PrivateMiB; public List<string> Notes; public Action<string, bool, string> Check;
        }

        const double MiB = 1024.0 * 1024.0;
        readonly Setup u;
        public int ExitCode;
        public readonly SweepReport Rep = new SweepReport();

        public WorldGenSweep(Setup setup) { u = setup; }

        string Arg(string name, string def = null) { for (int i = 0; i < u.Args.Length - 1; i++) if (u.Args[i] == name) return u.Args[i + 1]; return def; }

        // --sweep-area x0,z0,x1,z1 | spawn:<size m> | node:<id>:<size m>
        bool ParseArea(WorldGenMap w, out Rect area, out string err)
        {
            area = new Rect(); err = null;
            string a = Arg("--sweep-area");
            if (a == null) return false;
            string[] p = a.Split(':');
            if (p[0] == "spawn" && p.Length == 2)
            {
                if (!u.HasSpawn) { err = "--sweep-area spawn:<m> needs --worldgen-spawn <feature>"; return false; }
                float sz = float.Parse(p[1], CultureInfo.InvariantCulture);
                area = new Rect(u.SpawnPos.x - sz * 0.5f, u.SpawnPos.z - sz * 0.5f, sz, sz); return true;
            }
            if (p[0] == "node" && p.Length == 3)
            {
                int n = int.Parse(p[1], CultureInfo.InvariantCulture); float sz = float.Parse(p[2], CultureInfo.InvariantCulture);
                if (n < 0 || n >= w.Graph.Nodes.Count) { err = "--sweep-area node " + n + " not in the graph"; return false; }
                WG.GNode gn = w.Graph.Nodes[n];
                area = new Rect((float)gn.P.X - sz * 0.5f, (float)gn.P.Z - sz * 0.5f, sz, sz); return true;
            }
            string[] v = a.Split(',');
            if (v.Length != 4) { err = "--sweep-area x0,z0,x1,z1 | spawn:<m> | node:<id>:<m>"; return false; }
            float x0 = float.Parse(v[0], CultureInfo.InvariantCulture), z0 = float.Parse(v[1], CultureInfo.InvariantCulture), x1 = float.Parse(v[2], CultureInfo.InvariantCulture), z1 = float.Parse(v[3], CultureInfo.InvariantCulture);
            area = Rect.MinMaxRect(Mathf.Min(x0, x1), Mathf.Min(z0, z1), Mathf.Max(x0, x1), Mathf.Max(z0, z1)); return true;
        }

        public IEnumerator Run()
        {
            var wall = Stopwatch.StartNew();
            WorldGenMap world = u.Src.World;
            SectorStreamer streamer = u.Streamer;
            Rep.series = u.Series; Rep.spec = u.SpecPath; Rep.seed = u.Seed; Rep.map = world.TerrainOn ? "terrain" : "flat";
            Rep.mapSectors = world.Map.Count;
            Rect area; string err;
            bool hasArea = ParseArea(world, out area, out err);
            if (err != null) { u.Check("sweep: arguments", false, err); ExitCode = 2; yield break; }
            Rep.area = hasArea ? area.xMin.ToString("F0", CultureInfo.InvariantCulture) + "," + area.yMin.ToString("F0", CultureInfo.InvariantCulture) + "," + area.xMax.ToString("F0", CultureInfo.InvariantCulture) + "," + area.yMax.ToString("F0", CultureInfo.InvariantCulture) : "full map";

            // walk order: rows by Z, X alternating (serpentine)
            var ids = new List<SectorId>();
            foreach (SectorInfo si in world.Map.All)
            {
                float x0 = world.Grid.MinX(si.Id), z0 = world.Grid.MinZ(si.Id);
                if (hasArea && (x0 + WorldGenMap.CellSize <= area.xMin || x0 >= area.xMax || z0 + WorldGenMap.CellSize <= area.yMin || z0 >= area.yMax)) continue;
                ids.Add(si.Id);
            }
            ids.Sort((a, b) => a.Z != b.Z ? a.Z.CompareTo(b.Z) : ((a.Z & 1) == 0 ? a.X.CompareTo(b.X) : b.X.CompareTo(a.X)));
            Rep.walkedSectors = ids.Count;

            var ctx = new SweepCtx { World = world, Graph = world.Graph, Src = u.Src, Roads = new SweepRoads(world), Sink = new SweepSink(), Mask = NightRacer.Kn5Test.Kn5Track.GroundMask };
            var rain = new WorldGenSweepRain();
            var flood = new WorldGenSweepFlood();
            WorldGenSweepInject inject = null;
            string injectArg = Arg("--sweep-inject");
            Rep.inject = injectArg ?? "";
            if (injectArg != null)
            {
                Vector3 at = hasArea ? new Vector3(area.center.x, 0f, area.center.y) : u.SpawnPos;
                SectorId target = world.Grid.CellOf(at.x, at.z), colTarget = target;
                int bestD = int.MaxValue;
                foreach (SectorId id in ids)   // the collider inject goes to the nearest other walked sector with road segments (dropping the road collider would mask the other kinds)
                {
                    SectorInfo si; world.Map.TryGet(id, out si);
                    if (id == target || si == null || si.Triangles <= 2) continue;
                    int d = Math.Abs(id.X - target.X) + Math.Abs(id.Z - target.Z);
                    if (d < bestD) { bestD = d; colTarget = id; }
                }
                inject = new WorldGenSweepInject(injectArg, target, colTarget);
            }
            Rep.startAllocMiB = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / MiB;
            var walk = Stopwatch.StartNew();
            int frame = 0;
            var buildMs = new List<double>(); var testMs = new List<double>();
            for (int k = 0; k < ids.Count; k++)
            {
                SectorId id = ids[k];
                float cs = WorldGenMap.CellSize;
                var cur = new Vector3(world.Grid.MinX(id) + cs * 0.5f, 0f, world.Grid.MinZ(id) + cs * 0.5f);
                var bw = Stopwatch.StartNew();
                int guard = 0;
                while (guard++ < 200000)
                {
                    streamer.Tick(cur, Vector3.zero, frame++);
                    if (guard > streamer.UpdateEveryFrames && !streamer.Busy && streamer.Planner.CriticalReady && RingLoaded(world, streamer, id)) break;
                }
                UnityEngine.Physics.SyncTransforms();
                var step = new SweepStep { sector = id.ToString(), buildMs = bw.Elapsed.TotalMilliseconds, loaded = streamer.Planner.LoadedCount, critical = 0 };
                foreach (SectorId l in streamer.Planner.Loaded()) if (Math.Abs(l.X - id.X) <= 1 && Math.Abs(l.Z - id.Z) <= 1) step.critical++;
                var tw = Stopwatch.StartNew();
                int before = ctx.Sink.Added;
                try
                {
                    ctx.Centre = id;
                    ctx.Roads.Prepare(id);
                    if (inject != null) inject.Apply(ctx, u.Holder);
                    rain.Run(ctx);
                    rain.Seams(ctx);
                    flood.Run(ctx);
                }
                catch (Exception e) { Debug.LogException(e); u.Check("sweep: step " + id + " ran", false, e.GetType().Name + ": " + e.Message); ExitCode = 2; }
                finally { if (inject != null) inject.Cleanup(); }
                step.testMs = tw.Elapsed.TotalMilliseconds;
                step.newDefects = ctx.Sink.Added - before;
                step.allocMiB = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / MiB;
                step.privateMiB = u.PrivateMiB();
                Rep.peakLoadedSectors = Math.Max(Rep.peakLoadedSectors, step.loaded);
                Rep.peakCriticalSectors = Math.Max(Rep.peakCriticalSectors, step.critical);
                Rep.peakAllocMiB = Math.Max(Rep.peakAllocMiB, step.allocMiB); Rep.peakPrivateMiB = Math.Max(Rep.peakPrivateMiB, step.privateMiB);
                Rep.steps.Add(step); buildMs.Add(step.buildMs); testMs.Add(step.testMs);
                if (k + 1 < ids.Count) u.Src.PrefetchAround(new Vector3(world.Grid.MinX(ids[k + 1]) + cs * 0.5f, 0f, world.Grid.MinZ(ids[k + 1]) + cs * 0.5f), cs * 1.6f);
                if ((k & 15) == 0) Debug.Log("[sweep] step " + (k + 1) + "/" + ids.Count + " sector " + id + " loaded " + step.loaded + " build " + step.buildMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms test " + step.testMs.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " ms defects " + ctx.Sink.Added);
                yield return null;   // deferred Destroy of the unloaded sectors happens at the end of this frame
            }
            Rep.walkSeconds = walk.Elapsed.TotalSeconds;
            buildMs.Sort(); testMs.Sort();
            if (buildMs.Count > 0) { Rep.buildMsP50 = buildMs[buildMs.Count / 2]; Rep.buildMsMax = buildMs[buildMs.Count - 1]; Rep.testMsP50 = testMs[testMs.Count / 2]; Rep.testMsMax = testMs[testMs.Count - 1]; }

            // statistics
            Rep.rainDrops = rain.Drops; Rep.rainFineDrops = rain.FineDrops; Rep.rainRoadDrops = rain.RoadDrops; Rep.rainBandDrops = rain.BandDrops; Rep.rainOffDrops = rain.OffDrops; Rep.rainPortalDrops = rain.PortalDrops;
            Rep.seamRays = rain.SeamRays; Rep.seamNodes = rain.SeamNodes; Rep.seamJunctions = rain.SeamJunctions; Rep.seamHairpins = rain.SeamHairpins;
            Rep.devCells = rain.DevCells; Rep.devOver03 = rain.DevOver; Rep.devOver03Bench = rain.DevOverBench; Rep.devMax = rain.DevMax; Rep.devWorst = rain.DevWorst;
            Rep.floodSeeds = flood.Seeds; Rep.floodSeedsOffRoad = flood.SeedsOffRoad; Rep.floodCells = flood.Cells; Rep.floodReached = flood.Reached; Rep.floodRoadCells = flood.RoadCells; Rep.floodOffCells = flood.OffCells; Rep.floodTraps = flood.Traps;
            Rep.rejectSlope = flood.RejectSlope; Rep.rejectUp = flood.RejectUp; Rep.rejectDown = flood.RejectDown; Rep.rejectClear = flood.RejectClear; Rep.stepSamples = flood.StepSamples; Rep.maxCellsPerStep = flood.MaxCellsPerStep;
            // excluded share: flood seeds that found no road where the graph has one (they are not flooded; the rain reports what is there instead)
            Rep.excludedShare = flood.Seeds > 0 ? (double)flood.SeedsOffRoad / flood.Seeds : 0;
            Rep.relaxedShare = rain.Drops > 0 ? (double)rain.BandDrops / rain.Drops : 0;
            Rep.excludedNote = "excludedShare = flood seeds without a road hit / seeds (not flooded, the rain classifies those places); relaxedShare = rain drops within +-" + WorldGenSweepRain.EdgeBand.ToString("F2", CultureInfo.InvariantCulture) + " m of a road outline edge, where road OR tile is accepted (measured, not excluded)";

            var all = new List<SweepDefect>(ctx.Sink.Clusters.Values);
            all.Sort((a, b) => a.type != b.type ? string.CompareOrdinal(a.type, b.type) : a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
            foreach (SweepDefect d in all) { if (d.known) { Rep.knownClusters++; Rep.knownDrops += d.drops; } else { Rep.unknownClusters++; Rep.unknownDrops += d.drops; } }
            Rep.counts.AddRange(ctx.Sink.Types.Values);
            Rep.counts.Sort((a, b) => a.known != b.known ? a.known.CompareTo(b.known) : string.CompareOrdinal(a.type, b.type));
            foreach (SweepTypeCount tc in Rep.counts) if (tc.type == "trap" && tc.drops > 0 && !tc.known) { Rep.unknownDrops += tc.drops; }
            int cap = int.Parse(Arg("--sweep-list-max", "20000"), CultureInfo.InvariantCulture);
            Rep.defectsTotal = all.Count;
            for (int i = 0; i < all.Count && i < cap; i++) Rep.defects.Add(all[i]);
            Rep.defectsListed = Rep.defects.Count;

            if (inject != null) VerifyInjects(inject, all);
            if (u.HasSpawn) BehindSpawn(all);
            Probes(world, all);
            yield return Shots(world, all);

            bool unknown = Rep.unknownClusters > 0 || ctx.Sink.Types.ContainsKey("trap");
            if (unknown && ExitCode == 0) ExitCode = 1;
            Rep.wallSeconds = wall.Elapsed.TotalSeconds;
            var sb = new StringBuilder();
            foreach (SweepTypeCount tc in Rep.counts) sb.Append(tc.type).Append(tc.known ? "*" : "").Append('=').Append(tc.drops).Append('/').Append(tc.clusters).Append(' ');
            Rep.summary = "RG-122 sweep " + u.Series + " (" + Rep.map + " seed " + u.Seed + ", " + Rep.area + "): " + Rep.walkedSectors + " sectors in " + Rep.walkSeconds.ToString("F0", CultureInfo.InvariantCulture) + " s, peak loaded " + Rep.peakLoadedSectors
                + ", unknown " + Rep.unknownClusters + " clusters / known " + Rep.knownClusters + "; drops/clusters by type (* = known): " + sb.ToString().Trim() + "; exit " + ExitCode;
            u.Notes.Add(Rep.summary);
            u.Check("sweep: block walk, peak loaded sectors <= 3 x 3 window", Rep.peakCriticalSectors <= 9 && Rep.peakLoadedSectors <= 12, "peak loaded " + Rep.peakLoadedSectors + ", peak in the 3 x 3 ring " + Rep.peakCriticalSectors + ", " + Rep.walkedSectors + " of " + Rep.mapSectors + " sectors walked, peak Unity allocated " + Rep.peakAllocMiB.ToString("F0", CultureInfo.InvariantCulture) + " MiB, peak private " + Rep.peakPrivateMiB.ToString("F0", CultureInfo.InvariantCulture) + " MiB");
            u.Check("sweep: no defect outside the known classes", !unknown, Rep.summary);
            try
            {
                Directory.CreateDirectory(u.ReportDir);
                File.WriteAllText(Path.Combine(u.ReportDir, "sweep-" + u.Series + ".json"), JsonUtility.ToJson(Rep, true));
                File.WriteAllText(Path.Combine(u.ReportDir, "sweep-" + u.Series + ".txt"), Rep.summary + "\n");
            }
            catch (Exception e) { u.Check("sweep: report written", false, e.Message); ExitCode = 2; }
            Debug.Log("[sweep] " + Rep.summary);
        }

        static bool RingLoaded(WorldGenMap w, SectorStreamer s, SectorId c)
        {
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var id = new SectorId(c.X + dx, c.Z + dz);
                    SectorInfo si;
                    if (w.Map.TryGet(id, out si) && s.Planner.StateOf(id) != SectorState.Loaded) return false;
                }
            return true;
        }

        void VerifyInjects(WorldGenSweepInject inj, List<SweepDefect> all)
        {
            foreach (WorldGenSweepInject.Plant p in inj.Plants)
            {
                var r = new SweepInjectResult { kind = p.Kind, expect = p.Expect, sector = p.Sector, detail = p.Detail, applied = p.Applied, x = p.At.x, z = p.At.z, radius = p.Radius, nearestM = -1f };
                foreach (SweepDefect d in all)
                {
                    if (Array.IndexOf(p.Expect.Split('|'), d.type) < 0) continue;
                    r.expectTypeTotal += d.drops;
                    float dist = Mathf.Sqrt((d.x - p.At.x) * (d.x - p.At.x) + (d.z - p.At.z) * (d.z - p.At.z));
                    if (p.Kind == "collider") dist = d.sector == p.Sector ? 0f : dist;
                    if (r.nearestM < 0f || dist < r.nearestM) r.nearestM = dist;
                    if (dist <= p.Radius) r.matches += d.drops;
                }
                r.found = p.Applied && r.matches > 0;
                Rep.injects.Add(r);
                u.Check("sweep inject " + p.Kind + ": found as " + p.Expect + " at the planted position", r.found, (p.Applied ? "" : "NOT APPLIED: ") + p.Detail + "; " + r.matches + " " + p.Expect + " drops within " + p.Radius.ToString("F1", CultureInfo.InvariantCulture) + " m (nearest " + r.nearestM.ToString("F1", CultureInfo.InvariantCulture) + " m), " + r.expectTypeTotal + " in the run");
                if (!r.found && ExitCode == 0) ExitCode = 1;
            }
        }

        // positive control: what lies 30-260 m behind the spawn (against its heading), within 100 m of the line
        void BehindSpawn(List<SweepDefect> all)
        {
            Vector3 h = u.SpawnDir; h.y = 0f; h.Normalize();
            Rep.spawnX = u.SpawnPos.x; Rep.spawnZ = u.SpawnPos.z; Rep.spawnHx = h.x; Rep.spawnHz = h.z; Rep.spawnRoute = u.SpawnRoute;
            var l = new List<SweepDefect>();
            foreach (SweepDefect d in all)
            {
                float dx = d.x - u.SpawnPos.x, dz = d.z - u.SpawnPos.z;
                float along = dx * h.x + dz * h.z, lat = -dx * h.z + dz * h.x;
                if (along > -30f || along < -260f || Mathf.Abs(lat) > 100f) continue;
                var c = (SweepDefect)MemberwiseCopy(d); c.along = along; c.lateral = lat;
                l.Add(c);
            }
            l.Sort((a, b) => b.along.CompareTo(a.along));
            Rep.behindSpawn = l.Count > 400 ? l.GetRange(0, 400) : l;
            u.Notes.Add("sweep behind the spawn (30-260 m against the heading, |lateral| <= 100 m): " + l.Count + " clusters");
        }

        static object MemberwiseCopy(SweepDefect d) { return JsonUtility.FromJson<SweepDefect>(JsonUtility.ToJson(d)); }

        // --sweep-probe-nodes 935,945: defects within 40 m of each node, by type
        void Probes(WorldGenMap w, List<SweepDefect> all)
        {
            string a = Arg("--sweep-probe-nodes");
            if (a == null) return;
            foreach (string t in a.Split(','))
            {
                int n;
                if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 0 || n >= w.Graph.Nodes.Count) continue;
                WG.GNode gn = w.Graph.Nodes[n];
                var pr = new SweepProbe { name = "node " + n + " (" + gn.Kind + ", degree " + w.Graph.Degrees()[n] + ", y " + gn.Y.ToString("F1", CultureInfo.InvariantCulture) + ")", x = (float)gn.P.X, z = (float)gn.P.Z };
                var counts = new SortedDictionary<string, int>();
                var near = new List<KeyValuePair<float, SweepDefect>>();
                foreach (SweepDefect d in all)
                {
                    float dist = Mathf.Sqrt((d.x - pr.x) * (d.x - pr.x) + (d.z - pr.z) * (d.z - pr.z));
                    if (dist > 40f) continue;
                    string k = d.type + (d.known ? "*" : ""); int c; counts.TryGetValue(k, out c); counts[k] = c + d.drops;
                    near.Add(new KeyValuePair<float, SweepDefect>(dist, d));
                }
                near.Sort((x, y) => x.Key.CompareTo(y.Key));
                var sb = new StringBuilder(); foreach (var kv in counts) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
                pr.counts = sb.ToString().Trim();
                for (int i = 0; i < near.Count && i < 25; i++) pr.nearest.Add(near[i].Value);
                Rep.probes.Add(pr);
            }
        }

        // PNGs of the 5 worst 40 m cells (unknown defects, by drops) + the worst cell behind the spawn, a red marker at the worst drop; for agents to read
        IEnumerator Shots(WorldGenMap w, List<SweepDefect> all)
        {
            if (u.Cam == null || Arg("--sweep-shots", "1") == "0") yield break;
            var cells = new Dictionary<long, KeyValuePair<int, SweepDefect>>();
            foreach (SweepDefect d in all)
            {
                if (d.known) continue;
                long k = ((long)Mathf.FloorToInt(d.x / 40f) << 32) ^ (uint)Mathf.FloorToInt(d.z / 40f);
                KeyValuePair<int, SweepDefect> kv;
                if (!cells.TryGetValue(k, out kv)) kv = new KeyValuePair<int, SweepDefect>(0, d);
                cells[k] = new KeyValuePair<int, SweepDefect>(kv.Key + d.drops, d.drops > kv.Value.drops ? d : kv.Value);
            }
            var worst = new List<KeyValuePair<int, SweepDefect>>(cells.Values);
            worst.Sort((a, b) => b.Key.CompareTo(a.Key));
            var poses = new List<KeyValuePair<string, SweepDefect>>();
            for (int i = 0; i < worst.Count && i < 5; i++) poses.Add(new KeyValuePair<string, SweepDefect>("worst-" + (i + 1) + "-" + worst[i].Value.type, worst[i].Value));
            if (Rep.behindSpawn.Count > 0)
            {
                SweepDefect b = null;
                foreach (SweepDefect d in Rep.behindSpawn) if (b == null || (!d.known && (b.known || d.drops > b.drops)) || (d.known == b.known && d.drops > b.drops)) b = d;
                poses.Add(new KeyValuePair<string, SweepDefect>("behind-spawn-" + b.type, b));
            }
            if (poses.Count == 0) yield break;
            string dir = Path.Combine(u.ReportDir, "sweep-shots-" + u.Series);
            Directory.CreateDirectory(dir);
            var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            UnityEngine.Object.DestroyImmediate(marker.GetComponent<Collider>());
            var mat = new Material(Resources.Load<Material>("Kn5/Kn5_Opaque")) { color = new Color(1f, 0.05f, 0.05f) };
            marker.GetComponent<MeshRenderer>().sharedMaterial = mat;
            marker.transform.localScale = Vector3.one * 0.8f;
            u.Cam.farClipPlane = Mathf.Max(u.Cam.farClipPlane, 1500f);
            foreach (var kv in poses)
            {
                SweepDefect d = kv.Value;
                var p = new Vector3(d.x, d.y, d.z);
                u.Streamer.LoadNow(p, Vector3.zero);
                if (u.Src.Far != null) u.Src.Far.Update(p, int.MaxValue);
                UnityEngine.Physics.SyncTransforms();
                marker.transform.position = p + Vector3.up * 0.4f;
                // steep view from above (slopes do not hide the spot); a spot under the terrain (tunnel) is shot from inside, 2.5 m up and 10 m away along x
                bool covered = w.TerrainOn && w.Terrain.Height(p.x, p.z) > p.y + 3f;
                Vector3 from = covered ? p + new Vector3(-10f, 2.5f, -4f) : p + new Vector3(-9f, 28f, -9f);
                u.Cam.transform.SetPositionAndRotation(from, Quaternion.LookRotation(p - from, Vector3.up));
                for (int f = 0; f < 4; f++) yield return null;
                yield return new WaitForEndOfFrame();
                u.Cam.targetTexture = rt; u.Cam.Render(); u.Cam.targetTexture = null;
                RenderTexture.active = rt; tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply(false); RenderTexture.active = null;
                string file = Path.Combine(dir, kv.Key + ".png");
                File.WriteAllBytes(file, ImageConversion.EncodeToPNG(tex));
                Rep.shots.Add(kv.Key + ".png: " + d.type + " at (" + d.x.ToString("F1", CultureInfo.InvariantCulture) + ", " + d.y.ToString("F1", CultureInfo.InvariantCulture) + ", " + d.z.ToString("F1", CultureInfo.InvariantCulture) + "), " + d.drops + " drops, " + d.detail);
            }
            UnityEngine.Object.Destroy(marker); UnityEngine.Object.Destroy(mat); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(tex);
        }
    }
}
