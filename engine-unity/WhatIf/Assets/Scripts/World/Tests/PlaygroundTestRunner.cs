using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NightRacer.Physics;
using UnityEngine;
using UPhysics = UnityEngine.Physics;   // the bare name `Physics` is the SDK namespace inside NightRacer.*

namespace NightRacer.Game
{
    /// <summary>
    /// RG-036 playground tests, run by the exported release player:
    ///   NightRacer.exe --playground-test &lt;name[,name]|all&gt; --playground-report &lt;dir&gt;   (one JSON report per test; exit 0 pass / 1 fail / 2 refused vehicle data)
    /// Tests: world (layout facts), surface (per-wheel SurfaceInfo), friction (wet vs dry braking), drop (no fall-through at 17 points), lap (PathBot lap), reset (manual and automatic).
    /// One physics step per rendered frame (Time.captureDeltaTime = fixed dt), the TestRig fixture plugin, input only through the real pipeline with fake device backends
    /// where the input matters. The automated tests read input.default.json only (never the user's file).
    /// </summary>
    public sealed class PlaygroundTestRunner : MonoBehaviour
    {
        public static readonly string[] AllTests = { "world", "surface", "friction", "drop", "lap", "reset" };
        public const float LapTimeLimitS = 200f;

        PlaygroundGame game;
        PlaygroundSpec spec;
        InputSettingsResult settingsResult;
        string reportDir;
        float dt;
        readonly List<PgCar> cars = new List<PgCar>();

        static Vector3 W(Vec3 v) { return new Vector3(v.X, v.Y, v.Z); }

        // ------------------------------------------------------------------ driver

        public void Refused(PlaygroundGame g, string error)
        {
            reportDir = Path.GetFullPath(PlaygroundGame.Arg("--playground-report", "playground-reports"));
            Directory.CreateDirectory(reportDir);
            var rep = new PlaygroundReport { scenario = "data", status = "refused", exitCode = 2, error = error, unityVersion = Application.unityVersion, platform = Application.platform.ToString() };
            rep.Check("vehicle data accepted", false, error);
            File.WriteAllText(Path.Combine(reportDir, "data.json"), JsonUtility.ToJson(rep, true));
            Application.Quit(2);
        }

        public void Run(PlaygroundGame g)
        {
            game = g;
            spec = g.Spec;
            StartCoroutine(RunAll());
        }

        IEnumerator RunAll()
        {
            reportDir = Path.GetFullPath(PlaygroundGame.Arg("--playground-report", "playground-reports"));
            Directory.CreateDirectory(reportDir);
            dt = Time.fixedDeltaTime;
            Time.captureDeltaTime = dt;   // exactly one fixed step per rendered frame
            settingsResult = InputSettingsLoader.Load(InputSettingsLoader.DefaultsPath, null);   // defaults only: reproducible
            string arg = PlaygroundGame.Arg("--playground-test", "all");
            var names = new List<string>(arg == "all" ? AllTests : arg.Split(','));
            int worst = 0;
            var summary = new List<string>();
            foreach (string name in names)
            {
                PlaygroundReport rep = NewReport(name);
                yield return Drive(Test(name, rep), rep);
                Cleanup();
                yield return null;
                yield return null;
                bool all = rep.checks.Count > 0;
                foreach (PhysCheck c in rep.checks) all &= c.pass;
                rep.status = all ? "pass" : "fail";
                rep.exitCode = all ? 0 : 1;
                WriteReport(rep, name);
                worst = Mathf.Max(worst, rep.exitCode);
                summary.Add(name + " " + rep.status);
                Debug.Log("[NightRacer] playground test " + name + ": " + rep.status + " (" + rep.checks.Count + " checks)");
            }
            Debug.Log("[NightRacer] playground tests: " + string.Join(", ", summary) + " -> exit " + worst);
            Application.Quit(worst);
        }

        // Runs a test coroutine with nested IEnumerators on an explicit stack so that an exception anywhere inside becomes a failed check, not a hung process.
        IEnumerator Drive(IEnumerator root, PlaygroundReport rep)
        {
            var stack = new Stack<IEnumerator>();
            if (root != null) stack.Push(root);
            while (stack.Count > 0)
            {
                IEnumerator top = stack.Peek();
                bool more;
                object cur = null;
                try { more = top.MoveNext(); if (more) cur = top.Current; }
                catch (Exception e)
                {
                    rep.error = e.GetType().Name + ": " + e.Message;
                    rep.Check("test ran without exception", false, e.ToString());
                    yield break;
                }
                if (!more) { stack.Pop(); continue; }
                if (cur is IEnumerator sub) { stack.Push(sub); continue; }
                yield return cur;
            }
        }

        IEnumerator Test(string name, PlaygroundReport rep)
        {
            switch (name)
            {
                case "world": return World(rep);
                case "surface": return Surface(rep);
                case "friction": return Friction(rep);
                case "drop": return Drop(rep);
                case "lap": return Lap(rep);
                case "reset": return ResetScenarios(rep);
                default:
                    rep.Check("known test", false, name);
                    return null;
            }
        }

        PlaygroundReport NewReport(string name)
        {
            var r = new PlaygroundReport
            {
                scenario = name, hz = Mathf.Round(1f / dt), fixedDt = dt, unityVersion = Application.unityVersion, platform = Application.platform.ToString(),
                sdkAssembly = typeof(VehicleSpec).Assembly.GetName().ToString(), plugin = PhysicsPluginSource.NameFromCommandLine(), layoutHash = spec.LayoutHash,
            };
#if ENABLE_MONO
            r.scriptingBackend = "Mono";
#elif ENABLE_IL2CPP
            r.scriptingBackend = "IL2CPP";
#else
            r.scriptingBackend = "unknown";
#endif
            r.FillMarkers(spec);
            return r;
        }

        void WriteReport(PlaygroundReport rep, string name)
        {
            try { File.WriteAllText(Path.Combine(reportDir, name + ".json"), JsonUtility.ToJson(rep, true)); }
            catch (Exception e) { Debug.LogError("[NightRacer] cannot write playground report: " + e.Message); rep.exitCode = 3; }
        }

        void Cleanup()
        {
            foreach (PgCar c in cars) if (c.go != null) Destroy(c.go);
            cars.Clear();
            Time.captureDeltaTime = dt;
        }

        // ------------------------------------------------------------------ helpers

        InputSettings Settings() { return settingsResult.Settings.Clone(); }

        PgCar SpawnAt(PgMarker m, Vector3 velocity, float lift, bool pipeline, bool session)
        {
            PlaygroundSpec.Pose(m, game.StaticY, out Vector3 pos, out Quaternion rot);
            pos += Vector3.up * lift;
            PgCar c = game.SpawnCar(pos, rot, velocity, false, pipeline ? Settings() : null, session);
            cars.Add(c);
            return c;
        }

