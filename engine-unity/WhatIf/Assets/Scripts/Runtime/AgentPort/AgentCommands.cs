#if !NIGHTRACER_RETAIL
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.Streaming;
using UnityEngine;
using UnityEngine.SceneManagement;
using UPhysics = UnityEngine.Physics;
using WG = NightRacer.WorldGen;

namespace NightRacer.AgentPort
{
    public sealed class AgentCall
    {
        public readonly AgentPort Port;
        public readonly IAgentHost Host;
        public readonly long Id;
        public readonly string Cmd;
        public readonly string[] Args;
        public readonly JW Out = new JW(1024);
        public readonly Stopwatch Watch;
        public string Error;
        public bool Cancelled;
        public AgentCall(AgentPort port, AgentRequest req, Stopwatch watch)
        {
            Port = port; Host = port.Host; Id = req.id; Cmd = req.cmd; Args = req.args ?? new string[0]; Watch = watch;
            Out.Obj().KI("id", Id).KB("ok", true).KS("cmd", Cmd);
        }
        // `--name value` option among the args, else def
        public string Opt(string name, string def = null) { for (int i = 0; i < Args.Length - 1; i++) if (Args[i] == name) return Args[i + 1]; return def; }
        public bool Flag(string name) { return Array.IndexOf(Args, name) >= 0; }
        // positional arg k (options and their values skipped)
        public string Pos(int k)
        {
            int n = 0;
            for (int i = 0; i < Args.Length; i++)
            {
                if (Args[i].StartsWith("--", StringComparison.Ordinal)) { if (i + 1 < Args.Length && !Args[i + 1].StartsWith("--", StringComparison.Ordinal) && OptTakesValue(Args[i])) i++; continue; }
                if (n++ == k) return Args[i];
            }
            return null;
        }
        static bool OptTakesValue(string o) { return o != "--components"; }
    }

    public sealed class AgentCommand
    {
        public string Usage, Help;
        public Func<AgentCall, IEnumerator> Run;
    }

    // RG-124: the fixed command table. JSON in -> JSON out; failures set call.Error and become {"ok": false, "error": ...}.
    public static class AgentCommands
    {
        public static readonly Dictionary<string, AgentCommand> Table = new Dictionary<string, AgentCommand>
        {
            { "help", new AgentCommand { Usage = "help", Help = "this table and the set/get keys", Run = Help } },
            { "state", new AgentCommand { Usage = "state", Help = "compact state: car, camera, surface, nearest worldgen node/edge, sectors, fps p50/p95 (2 s), log errors since the last state, paused, timescale", Run = State } },
            { "tree", new AgentCommand { Usage = "tree [path] [--depth n] [--components] [--max-nodes n] [--max-bytes n]", Help = "live hierarchy from a path ('/' = scene roots; segments are exact GameObject names); depth default 2; world position for depth <= 1; budget 2000 nodes / 200 kB -> truncated", Run = Tree } },
            { "teleport", new AgentCommand { Usage = "teleport x,y,z[,yawDeg] | node:<id> | spawn:<name> [--settle s]", Help = "moves the car (streams the destination first), answers after it settled (|v| < 0.3 m/s, >= 3 wheels, 0.3 s) or after --settle (default 5 s)", Run = Teleport } },
            { "drive", new AgentCommand { Usage = "drive <throttle 0..1> <steer -1..1> <brake 0..1> <seconds 0..120>", Help = "input override for the given game seconds, then zero input and the state (--stream-run agent only)", Run = Drive } },
            { "stop", new AgentCommand { Usage = "stop", Help = "cancels a running drive (taken even while the drive is busy), zero input", Run = Stop } },
            { "wait", new AgentCommand { Usage = "wait <seconds 0..120>", Help = "waits real seconds, then the state", Run = Wait } },
            { "shot", new AgentCommand { Usage = "shot <name> [x,y,z,yaw,pitch] [--size WxH]", Help = "PNG into <ReportDir>/agent-shots/<name>.png from the current camera or a fixed pose (sectors at the pose are streamed first)", Run = Shot } },
            { "set", new AgentCommand { Usage = "set <key> <value>", Help = "keys: timescale 0.05..10 | paused true/false | fps-cap vsync/0/10..240 | camera chase/bumper/free", Run = Set } },
            { "get", new AgentCommand { Usage = "get [key]", Help = "one key of the set table, or all of them", Run = Get } },
            { "log", new AgentCommand { Usage = "log [n]", Help = "last n (default 20, max 500) player log lines with level", Run = Log } },
            { "quit", new AgentCommand { Usage = "quit", Help = "normal finish: the report is written, the player exits (--stream-run agent / manual)", Run = Quit } },
            // RG-230 vegetation lab (--planet-veg-lab); every veg.* command answers the error "no veg lab" outside the lab
            { "veg.reload", new AgentCommand { Usage = "veg.reload", Help = "re-reads lab.json + the species directories, rebuilds meshes / textures / layout without a restart; answers when the lab is complete again (ms)", Run = VegReload } },
            { "veg.layer", new AgentCommand { Usage = "veg.layer <bark|leaves|impostor|shrub|grass|shadow> on|off", Help = "one vegetation layer on / off", Run = VegLayer } },
            { "veg.config", new AgentCommand { Usage = "veg.config <all|no_leaves|no_grass|no_shadows|impostors_only|nothing>", Help = "a bench layer configuration", Run = VegConfig } },
            { "veg.quality", new AgentCommand { Usage = "veg.quality low|medium|high|ultra", Help = "RG-225 grass level + tree distance set (low -> low set, else the max set)", Run = VegQuality } },
            { "veg.density", new AgentCommand { Usage = "veg.density <zone> <0..2>", Help = "instance density factor of a lab zone (re-layout)", Run = VegDensity } },
            { "veg.dist", new AgentCommand { Usage = "veg.dist <species> lod0,lod1,far", Help = "LOD / far distances (m) of one species, lod1 0 = no LOD1", Run = VegDist } },
            { "veg.only", new AgentCommand { Usage = "veg.only <species|*>", Help = "draw one species only (* = all)", Run = VegOnly } },
            { "veg.pose", new AgentCommand { Usage = "veg.pose [name]", Help = "a lab pose as x,y,z,yaw,pitch for shot (current frame); without a name the pose names", Run = VegPose } },
            { "veg.stats", new AgentCommand { Usage = "veg.stats", Help = "draw calls, instances, triangles per layer / species, overdraw estimate, frame / GPU / CPU main ms (P50/P95 of the last 120 frames)", Run = VegStats } },
        };

