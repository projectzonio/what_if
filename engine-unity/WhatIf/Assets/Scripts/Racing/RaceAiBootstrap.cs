#if !NIGHTRACER_RETAIL
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NightRacer.AgentPort;
using NightRacer.Game;
using NightRacer.Racing;
using UnityEngine;

namespace NightRacer.RacingRuntime
{
    // RG-061: run mode without touching the runner. A bootstrap that does nothing unless the command line has --race-ai <route.json|auto>.
    //   --stream-run agent --agent-port --stream-map worldgen ...   the runner parks the car at its own spawn and exposes Car / Adapter / World (IAgentHost)
    //   --race-ai <route.json|auto>    auto = a circuit built from the loaded WorldGen graph with RouteBuilder (default BuildOptions, first cycle in node order)
    //   --race-ai-runs <n>             laps driven back to back in this process (default 1); the car is put on the start gate before each (initial placement, never during a run)
    //   --race-ai-report <dir>         race-ai-report.json (+ the route JSON); default: the runner's report dir
    //   --race-ai-timescale <f>        Time.timeScale during the runs (default 1); the fixed physics step is never changed
    //   --race-ai-timeout <s>          simulated seconds per run before it counts as not completed (default 900)
    //   --race-ai-quit 0|1             quit the player after the last run (default 1; 0 = watch ride, ends on --kn5-seconds)
    //   --race-ai-debug 0|1            route debug render on at start (F2 toggles it either way)
    // The physics plugin is the runner's own --plugin <id>.
    public static class RaceAiBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            string[] a = Environment.GetCommandLineArgs();
            if (Array.IndexOf(a, "--race-ai") < 0) return;
            var go = new GameObject("RaceAiBootstrap");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<RaceAiRun>();
        }
    }

    [Serializable]
    public sealed class RaceAiRunReport
    {
        public int run;
        public bool completed;
        public string endReason = "";
        public double lapTimeS, routeLengthM, progressS, maxLateralM, lateralLimitM, avgSpeedMps, maxSpeedMps;
        public int contacts, nonRoadContacts, slides, shortcutJumps, teleportsDuringRun;
        public double finalGrip, minZ, belowRoadM;
        public string firstContact = "";
        public double startOffsetM;
    }

    [Serializable]
    public sealed class RaceAiReport
    {
        public string schema = "nightracer.race-ai-report.v1";
        public string route = "", plugin = "", unityVersion = "", error = "";
        public double fixedDtS, timeScale, routeLengthM;
        public int runsRequested, runsCompleted, runsFinished;
        public int contactsTotal, nonRoadContactsTotal;
        public double completionRate;
        public List<RaceAiRunReport> runs = new List<RaceAiRunReport>();
    }

    public sealed class RaceAiRun : MonoBehaviour
    {
        static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }
        static double D(string name, double def) { double v; return double.TryParse(Arg(name, null), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def; }

        IAgentHost _host;
        RaceRoute _route;
        AiDriver _drv;
        bool _debug;
        Material _mat;
        readonly RaceAiReport _rep = new RaceAiReport();
        string _reportDir = "";

        void OnEnable() { UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += OnEndCamera; }
        void OnDisable() { UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= OnEndCamera; }

        void Start() { _debug = Arg("--race-ai-debug", "0") == "1"; StartCoroutine(Main()); }

        void Update() { if (UnityEngine.Input.GetKeyDown(KeyCode.F2)) _debug = !_debug; }

        void Fail(string msg)
        {
            Debug.LogError("[NightRacer] race-ai: " + msg);
            _rep.error = msg;
            WriteReport();
            Finish();
        }

        void Finish()
        {
            Time.timeScale = 1f;
            if (Arg("--race-ai-quit", "1") == "1" && _host != null) _host.Quit();
        }

        void WriteReport()
        {
            try
            {
                if (_reportDir.Length == 0) return;
                _rep.runsCompleted = _rep.runs.Count;
                int fin = 0, c = 0, n = 0;
                foreach (var r in _rep.runs) { if (r.completed) fin++; c += r.contacts; n += r.nonRoadContacts; }
                _rep.runsFinished = fin; _rep.contactsTotal = c; _rep.nonRoadContactsTotal = n;
                _rep.completionRate = _rep.runs.Count == 0 ? 0 : (double)fin / _rep.runs.Count;
                Directory.CreateDirectory(_reportDir);
                File.WriteAllText(Path.Combine(_reportDir, "race-ai-report.json"), JsonUtility.ToJson(_rep, true), new UTF8Encoding(false));
            }
            catch (Exception e) { Debug.LogError("[NightRacer] race-ai: report write failed: " + e.Message); }
        }

        IEnumerator Main()
        {
            float t0 = Time.realtimeSinceStartup;
            // 1) wait for the runner: car spawned, WorldGen world built
            while (true)
            {
                _host = null;
                foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                {
                    if (mb is IAgentHost h) { _host = h; break; }
                }
                if (_host != null && _host.Car != null && _host.Adapter != null && _host.World != null) break;
                if (Time.realtimeSinceStartup - t0 > 900f) { Fail("timeout waiting for the runner (needs --stream-run agent --agent-port --stream-map worldgen)"); yield break; }
                yield return null;
            }
            if (_host.RunKind != "agent") { Fail("needs --stream-run agent (got " + _host.RunKind + ")"); yield break; }
            _reportDir = Arg("--race-ai-report", _host.ReportDir ?? "");
            var ad = _host.Adapter;
            _rep.plugin = ad.Plugin != null ? ad.Plugin.Info.Name : "";
            _rep.unityVersion = Application.unityVersion;
            _rep.fixedDtS = Time.fixedDeltaTime;
            _rep.timeScale = D("--race-ai-timescale", 1.0);

            // 2) the route
            string spec = Arg("--race-ai", "auto");
            try
            {
                if (spec == "auto") _route = RouteBuilder.BuildCircuit(_host.World.Graph, -1, new BuildOptions { SourceNote = "race-ai auto, seed " + _host.World.Spec.Seed });
                else _route = RaceRoute.FromJson(File.ReadAllText(spec, Encoding.UTF8));
            }
            catch (Exception e) { Fail("route: " + e.Message); yield break; }
            var findings = RouteValidator.Validate(_route);
            if (findings.Count > 0) { Fail("route invalid: " + findings[0].Code + " at s=" + findings[0].S.ToString("F0")); yield break; }
            _rep.route = spec == "auto" ? _route.SourceNote : spec;
            _rep.routeLengthM = _route.LengthM;
            if (_reportDir.Length > 0) { Directory.CreateDirectory(_reportDir); File.WriteAllText(Path.Combine(_reportDir, "race-ai-route.json"), _route.ToJson(), new UTF8Encoding(false)); }

            // 3) the runs
            int runs = Mathf.Max(1, (int)D("--race-ai-runs", 1));
            _rep.runsRequested = runs;
            Time.timeScale = (float)_rep.timeScale;
            for (int i = 1; i <= runs; i++)
            {
                RaceAiRunReport rr = null;
                yield return DriveRun(i, r => rr = r);
                _rep.runs.Add(rr);
                WriteReport();
                Debug.Log("[NightRacer] race-ai run " + i + "/" + runs + ": " + (rr.completed ? "completed " + rr.lapTimeS.ToString("F1") + " s" : "NOT completed (" + rr.endReason + ")") + ", max lateral " + rr.maxLateralM.ToString("F1") + " m, contacts " + rr.contacts + "/" + rr.nonRoadContacts);
            }
            Finish();
        }

        IEnumerator DriveRun(int index, Action<RaceAiRunReport> done)
        {
            var ad = _host.Adapter;
            var res = new RaceAiRunReport { run = index, routeLengthM = _route.LengthM };
            // placement on the start gate (initial placement only; a lateral offset varies the runs slightly)
            double x, z, y, dx, dz, w;
            _route.At(0, out x, out z, out y, out dx, out dz, out w);
            double off = ((index - 1) % 5 - 2) * 0.5;   // -1.0 .. +1.0 m
            res.startOffsetM = off;
            var pos = new Vector3((float)(x - dz * off), (float)y + 0.5f, (float)(z + dx * off));
            var dir = new Vector3((float)dx, 0f, (float)dz);
            _host.PrepareView(pos);
            int tp0 = ad.Stats.Teleports;
            ad.RequestTeleport(pos, Quaternion.LookRotation(dir, Vector3.up), Vector3.zero, Vector3.zero);
            ad.Input = new NightRacer.Physics.DriverInput { Brake = 1f };
            float settle = Time.time + 1.5f;
            while (Time.time < settle) { _host.PrepareView(pos); yield return null; }
            // a short wait lets the sectors under the start load; the car must have ground under it
            var car = _host.Car;
            tp0 = ad.Stats.Teleports;

            _drv = car.AddComponent<AiDriver>();
            _drv.Adapter = ad; _drv.Route = _route; _drv.Surface = _host.Surface;
            _drv.Begin();
            yield return null;
            double timeout = D("--race-ai-timeout", 900), t0 = Time.fixedTimeAsDouble, lastS = 0, sampleT = 0, travelled = 0;
            var rb = car.GetComponent<Rigidbody>();
            Vector3 lastPos = rb.position; double distSum = 0; double minY = 1e9;
            string reason = "";
            while (true)
            {
                double t = Time.fixedTimeAsDouble - t0;
                if (_drv.Driver.Finished && rb.linearVelocity.magnitude < 0.8f) { res.completed = true; reason = "finished"; break; }
                if (t > timeout) { reason = "timeout"; break; }
                if (_host.RunKind != "agent") { reason = "aborted"; break; }
                Vector3 p = rb.position;
                distSum += (p - lastPos).magnitude; lastPos = p;
                if (t - sampleT >= 0.5)
                {
                    // independent progress check: global nearest point on the route (not the driver's cursor), a jump larger than the distance travelled = shortcut
                    double s = GlobalS(p.x, p.z);
                    if (t > 1.0 && Math.Abs(s - lastS) > travelled + 25.0 && !(_route.IsCircuit && lastS > _route.LengthM - 60 && s < 60)) res.shortcutJumps++;
                    lastS = s; sampleT = t; travelled = 0;
                }
                travelled += rb.linearVelocity.magnitude * Time.fixedDeltaTime;
                double ry = GroundRef(_drv.Driver.S);
                if (p.y < minY) minY = p.y;
                if (p.y < ry - 5.0) { reason = "fell-below-road (streaming gap?)"; res.belowRoadM = ry - p.y; break; }
                yield return new WaitForFixedUpdate();
            }
            res.endReason = reason;
            res.lapTimeS = Time.fixedTimeAsDouble - t0;
            res.progressS = _drv.Driver.S;
            res.maxLateralM = _drv.Driver.MaxAbsLateral;
            double minHalf = 1e9; foreach (var pt in _route.Points) minHalf = Math.Min(minHalf, pt.Width / 2);
            res.lateralLimitM = minHalf + 1.0;
            res.avgSpeedMps = distSum / Math.Max(1e-6, res.lapTimeS);
            res.maxSpeedMps = _drv.MaxSpeed;
            res.contacts = _drv.Contacts; res.nonRoadContacts = _drv.NonRoadContacts; res.firstContact = _drv.FirstContact;
            res.slides = _drv.Driver.Slides; res.finalGrip = _drv.Driver.Grip;
            res.teleportsDuringRun = ad.Stats.Teleports - tp0;
            res.minZ = minY;
            Destroy(_drv); _drv = null;
            ad.Input = new NightRacer.Physics.DriverInput { Brake = 1f };
            yield return null;
            done(res);
        }

        double GlobalS(double px, double pz)
        {
            var p = _route.Points; double best = double.MaxValue, bs = 0;
            for (int i = 0; i < p.Length - 1; i++)
            {
                double ax = p[i].X, az = p[i].Z, ex = p[i + 1].X - ax, ez = p[i + 1].Z - az, l2 = ex * ex + ez * ez;
                double t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((px - ax) * ex + (pz - az) * ez) / l2));
                double d = (px - ax - ex * t) * (px - ax - ex * t) + (pz - az - ez * t) * (pz - az - ez * t);
                if (d < best) { best = d; bs = p[i].S + (p[i + 1].S - p[i].S) * t; }
            }
            return bs;
        }

        double GroundRef(double s) { double x, z, y, dx, dz, w; _route.At(s, out x, out z, out y, out dx, out dz, out w); return y; }

        // ---------------- F2: route debug render (line coloured by reference speed, gates) ----------------
        void OnEndCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera cam)
        {
            if (!_debug || _route == null || cam.cameraType != CameraType.Game) return;
            if (_mat == null)
            {
                Shader sh = Resources.Load<Shader>("HudUnlit");
                if (sh == null) return;
                _mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            }
            GL.PushMatrix();
            GL.LoadProjectionMatrix(cam.projectionMatrix);
            GL.modelview = cam.worldToCameraMatrix;
            _mat.SetPass(0);
            GL.Begin(GL.LINES);
            var pts = _route.Points;
            double vmax = 1; foreach (var p in pts) if (p.V > vmax) vmax = p.V;
            Vector3 cp = cam.transform.position;
            for (int i = 0; i + 1 < pts.Length; i++)
            {
                var a = pts[i]; var b = pts[i + 1];
                if (Mathf.Abs((float)a.X - cp.x) > 400f || Mathf.Abs((float)a.Z - cp.z) > 400f) continue;
                float t = (float)Math.Min(1.0, a.V / 20.0);          // red = slow, green = 72 km/h and above
                GL.Color(new Color(1f - t, t, 0.1f, 0.9f));
                float lift = 0.35f;
                GL.Vertex3((float)a.X, (float)a.Y + lift, (float)a.Z);
                GL.Vertex3((float)b.X, (float)b.Y + lift, (float)b.Z);
            }
            GL.Color(new Color(1f, 1f, 1f, 0.9f));
            DrawGate(_route.Start); DrawGate(_route.Finish);
            foreach (var g in _route.Checkpoints) DrawGate(g);
            if (_drv != null && _drv.Driver != null)
            {
                GL.Color(new Color(0.2f, 0.6f, 1f, 1f));
                float lx = (float)_drv.Driver.LookaheadX, lz = (float)_drv.Driver.LookaheadZ, ly = _host.Car.transform.position.y + 0.5f;
                GL.Vertex3(lx - 0.6f, ly, lz); GL.Vertex3(lx + 0.6f, ly, lz); GL.Vertex3(lx, ly, lz - 0.6f); GL.Vertex3(lx, ly, lz + 0.6f);
            }
            GL.End();
            GL.PopMatrix();
        }

        static void DrawGate(Gate g)
        {
            if (g == null) return;
            double nx = -g.Dz, nz = g.Dx, h = g.WidthM / 2;
            GL.Vertex3((float)(g.X - nx * h), (float)g.Y + 0.4f, (float)(g.Z - nz * h));
            GL.Vertex3((float)(g.X + nx * h), (float)g.Y + 0.4f, (float)(g.Z + nz * h));
            GL.Vertex3((float)(g.X - nx * h), (float)g.Y + 0.4f, (float)(g.Z - nz * h)); GL.Vertex3((float)(g.X - nx * h), (float)g.Y + 3.0f, (float)(g.Z - nz * h));
            GL.Vertex3((float)(g.X + nx * h), (float)g.Y + 0.4f, (float)(g.Z + nz * h)); GL.Vertex3((float)(g.X + nx * h), (float)g.Y + 3.0f, (float)(g.Z + nz * h));
        }
    }
}
#endif