        PgMarker AtS(float s)
        {
            spec.Track.Sample(s, out Vector2 p, out float psi);
            return new PgMarker
            {
                Name = "s" + s, Position = new Vector3(p.x, spec.Elevation.HeightAt(s) + PlaygroundSpec.RoadYOffset, p.y), YawDeg = psi * Mathf.Rad2Deg,
                PitchDeg = Mathf.Atan(spec.Elevation.SlopeAt(s)) * Mathf.Rad2Deg,
            };
        }

        IEnumerator WaitSteps(PgCar car, int n, float timeoutRealS = 120f)
        {
            long target = car.ad.Stats.FixedSteps + n;
            float t0 = Time.realtimeSinceStartup;
            while (car.ad.Stats.FixedSteps < target)
            {
                if (Time.realtimeSinceStartup - t0 > timeoutRealS) yield break;
                yield return null;
            }
        }

        IEnumerator WaitUntil(Func<bool> done, float realSeconds)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!done())
            {
                if (Time.realtimeSinceStartup - t0 > realSeconds) yield break;
                yield return null;
            }
        }

        static string Fmt(Vector3 v) { return v.x.ToString("F2") + "," + v.y.ToString("F3") + "," + v.z.ToString("F2"); }

        static string F(double v) { return PlaygroundReport.F(v); }

        static string Name(SurfaceInfo s)
        {
            foreach (PgSurface x in PgSurface.All)
                if (x.Kind == s.Kind && x.FrictionScale == s.FrictionScale && x.RollingResistance == s.RollingResistance) return x.Id;
            return s.Kind + "/" + s.FrictionScale + "/" + s.RollingResistance;
        }

        static bool SameSurface(SurfaceInfo a, SurfaceInfo b)
        {
            return a.Kind == b.Kind && a.FrictionScale == b.FrictionScale && a.RollingResistance == b.RollingResistance;
        }

        // ------------------------------------------------------------------ world: layout facts and probes

        IEnumerator World(PlaygroundReport rep)
        {
            PgTrack tr = spec.Track;
            PgElevation el = spec.Elevation;
            PlaygroundWorld w = game.World;
            rep.Metric("track_length", tr.Length, "m"); rep.Metric("track_closure_error", tr.ClosureErrorM, "m");
            rep.Metric("closing_straight_a", tr.ClosingA, "m"); rep.Metric("closing_straight_b", tr.ClosingB, "m");
            rep.Metric("colliders", w.ColliderCount); rep.Metric("renderers", w.RendererCount); rep.Metric("generated_triangles", w.TriangleCount); rep.Metric("markers", spec.Markers.Count);
            rep.notes.Add("layout hash " + spec.LayoutHash + " (SHA-256 prefix of the generated definition: track, sections, boxes, markers, surface table)");

            rep.Check("the circuit closes: lap ends at its start within 5 cm", tr.ClosureErrorM <= 0.05f, F(tr.ClosureErrorM) + " m, length " + F(tr.Length) + " m");
            float padW = spec.PadMaxX - spec.PadMinX, padL = spec.PadMaxZ - spec.PadMinZ;
            rep.Check("flat open area at least 100 x 100 m with the spawn", padW >= 100f && padL >= 100f && spec.Marker("Marker_Spawn").Position.x > spec.PadMinX && spec.Marker("Marker_Spawn").Position.x < spec.PadMaxX
                && spec.Marker("Marker_Spawn").Position.z > spec.PadMinZ, padW + " x " + padL + " m, spawn " + Fmt(spec.Marker("Marker_Spawn").Position));

            int left = 0, right = 0, hairpins = 0, ring = 0;
            foreach (PgTrack.Seg g in tr.Segs)
            {
                if (g.Kind == 'L') left++;
                if (g.Kind == 'R') right++;
                if (g.Kind != 'S' && g.AngleRad >= 170f * Mathf.Deg2Rad && g.Radius <= 15f) hairpins++;
                if (g.Name == "Roundabout_Quarter") ring++;
            }
            rep.Check("corners both ways plus a hairpin: left arcs >= 1, right arcs >= 1, hairpin (>= 170 degrees, radius <= 15 m) >= 1", left >= 1 && right >= 1 && hairpins >= 1, "left " + left + ", right " + right + ", hairpins " + hairpins);

            // roundabout: island with a kerb, ring road around it
            bool hit = PlaygroundWorld.Probe(new Vector3(spec.IslandCentre.x, 0f, spec.IslandCentre.y), out RaycastHit h, 6f);
            rep.Check("roundabout: island top at the kerb height (" + PlaygroundSpec.KerbHeight + " m), tagged grass", hit && Mathf.Abs(h.point.y - PlaygroundSpec.KerbHeight) < 0.005f && h.collider.GetComponent<SurfaceTag>() != null, hit ? "y " + F(h.point.y) : "no hit");
            bool ringHit = PlaygroundWorld.Probe(new Vector3(spec.IslandCentre.x - PlaygroundSpec.RingRadius, 0f, spec.IslandCentre.y), out RaycastHit hr, 6f);
            rep.Check("roundabout: ring road around the island at ground level (radius " + PlaygroundSpec.RingRadius + " m, island radius " + PlaygroundSpec.IslandRadius + " m)", ringHit && Mathf.Abs(hr.point.y - PlaygroundSpec.RoadYOffset) < 0.005f && ring == 1, ringHit ? "y " + F(hr.point.y) : "no hit");

            // hill: slope measured with real ray casts against the colliders
            float s1 = el.HillStart + PgElevation.HillRampIn + 4f, s2 = s1 + 10f;
            PlaygroundWorld.Probe(MarkerPoint(AtS(s1)), out RaycastHit a1, 12f);
            PlaygroundWorld.Probe(MarkerPoint(AtS(s2)), out RaycastHit a2, 12f);
            float slope = (a2.point.y - a1.point.y) / 10f;
            rep.Metric("hill_upslope_measured", slope);
            rep.Check("hill: up-slope measured by ray casts is 8-12 % (" + F(slope * 100f) + " %)", slope >= 0.08f && slope <= 0.12f, "y " + F(a1.point.y) + " -> " + F(a2.point.y) + " over 10 m");
            float sc = el.HillStart + PgElevation.HillRampIn + PgElevation.HillUp + PgElevation.HillCrest * 0.5f;
            bool crestHit = PlaygroundWorld.Probe(MarkerPoint(AtS(sc)), out RaycastHit ac, 12f);
            bool endHit = PlaygroundWorld.Probe(MarkerPoint(AtS(el.HillStart + PgElevation.HillLength + 3f)), out RaycastHit ae, 12f);
            rep.Metric("hill_crest_height", ac.point.y, "m");
            rep.Check("hill: a crest above 2.5 m (2.9 m by design) and the road comes back down to ground level after it", crestHit && ac.point.y > 2.5f && endHit && Mathf.Abs(ae.point.y - PlaygroundSpec.RoadYOffset) < 0.01f, "crest " + F(ac.point.y) + " m, after the hill " + F(ae.point.y) + " m");

            // bumps: ridges and a large bump
            int ridgeOk = 0;
            for (int k = 0; k < PgElevation.RidgeCount; k++)
            {
                bool top = PlaygroundWorld.Probe(MarkerPoint(AtS(el.RidgeCentre(k))), out RaycastHit rt, 12f);
                bool between = PlaygroundWorld.Probe(MarkerPoint(AtS(el.RidgeCentre(k) + PgElevation.RidgeSpacing * 0.5f)), out RaycastHit rb, 12f);
                if (top && between && rt.point.y - rb.point.y > PgElevation.RidgeHeight * 0.9f) ridgeOk++;
            }
            bool bigHit = PlaygroundWorld.Probe(MarkerPoint(AtS(el.BigBumpCentre)), out RaycastHit big, 12f);
            rep.Check("bump section: " + PgElevation.RidgeCount + " ridges of " + PgElevation.RidgeHeight * 100f + " cm (measured by ray casts) and a large bump of " + PgElevation.BigBumpHeight * 100f + " cm", ridgeOk == PgElevation.RidgeCount && bigHit && big.point.y - PlaygroundSpec.RoadYOffset > PgElevation.BigBumpHeight * 0.9f, ridgeOk + " ridges ok, large bump " + F(big.point.y) + " m");

            // barrier
            Transform bar = w.Root.transform.Find("Barrier_Main");
            rep.Check("barrier to drive into: a collider of at least 0.9 m height marked as wall", bar != null && bar.GetComponent<PgWall>() != null && bar.GetComponent<Collider>() != null && bar.GetComponent<Collider>().bounds.size.y >= 0.9f, bar != null ? bar.GetComponent<Collider>().bounds.size.ToString("F2") : "missing");

            // surface table: the SurfaceTag on the collider under each patch marker equals the table
            var tbl = rep.Table("surface_table", "surface", "kind", "friction_scale", "rolling_resistance", "note");
            foreach (PgSurface s in PgSurface.All) tbl.Add(s.Id, s.Kind.ToString(), F(s.FrictionScale), F(s.RollingResistance), s.Note);
            bool allTags = true;
            string tagDetail = "";
            foreach (string[] p in PlaygroundSpec.SurfacePatches)
            {
                PgMarker m = spec.Marker(p[1]);
                PgSurface exp = PgSurface.ById(p[2]);
                bool ok = PlaygroundWorld.Probe(MarkerPoint(m), out RaycastHit ph, 6f) && ph.collider.TryGetComponent(out SurfaceTag tag) && SameSurface(tag.ToSurfaceInfo(), exp.ToInfo());
                allTags &= ok;
                tagDetail += p[0] + "=" + (ok ? "ok" : "MISMATCH") + " ";
            }
            rep.Check("every surface patch carries a SurfaceTag equal to the surface table (dry asphalt, wet asphalt, gravel, grass; island top grass)", allTags, tagDetail);
            rep.Check("wet asphalt is Asphalt with FrictionScale 0.7 (no new SDK kind)", PgSurface.Wet.Kind == SurfaceKind.Asphalt && PgSurface.Wet.FrictionScale == 0.7f && PgSurface.Dry.FrictionScale == 1f, PgSurface.Wet.Kind + " " + PgSurface.Wet.FrictionScale);
            rep.Check("surface values inside the SDK ranges (FrictionScale 0..2, RollingResistance 0..1) and ordered dry > wet > gravel > grass", PgSurface.Dry.FrictionScale > PgSurface.Wet.FrictionScale && PgSurface.Wet.FrictionScale > PgSurface.Gravel.FrictionScale
                && PgSurface.Gravel.FrictionScale > PgSurface.Grass.FrictionScale && PgSurface.Grass.FrictionScale >= 0f && PgSurface.Dry.FrictionScale <= 2f && PgSurface.Grass.RollingResistance <= 1f);

            // markers: every marker has a transform and ground below it
            int missing = 0, noGround = 0;
            string bad = "";
            foreach (PgMarker m in spec.Markers)
            {
                if (!w.MarkerTransforms.TryGetValue(m.Name, out Transform t) || (t.position - m.Position).sqrMagnitude > 1e-6f) { missing++; bad += m.Name + " (transform) "; continue; }
                if (m.Element == "roundabout_kerb_edge" || m.Element == "barrier" || m.Element.StartsWith("surface_split")) continue;   // on an edge / on top of the barrier: the ray result would depend on the side
                if (!PlaygroundWorld.Probe(m.Position, out RaycastHit mh, 3f) || Mathf.Abs(mh.point.y - m.Position.y) > 0.02f) { noGround++; bad += m.Name + " (ground y " + (mh.collider != null ? F(mh.point.y) : "none") + " vs " + F(m.Position.y) + ") "; }
            }
            rep.Check("all " + spec.Markers.Count + " markers exist as named transforms and have ground within 2 cm below them (ray from above)", missing == 0 && noGround == 0, bad.Length == 0 ? "ok" : bad);
            bool carLayer = false;
            foreach (Collider c in w.Root.GetComponentsInChildren<Collider>()) if (c.gameObject.layer == VehiclePhysicsAdapter.CarLayer) carLayer = true;
            rep.Check("no world collider is on the Car layer (the wheel rays ignore that layer)", !carLayer);
            // generated layout tables (the map script and later tickets read these)
            var cl = rep.Table("centre_line", "s_m", "x", "y", "z", "heading_deg", "slope");
            for (float s = 0f; s < tr.Length; s += 10f)
            {
                tr.Sample(s, out Vector2 q, out float psi);
                cl.Add(F(s), F(q.x), F(el.HeightAt(s) + PlaygroundSpec.RoadYOffset), F(q.y), F(psi * Mathf.Rad2Deg), F(el.SlopeAt(s)));
            }
            var secT = rep.Table("road_sections", "name", "s_from_m", "s_to_m", "surface");
            foreach (PgSection sec in spec.Sections) secT.Add(sec.Name, F(sec.S0), F(sec.S1), sec.Surface.Id);
            var boxT = rep.Table("boxes", "name", "centre_x", "centre_z", "size_x", "size_z", "top_y", "surface");
            foreach (PgBox b in spec.Boxes) boxT.Add(b.Name, F(b.Centre.x), F(b.Centre.y), F(b.Size.x), F(b.Size.y), F(b.TopY), b.Surface != null ? b.Surface.Id : (b.Wall ? "wall" : "-"));
            var segT = rep.Table("track_segments", "name", "kind", "radius_m", "angle_deg", "length_m", "s_from_m");
            foreach (PgTrack.Seg g in tr.Segs) segT.Add(g.Name, g.Kind.ToString(), F(g.Radius), F(g.AngleRad * Mathf.Rad2Deg), F(g.Length), F(g.S0));
            rep.notes.Add("island centre " + Fmt(new Vector3(spec.IslandCentre.x, 0f, spec.IslandCentre.y)) + ", island radius " + PlaygroundSpec.IslandRadius + " m, kerb " + PlaygroundSpec.KerbHeight + " m, ring radius " + PlaygroundSpec.RingRadius + " m, hairpin centre " + Fmt(new Vector3(spec.HairpinCentre.x, 0f, spec.HairpinCentre.y)));
            rep.notes.Add("the markers section of this report is generated from PlaygroundSpec; nothing is hand-edited");
            yield break;
        }

        static Vector3 MarkerPoint(PgMarker m) { return new Vector3(m.Position.x, m.Position.y, m.Position.z); }

        // ------------------------------------------------------------------ surface: per-wheel SurfaceInfo handed to the plugin

        IEnumerator Surface(PlaygroundReport rep)
        {
            var table = rep.Table("surface_per_wheel", "patch", "marker", "expected", "FL", "FR", "RL", "RR", "steps", "wheel_steps_wrong", "wheel_steps_without_contact");
            bool allOk = true;
            foreach (string[] p in PlaygroundSpec.SurfacePatches)
            {
                PgMarker m = spec.Marker(p[1]);
                SurfaceInfo exp = PgSurface.ById(p[2]).ToInfo();
                yield return SurfaceCase(rep, table, p[0], m, new[] { exp, exp, exp, exp }, p[2]);
            }
            // straddle: left wheels (FL, RL) on the wet patch, right wheels (FR, RR) on the pad -> per-wheel values differ
            SurfaceInfo wet = PgSurface.Wet.ToInfo(), dry = PgSurface.Dry.ToInfo();
            yield return SurfaceCase(rep, table, "straddle_wet_left_dry_right", spec.Marker("Marker_Surface_Straddle"), new[] { wet, dry, wet, dry }, "FL,RL wet | FR,RR dry");
            foreach (PgRow r in table.rows) allOk &= r.cells[8] == "0" && r.cells[9] == "0";
            rep.Check("all " + table.rows.Count + " cases: the SurfaceInfo of every wheel equals the patch's SurfaceTag on every observed step", allOk, allOk ? "no mismatch" : "see table surface_per_wheel");
        }

        IEnumerator SurfaceCase(PlaygroundReport rep, PgTable table, string patch, PgMarker m, SurfaceInfo[] expected, string expText)
        {
            PgCar car = SpawnAt(m, Vector3.zero, 0f, false, false);
            int steps = 0, wrong = 0, noContact = 0;
            var first = new string[4];
            car.ad.StepObserver = s =>
            {
                steps++;
                if (steps < 5) return;
                for (int i = 0; i < 4; i++)
                {
                    WheelContact c = s.Contacts[i];
                    if (!c.InContact) { noContact++; continue; }
                    if (first[i] == null) first[i] = Name(c.Surface);
                    if (!SameSurface(c.Surface, expected[i])) wrong++;
                }
            };
            yield return WaitSteps(car, 110);
            car.ad.StepObserver = null;
            table.Add(patch, m.Name, expText, first[0], first[1], first[2], first[3], steps.ToString(), wrong.ToString(), noContact.ToString());
            rep.Check("surface case '" + patch + "': all four wheels in contact on every step and SurfaceInfo as expected (" + expText + ")", steps >= 100 && wrong == 0 && noContact == 0,
                "steps " + steps + ", wrong wheel-steps " + wrong + ", wheel-steps without contact " + noContact + ", first seen FL/FR/RL/RR " + first[0] + "/" + first[1] + "/" + first[2] + "/" + first[3]);
            if (patch.StartsWith("straddle")) rep.Check("straddle: the four wheels do not all see the same surface (values are per wheel, not per car)", first[0] != first[1] && first[0] == first[2] && first[1] == first[3], first[0] + " | " + first[1]);
        }

        // ------------------------------------------------------------------ friction: the surface has an effect on the physics

        IEnumerator Friction(PlaygroundReport rep)
        {
            const float v0 = 15f;
            var table = rep.Table("braking_from_15_mps", "lane", "surface", "start_speed_mps", "stop_distance_m", "stop_time_s", "mean_decel_mps2");
            float[] dist = new float[2], time = new float[2];
            string[] lanes = { "Marker_Brake_Dry_Start", "Marker_Brake_Wet_Start" };
            string[] surf = { PgSurface.Dry.Id, PgSurface.Wet.Id };
            for (int k = 0; k < 2; k++)
            {
                PgMarker m = spec.Marker(lanes[k]);
                PgCar car = SpawnAt(m, m.Rotation * Vector3.forward * v0, 0f, false, false);
                car.ad.Input = new DriverInput { Brake = 1f };
                Vector3 p0 = Vector3.zero;
                int steps = 0;
                bool stopped = false;
                float startSpeed = 0f;
                car.ad.StepObserver = s =>
                {
                    steps++;
                    if (steps == 1) { p0 = s.Position; startSpeed = s.LinearVelocityWorld.magnitude; }
                    if (!stopped && steps > 3 && s.LinearVelocityWorld.magnitude < 0.2f)
                    {
                        stopped = true;
                        dist[k] = Vector2.Distance(new Vector2(s.Position.x, s.Position.z), new Vector2(p0.x, p0.z));
                        time[k] = steps * dt;
                    }
                };
                yield return WaitUntil(() => stopped || steps > 700, 120f);
                car.ad.StepObserver = null;
                table.Add(lanes[k], surf[k], F(startSpeed), F(dist[k]), F(time[k]), stopped ? F(startSpeed / Mathf.Max(0.01f, time[k])) : "-");
                rep.Check("braking on " + surf[k] + " from " + v0 + " m/s with the same full brake input: the car stops", stopped && startSpeed > v0 - 1f, "start speed " + F(startSpeed) + " m/s, stop distance " + F(dist[k]) + " m in " + F(time[k]) + " s");
                rep.Metric("stop_distance_" + surf[k], dist[k], "m");
                rep.Metric("stop_time_" + surf[k], time[k], "s");
            }
            float ratio = dist[1] / Mathf.Max(0.01f, dist[0]);
            rep.Metric("wet_over_dry_stop_distance_ratio", ratio);
            rep.Check("friction has an effect: the wet stopping distance (" + F(dist[1]) + " m) is longer than the dry one (" + F(dist[0]) + " m), ratio " + F(ratio), dist[1] > dist[0] + 0.5f && ratio >= 1.05f);
            rep.notes.Add("TestRig caps traction at mu * FrictionScale * load per wheel; under braking the rear wheels saturate first, so the distance ratio is smaller than 1 / 0.7 (the load transfer is part of the model)");
        }

        // ------------------------------------------------------------------ drop: no falling through anywhere, settles at the ride height

        IEnumerator Drop(PlaygroundReport rep)
        {
            const float lift = 0.35f;
            var table = rep.Table("drops_from_0.35m", "marker", "element", "ground_under_wheels_y", "origin_y", "origin_over_ground_mean", "expected", "tolerance", "min_origin_y_minus_ground", "wheels_in_contact_end", "end_speed_mps", "pass");
            int pass = 0;
            long rejected = 0;
            foreach (string name in PlaygroundSpec.DropMarkers)
            {
                PgMarker m = spec.Marker(name);
                PgCar car = SpawnAt(m, Vector3.zero, lift, false, false);
                car.ad.Input = new DriverInput { Brake = 1f };   // keeps the car on the slopes
                int steps = 0, tailSteps = 0, minWheels = 4;
                bool finite = true;
                float minY = float.MaxValue, sumG = 0f, sumO = 0f, endSpeed = 0f;
                int inContactEnd = 0;
                car.ad.StepObserver = s =>
                {
                    steps++;
                    finite &= float.IsFinite(s.Position.x) && float.IsFinite(s.Position.y) && float.IsFinite(s.Position.z) && float.IsFinite(s.LinearVelocityWorld.x) && float.IsFinite(s.LinearVelocityWorld.y);
                    minY = Mathf.Min(minY, s.Position.y);
                    if (steps > 120)
                    {
                        float g = 0f; int n = 0;
                        for (int i = 0; i < 4; i++) if (s.Contacts[i].InContact) { g += (s.Position + s.Rotation * W(s.Contacts[i].PointBody)).y; n++; }
                        if (n > 0) { sumG += g / n; sumO += s.Position.y; tailSteps++; }
                        minWheels = Mathf.Min(minWheels, n);
                        inContactEnd = n;
                        endSpeed = s.LinearVelocityWorld.magnitude;
                    }
                };
                yield return WaitSteps(car, 160);
                car.ad.StepObserver = null;
                rejected += car.ad.Stats.RejectedSteps;
                float gm = tailSteps > 0 ? sumG / tailSteps : float.NaN, om = tailSteps > 0 ? sumO / tailSteps : float.NaN;
                float rel = om - gm;
                bool rough = m.Element.StartsWith("bump") || m.Element.StartsWith("roundabout_kerb") || m.Element.StartsWith("hairpin") || m.Element.StartsWith("hill");
                float tol = rough ? 0.05f : 0.02f;
                bool fallThrough = !(minY > gm + game.StaticY - 0.2f);
                bool ok = finite && tailSteps > 20 && !fallThrough && Mathf.Abs(rel - game.StaticY) <= tol && minWheels >= (m.Element.StartsWith("roundabout_kerb") ? 3 : 4) && endSpeed < 0.6f;
                if (ok) pass++;
                table.Add(name, m.Element, F(gm), F(om), F(rel), F(game.StaticY), F(tol), F(minY - gm), inContactEnd + " (min " + minWheels + ")", F(endSpeed), ok ? "pass" : "FAIL");
                rep.Check("drop at " + name + " (" + m.Element + "): finite, never below the ground (min origin y " + F(minY) + "), settles at the ride height (origin " + F(rel) + " m over the mean wheel contact, expected " + F(game.StaticY) + " +- " + F(tol) + "), wheels in contact >= 3, end speed < 0.6 m/s",
                    ok, "min wheels in contact " + minWheels + ", end speed " + F(endSpeed) + " m/s, ground " + F(gm) + " m");
                Destroy(car.go);
                cars.Remove(car);
                yield return null;
            }
            rep.Metric("drop_points", PlaygroundSpec.DropMarkers.Length); rep.Metric("drop_points_passed", pass); rep.Metric("adapter_rejected_steps", rejected);
            rep.Check("at least 10 drop points, one per element: flat area, hill slope up/crest/slope down, bumps (ridge, between, large), roundabout ring / island top / kerb edge, hairpin and every surface", PlaygroundSpec.DropMarkers.Length >= 10 && pass == PlaygroundSpec.DropMarkers.Length, pass + " of " + PlaygroundSpec.DropMarkers.Length + " passed");
            rep.Check("the adapter rejected no step during the drops", rejected == 0, rejected + " rejected");
            rep.notes.Add("ride height: the TestRig static compression g/(2 pi f)^2 puts the body origin 0.110 m below the design height (RG-023); the reference is the mean world height of the four wheel contacts, so slopes and uneven ground are comparable");
        }

        // ------------------------------------------------------------------ lap: PathBot through the real input pipeline over every element

        sealed class Zone
        {
            public string name; public float s0, s1;
            public float entryTime = -1f, entrySpeed, maxSpeed, maxOffset; public int minWheels = 4;
        }

        IEnumerator Lap(PlaygroundReport rep)
        {
            TestCircuit circuit = spec.ToCircuit();
            PgElevation el = spec.Elevation;
            PgCar car = SpawnAt(spec.Marker("Marker_Spawn"), Vector3.zero, 0f, true, true);
            InputSettings settings = Settings();
            car.pipe.SetMode(InputDeviceMode.Keyboard);
            var bot = new PathBot(circuit);
            IBotDevice dev = new KeyboardBotDevice(car.kb, KeyboardMap.From(settings.keyboard));

            var zones = new List<Zone>
            {
                new Zone { name = "pad_run", s0 = 0f, s1 = spec.Track.Segs[PgTrack.SegCornerR1].S0 },
                new Zone { name = "corner_right_1", s0 = spec.Track.Segs[PgTrack.SegCornerR1].S0, s1 = spec.Track.Segs[PgTrack.SegHill].S0 },
                new Zone { name = "hill", s0 = el.HillStart, s1 = el.HillStart + PgElevation.HillLength },
                new Zone { name = "hill_crest", s0 = el.HillStart + PgElevation.HillRampIn + PgElevation.HillUp, s1 = el.HillStart + PgElevation.HillRampIn + PgElevation.HillUp + PgElevation.HillCrest },
                new Zone { name = "roundabout_quarter", s0 = spec.Track.Segs[PgTrack.SegRoundabout].S0, s1 = spec.Track.Segs[PgTrack.SegBumps].S0 },
                new Zone { name = "bumps", s0 = el.BumpZoneStart, s1 = el.BumpZoneEnd },
                new Zone { name = "corner_right_2", s0 = spec.Track.Segs[PgTrack.SegCornerR2].S0, s1 = spec.Track.Segs[PgTrack.SegSBend].S0 },
                new Zone { name = "corner_left_1", s0 = spec.Track.Segs[PgTrack.SegCornerL1].S0, s1 = spec.Track.Segs[PgTrack.SegWet].S0 },
                new Zone { name = "wet", s0 = spec.Sections[1].S0, s1 = spec.Sections[1].S1 },
                new Zone { name = "corner_right_3", s0 = spec.Track.Segs[PgTrack.SegCornerR3].S0, s1 = spec.Track.Segs[PgTrack.SegGravel].S0 },
                new Zone { name = "gravel", s0 = spec.Sections[3].S0, s1 = spec.Sections[3].S1 },
                new Zone { name = "hairpin", s0 = spec.Track.Segs[PgTrack.SegHairpin].S0, s1 = spec.Track.Segs[PgTrack.SegHairpin + 1].S0 },
                new Zone { name = "corner_left_2", s0 = spec.Track.Segs[PgTrack.SegCornerL2].S0, s1 = spec.Track.Segs[PgTrack.SegCornerL2 + 1].S0 },
                new Zone { name = "run_in", s0 = spec.Track.Segs[PgTrack.SegCornerL2 + 1].S0, s1 = spec.Track.Length },
            };

            bool done = false, aborted = false, allFinite = true;
            int steps = 0, minWheels = 4;
            float maxSpeed = 0f, maxOffset = 0f;
            double lapTime = 0.0;
            bool completed = false;
            car.ad.StepObserver = s =>
            {
                if (done) return;
                steps++;
                double simT = steps * (double)dt;
                BotCommand cmd = bot.Decide(s);
                dev.Apply(in cmd, car.pipe);
                float speed = s.State.LinearVelocityBody.Z;
                maxSpeed = Mathf.Max(maxSpeed, speed);
                maxOffset = Mathf.Max(maxOffset, Mathf.Abs(bot.LastOffsetM));
                minWheels = Mathf.Min(minWheels, s.WheelsInContact);
                if (!float.IsFinite(s.Position.x) || !float.IsFinite(s.Position.y) || !float.IsFinite(s.Position.z)) { allFinite = false; aborted = true; done = true; return; }
                if (s.Faulted) { aborted = true; done = true; return; }
                float prog = bot.Progress;
                foreach (Zone z in zones)
                {
                    if (prog < z.s0 || prog >= z.s1) continue;
                    if (z.entryTime < 0f) { z.entryTime = (float)simT; z.entrySpeed = speed; }
                    z.maxSpeed = Mathf.Max(z.maxSpeed, speed);
                    z.maxOffset = Mathf.Max(z.maxOffset, Mathf.Abs(bot.LastOffsetM));
                    z.minWheels = Mathf.Min(z.minWheels, s.WheelsInContact);
                }
                if (prog >= circuit.Length) { completed = true; lapTime = simT; done = true; }
                if (simT > LapTimeLimitS) done = true;
            };
            yield return WaitUntil(() => done, 900f);
            car.ad.StepObserver = null;
            dev.Release();

            AdapterStats a = car.ad.Stats;
            PlaygroundSession se = car.session;
            var table = rep.Table("lap_zones", "zone", "s_from_m", "s_to_m", "entry_time_s", "entry_speed_mps", "max_speed_mps", "min_wheels_in_contact", "max_offset_from_centre_line_m");
            foreach (Zone z in zones) table.Add(z.name, F(z.s0), F(z.s1), z.entryTime < 0f ? "-" : F(z.entryTime), F(z.entrySpeed), F(z.maxSpeed), z.entryTime < 0f ? "-" : z.minWheels.ToString(), F(z.maxOffset));
            Zone crest = zones.Find(z => z.name == "hill_crest"), bumps = zones.Find(z => z.name == "bumps");
            rep.Metric("lap_time", lapTime, "s"); rep.Metric("circuit_length", circuit.Length, "m"); rep.Metric("wall_contact_events", car.walls.Enter); rep.Metric("wall_contact_steps", car.walls.Stay);
            rep.Metric("min_wheels_in_contact_crest", crest.minWheels); rep.Metric("min_wheels_in_contact_bumps", bumps.minWheels); rep.Metric("min_wheels_in_contact_lap", minWheels);
            rep.Metric("adapter_rejected_steps", a.RejectedSteps); rep.Metric("adapter_auto_resets", a.AutoResets); rep.Metric("teleports", a.Teleports); rep.Metric("max_offset_from_centre_line", maxOffset, "m");
            rep.Metric("max_speed", maxSpeed, "m/s"); rep.Metric("gates_touched", se.GateTouches); rep.Metric("steps_with_no_wheel_contact", a.StepsWithoutAnyContact);
            rep.Check("the lap is completed (cumulative arc length along the centre line, no shortcut) within " + LapTimeLimitS + " s of simulated time", completed && !aborted, "lap time " + F(lapTime) + " s, progress " + F(bot.Progress) + " of " + F(circuit.Length) + " m, simulated " + F(steps * dt) + " s");
            rep.Check("no reset was needed: no teleport, no automatic reset (fall / roll), no adapter plugin reset, no rejected step, no fault latch", a.Teleports == 0 && se.FallResets == 0 && se.RollResets == 0 && a.AutoResets == 0 && a.RejectedSteps == 0 && !a.Faulted,
                "teleports " + a.Teleports + ", session resets " + (se.FallResets + se.RollResets) + ", adapter resets " + a.AutoResets + ", rejected " + a.RejectedSteps + ", faulted " + a.Faulted);
            rep.Check("wall contacts: none (barrier and tyre wall events reported: " + car.walls.Enter + ", contact steps " + car.walls.Stay + ")", car.walls.Enter == 0, car.walls.Enter + " events");
            rep.Check("the car stayed on the road all lap (max " + F(maxOffset) + " m from the centre line, road half width " + PlaygroundSpec.RoadHalfWidth + " m) and every value stayed finite", allFinite && maxOffset < PlaygroundSpec.RoadHalfWidth + 0.5f, "max offset " + F(maxOffset));
            rep.Check("WheelsInContact never below 2 on the crest (min " + crest.minWheels + ") and in the bump section (min " + bumps.minWheels + "); lap minimum " + minWheels, crest.entryTime >= 0f && bumps.entryTime >= 0f && crest.minWheels >= 2 && bumps.minWheels >= 2, "crest " + crest.minWheels + ", bumps " + bumps.minWheels + ", lap " + minWheels);
            rep.Check("every zone of the playground was driven (hill, crest, roundabout, bumps, corners both ways, wet, gravel, hairpin)", zones.TrueForAll(z => z.entryTime >= 0f), zones.FindAll(z => z.entryTime < 0f).Count + " zones not entered");
            rep.Check("the session counted the gates in order: all " + spec.Checkpoints.Count + " checkpoints touched and the start/finish line crossed once more (laps " + se.Laps + ", touches " + se.GateTouches + ")", se.Laps == 1 && se.GateTouches >= spec.Checkpoints.Count, "laps " + se.Laps + ", touches " + se.GateTouches + ", last lap " + F(se.LastLapS) + " s");
            rep.Check("the adapter had to sanitize no DriverInput", a.DriverInputSanitized == 0, a.DriverInputSanitized + " sanitized steps");
            rep.notes.Add("keyboard bot (PathBot from RG-031, read-only): closed-loop key presses through KeyboardSource and the ramp processing; the target speed profile comes from PlaygroundSpec.ToCircuit (curvature plus caps: bumps 6.5 m/s, hill 12 m/s, wet / gravel 10 m/s)");
        }

        // ------------------------------------------------------------------ reset: manual (R) and automatic

        bool RoadUnder(Vector3 p, out string surface)
        {
            surface = "none";
            if (!UPhysics.Raycast(p + Vector3.up * 1f, Vector3.down, out RaycastHit hit, 3f, ~(1 << VehiclePhysicsAdapter.CarLayer), QueryTriggerInteraction.Ignore)) return false;
            if (!hit.collider.TryGetComponent(out SurfaceTag tag)) return false;
            surface = Name(tag.ToSurfaceInfo());
            return tag.kind == SurfaceKind.Asphalt;
        }

        void EvalReset(PlaygroundReport rep, PgTable table, string label, PgCar car, Vector3 expPos, Quaternion expRot, double secondsToReset, string extra)
        {
            Vector3 p = car.rb.position;
            float horiz = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(expPos.x, expPos.z));
            float dy = p.y - expPos.y;
            float upY = (car.rb.rotation * Vector3.up).y;
            float yawErr = Mathf.Abs(Mathf.DeltaAngle(car.rb.rotation.eulerAngles.y, expRot.eulerAngles.y));
            float speed = car.rb.linearVelocity.magnitude;
            bool road = RoadUnder(p, out string surf);
            bool ok = upY >= 0.98f && speed < 0.05f && horiz < 1.0f && Mathf.Abs(dy) < 0.08f && yawErr < 5f && road;
            table.Add(label, F(secondsToReset), F(horiz), F(dy), F(yawErr), F(upY), F(speed), surf, ok ? "pass" : "FAIL");
            rep.Check(label + ": 1 s after the reset the car is upright (up.y " + F(upY) + "), on the road (" + surf + "), speed " + F(speed) + " m/s < 0.05, " + F(horiz) + " m and " + F(yawErr) + " deg from the reset pose" + extra, ok,
                "horizontal error " + F(horiz) + " m, height error " + F(dy) + " m, yaw error " + F(yawErr) + " deg");
        }

        IEnumerator PressReset(PgCar car, KeyboardMap map)
        {
            car.kb.Press(map.Reset[0]);
            yield return null;
            car.kb.Release(map.Reset[0]);
        }

        IEnumerator ResetScenarios(PlaygroundReport rep)
        {
            KeyboardMap map = KeyboardMap.From(Settings().keyboard);
            var table = rep.Table("resets", "situation", "seconds_to_reset", "horizontal_error_m", "height_error_m", "yaw_error_deg", "up_y", "speed_mps", "surface", "result");
            PgMarker spawn = spec.Marker("Marker_Spawn");
            PlaygroundSpec.Pose(spawn, game.StaticY, out Vector3 spawnPos, out Quaternion spawnRot);

            // ---- manual reset 1: off track (grass), no checkpoint yet -> spawn
            {
                PgCar car = SpawnAt(spec.Marker("Marker_Surface_Grass"), Vector3.zero, 0f, true, true);
                car.pipe.SetMode(InputDeviceMode.Keyboard);
                yield return WaitSteps(car, 60);
                int t0 = car.ad.Stats.Teleports;
                long s0 = car.ad.Stats.FixedSteps;
                yield return PressReset(car, map);
                yield return WaitUntil(() => car.ad.Stats.Teleports > t0, 10f);
                long sReset = car.ad.Stats.FixedSteps;
                yield return WaitSteps(car, 50);
                rep.Check("manual reset (R) off track: exactly one teleport requested by the key press", car.ctl.ResetsRequested == 1 && car.ad.Stats.Teleports == t0 + 1, "requests " + car.ctl.ResetsRequested + ", teleports " + car.ad.Stats.Teleports);
                EvalReset(rep, table, "manual reset off track (on grass, no checkpoint passed -> spawn)", car, spawnPos, spawnRot, (sReset - s0) * (double)dt, "");
                Destroy(car.go); cars.Remove(car);
                yield return null;
            }

            // ---- manual reset 2: against the barrier -> spawn
            {
                PgCar car = SpawnAt(spec.Marker("Marker_Barrier_Approach"), Vector3.zero, 0f, true, true);
                car.pipe.SetMode(InputDeviceMode.Keyboard);
                car.kb.Press(map.Throttle[0]);
                float speedBeforeHit = 0f;
                car.ad.StepObserver = st => { if (car.walls.Enter == 0) speedBeforeHit = Mathf.Max(speedBeforeHit, st.LinearVelocityWorld.magnitude); };
                yield return WaitUntil(() => car.walls.Enter > 0, 60f);
                bool hitWall = car.walls.Enter > 0;
                float speedAtHit = speedBeforeHit;
                car.ad.StepObserver = null;
                car.kb.Release(map.Throttle[0]);
                yield return WaitSteps(car, 30);
                rep.Check("the barrier test drove into the wall (hull contact event, speed just before the contact " + F(speedAtHit) + " m/s)", hitWall && speedAtHit > 5f && car.rb.position.z > 40f, "wall events " + car.walls.Enter + ", z " + F(car.rb.position.z));
                int t0 = car.ad.Stats.Teleports;
                long s0 = car.ad.Stats.FixedSteps;
                yield return PressReset(car, map);
                yield return WaitUntil(() => car.ad.Stats.Teleports > t0, 10f);
                long sReset = car.ad.Stats.FixedSteps;
                yield return WaitSteps(car, 50);
                EvalReset(rep, table, "manual reset against the barrier (no checkpoint passed -> spawn)", car, spawnPos, spawnRot, (sReset - s0) * (double)dt, "");
                Destroy(car.go); cars.Remove(car);
                yield return null;
            }

            // ---- manual reset 3: after a checkpoint -> that checkpoint
            {
                const int cpIndex = 2;
                PgCheckpoint cp = spec.Checkpoints[cpIndex];
                PgMarker before = AtS(cp.S - 14f);
                PgCar car = SpawnAt(before, before.Rotation * Vector3.forward * 8f, 0f, true, true);
                car.pipe.SetMode(InputDeviceMode.Keyboard);
                car.kb.Press(map.Throttle[0]);
                yield return WaitUntil(() => car.session.LastCheckpoint == cpIndex, 30f);
                car.kb.Release(map.Throttle[0]);
                rep.Check("driving through the gate " + cp.Name + " makes it the last checkpoint", car.session.LastCheckpoint == cpIndex, "last checkpoint index " + car.session.LastCheckpoint);
                yield return WaitSteps(car, 10);
                // scripted displacement: the harness drops the car on the grass, far from every gate
                PlaygroundSpec.Pose(spec.Marker("Marker_Surface_Grass"), game.StaticY, out Vector3 gp, out Quaternion gr);
                int t0 = car.ad.Stats.Teleports;
                car.ad.RequestTeleport(gp, gr, Vector3.zero, Vector3.zero);
                yield return WaitUntil(() => car.ad.Stats.Teleports > t0, 10f);
                yield return WaitSteps(car, 30);
                int t1 = car.ad.Stats.Teleports;
                long s0 = car.ad.Stats.FixedSteps;
                yield return PressReset(car, map);
                yield return WaitUntil(() => car.ad.Stats.Teleports > t1, 10f);
                long sReset = car.ad.Stats.FixedSteps;
                yield return WaitSteps(car, 50);
                PlaygroundSpec.Pose(cp, game.StaticY, out Vector3 cpPos, out Quaternion cpRot);
                EvalReset(rep, table, "manual reset after passing " + cp.Name + " (-> that checkpoint)", car, cpPos, cpRot, (sReset - s0) * (double)dt, "");
                Destroy(car.go); cars.Remove(car);
                yield return null;
            }

            // ---- automatic reset 1: scripted fall below the world -> spawn
            {
                PgCar car = SpawnAt(spawn, Vector3.zero, 0f, true, true);
                car.pipe.SetMode(InputDeviceMode.Keyboard);
                yield return WaitSteps(car, 30);
                int t0 = car.ad.Stats.Teleports;
                float triggerY = float.NaN;
                car.session.OnAutoReset = reason => triggerY = car.rb.position.y;
                car.ad.RequestTeleport(new Vector3(350f, 3f, 300f), Quaternion.identity, Vector3.zero, Vector3.zero);   // beyond the ground slab (x up to 300, z up to 200)
                yield return WaitUntil(() => car.session.FallResets > 0, 20f);
                long sFall = car.ad.Stats.FixedSteps;
                float minY = triggerY;
                yield return WaitUntil(() => car.ad.Stats.Teleports > t0 + 1, 10f);
                long sReset = car.ad.Stats.FixedSteps;
                yield return WaitSteps(car, 50);
                rep.Check("automatic reset after a fall: triggered below y = " + PlaygroundSpec.FallResetY + " m (reason '" + car.session.LastAutoReason + "', fall resets " + car.session.FallResets + ", lowest y seen " + F(minY) + ")", car.session.FallResets == 1 && car.session.LastAutoReason == "fall" && minY <= PlaygroundSpec.FallResetY + 1f, "fall resets " + car.session.FallResets);
                EvalReset(rep, table, "automatic reset after a fall below the world (-> spawn)", car, spawnPos, spawnRot, (sReset - sFall) * (double)dt, "");
                Destroy(car.go); cars.Remove(car);
                yield return null;
            }

            // ---- automatic reset 2: scripted roll-over (upside down for more than 3 s) -> spawn
            {
                PgCar car = SpawnAt(spec.Marker("Marker_Pad_Flat_A"), Vector3.zero, 0f, true, true);
                car.pipe.SetMode(InputDeviceMode.Keyboard);
                yield return WaitSteps(car, 30);
                PlaygroundSpec.Pose(spec.Marker("Marker_Pad_Flat_A"), game.StaticY, out Vector3 fp, out Quaternion fr);
                int t0 = car.ad.Stats.Teleports;
                car.ad.RequestTeleport(fp + Vector3.up * 1.5f, fr * Quaternion.Euler(0f, 0f, 180f), Vector3.zero, Vector3.zero);   // on its roof
                yield return WaitUntil(() => car.ad.Stats.Teleports > t0, 10f);
                long sFlip = car.ad.Stats.FixedSteps;
                yield return WaitSteps(car, 50);
                float upAfter1S = (car.rb.rotation * Vector3.up).y;
                rep.Check("the scripted roll-over leaves the car on its roof (up.y " + F(upAfter1S) + " one second after the flip): it does not right itself", upAfter1S < -0.9f, "up.y " + F(upAfter1S));
                yield return WaitUntil(() => car.session.RollResets > 0, 20f);
                float timerAtReset = car.session.LastUpsideDownS;
                float sinceFlip = (car.ad.Stats.FixedSteps - sFlip) * dt;
                yield return WaitUntil(() => car.ad.Stats.Teleports > t0 + 1, 10f);
                long sReset = car.ad.Stats.FixedSteps;
                yield return WaitSteps(car, 50);
                rep.Check("automatic reset after a roll-over: fires once the car has been upside down for more than " + PlaygroundSession.UpsideDownLimitS + " s (timer " + F(timerAtReset) + " s at the reset, " + F(sinceFlip) + " s after the flip)",
                    car.session.RollResets == 1 && car.session.LastAutoReason == "roll" && timerAtReset > PlaygroundSession.UpsideDownLimitS && timerAtReset < PlaygroundSession.UpsideDownLimitS + 0.1f,
                    "roll resets " + car.session.RollResets + ", timer " + F(timerAtReset) + " s");
                EvalReset(rep, table, "automatic reset after a roll-over (-> spawn)", car, spawnPos, spawnRot, (sReset - sFlip) * (double)dt, "");
                Destroy(car.go); cars.Remove(car);
                yield return null;
            }
            rep.notes.Add("manual resets press R on the fake keyboard of the real InputPipeline / InputController; every reset is RequestTeleport with zero velocity; 'seconds_to_reset' is the simulated time from the trigger (key press, fall start, flip) to the teleport");
        }
    }
}