        static readonly string[] SetKeys = { "timescale", "paused", "fps-cap", "camera" };
        static readonly Regex ShotName = new Regex("^[A-Za-z0-9_-]{1,64}$");
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        static bool F(string s, out float v) { return float.TryParse(s, NumberStyles.Float, IC, out v) && !float.IsNaN(v) && !float.IsInfinity(v); }

        // ------------------------------------------------------------------------------------------------ help
        static IEnumerator Help(AgentCall c)
        {
            c.Out.K("commands").Arr();
            foreach (var kv in Table) c.Out.Obj().KS("name", kv.Key).KS("usage", kv.Value.Usage).KS("help", kv.Value.Help).EndObj();
            c.Out.EndArr().K("set_keys").Arr();
            foreach (string k in SetKeys) c.Out.S(k);
            c.Out.EndArr().KS("spawn_names", c.Host.SpawnNames).KI("protocol", AgentPort.ProtocolVersion);
            yield break;
        }

        // ------------------------------------------------------------------------------------------------ state
        static IEnumerator State(AgentCall c) { c.Out.K("state"); WriteState(c.Port, c.Out); yield break; }

        public static void WriteState(AgentPort port, JW w)
        {
            IAgentHost h = port.Host;
            w.Obj().KN("t", Time.realtimeSinceStartup, 2).KN("gt", Time.time, 2).KI("frame", Time.frameCount).KS("run", h.RunKind);
            GameObject car = h.Car;
            VehiclePhysicsAdapter ad = h.Adapter;
            Vector3 probe;
            if (car != null)
            {
                Rigidbody rb = ad != null ? ad.Body : car.GetComponent<Rigidbody>();
                probe = car.transform.position;
                w.K("car").Obj().KV3("pos", probe).KN("yaw", car.transform.eulerAngles.y, 1).KN("speed_kmh", rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f, 1);
                var tap = ad != null ? ad.Plugin as HudTelemetryTap : null;
                if (tap != null && tap.HasTelemetry) w.KI("gear", tap.Telemetry.Gear).KN("rpm", tap.Telemetry.EngineRpm, 0); else w.K("gear").Null().K("rpm").Null();
                StepInfo st = h.LastStep;
                w.KI("wheels", st != null ? st.WheelsInContact : -1);
                if (ad != null) w.K("input").Arr().N(ad.Input.Throttle, 2).N(ad.Input.Steer, 2).N(ad.Input.Brake, 2).EndArr();
                w.EndObj();
            }
            else { probe = h.Camera != null ? h.Camera.transform.position : Vector3.zero; w.K("car").Null(); }
            if (h.Camera != null)
            {
                Vector3 e = h.Camera.transform.eulerAngles;
                w.K("cam").Obj().KV3("pos", h.Camera.transform.position).KN("yaw", e.y, 1).KN("pitch", e.x > 180f ? e.x - 360f : e.x, 1).KS("mode", port.CameraMode).EndObj();
            }
            WriteSurface(h, probe, w);
            if (h.World != null) WriteWorldGen(h.World, probe, w);
            w.K("sectors").Obj().KI("loaded", h.LoadedSectors).KS("cell", h.CarCell).K("cells").Arr();
            int n = 0;
            foreach (SectorId id in h.LoadedCells) { if (++n > 48) break; w.S(id.ToString()); }
            w.EndArr().EndObj();
            double p50, p95; int frames;
            port.FrameStats(2f, out p50, out p95, out frames);
            w.K("fps").Obj().KN("p50_ms", p50, 2).KN("p95_ms", p95, 2).KN("fps", p50 > 0 ? 1000.0 / p50 : double.NaN, 1).KI("frames", frames).EndObj();
            long err, exc, warn; port.LogDeltas(out err, out exc, out warn);
            w.K("log").Obj().KI("errors", err).KI("exceptions", exc).KI("warnings", warn).EndObj();
            w.KB("paused", port.Paused).KN("timescale", port.Paused || port.Holding ? port.ResumeTimeScale : Time.timeScale, 3).KI("stream_holds", port.Holds).KN("stream_hold_s", port.HoldWallS, 2).KB("holding", port.Holding).KS("fps_cap", FpsCap()).KS("busy", port.Busy != null ? port.Busy.Cmd : null);
            w.EndObj();
        }

        static void WriteSurface(IAgentHost h, Vector3 at, JW w)
        {
            RaycastHit hit;
            int mask = ~(1 << VehiclePhysicsAdapter.CarLayer);
            w.K("surface").Obj();
            if (UPhysics.Raycast(at + Vector3.up * 1.0f, Vector3.down, out hit, 6f, mask, QueryTriggerInteraction.Ignore))
            {
                string kind = h.Surface(hit.collider);
                WG.GEdge e = null; double d;
                if (kind == "road" && h.World != null && (e = WgIndex.For(h.World).NearestEdge(at.x, at.z, out d, out _)) != null && d <= e.WidthM * 0.5 + 2.0)
                {
                    if (e.Span == "tunnel") kind = "tunnel"; else if (e.Span == "bridge") kind = "viaduct";
                }
                w.KS("kind", kind).KS("collider", hit.collider.name).KN("below_m", at.y - hit.point.y, 2);
            }
            else w.KS("kind", "none");
            w.EndObj();
        }

