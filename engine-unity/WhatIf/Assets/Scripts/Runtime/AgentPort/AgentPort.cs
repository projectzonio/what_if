#if !NIGHTRACER_RETAIL
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NightRacer.Game;
using NightRacer.Streaming;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace NightRacer.AgentPort
{
    // RG-124 (ADR-033): what the port may see and do in the running player. Implemented by the KN5 test runner (Kn5TestRunner.AgentPort.cs).
    public interface IAgentHost
    {
        string RunKind { get; }
        string ReportDir { get; }
        Camera Camera { get; }
        CameraRig Rig { get; }
        GameObject Car { get; }                       // null until spawned (and in the fly run)
        VehiclePhysicsAdapter Adapter { get; }
        StepInfo LastStep { get; }
        bool CanDrive { get; }                        // true only when nothing else writes adapter.Input (--stream-run agent)
        bool CanQuit { get; }
        void Quit();
        void PrepareView(Vector3 at);                 // streams the sectors (+ colliders) around a point now, lamps and far ring included
        string Surface(Collider c);                   // road | ground | tunnel | viaduct | other
        NightRacer.StreamingRuntime.WorldGenMap World { get; }   // null outside --stream-map worldgen
        bool SpawnPose(string name, out Vector3 pos, out Vector3 dir, out string error);
        string SpawnNames { get; }
        int LoadedSectors { get; }
        IEnumerable<SectorId> LoadedCells { get; }
        string CarCell { get; }
    }

    // RG-124: the live local command channel. A transport thread (pipe) or a per-frame poll (mailbox) queues raw request lines; parsing and execution
    // happen here on the main thread in Update, at most PerFrame requests per frame. Long commands (teleport, drive, wait, shot) run as coroutines and
    // answer when they end. Fixed command table only (AgentCommands): no eval, no reflection by a requested name, no code loading. No TCP / UDP.
    public sealed class AgentPort : MonoBehaviour
    {
        public const int ProtocolVersion = 1;
        public const string InfoFile = "agent-port.json";

        public IAgentHost Host { get; private set; }
        public IAgentTransport Transport { get; private set; }
        public string PipeSpike { get; private set; } = "";
        public int PerFrame = 4;
        public int Answered, BadTokens, Errors, MaxQueued;
        internal string CameraMode = "chase";
        internal float ResumeTimeScale = 1f;
        internal bool Paused;
        // RG-135 streaming brake: at timescale > 1 the car may outrun the collision sectors, so time is held at 0 while the runner reports them missing.
        public bool Holding { get; private set; }
        public int Holds; public double HoldWallS; double holdT0;
        public void StreamBrake(bool collisionSectorsMissing)
        {
            bool want = collisionSectorsMissing && !Paused && ResumeTimeScale > 1f;
            if (want && !Holding) { Holding = true; Holds++; holdT0 = Time.realtimeSinceStartupAsDouble; }
            else if (!want && Holding) { Holding = false; HoldWallS += Time.realtimeSinceStartupAsDouble - holdT0; if (!Paused) Time.timeScale = ResumeTimeScale; }
            if (Holding) Time.timeScale = 0f;
        }

        string token, infoPath, reportDir;
        readonly object gate = new object();
        readonly List<AgentSlot> inbox = new List<AgentSlot>();
        volatile int queued;
        internal AgentCall Busy;

        public static AgentPort Create(GameObject go, IAgentHost host, string transport, int perFrame, out string error)
        {
            error = null;
            var port = go.AddComponent<AgentPort>();
            port.Host = host; port.reportDir = host.ReportDir; port.PerFrame = Mathf.Clamp(perFrame, 1, 64);
            byte[] rnd = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(rnd);
            port.token = BitConverter.ToString(rnd).Replace("-", "").ToLowerInvariant();
            if (transport != "auto" && transport != "pipe" && transport != "mailbox") { error = "--agent-port-transport must be auto|pipe|mailbox, got '" + transport + "'"; Destroy(port); return null; }
            if (transport != "mailbox")
            {
                try
                {
                    port.Transport = new PipeTransport("nightracer-agent-" + Process.GetCurrentProcess().Id, port.Enqueue);
                    port.PipeSpike = "NamedPipeServerStream created in the " + Backend() + " player";
                }
                catch (Exception e)
                {
                    port.PipeSpike = "NamedPipeServerStream failed in the " + Backend() + " player: " + e.GetType().FullName + ": " + e.Message;
                    if (transport == "pipe") { error = port.PipeSpike; Destroy(port); return null; }
                }
            }
            else port.PipeSpike = "not tried (--agent-port-transport mailbox)";
            if (port.Transport == null) port.Transport = new MailboxTransport(Path.Combine(port.reportDir, "agent-port"));
            Application.logMessageReceivedThreaded += port.OnLog;
            port.infoPath = Path.Combine(port.reportDir, InfoFile);
            port.WriteInfo();
            Debug.Log("[agent-port] " + port.Describe());
            return port;
        }

        static string Backend()
        {
#if ENABLE_MONO
            return "Mono";
#elif ENABLE_IL2CPP
            return "IL2CPP";
#else
            return "unknown-backend";
#endif
        }

        public string Describe() { return "agent port " + Transport.Kind + " " + Transport.Endpoint + " (protocol " + ProtocolVersion + ", info " + InfoFile + "); pipe spike: " + PipeSpike; }
        public string Summary() { return "agent port: " + Answered + " answers, " + Errors + " error answers, " + BadTokens + " bad tokens, max queue " + MaxQueued + ", stream_holds " + Holds + ", stream_hold_s " + HoldWallS.ToString("F2", CultureInfo.InvariantCulture) + ", transport " + Transport.Kind + " (" + Transport.Status + "); " + IdleCost(); }

        void WriteInfo()
        {
            var w = new JW(512);
            w.Obj().KI("protocol", ProtocolVersion).KS("transport", Transport.Kind).KS("endpoint", Transport.Endpoint).KS("token", token)
                .KI("pid", Process.GetCurrentProcess().Id).KS("run", Host.RunKind).KS("pipe_spike", PipeSpike)
                .KS("started_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).EndObj();
            string tmp = infoPath + ".tmp";
            File.WriteAllText(tmp, w.ToString(), new UTF8Encoding(false));
            if (File.Exists(infoPath)) File.Delete(infoPath);
            File.Move(tmp, infoPath);
        }

        void Enqueue(AgentSlot s)
        {
            lock (gate) { inbox.Add(s); queued = inbox.Count; if (queued > MaxQueued) MaxQueued = queued; }
        }

        // ------------------------------------------------------------------------------------------------ frame
        const int FrameRing = 512;
        readonly float[] frameT = new float[FrameRing], frameMs = new float[FrameRing];
        int frameHead;

        // idle cost of this Update (frames without a request), histogram in microseconds: the port's own per-frame price, reported in Summary()
        readonly int[] idleUs = new int[2001];
        long idleFrames;

        void Update()
        {
            long t0 = Stopwatch.GetTimestamp();
            frameT[frameHead] = Time.realtimeSinceStartup; frameMs[frameHead] = Time.unscaledDeltaTime * 1000f; frameHead = (frameHead + 1) % FrameRing;
            var pipe = Transport as PipeTransport;
            if (pipe != null && pipe.Dead) SwitchToMailbox(pipe);
            Transport.Poll(Enqueue);
            // RG-135 lockstep: above timescale 1 game time only runs while a command is queued or running. Without it the car coasts N x the client round trip
            // between two drive slices (input is reset when a slice ends), and x4 finds stuck cases that x1 never sees.
            if (ResumeTimeScale > 1f && !Paused && !Holding) Time.timeScale = (queued > 0 || Busy != null) ? ResumeTimeScale : 0f;
            if (queued == 0 && Busy == null)
            {
                long us = (Stopwatch.GetTimestamp() - t0) * 1000000L / Stopwatch.Frequency;
                idleUs[us > 2000 ? 2000 : us]++; idleFrames++;
                return;
            }
            for (int n = 0; n < PerFrame; n++)
            {
                AgentSlot slot = Take();
                if (slot == null) break;
                Handle(slot);
            }
        }

        public string IdleCost()
        {
            if (idleFrames == 0) return "idle Update: no idle frames";
            long acc = 0; int p50 = -1, p95 = -1, max = 0;
            for (int i = 0; i < idleUs.Length; i++)
            {
                if (idleUs[i] == 0) continue;
                acc += idleUs[i]; max = i;
                if (p50 < 0 && acc * 100 >= idleFrames * 50) p50 = i;
                if (p95 < 0 && acc * 100 >= idleFrames * 95) p95 = i;
            }
            return "idle Update cost over " + idleFrames + " frames: p50 " + p50 + " us, p95 " + p95 + " us, max " + (max >= 2000 ? ">=2000" : max.ToString(CultureInfo.InvariantCulture)) + " us (Stopwatch around AgentPort.Update incl. transport poll)";
        }

        void SwitchToMailbox(PipeTransport pipe)
        {
            PipeSpike += "; pipe thread stopped: " + pipe.Status + " -> mailbox";
            Transport = new MailboxTransport(Path.Combine(reportDir, "agent-port"));
            WriteInfo();
            Debug.LogWarning("[agent-port] " + Describe());
        }

        // Next request; while a long command runs only `stop` is taken (it cancels the drive), everything else waits in order.
        AgentSlot Take()
        {
            lock (gate)
            {
                for (int i = 0; i < inbox.Count; i++)
                {
                    AgentSlot s = inbox[i];
                    if (Busy != null && !IsStop(s)) continue;
                    inbox.RemoveAt(i); queued = inbox.Count;
                    return s;
                }
            }
            return null;
        }

        static bool IsStop(AgentSlot s) { return s.Line.IndexOf("\"stop\"", StringComparison.Ordinal) >= 0; }

        void Handle(AgentSlot slot)
        {
            var sw = Stopwatch.StartNew();
            AgentRequest req = null; string err = null;
            try { req = JsonUtility.FromJson<AgentRequest>(slot.Line); }
            catch (Exception jx) { err = "request is not JSON: " + jx.Message; }
            long id = req != null ? req.id : 0; string cmd = req != null ? req.cmd ?? "" : "";
            if (err == null && (req == null || string.IsNullOrEmpty(req.cmd))) err = "request needs {\"id\": n, \"token\": \"...\", \"cmd\": \"...\", \"args\": [...]}";
            if (err == null && req.token != token) { err = "bad token (read it from " + InfoFile + " in the report folder)"; BadTokens++; }
            AgentCommand c = null;
            if (err == null && !AgentCommands.Table.TryGetValue(cmd, out c)) err = "unknown command '" + cmd + "' (help lists " + AgentCommands.Table.Count + " commands)";
            if (err == null && Busy != null && cmd != "stop") err = "busy with " + Busy.Cmd;
            if (err != null) { Answer(slot, JW.Error(id, cmd, err), true); return; }
            var call = new AgentCall(this, req, sw);
            IEnumerator e;
            try { e = c.Run(call); }
            catch (Exception ex) { Answer(slot, JW.Error(id, cmd, ex.GetType().Name + ": " + ex.Message), true); return; }
            if (!Step(e, call)) { Complete(slot, call); return; }
            Busy = call;
            StartCoroutine(Continue(e, call, slot));
        }

        static bool Step(IEnumerator e, AgentCall call)
        {
            try { return e.MoveNext(); }
            catch (Exception ex) { call.Error = ex.GetType().Name + ": " + ex.Message; return false; }
        }

        IEnumerator Continue(IEnumerator e, AgentCall call, AgentSlot slot)
        {
            object cur = e.Current;
            while (true)
            {
                yield return cur;
                if (!Step(e, call)) break;
                cur = e.Current;
            }
            if (Busy == call) Busy = null;
            Complete(slot, call);
        }

        void Complete(AgentSlot slot, AgentCall call)
        {
            if (call.Error != null) { Answer(slot, JW.Error(call.Id, call.Cmd, call.Error), true); return; }
            call.Out.KN("exec_ms", call.Watch.Elapsed.TotalMilliseconds, 2).EndObj();
            if (call.Cmd == "quit") slot.CloseAfter = true;
            Answer(slot, call.Out.ToString(), false);
        }

        void Answer(AgentSlot slot, string json, bool error)
        {
            slot.Response = json;
            Answered++; if (error) Errors++;
            Transport.Reply(slot);
        }

        // ------------------------------------------------------------------------------------------------ log capture
        public struct LogLine { public float T; public LogType Type; public string Text; }
        const int LogRing = 1000;
        readonly LogLine[] logs = new LogLine[LogRing];
        int logHead, logCount;
        long errTotal, excTotal, warnTotal;
        long errSeen, excSeen, warnSeen;
        float nowForLog;

        void LateUpdate() { nowForLog = Time.realtimeSinceStartup; }

        void OnLog(string cond, string stack, LogType type)
        {
            lock (logs)
            {
                logs[logHead] = new LogLine { T = nowForLog, Type = type, Text = cond.Length > 300 ? cond.Substring(0, 300) : cond };
                logHead = (logHead + 1) % LogRing; if (logCount < LogRing) logCount++;
                if (type == LogType.Exception) excTotal++; else if (type == LogType.Error || type == LogType.Assert) errTotal++; else if (type == LogType.Warning) warnTotal++;
            }
        }

        internal List<LogLine> LastLogs(int n)
        {
            var r = new List<LogLine>();
            lock (logs)
            {
                n = Math.Min(n, logCount);
                for (int i = n; i >= 1; i--) r.Add(logs[((logHead - i) % LogRing + LogRing) % LogRing]);
            }
            return r;
        }

        internal void LogDeltas(out long err, out long exc, out long warn)
        {
            lock (logs)
            {
                err = errTotal - errSeen; exc = excTotal - excSeen; warn = warnTotal - warnSeen;
                errSeen = errTotal; excSeen = excTotal; warnSeen = warnTotal;
            }
        }

        // frame times of the last `seconds` (unscaled), nearest-rank percentiles
        internal void FrameStats(float seconds, out double p50, out double p95, out int frames)
        {
            float now = Time.realtimeSinceStartup;
            var v = new List<float>(256);
            for (int i = 1; i <= FrameRing; i++)
            {
                int k = ((frameHead - i) % FrameRing + FrameRing) % FrameRing;
                if (frameT[k] <= 0f || now - frameT[k] > seconds) break;
                v.Add(frameMs[k]);
            }
            frames = v.Count;
            if (v.Count == 0) { p50 = p95 = double.NaN; return; }
            v.Sort();
            p50 = v[Math.Max(1, (int)Math.Ceiling(0.50 * v.Count)) - 1];
            p95 = v[Math.Max(1, (int)Math.Ceiling(0.95 * v.Count)) - 1];
        }

        // ------------------------------------------------------------------------------------------------ shutdown
        bool closed;
        public void Close()
        {
            if (closed) return;
            closed = true;
            Application.logMessageReceivedThreaded -= OnLog;
            try { Transport.Stop(); } catch { }
            var pipe = Transport as PipeTransport;
            if (pipe != null && pipe.StopNote.Length > 0) Debug.LogWarning("[agent-port] " + pipe.StopNote);
            lock (gate)
            {
                foreach (AgentSlot s in inbox) { s.Response = JW.Error(0, "", "port closed"); Transport.Reply(s); }
                inbox.Clear(); queued = 0;
            }
            try { if (infoPath != null && File.Exists(infoPath)) File.Delete(infoPath); } catch { }
        }

        void OnApplicationQuit() { Close(); }
        void OnDestroy() { Close(); }
    }
}
#endif