        static void WriteWorldGen(NightRacer.StreamingRuntime.WorldGenMap world, Vector3 at, JW w)
        {
            WgIndex ix = WgIndex.For(world);
            double dn, de, s;
            int node = ix.NearestNode(at.x, at.z, out dn);
            WG.GEdge e = ix.NearestEdge(at.x, at.z, out de, out s);
            w.K("wg").Obj();
            if (node >= 0) { WG.GNode gn = world.Graph.Nodes[node]; w.K("node").Obj().KI("id", node).KS("kind", gn.Kind).KN("d_m", dn, 1).KN("y", gn.Y, 2).KI("layer", gn.Layer).EndObj(); }
            else w.K("node").Null();
            if (e != null) w.K("edge").Obj().KI("id", e.Id).KI("a", e.A).KI("b", e.B).KN("s_m", s, 1).KN("len_m", e.LengthM, 1).KS("span", e.Span).KS("class", e.Class).KI("layer", e.Layer).KN("d_m", de, 1).EndObj();
            else w.K("edge").Null();
            w.EndObj();
        }

        static string FpsCap()
        {
            if (QualitySettings.vSyncCount > 0) return "vsync";
            return Application.targetFrameRate > 0 ? Application.targetFrameRate.ToString(IC) : "0";
        }

        // ------------------------------------------------------------------------------------------------ tree
        sealed class TreeBudget { public int Nodes, MaxNodes, MaxBytes; public bool Truncated; public bool Comps; }

        static IEnumerator Tree(AgentCall c)
        {
            string path = c.Pos(0) ?? "/";
            int depth, maxNodes, maxBytes;
            if (!int.TryParse(c.Opt("--depth", "2"), NumberStyles.Integer, IC, out depth) || depth < 0 || depth > 12) { c.Error = "--depth must be 0..12"; yield break; }
            if (!int.TryParse(c.Opt("--max-nodes", "2000"), NumberStyles.Integer, IC, out maxNodes) || maxNodes < 1 || maxNodes > 20000) { c.Error = "--max-nodes must be 1..20000"; yield break; }
            if (!int.TryParse(c.Opt("--max-bytes", "200000"), NumberStyles.Integer, IC, out maxBytes) || maxBytes < 1000 || maxBytes > 1000000) { c.Error = "--max-bytes must be 1000..1000000"; yield break; }
            var roots = new List<GameObject>();
            for (int i = 0; i < SceneManager.sceneCount; i++) { Scene sc = SceneManager.GetSceneAt(i); if (sc.isLoaded) roots.AddRange(sc.GetRootGameObjects()); }
            var b = new TreeBudget { MaxNodes = maxNodes, MaxBytes = maxBytes, Comps = c.Flag("--components") };
            string[] segs = path.Trim('/').Length == 0 ? new string[0] : path.Trim('/').Split('/');
            Transform start = null;
            if (segs.Length > 0)
            {
                foreach (GameObject r in roots) if (r.name == segs[0]) { start = r.transform; break; }
                for (int k = 1; k < segs.Length && start != null; k++)
                {
                    Transform next = null;
                    for (int j = 0; j < start.childCount; j++) if (start.GetChild(j).name == segs[k]) { next = start.GetChild(j); break; }
                    start = next;
                }
                if (start == null) { c.Error = "no GameObject at path '" + path + "' (segments are exact names; 'tree / --depth 1' lists the roots)"; yield break; }
            }
            JW w = c.Out;
            w.KS("path", path).K("tree");
            int bodyStart = w.Length;
            if (start == null)
            {
                b.Nodes++;
                w.Obj().KS("name", "/").KI("children", roots.Count);
                if (depth > 0)
                {
                    w.K("kids").Arr();
                    foreach (GameObject r in roots) { if (!Room(b, w, bodyStart)) break; Node(r.transform, depth - 1, 1, b, w, bodyStart); }
                    w.EndArr();
                }
                w.EndObj();
            }
            else Node(start, depth, 0, b, w, bodyStart);
            w.KI("nodes", b.Nodes).KB("truncated", b.Truncated).KI("max_nodes", maxNodes).KI("max_bytes", maxBytes);
        }

        static bool Room(TreeBudget b, JW w, int bodyStart)
        {
            if (b.Nodes >= b.MaxNodes || w.Length - bodyStart >= b.MaxBytes) { b.Truncated = true; return false; }
            return true;
        }

        static void Node(Transform t, int depth, int level, TreeBudget b, JW w, int bodyStart)
        {
            b.Nodes++;
            w.Obj().KS("name", t.name).KB("active", t.gameObject.activeSelf).KI("children", t.childCount);
            if (level <= 1) w.KV3("pos", t.position);
            if (b.Comps)
            {
                w.K("comps").Arr();
                foreach (Component comp in t.GetComponents<Component>()) if (comp != null && !(comp is Transform)) w.S(comp.GetType().Name);
                w.EndArr();
            }
            if (depth > 0 && t.childCount > 0)
            {
                w.K("kids").Arr();
                for (int i = 0; i < t.childCount; i++) { if (!Room(b, w, bodyStart)) break; Node(t.GetChild(i), depth - 1, level + 1, b, w, bodyStart); }
                w.EndArr();
            }
            w.EndObj();
        }

        // ------------------------------------------------------------------------------------------------ teleport
        static IEnumerator Teleport(AgentCall c)
        {
            IAgentHost h = c.Host;
            GameObject car = h.Car; VehiclePhysicsAdapter ad = h.Adapter;
            if (car == null || ad == null) { c.Error = "no car in this run (--stream-run agent spawns one)"; yield break; }
            if (c.Port.Paused || Time.timeScale <= 0f && !c.Port.Holding) { c.Error = "paused: 'set paused false' first (the teleport is applied in the next physics step)"; yield break; }
            string target = c.Pos(0);
            float settle;
            if (!F(c.Opt("--settle", "5"), out settle) || settle < 0.2f || settle > 60f) { c.Error = "--settle must be 0.2..60 s"; yield break; }
            if (target == null) { c.Error = "usage: " + Table["teleport"].Usage; yield break; }
            Vector3 pos, dir = Vector3.forward; float? surfaceY = null; string what;
            if (target.StartsWith("node:", StringComparison.Ordinal))
            {
                if (h.World == null) { c.Error = "node:<id> needs --stream-map worldgen"; yield break; }
                int id;
                var g = h.World.Graph;
                if (!int.TryParse(target.Substring(5), NumberStyles.Integer, IC, out id) || id < 0 || id >= g.Nodes.Count) { c.Error = "node id must be 0.." + (g.Nodes.Count - 1); yield break; }
                WG.GNode gn = g.Nodes[id];
                pos = new Vector3((float)gn.P.X, (float)gn.Y, (float)gn.P.Z);
                surfaceY = (float)gn.Y;
                dir = WgIndex.For(h.World).NodeHeading(id);
                what = "node " + id + " (" + gn.Kind + ", layer " + gn.Layer + ")";
            }
            else if (target.StartsWith("spawn:", StringComparison.Ordinal))
            {
                string err;
                if (!h.SpawnPose(target.Substring(6), out pos, out dir, out err)) { c.Error = err; yield break; }
                surfaceY = pos.y;
                what = target;
            }
            else
            {
                string[] p = target.Split(',');
                float x, y, z, yaw = 0f;
                if ((p.Length != 3 && p.Length != 4) || !F(p[0], out x) || !F(p[1], out y) || !F(p[2], out z) || (p.Length == 4 && !F(p[3], out yaw))) { c.Error = "target must be x,y,z[,yawDeg] | node:<id> | spawn:<name>"; yield break; }
                if (Mathf.Abs(x) > 1e6f || Mathf.Abs(z) > 1e6f || Mathf.Abs(y) > 1e5f) { c.Error = "coordinates out of range"; yield break; }
                pos = new Vector3(x, y, z); dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                what = "point";
            }
            CancelDrive(c.Port);
            dir.y = 0f; if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward; dir.Normalize();
            Vector3 at = pos + Vector3.up * 0.3f;
            Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
            h.PrepareView(at);
            int tp0 = ad.Stats.Teleports;
            ad.Input = default(DriverInput);
            ad.RequestTeleport(at, rot, Vector3.zero, Vector3.zero);
            float t0 = Time.realtimeSinceStartup;
            while (ad.Stats.Teleports == tp0 && Time.realtimeSinceStartup - t0 < 2f) yield return new WaitForFixedUpdate();
            bool applied = ad.Stats.Teleports != tp0;
            float still = 0f; bool settled = false;
            Rigidbody rb = ad.Body;
            float settleGame = 0f;   // RG-135: --settle and the 0.3 s calm window are GAME seconds, or a car rolling on a grade moves N x further at timescale N before the drive starts
            while (applied && settleGame < settle && Time.realtimeSinceStartup - t0 < settle * 2f + 5f)
            {
                yield return null;
                settleGame += Time.deltaTime;
                StepInfo st = h.LastStep;
                bool calm = rb != null && rb.linearVelocity.magnitude < 0.3f && st != null && st.WheelsInContact >= 3;
                still = calm ? still + Time.deltaTime : 0f;
                if (still >= 0.3f) { settled = true; break; }
            }
            Vector3 cp = car.transform.position;
            JW w = c.Out;
            w.KS("target", what).KV3("target_pos", pos).KN("target_yaw", Quaternion.LookRotation(dir).eulerAngles.y, 1).KB("applied", applied).KB("settled", settled)
             .KN("settle_s", Time.realtimeSinceStartup - t0, 2).KN("dxz_m", new Vector2(cp.x - pos.x, cp.z - pos.z).magnitude, 2);
            if (surfaceY.HasValue) w.KN("dy_m", cp.y - surfaceY.Value, 2);
            w.K("state"); WriteState(c.Port, w);
        }

        // ------------------------------------------------------------------------------------------------ drive / stop / wait
        static void CancelDrive(AgentPort port)
        {
            if (port.Busy != null && port.Busy.Cmd == "drive") port.Busy.Cancelled = true;
            if (port.Host.Adapter != null) port.Host.Adapter.Input = default(DriverInput);
        }

        static IEnumerator Drive(AgentCall c)
        {
            IAgentHost h = c.Host;
            if (!h.CanDrive || h.Adapter == null) { c.Error = "drive needs --stream-run agent (in other runs the input controller or the PathBot owns the input)"; yield break; }
            if (c.Port.Paused || Time.timeScale <= 0f && !c.Port.Holding) { c.Error = "paused: 'set paused false' first"; yield break; }
            float th, st, br, secs;
            if (c.Args.Length != 4 || !F(c.Args[0], out th) || !F(c.Args[1], out st) || !F(c.Args[2], out br) || !F(c.Args[3], out secs)) { c.Error = "usage: " + Table["drive"].Usage; yield break; }
            if (th < 0f || th > 1f || br < 0f || br > 1f || st < -1f || st > 1f || secs < 0f || secs > 120f) { c.Error = "ranges: throttle 0..1, steer -1..1, brake 0..1, seconds 0..120"; yield break; }
            var input = new DriverInput { Throttle = th, Steer = st, Brake = br };
            float t = 0f;
            while (t < secs && !c.Cancelled)
            {
                h.Adapter.Input = input;
                yield return null;
                t += Time.deltaTime;
            }
            if (!c.Cancelled) h.Adapter.Input = default(DriverInput);
            c.Out.KN("driven_s", t, 2).KB("cancelled", c.Cancelled).K("state"); WriteState(c.Port, c.Out);
        }

        static IEnumerator Stop(AgentCall c)
        {
            string was = c.Port.Busy != null ? c.Port.Busy.Cmd : null;
            CancelDrive(c.Port);
            c.Out.KS("cancelled", was == "drive" ? was : null).K("state"); WriteState(c.Port, c.Out);
            yield break;
        }

        static IEnumerator Wait(AgentCall c)
        {
            float secs;
            if (c.Args.Length != 1 || !F(c.Args[0], out secs) || secs < 0f || secs > 120f) { c.Error = "usage: wait <seconds 0..120>"; yield break; }
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < secs) yield return null;
            c.Out.KN("waited_s", Time.realtimeSinceStartup - t0, 2).K("state"); WriteState(c.Port, c.Out);
        }

        // ------------------------------------------------------------------------------------------------ shot
        static IEnumerator Shot(AgentCall c)
        {
            IAgentHost h = c.Host;
            string name = c.Pos(0), pose = c.Pos(1);
            if (name == null || !ShotName.IsMatch(name)) { c.Error = "shot name must match [A-Za-z0-9_-]{1,64}"; yield break; }
            Camera cam = h.Camera;
            if (cam == null) { c.Error = "no camera"; yield break; }
            int wd = 1280, ht = 720;
            string size = c.Opt("--size");
            if (size != null)
            {
                string[] s = size.Split('x');
                if (s.Length != 2 || !int.TryParse(s[0], NumberStyles.Integer, IC, out wd) || !int.TryParse(s[1], NumberStyles.Integer, IC, out ht) || wd < 64 || ht < 64 || wd > 3840 || ht > 2160) { c.Error = "--size must be WxH within 64x64..3840x2160"; yield break; }
            }
            Vector3 camPos0 = cam.transform.position; Quaternion camRot0 = cam.transform.rotation;
            CameraRig rig = h.Rig; bool rigOn = rig != null && rig.enabled;
            Vector3 at = Vector3.zero; Quaternion rot = Quaternion.identity;
            if (pose != null)
            {
                string[] p = pose.Split(',');
                float x, y, z, yaw, pitch;
                if (p.Length != 5 || !F(p[0], out x) || !F(p[1], out y) || !F(p[2], out z) || !F(p[3], out yaw) || !F(p[4], out pitch) || Mathf.Abs(pitch) > 89.9f) { c.Error = "pose must be x,y,z,yawDeg,pitchDeg (|pitch| < 90, + = down)"; yield break; }
                at = new Vector3(x, y, z); rot = Quaternion.Euler(pitch, yaw, 0f);
                if (rig != null) rig.enabled = false;
                h.PrepareView(at);
                cam.transform.SetPositionAndRotation(at, rot);
                for (int f = 0; f < 3; f++) { yield return null; cam.transform.SetPositionAndRotation(at, rot); }
            }
            yield return new WaitForEndOfFrame();
            if (pose != null) { h.PrepareView(at); cam.transform.SetPositionAndRotation(at, rot); }
            string dir = Path.Combine(h.ReportDir, "agent-shots");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name + ".png");
            var rt = new RenderTexture(wd, ht, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var tex = new Texture2D(wd, ht, TextureFormat.RGB24, false);
            RenderTexture prevTarget = cam.targetTexture;
            long bytes;
            try
            {
                cam.targetTexture = rt; cam.Render(); cam.targetTexture = prevTarget;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, wd, ht), 0, 0); tex.Apply(false);
                RenderTexture.active = null;
                byte[] png = ImageConversion.EncodeToPNG(tex);
                File.WriteAllBytes(file, png);
                bytes = png.Length;
            }
            finally
            {
                cam.targetTexture = prevTarget; RenderTexture.active = null;
                UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(tex);
                if (pose != null) { cam.transform.SetPositionAndRotation(camPos0, camRot0); if (rig != null) rig.enabled = rigOn; }
            }
            c.Out.KS("file", file.Replace('\\', '/')).KI("width", wd).KI("height", ht).KI("bytes", bytes);
            if (pose != null) c.Out.KV3("pose_pos", at).KN("pose_yaw", rot.eulerAngles.y, 1);
            else c.Out.KV3("cam_pos", camPos0);
        }

        // ------------------------------------------------------------------------------------------------ RG-230 veg lab
        static NightRacer.PlanetViewer.PlanetVegLab Lab(AgentCall c)
        {
            var lab = NightRacer.PlanetViewer.PlanetVegLab.Active;
            if (lab == null || lab.Veg == null) c.Error = "no veg lab (start the planet run with --planet-veg-lab)";
            return lab;
        }

        static IEnumerator VegReload(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            var sw = Stopwatch.StartNew();
            string err = lab.Reload();
            if (err != null) { c.Error = err; yield break; }
            while (!(lab.Veg.LoadDone && lab.TilesPending == 0 && lab.Veg.Rebuilds > 0) && sw.Elapsed.TotalSeconds < 120) yield return null;
            yield return null;
            lab.LastReloadMs = sw.Elapsed.TotalMilliseconds;
            if (!lab.Veg.LoadDone) { c.Error = "reload: species not loaded after 120 s"; yield break; }
            c.Out.KN("reload_ms", lab.LastReloadMs, 0).KI("species", lab.Species.Length).KI("instances", lab.InstanceCount).KB("ready", lab.Veg.IsReady)
                .KN("read_ms", lab.Veg.ReadMs, 0).KN("gpu_build_ms", lab.Veg.GpuBuildMs, 0).KS("skipped", lab.Veg.SkippedNote).KS("notes", string.Join(" | ", lab.Notes.ToArray()));
        }

        static IEnumerator VegLayer(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            string layer = c.Pos(0), v = c.Pos(1);
            bool known = layer == "grass" || Array.IndexOf(NightRacer.PlanetViewer.PlanetVegetationSeasonal.LayerNames, layer) >= 0;
            if (!known || (v != "on" && v != "off")) { c.Error = "usage: veg.layer <bark|leaves|impostor|shrub|grass|shadow> on|off"; yield break; }
            lab.SetLayer(layer, v == "on"); lab.Veg.MarkDirty();
            c.Out.KS("layer", layer).KB("on", lab.LayerOn(layer));
        }

        static IEnumerator VegConfig(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            if (!lab.ApplyConfig(c.Pos(0) ?? "")) { c.Error = "usage: veg.config <all|no_leaves|no_grass|no_shadows|impostors_only|nothing>"; yield break; }
            c.Out.KS("config", c.Pos(0));
        }

        static IEnumerator VegQuality(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            string err = lab.SetQuality(c.Pos(0) ?? "");
            if (err != null) { c.Error = err; yield break; }
            c.Out.KS("grass_level", NightRacer.PlanetViewer.PlanetGrassQuality.Current.Name);
        }

        static IEnumerator VegDensity(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            float d;
            if (c.Pos(0) == null || !F(c.Pos(1) ?? "", out d)) { c.Error = "usage: veg.density <zone> <0..2>"; yield break; }
            string err = lab.SetDensity(c.Pos(0), d);
            if (err != null) { c.Error = err; yield break; }
            c.Out.KS("zone", c.Pos(0)).KN("density", d, 2).KI("instances", lab.InstanceCount);
        }

        static IEnumerator VegDist(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            string[] p = (c.Pos(1) ?? "").Split(',');
            float l0, l1, far;
            if (c.Pos(0) == null || p.Length != 3 || !F(p[0], out l0) || !F(p[1], out l1) || !F(p[2], out far)) { c.Error = "usage: veg.dist <species> lod0,lod1,far"; yield break; }
            string err = lab.SetDist(c.Pos(0), l0, l1, far);
            if (err != null) { c.Error = err; yield break; }
            c.Out.KS("species", c.Pos(0)).KN("lod0", l0, 1).KN("lod1", l1, 1).KN("far", far, 1);
        }

        static IEnumerator VegOnly(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            string err = lab.SetOnly(c.Pos(0) ?? "");
            if (err != null) { c.Error = err; yield break; }
            c.Out.KS("only", c.Pos(0));
        }

        static IEnumerator VegPose(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            string name = c.Pos(0);
            if (name == null)
            {
                c.Out.K("poses").Arr();
                foreach (string n in lab.PoseNames()) c.Out.S(n);
                c.Out.EndArr();
                yield break;
            }
            string pose = lab.PoseUnity(name);
            if (pose == null) { c.Error = "no pose " + name + " (veg.pose lists them)"; yield break; }
            c.Out.KS("name", name).KS("pose", pose);
        }

        static IEnumerator VegStats(AgentCall c)
        {
            var lab = Lab(c); if (lab == null) yield break;
            var veg = lab.Veg; var w = c.Out; var view = lab.View;
            double f50, f95, g50, g95, c50, c95; int n;
            lab.RingStats(out f50, out f95, out g50, out g95, out c50, out c95, out n);
            double scr = lab.ScreenPx;
            bool grass = view.Grass != null && lab.GrassOn;
            w.KI("frames", n).KN("frame_p50_ms", f50).KN("frame_p95_ms", f95).KN("gpu_p50_ms", g50).KN("gpu_p95_ms", g95).KN("cpu_main_p50_ms", c50).KN("cpu_main_p95_ms", c95)
             .KI("veg_draw_calls", veg.DrawCallsLast).KI("veg_instances", veg.InstancesLast).KI("veg_tris", veg.TrianglesLast)
             .KI("grass_instances", grass ? view.Grass.Instances : 0).KI("grass_tris", grass ? view.Grass.Triangles : 0)
             .KI("planet_draws", view.Draws).KI("planet_tris", view.Triangles).KI("lab_instances", lab.InstanceCount).KI("tiles_pending", lab.TilesPending)
             .KB("veg_ready", veg.IsReady).KS("grass_level", NightRacer.PlanetViewer.PlanetGrassQuality.Current.Name).KB("impostors_only", veg.ForceImpostor)
             .KN("overdraw_leaf", veg.OverdrawLeafPx / scr).KN("overdraw_leaf_covered", veg.OverdrawLeafCoveredPx / scr).KN("overdraw_bark", veg.OverdrawBarkPx / scr).KN("overdraw_impostor", veg.OverdrawImpPx / scr)
             .KN("last_reload_ms", lab.LastReloadMs, 0);
            w.K("layers").Obj();
            for (int i = 0; i < NightRacer.PlanetViewer.PlanetVegetationSeasonal.LayerCount; i++)
                w.K(NightRacer.PlanetViewer.PlanetVegetationSeasonal.LayerNames[i]).Obj().KB("on", (veg.Layers & (1 << i)) != 0).KI("calls", veg.LayerCalls[i]).KI("instances", veg.LayerInstances[i]).KI("tris", veg.LayerTris[i]).EndObj();
            w.K("grass").Obj().KB("on", lab.GrassOn).EndObj().EndObj();
            w.K("species").Arr();
            for (int s = 0; s < lab.Species.Length; s++)
            {
                var d = veg.DistOf(s);
                w.Obj().KS("id", lab.Species[s].Id).KB("loaded", veg.GpuOf(s) != null).KI("placed", lab.PerSpeciesPlaced[s]).KI("drawn", veg.DrawnBySpecies[s]).KI("tris", veg.TrisBySpecies[s])
                 .KN("leaf_overdraw", veg.LeafPxBySpecies[s] / scr).KS("dist", d.Lod0M.ToString("F0", IC) + "," + d.Lod1M.ToString("F0", IC) + "," + d.FarM.ToString("F0", IC)).EndObj();
            }
            w.EndArr();
            yield break;
        }

        // ------------------------------------------------------------------------------------------------ set / get
        static IEnumerator Set(AgentCall c)
        {
            if (c.Args.Length != 2) { c.Error = "usage: set <key> <value>; keys: " + string.Join(", ", SetKeys); yield break; }
            string key = c.Args[0], val = c.Args[1];
            AgentPort port = c.Port;
            switch (key)
            {
                case "timescale":
                    float ts;
                    if (!F(val, out ts) || ts < 0.05f || ts > 10f) { c.Error = "timescale must be 0.05..10 (use 'set paused true' to stop time)"; yield break; }
                    port.ResumeTimeScale = ts;
                    if (!port.Paused) Time.timeScale = ts;
                    break;
                case "paused":
                    bool pz;
                    if (val == "true" || val == "1") pz = true; else if (val == "false" || val == "0") pz = false; else { c.Error = "paused must be true|false"; yield break; }
                    if (pz && !port.Paused) { port.ResumeTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f; Time.timeScale = 0f; }
                    else if (!pz && port.Paused) Time.timeScale = port.ResumeTimeScale;
                    port.Paused = pz;
                    break;
                case "fps-cap":
                    int cap;
                    if (val == "vsync") { QualitySettings.vSyncCount = 1; Application.targetFrameRate = -1; }
                    else if (int.TryParse(val, NumberStyles.Integer, IC, out cap) && (cap == 0 || (cap >= 10 && cap <= 240))) { QualitySettings.vSyncCount = 0; Application.targetFrameRate = cap == 0 ? -1 : cap; }
                    else { c.Error = "fps-cap must be vsync | 0 (uncapped) | 10..240"; yield break; }
                    break;
                case "camera":
                    CameraRig rig = c.Host.Rig;
                    if (rig == null) { c.Error = "no camera rig in this run (fly run: the route owns the camera)"; yield break; }
                    if (val == "chase") { rig.enabled = true; rig.SetProfile(CameraProfileKind.Chase); }
                    else if (val == "bumper") { rig.enabled = true; rig.SetProfile(CameraProfileKind.Bumper); }
                    else if (val == "free") rig.enabled = false;   // detached: the camera stays where it is (shot poses move it)
                    else { c.Error = "camera must be chase|bumper|free"; yield break; }
                    port.CameraMode = val;
                    break;
                default:
                    c.Error = "key '" + key + "' is not settable; keys: " + string.Join(", ", SetKeys);
                    yield break;
            }
            c.Out.KS("key", key); WriteValue(port, key, c.Out);
        }

        static IEnumerator Get(AgentCall c)
        {
            if (c.Args.Length > 1) { c.Error = "usage: get [key]"; yield break; }
            if (c.Args.Length == 1)
            {
                if (Array.IndexOf(SetKeys, c.Args[0]) < 0) { c.Error = "unknown key '" + c.Args[0] + "'; keys: " + string.Join(", ", SetKeys); yield break; }
                c.Out.KS("key", c.Args[0]); WriteValue(c.Port, c.Args[0], c.Out);
                yield break;
            }
            c.Out.K("values").Obj();
            foreach (string k in SetKeys) { c.Out.K(k); Value(c.Port, k, c.Out); }
            c.Out.EndObj();
        }

        static void WriteValue(AgentPort port, string key, JW w) { w.K("value"); Value(port, key, w); }

        static void Value(AgentPort port, string key, JW w)
        {
            switch (key)
            {
                case "timescale": w.N(port.Paused ? port.ResumeTimeScale : Time.timeScale, 3); break;
                case "paused": w.B(port.Paused); break;
                case "fps-cap": w.S(FpsCap()); break;
                case "camera": w.S(port.CameraMode); break;
                default: w.Null(); break;
            }
        }

        // ------------------------------------------------------------------------------------------------ log / quit
        static IEnumerator Log(AgentCall c)
        {
            int n = 20;
            if (c.Args.Length > 1 || (c.Args.Length == 1 && (!int.TryParse(c.Args[0], NumberStyles.Integer, IC, out n) || n < 1 || n > 500))) { c.Error = "usage: log [n 1..500]"; yield break; }
            c.Out.K("lines").Arr();
            foreach (AgentPort.LogLine l in c.Port.LastLogs(n)) c.Out.Obj().KN("t", l.T, 2).KS("level", l.Type.ToString().ToLowerInvariant()).KS("text", l.Text).EndObj();
            c.Out.EndArr();
        }

        static IEnumerator Quit(AgentCall c)
        {
            if (!c.Host.CanQuit) { c.Error = "quit ends --stream-run agent / manual only; this run ends by itself"; yield break; }
            CancelDrive(c.Port);
            c.Port.StartCoroutine(QuitAfterAnswer(c.Port));
            c.Out.KS("finishing", "report is written, the player exits");
        }

        static IEnumerator QuitAfterAnswer(AgentPort port)
        {
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 0.3f) yield return null;   // the transport thread writes the answer meanwhile
            port.Host.Quit();
        }
    }

    // RG-124: nearest worldgen node / edge sample, 64 m buckets, built once per map on the first query.
    public sealed class WgIndex
    {
        const double Cell = 64.0;
        static WgIndex last;
        readonly NightRacer.StreamingRuntime.WorldGenMap world;
        readonly Dictionary<long, List<int>> nodes = new Dictionary<long, List<int>>();
        readonly Dictionary<long, List<long>> samples = new Dictionary<long, List<long>>();

        public static WgIndex For(NightRacer.StreamingRuntime.WorldGenMap w)
        {
            if (last == null || last.world != w) last = new WgIndex(w);
            return last;
        }

        static long Key(int cx, int cz) { return ((long)cx << 32) ^ (uint)cz; }
        static int C(double v) { return (int)Math.Floor(v / Cell); }

        WgIndex(NightRacer.StreamingRuntime.WorldGenMap w)
        {
            world = w;
            foreach (WG.GNode n in w.Graph.Nodes) Add(nodes, Key(C(n.P.X), C(n.P.Z)), n.Id);
            foreach (WG.GEdge e in w.Graph.Edges)
                for (int i = 0; i < e.Pts.Length; i++) Add(samples, Key(C(e.Pts[i].X), C(e.Pts[i].Z)), ((long)e.Id << 20) | (long)i);
        }

        static void Add<T>(Dictionary<long, List<T>> d, long k, T v) { List<T> l; if (!d.TryGetValue(k, out l)) d[k] = l = new List<T>(); l.Add(v); }

        public int NearestNode(double x, double z, out double dist)
        {
            int best = -1; double bd = double.MaxValue;
            int cx = C(x), cz = C(z);
            for (int r = 1; r <= 32; r *= 2)
            {
                for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++)
                {
                    List<int> l; if (!nodes.TryGetValue(Key(cx + i, cz + j), out l)) continue;
                    foreach (int id in l) { WG.GNode n = world.Graph.Nodes[id]; double d = (n.P.X - x) * (n.P.X - x) + (n.P.Z - z) * (n.P.Z - z); if (d < bd) { bd = d; best = id; } }
                }
                if (best >= 0 && Math.Sqrt(bd) <= r * Cell) break;
            }
            dist = best >= 0 ? Math.Sqrt(bd) : double.NaN;
            return best;
        }

        // nearest centreline point over the edge segments around the nearest sample; s = metres from node A
        public WG.GEdge NearestEdge(double x, double z, out double dist, out double s)
        {
            long best = -1; double bd = double.MaxValue;
            int cx = C(x), cz = C(z);
            for (int r = 1; r <= 32; r *= 2)
            {
                for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++)
                {
                    List<long> l; if (!samples.TryGetValue(Key(cx + i, cz + j), out l)) continue;
                    foreach (long k in l)
                    {
                        WG.GEdge e = world.Graph.Edges[(int)(k >> 20)]; int si = (int)(k & 0xFFFFF);
                        for (int q = Math.Max(0, si - 1); q < Math.Min(e.Pts.Length - 1, si + 1); q++)
                        {
                            double d = SegDist(e.Pts[q].X, e.Pts[q].Z, e.Pts[q + 1].X, e.Pts[q + 1].Z, x, z, out _);
                            if (d < bd) { bd = d; best = ((long)e.Id << 20) | (long)q; }
                        }
                    }
                }
                if (best >= 0 && bd <= r * Cell) break;
            }
            dist = double.NaN; s = double.NaN;
            if (best < 0) return null;
            WG.GEdge be = world.Graph.Edges[(int)(best >> 20)]; int bq = (int)(best & 0xFFFFF);
            double u; dist = SegDist(be.Pts[bq].X, be.Pts[bq].Z, be.Pts[bq + 1].X, be.Pts[bq + 1].Z, x, z, out u);
            s = 0; for (int q = 0; q < bq; q++) s += Len(be, q);
            s += u * Len(be, bq);
            return be;
        }

        static double Len(WG.GEdge e, int q) { double dx = e.Pts[q + 1].X - e.Pts[q].X, dz = e.Pts[q + 1].Z - e.Pts[q].Z; return Math.Sqrt(dx * dx + dz * dz); }

        static double SegDist(double ax, double az, double bx, double bz, double px, double pz, out double u)
        {
            double vx = bx - ax, vz = bz - az, l2 = vx * vx + vz * vz;
            u = l2 > 1e-12 ? Math.Max(0, Math.Min(1, ((px - ax) * vx + (pz - az) * vz) / l2)) : 0;
            double dx = ax + u * vx - px, dz = az + u * vz - pz;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        // heading out of a node along its first incident edge (graph order)
        public Vector3 NodeHeading(int node)
        {
            foreach (WG.GEdge e in world.Graph.Edges)
            {
                if (e.Pts.Length < 2) continue;
                if (e.A == node) return new Vector3((float)(e.Pts[1].X - e.Pts[0].X), 0f, (float)(e.Pts[1].Z - e.Pts[0].Z));
                if (e.B == node) { int n = e.Pts.Length; return new Vector3((float)(e.Pts[n - 2].X - e.Pts[n - 1].X), 0f, (float)(e.Pts[n - 2].Z - e.Pts[n - 1].Z)); }
            }
            return Vector3.forward;
        }
    }
}
#endif
