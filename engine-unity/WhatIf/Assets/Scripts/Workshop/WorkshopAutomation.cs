using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Evidence modes of the Workshop client (WI-015), started only by command-line options (see WorkshopOptions):
    ///   --workshop-shot   one screenshot of whatever is on screen after 2 s (the error screen without a server), then quit;
    ///   --workshop-demo   floor 0 at the elevator, ride to 5 (hall), ride to 107, screenshots of each, then quit; the rides use the same request path as a player;
    ///   --workshop-measure  frame-time series: N s at floor 0, ride to 5, N s there, JSON with P50/P95/P99/max, then quit. The camera turns 20 deg/s so the
    ///                       whole floor is sampled. VSync is switched off for the measurement (player-local, not a project setting).
    ///   --oracle-scenario  WI-055 outcome oracle along the PLAYER's path (see the "outcome oracle" region below and .claude/skills/wi-qa/SKILL.md).
    ///                      Unlike the modes above it does not switch the client into automation mode: the cursor starts locked, input is on,
    ///                      and a button counts as clicked only if a real pointer at its centre would reach it.
    /// </summary>
    public sealed class WorkshopAutomation : MonoBehaviour
    {
        public WorkshopBootstrap Boot;

        /// <summary>Set by <see cref="OracleAutoStart"/>: this instance runs only the oracle scenario.</summary>
        public bool OracleOnly;

        // The oracle must not go through WorkshopBootstrap's automation switch (that would unlock the cursor and turn input off,
        // i.e. test a different client than the player gets). It is attached here, after the scene loaded, only when the flag is present.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void OracleAutoStart()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "--oracle-scenario") < 0) return;
            var boot = FindFirstObjectByType<WorkshopBootstrap>();
            if (boot == null) return;
            var a = boot.gameObject.AddComponent<WorkshopAutomation>();
            a.Boot = boot;
            a.OracleOnly = true;
        }

        IEnumerator Start()
        {
            if (OracleOnly)
            {
                while (Boot.Options == null) yield return null;   // WorkshopBootstrap.Start parses the options
                yield return Oracle();
                yield break;
            }
            var o = Boot.Options;
            if (o.ShotDir != null)
            {
                float t0 = Time.realtimeSinceStartup;   // wait for the first failed (or successful) connect before the screenshot
                while (Boot.Phase == WorkshopBootstrap.PhaseKind.Connecting && !Boot.ErrorText.StartsWith("Server") && Time.realtimeSinceStartup - t0 < 30f) yield return null;
                yield return Shot(o.ShotDir); Quit(0); yield break;
            }
            yield return WaitReady(60f);
            if (Boot.Phase != WorkshopBootstrap.PhaseKind.Ready) { Debug.Log("WORKSHOP automation: server not ready"); Quit(2); yield break; }
            if (o.DemoDir != null) { yield return Demo(o.DemoDir); Quit(0); yield break; }
            if (o.Reality1TestDir != null) { yield return Reality1Test(o.Reality1TestDir); Quit(0); yield break; }
            if (o.Reality1AssemblyDir != null) { yield return Reality1AssemblyTest(o.Reality1AssemblyDir); Quit(0); yield break; }
            if (o.MeasureDir != null) { yield return Measure(o.MeasureDir, o.MeasureSeconds); Quit(0); yield break; }
        }

        IEnumerator WaitReady(float timeout)
        {
            float t0 = Time.realtimeSinceStartup;
            while (Boot.Phase != WorkshopBootstrap.PhaseKind.Ready && Time.realtimeSinceStartup - t0 < timeout) yield return null;
        }

        static void Quit(int code) { Debug.Log("WORKSHOP automation quit " + code); Application.Quit(code); }

        IEnumerator Shot(string dir, string name = "screen")
        {
            Directory.CreateDirectory(dir);
            yield return new WaitForSecondsRealtime(2f);
            yield return new WaitForEndOfFrame();
            string p = Path.Combine(dir, name + ".png");
            // ScreenCapture needs the screencapture module, which is not in Packages/manifest.json (read-only here): ReadPixels + EncodeToPNG instead
            var tex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); tex.Apply();
            File.WriteAllBytes(p, tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log("WORKSHOP shot " + p);
        }

        IEnumerator Ride(int floor)
        {
            yield return null; yield return null;   // the panel finds the door in its own Update after a teleport
            Boot.Panel.Go(floor);
            yield return null;
            float t0 = Time.realtimeSinceStartup;
            while ((Boot.Riding || Boot.CurrentIndex != floor) && Time.realtimeSinceStartup - t0 < 20f) yield return null;
            if (Boot.CurrentIndex != floor) Debug.Log("WORKSHOP automation: ride to " + floor + " did not arrive");
        }

        IEnumerator Demo(string dir)
        {
            Directory.CreateDirectory(dir);
            yield return Shot(dir, "01-floor0-spawn");
            Boot.ReturnToLanding();
            yield return Shot(dir, "01b-floor0-elevator-panel");
            yield return Ride(5);
            yield return Shot(dir, "02-floor5-door");
            var f5 = Boot.Floor;
            float e5 = (float)f5.elevation;
            Boot.Walker.Teleport(new Vector3(80f, e5, 30f), 180f); yield return Shot(dir, "03-floor5-hall-south");
            Boot.Walker.Teleport(new Vector3(20f, e5, 20f), 60f); yield return Shot(dir, "04-floor5-hall-corner");
            Boot.ReturnToLanding();
            yield return Ride(107);
            yield return Shot(dir, "05-floor107-door");
            Boot.Walker.Teleport(new Vector3(80f, (float)Boot.Floor.elevation, 30f), 180f); yield return Shot(dir, "06-floor107-view");
            Boot.ReturnToLanding();
            yield return Ride(0);
            yield return Shot(dir, "07-floor0-back");
        }

        IEnumerator Reality1Test(string dir)
        {
            Directory.CreateDirectory(dir);
            float t0 = Time.realtimeSinceStartup;
            while ((Boot.Zonio == null || !Boot.Zonio.Probed || (Boot.Zonio.Reality1Enabled && Boot.Zonio.Series.Count == 0))
                   && Time.realtimeSinceStartup - t0 < 15f)
            {
                yield return null;
            }

            if (Boot.Zonio == null || !Boot.Zonio.Reality1Enabled)
            {
                File.WriteAllText(Path.Combine(dir, "reality1-test.json"), "{ \"enabled\": false }\n");
                Debug.Log("WORKSHOP reality1-test: disabled");
                yield break;
            }

            yield return Shot(dir, "01-reality1-spawn");
            Boot.Walker.Teleport(new Vector3(68.5f, 0f, 45.8f), 0f);
            yield return Shot(dir, "02-reality1-desk-beacon");

            var s = Boot.Zonio.LatestState ?? new ZonioStateResponse();
            var ci = CultureInfo.InvariantCulture;
            // WI-056: the HUD panel is gone; the https-only rule is applied here to what the server reports (measure-reality1.ps1 still checks this field)
            string reported = s.dashboardUrl ?? "";
            bool httpsOk = Uri.TryCreate(reported, UriKind.Absolute, out Uri dashUri) && string.Equals(dashUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            string dashUrl = httpsOk ? reported : "";
            string dashRejected = !httpsOk && reported.Length > 0 ? reported : "";
            var json = "{\n"
                + "  \"enabled\": true,\n"
                + "  \"runId\": \"" + Esc(s.runId) + "\",\n"
                + "  \"connectionState\": \"" + Esc(s.connectionState) + "\",\n"
                + "  \"syncMode\": \"" + Esc(s.syncMode) + "\",\n"
                + "  \"gapCount\": " + s.gapCount + ",\n"
                + "  \"resyncRequired\": " + (s.resyncRequired ? "true" : "false") + ",\n"
                + "  \"labActivityState\": \"" + Esc(s.labActivityState) + "\",\n"
                + "  \"dashboardUrl\": \"" + Esc(dashUrl) + "\",\n"
                + "  \"dashboardUrlRejected\": \"" + Esc(dashRejected) + "\",\n"
                + "  \"seriesCount\": " + Boot.Zonio.Series.Count + ",\n"
                + "  \"unitsCount\": " + Boot.Zonio.Units.Count + ",\n"
                + "  \"unitVisualCount\": " + (Boot.UnitAssembler != null ? Boot.UnitAssembler.ActiveUnitVisualCount : 0) + ",\n"
                + "  \"lastDisplayLatencyMs\": " + Boot.Zonio.LastDisplayLatencyMs.ToString("F3", ci) + "\n"
                + "}\n";
            File.WriteAllText(Path.Combine(dir, "reality1-test.json"), json);
            Debug.Log("WORKSHOP reality1-test written " + Path.Combine(dir, "reality1-test.json"));
        }

        IEnumerator Reality1AssemblyTest(string dir)
        {
            Directory.CreateDirectory(dir);
            float t0 = Time.realtimeSinceStartup;
            while ((Boot.Zonio == null || !Boot.Zonio.Probed || !Boot.Zonio.UnitsProbed || (Boot.Zonio.Reality1Enabled && Boot.Zonio.Units.Count == 0))
                   && Time.realtimeSinceStartup - t0 < 15f)
            {
                yield return null;
            }

            if (Boot.Zonio == null || !Boot.Zonio.Reality1Enabled || Boot.Zonio.Capabilities == null || !Boot.Zonio.Capabilities.canAssemble)
            {
                File.WriteAllText(Path.Combine(dir, "reality1-assembly.json"), "{ \"ok\": false, \"reason\": \"not-enabled-or-readonly\" }\n");
                Quit(3);
                yield break;
            }

            int initialUnits = Boot.Zonio.Units.Count;
            string simUnitId = Boot.Zonio.Units[0].unitId;
            SlotDef freeSlot = null;
            if (Boot.Floor != null && Boot.Floor.slots != null)
            {
                for (int i = 0; i < Boot.Floor.slots.Length; i++)
                {
                    var sl = Boot.Floor.slots[i];
                    if (sl == null || string.IsNullOrEmpty(sl.id)) continue;
                    bool occ = false;
                    for (int j = 0; j < Boot.Zonio.Units.Count; j++)
                    {
                        var u = Boot.Zonio.Units[j];
                        if (u.placement != null && u.placement.floorIndex == Boot.CurrentIndex && string.Equals(u.placement.slotId, sl.id, StringComparison.Ordinal))
                        {
                            occ = true;
                            break;
                        }
                    }
                    if (!occ) { freeSlot = sl; break; }
                }
            }
            if (freeSlot == null)
            {
                File.WriteAllText(Path.Combine(dir, "reality1-assembly.json"), "{ \"ok\": false, \"reason\": \"no-free-slot\" }\n");
                Quit(4);
                yield break;
            }

            // 1. Unity -> sim: create unit with stable idempotencyKey
            string createKey = ZonioWorkshopClient.GenerateIdempotencyKey(Boot.CurrentIndex, freeSlot.id);
            ZonioAssemblyRequestResponse createResp = null;
            string createErr = null;
            Boot.Zonio.CreateUnit("grow_led", freeSlot, Boot.Floor, Boot.Header.id, true, true, createKey, r =>
            {
                createResp = r.Body;
                createErr = r.Error;
            });

            float tc = Time.realtimeSinceStartup;
            while (createResp == null && createErr == null && Time.realtimeSinceStartup - tc < 10f) yield return null;
            if (createResp == null)
            {
                File.WriteAllText(Path.Combine(dir, "reality1-assembly.json"), "{ \"ok\": false, \"reason\": \"create-http-failed\", \"err\": \"" + Esc(createErr) + "\" }\n");
                Quit(5);
                yield break;
            }

            string createdReqId = createResp.requestId;
            string createdUnitId = createResp.unitId;
            while (Time.realtimeSinceStartup - tc < 15f)
            {
                var tr = Boot.Zonio.GetTrackedRequest(createdReqId);
                if (tr != null && (tr.status == "confirmed" || tr.status == "rejected")) { createResp = tr; break; }
                yield return null;
            }
            if (createResp.status != "confirmed")
            {
                File.WriteAllText(Path.Combine(dir, "reality1-assembly.json"), "{ \"ok\": false, \"reason\": \"create-not-confirmed\", \"status\": \"" + Esc(createResp.status) + "\" }\n");
                Quit(6);
                yield break;
            }

            yield return null;
            yield return null;
            int afterCreateUnits = Boot.Zonio.Units.Count;
            int visualsAfterCreate = Boot.UnitAssembler != null ? Boot.UnitAssembler.ActiveUnitVisualCount : 0;

            // 2. Link sim unit -> created unit
            ZonioAssemblyRequestResponse linkResp = null;
            string linkErr = null;
            string linkKind = (Boot.Zonio.Capabilities != null && Boot.Zonio.Capabilities.canLinkHttp) ? "link_bridge" : "home_binding";
            Boot.Zonio.CreateLink(simUnitId, createdUnitId, linkKind, "", null, r =>
            {
                linkResp = r.Body;
                linkErr = r.Error;
            });
            float tl = Time.realtimeSinceStartup;
            while (linkResp == null && linkErr == null && Time.realtimeSinceStartup - tl < 10f) yield return null;
            if (linkResp != null)
            {
                string lReqId = linkResp.requestId;
                while (Time.realtimeSinceStartup - tl < 10f)
                {
                    var tr = Boot.Zonio.GetTrackedRequest(lReqId);
                    if (tr != null && (tr.status == "confirmed" || tr.status == "rejected")) { linkResp = tr; break; }
                    yield return null;
                }
            }

            yield return Shot(dir, "01-assembly-units");

            // 3. Remove created unit
            ZonioAssemblyRequestResponse rmResp = null;
            string rmErr = null;
            Boot.Zonio.RemoveUnit(createdUnitId, "automation-verify", null, r =>
            {
                rmResp = r.Body;
                rmErr = r.Error;
            });
            float trm = Time.realtimeSinceStartup;
            while (rmResp == null && rmErr == null && Time.realtimeSinceStartup - trm < 10f) yield return null;
            if (rmResp != null)
            {
                string rmReqId = rmResp.requestId;
                while (Time.realtimeSinceStartup - trm < 10f)
                {
                    var tr = Boot.Zonio.GetTrackedRequest(rmReqId);
                    if (tr != null && (tr.status == "confirmed" || tr.status == "rejected")) { rmResp = tr; break; }
                    yield return null;
                }
            }

            var json = "{\n"
                + "  \"ok\": true,\n"
                + "  \"initialUnits\": " + initialUnits + ",\n"
                + "  \"afterCreateUnits\": " + afterCreateUnits + ",\n"
                + "  \"visualsAfterCreate\": " + visualsAfterCreate + ",\n"
                + "  \"createIdempotencyKey\": \"" + Esc(createKey) + "\",\n"
                + "  \"createStatus\": \"" + Esc(createResp.status) + "\",\n"
                + "  \"createdUnitId\": \"" + Esc(createdUnitId) + "\",\n"
                + "  \"linkStatus\": \"" + Esc(linkResp != null ? linkResp.status : (linkErr ?? "null")) + "\",\n"
                + "  \"removeStatus\": \"" + Esc(rmResp != null ? rmResp.status : (rmErr ?? "null")) + "\"\n"
                + "}\n";
            File.WriteAllText(Path.Combine(dir, "reality1-assembly.json"), json);
            Debug.Log("WORKSHOP reality1-assembly written " + Path.Combine(dir, "reality1-assembly.json"));
        }

        static string Esc(string v) => (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        IEnumerator Measure(string dir, float seconds)
        {
            Directory.CreateDirectory(dir);
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            if (Boot.Zonio != null)
            {
                float z0 = Time.realtimeSinceStartup;
                while (!Boot.Zonio.Probed && Time.realtimeSinceStartup - z0 < 5f) yield return null;
            }
            var sb = new StringBuilder();
            sb.Append("{\n  \"schema\": \"wi032-frametime-1\",\n");
            sb.Append("  \"gpu\": \"").Append(SystemInfo.graphicsDeviceName).Append("\", \"cpu\": \"").Append(SystemInfo.processorType).Append("\",\n");
            sb.Append("  \"resolution\": \"").Append(Screen.width).Append("x").Append(Screen.height).Append("\", \"vsync\": ").Append(QualitySettings.vSyncCount).Append(",\n");
            sb.Append("  \"reality1_enabled\": ").Append(Boot.Zonio != null && Boot.Zonio.Reality1Enabled ? "true" : "false").Append(",\n");
            sb.Append("  \"seconds_per_run\": ").Append(seconds.ToString("F0", CultureInfo.InvariantCulture)).Append(", \"warmup_seconds\": 3, \"camera_turn_deg_per_s\": 20,\n  \"runs\": [\n");
            yield return Run(sb, 0, seconds); sb.Append(",\n");
            Boot.ReturnToLanding();   // the spawn point is outside the 2 m door reach
            yield return Ride(5);
            if (Boot.CurrentIndex != 5) throw new Exception("measure: ride to floor 5 failed");
            Boot.Walker.Teleport(new Vector3(80f, (float)Boot.Floor.elevation, 30f), 0f);   // hall centre
            yield return Run(sb, 5, seconds);
            sb.Append("\n  ]\n}\n");
            File.WriteAllText(Path.Combine(dir, "frametime.json"), sb.ToString());
            Debug.Log("WORKSHOP measure written " + Path.Combine(dir, "frametime.json"));
        }

        IEnumerator Run(StringBuilder sb, int floor, float seconds)
        {
            var w = Boot.Walker;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 3f) { w.Yaw += 20f * Time.deltaTime; yield return null; }   // warm-up

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long gcStart = GC.GetTotalMemory(false);
            int gen0Start = GC.CollectionCount(0);
            int gen1Start = GC.CollectionCount(1);
            int gen2Start = GC.CollectionCount(2);

            var ms = new List<float>(8192);
            var latMs = new List<double>(256);
            int lastZVer = Boot.Zonio != null ? Boot.Zonio.StateVersion : -1;

            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < seconds)
            {
                w.Yaw += 20f * Time.deltaTime;
                ms.Add(Time.unscaledDeltaTime * 1000f);
                if (Boot.Zonio != null && Boot.Zonio.Reality1Enabled && Boot.Zonio.StateVersion != lastZVer)
                {
                    lastZVer = Boot.Zonio.StateVersion;
                    latMs.Add(Boot.Zonio.LastDisplayLatencyMs);
                }
                yield return null;
            }

            long gcEnd = GC.GetTotalMemory(false);
            int gen0Delta = GC.CollectionCount(0) - gen0Start;
            int gen1Delta = GC.CollectionCount(1) - gen1Start;
            int gen2Delta = GC.CollectionCount(2) - gen2Start;
            long wsBytes = 0, peakWsBytes = 0;
            using (var proc = Process.GetCurrentProcess())
            {
                proc.Refresh();
                wsBytes = proc.WorkingSet64;
                peakWsBytes = proc.PeakWorkingSet64;
            }

            ms.Sort();
            float mean = 0f; foreach (var v in ms) mean += v; mean /= Mathf.Max(1, ms.Count);
            Func<float, float> pct = q => ms[Mathf.Clamp((int)Math.Ceiling(q * ms.Count) - 1, 0, ms.Count - 1)];

            double latP50 = 0, latP95 = 0, latMax = 0;
            if (latMs.Count > 0)
            {
                latMs.Sort();
                latP50 = latMs[Mathf.Clamp((int)Math.Ceiling(0.50 * latMs.Count) - 1, 0, latMs.Count - 1)];
                latP95 = latMs[Mathf.Clamp((int)Math.Ceiling(0.95 * latMs.Count) - 1, 0, latMs.Count - 1)];
                latMax = latMs[latMs.Count - 1];
            }

            var ci = CultureInfo.InvariantCulture;
            sb.Append("    { \"floor\": ").Append(floor).Append(", \"band\": \"").Append(Boot.Floor.bandId).Append("\", \"frames\": ").Append(ms.Count)
              .Append(", \"mean_ms\": ").Append(mean.ToString("F3", ci)).Append(", \"p50_ms\": ").Append(pct(0.50f).ToString("F3", ci))
              .Append(", \"p95_ms\": ").Append(pct(0.95f).ToString("F3", ci)).Append(", \"p99_ms\": ").Append(pct(0.99f).ToString("F3", ci))
              .Append(", \"max_ms\": ").Append(ms[ms.Count - 1].ToString("F3", ci))
              .Append(", \"working_set_bytes\": ").Append(wsBytes).Append(", \"peak_working_set_bytes\": ").Append(peakWsBytes)
              .Append(", \"gc_total_memory_start_bytes\": ").Append(gcStart).Append(", \"gc_total_memory_end_bytes\": ").Append(gcEnd)
              .Append(", \"gc_delta_bytes\": ").Append(gcEnd - gcStart)
              .Append(", \"gc_gen0_collections\": ").Append(gen0Delta).Append(", \"gc_gen1_collections\": ").Append(gen1Delta).Append(", \"gc_gen2_collections\": ").Append(gen2Delta)
              .Append(", \"latency_samples\": ").Append(latMs.Count)
              .Append(", \"latency_p50_ms\": ").Append(latP50.ToString("F3", ci))
              .Append(", \"latency_p95_ms\": ").Append(latP95.ToString("F3", ci))
              .Append(", \"latency_max_ms\": ").Append(latMax.ToString("F3", ci))
              .Append(", \"latency_definition\": \"Stopwatch delta from WS/HTTP sample receipt to console/state Update consumption\"")
              .Append(" }");
        }

        #region WI-055 outcome oracle
        // Scenario format (tools/whatif-workshop/oracle/*.json, documented in .claude/skills/wi-qa/SKILL.md):
        //   { "schema": "wi055-oracle-1", "name": "...", "timeoutS": 240, "requires": ["reality1","upstreamLive","canAssemble"],
        //     "steps": [ {"type":"waitReady","timeoutS":60}, {"type":"key","key":"Return"}, {"type":"type","text":"//spawn weather"}, {"type":"key","key":"Return"},
        //                {"type":"expect","timeoutS":20,"checks":["unitsDelta=1","requestStatus=confirmed","serverLog~POST /v0/zonio/units status=20","chat~OK u_"]},
        //                {"type":"wait","timeoutS":1}, {"type":"screenshot","name":"after-create"} ] }
        // WI-056: the right-hand panels are gone; the player's path is the console. Steps "key" (a key the console handles: Return, Escape, UpArrow, DownArrow, PageUp,
        // PageDown, F1; same entry as the keyboard, ConsoleView.HandleKey) and "type" (text into the input line; {lastUnit} {prevUnit} {lastLink} {lastSlot} are replaced by
        // what the previous command answered) replace the panel clicks. "click" still exists for the popup (click closes it).
        // Verdicts: PASS (every step ok), FAIL (a click was blocked or an expectation was not met in time),
        // INVALID RUN (the precondition was not reproduced: no server, Reality 1 off, upstream not live, broken scenario, missing evidence).

        enum StepOutcome { Ok, Fail, Invalid }
        enum ClickOutcome { Clicked, Blocked, NotFound }

        StepOutcome _stepOutcome;
        string _stepDetail = "";
        string _oracleOut;
        int _baseUnits, _baseLinks;
        string _reqIdAtClick = "";
        long _srvLogPosAtClick, _uiLogPosAtClick;
        int _postsAtClick;
        readonly List<RaycastResult> _hits = new List<RaycastResult>(16);

        IEnumerator Oracle()
        {
            var o = Boot.Options;
            string activeMutant = !string.IsNullOrEmpty(o.OracleMutant) ? o.OracleMutant : (Environment.GetEnvironmentVariable("WHATIF_ORACLE_MUTANT") ?? "");
            var result = new OracleClientResult
            {
                scenarioFile = o.OracleScenario ?? "",
                mutant = activeMutant,
                startedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                serverLog = o.OracleServerLog ?? "",
                playerLog = o.PlayerLogFile ?? "",
                resolution = Screen.width + "x" + Screen.height
            };
            _oracleOut = !string.IsNullOrEmpty(o.OracleOut) ? o.OracleOut
                : (!string.IsNullOrEmpty(o.PlayerLogFile) && o.PlayerLogFile != "-" ? Path.GetDirectoryName(Path.GetFullPath(o.PlayerLogFile)) : null);
            if (string.IsNullOrEmpty(_oracleOut))
            {
                // no output directory: never fall back to persistentDataPath (C:, PD-007)
                Debug.Log("WORKSHOP oracle INVALID RUN: no --oracle-out and no -logFile");
                Quit(3);
                yield break;
            }
            Directory.CreateDirectory(_oracleOut);

            OracleScenarioDef sc = null;
            string loadErr = null;
            try { sc = JsonUtility.FromJson<OracleScenarioDef>(File.ReadAllText(o.OracleScenario)); }
            catch (Exception e) { loadErr = e.GetType().Name + ": " + e.Message; }
            if (sc == null || sc.steps == null || sc.steps.Length == 0) loadErr = loadErr ?? "scenario has no steps";

            var steps = new List<OracleStepResult>();
            string verdict = null, reason = "";
            int failedStep = -1;
            if (loadErr != null)
            {
                verdict = "INVALID RUN"; reason = "scenario unreadable: " + loadErr;
            }
            else
            {
                result.scenario = sc.name ?? "";
                WorkshopUiLog.Info("oracle", "start scenario=" + sc.name + " file=" + o.OracleScenario + " steps=" + sc.steps.Length
                    + " mutant=" + (string.IsNullOrEmpty(activeMutant) ? "-" : activeMutant) + " out=" + _oracleOut);
                float t0 = Time.realtimeSinceStartup;
                for (int i = 0; i < sc.steps.Length; i++)
                {
                    var st = sc.steps[i] ?? new OracleStepDef();
                    var sr = new OracleStepResult { index = i, type = st.type ?? "" };
                    if (Time.realtimeSinceStartup - t0 > sc.timeoutS)
                    {
                        _stepOutcome = StepOutcome.Invalid; _stepDetail = "scenario timeout " + sc.timeoutS.ToString("F0", CultureInfo.InvariantCulture) + " s";
                    }
                    else
                    {
                        _stepOutcome = StepOutcome.Ok; _stepDetail = "";
                        yield return RunStep(st, sc);
                    }
                    sr.result = _stepOutcome == StepOutcome.Ok ? "ok" : (_stepOutcome == StepOutcome.Fail ? "fail" : "invalid");
                    sr.detail = _stepDetail;
                    sr.tS = Time.realtimeSinceStartup - t0;
                    steps.Add(sr);
                    WorkshopUiLog.Write(_stepOutcome == StepOutcome.Ok ? WorkshopUiLog.Level.Info : WorkshopUiLog.Level.Warn, "oracle",
                        "step " + i + " " + st.type + " " + sr.result + " :: " + _stepDetail);
                    if (_stepOutcome != StepOutcome.Ok)
                    {
                        verdict = _stepOutcome == StepOutcome.Fail ? "FAIL" : "INVALID RUN";
                        reason = "step " + i + " (" + st.type + "): " + _stepDetail;
                        failedStep = i;
                        break;
                    }
                }
                if (verdict == null) { verdict = "PASS"; reason = "all " + sc.steps.Length + " steps ok"; }
            }

            // evidence: the final screen is always captured, also on FAIL (what the player saw)
            yield return Shot(_oracleOut, "oracle-final");
            string shot = Path.Combine(_oracleOut, "oracle-final.png");
            result.screenshot = File.Exists(shot) ? shot : "";
            if (verdict == "PASS" && result.screenshot.Length == 0) { verdict = "INVALID RUN"; reason = "screenshot missing"; }
            if (verdict == "PASS" && string.IsNullOrEmpty(WorkshopUiLog.FilePath)) { verdict = "INVALID RUN"; reason = "UI log missing (no -logFile / --workshop-ui-log)"; }

            result.verdict = verdict;
            result.reason = reason;
            result.failedStep = failedStep;
            result.steps = steps.ToArray();
            result.uiLog = WorkshopUiLog.FilePath ?? "";
            result.clicks = WorkshopUiLog.ClickCount;
            result.posts = WorkshopUiLog.PostCount;
            result.zonioPosts = WorkshopUiLog.ZonioPostCount;
            result.baselineUnits = _baseUnits;
            result.baselineLinks = _baseLinks;
            result.finalUnits = Boot.Zonio != null ? ActiveUnits() : -1;
            result.finalLinks = Boot.Zonio != null ? ActiveLinks() : -1;
            result.finishedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            File.WriteAllText(Path.Combine(_oracleOut, "oracle-client.json"), JsonUtility.ToJson(result, true));
            WorkshopUiLog.Write(verdict == "PASS" ? WorkshopUiLog.Level.Info : WorkshopUiLog.Level.Warn, "oracle", "verdict " + verdict + " :: " + reason);
            Debug.Log("WORKSHOP oracle verdict " + verdict + " :: " + reason);
            Quit(verdict == "PASS" ? 0 : (verdict == "FAIL" ? 1 : 3));
        }

        IEnumerator RunStep(OracleStepDef st, OracleScenarioDef sc)
        {
            switch (st.type)
            {
                case "waitReady": yield return StepWaitReady(st, sc); break;
                case "cursor":
                    if (st.action == "unlock") { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }   // = the effect of Tab (WorkshopWalker.Update)
                    else if (st.action == "lock") { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
                    else { _stepOutcome = StepOutcome.Invalid; _stepDetail = "cursor action must be unlock|lock"; yield break; }
                    yield return null;
                    _stepDetail = "cursor " + Cursor.lockState;
                    break;
                case "click":
                    MarkClick();
                    ClickOutcome co = TryClick(st, out string cd);
                    if (st.expectBlocked)
                    {
                        if (co == ClickOutcome.Blocked) _stepDetail = "blocked as expected: " + cd;
                        else { _stepOutcome = co == ClickOutcome.NotFound ? StepOutcome.Invalid : StepOutcome.Fail; _stepDetail = "expected blocked, got " + co + ": " + cd; }
                    }
                    else if (co == ClickOutcome.Clicked) _stepDetail = cd;
                    else { _stepOutcome = co == ClickOutcome.NotFound ? StepOutcome.Invalid : StepOutcome.Fail; _stepDetail = co + ": " + cd; }
                    yield return null;
                    break;
                case "key": StepKey(st); yield return null; break;
                case "hold": yield return StepHold(st); break;
                case "kartAutopilot": yield return StepKartAutopilot(st); break;
                case "type": StepType(st); yield return null; break;
                case "teleport": StepTeleport(st); yield return null; yield return null; break;
                case "walk": yield return StepWalk(st); break;
                case "elevator": StepElevator(st); yield return null; break;
                case "expect": yield return StepExpect(st); break;
                case "wait": yield return new WaitForSecondsRealtime(Mathf.Max(0f, st.timeoutS)); _stepDetail = "waited " + st.timeoutS.ToString("F1", CultureInfo.InvariantCulture) + " s"; break;
                case "screenshot":
                    string nm = string.IsNullOrEmpty(st.name) ? "step" : st.name;
                    yield return Shot(_oracleOut, nm);
                    _stepDetail = Path.Combine(_oracleOut, nm + ".png");
                    break;
                default: _stepOutcome = StepOutcome.Invalid; _stepDetail = "unknown step type '" + st.type + "'"; break;
            }
        }

        IEnumerator StepWaitReady(OracleStepDef st, OracleScenarioDef sc)
        {
            float timeout = st.timeoutS > 0f ? st.timeoutS : 60f;
            float t0 = Time.realtimeSinceStartup;
            while (Boot.Phase != WorkshopBootstrap.PhaseKind.Ready && Time.realtimeSinceStartup - t0 < timeout) yield return null;
            if (Boot.Phase != WorkshopBootstrap.PhaseKind.Ready) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "Workshop server not ready: " + Boot.ErrorText.Replace('\n', ' '); yield break; }
            while ((Boot.Zonio == null || !Boot.Zonio.Probed || (Boot.Zonio.Reality1Enabled && !Boot.Zonio.UnitsProbed)) && Time.realtimeSinceStartup - t0 < timeout) yield return null;

            string unmet = UnmetRequirements(sc.requires);
            while (unmet.Length > 0 && Time.realtimeSinceStartup - t0 < timeout)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                unmet = UnmetRequirements(sc.requires);
            }
            if (unmet.Length > 0) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "precondition not reproduced: " + unmet; yield break; }

            // let the panels build their lists from the first units snapshot before anything is clicked
            yield return new WaitForSecondsRealtime(1f);
            string activeMutant = !string.IsNullOrEmpty(Boot.Options.OracleMutant) ? Boot.Options.OracleMutant : (Environment.GetEnvironmentVariable("WHATIF_ORACLE_MUTANT") ?? "");
            if (!ApplyMutant(activeMutant, out string md)) { _stepOutcome = StepOutcome.Invalid; _stepDetail = md; yield break; }
            _baseUnits = Boot.Zonio != null ? ActiveUnits() : 0;
            _baseLinks = Boot.Zonio != null ? ActiveLinks() : 0;
            var s = Boot.Zonio != null ? Boot.Zonio.LatestState : null;
            _stepDetail = "ready units=" + _baseUnits + " links=" + _baseLinks + " conn=" + (s != null ? s.connectionState : "-")
                + " canAssemble=" + (Boot.Zonio != null && Boot.Zonio.Capabilities != null && Boot.Zonio.Capabilities.canAssemble)
                + " cursor=" + Cursor.lockState + (md.Length > 0 ? " " + md : "");
        }

        string UnmetRequirements(string[] reqs)
        {
            if (reqs == null) return "";
            var z = Boot.Zonio;
            var sb = new StringBuilder();
            for (int i = 0; i < reqs.Length; i++)
            {
                switch (reqs[i])
                {
                    case "reality1":
                        if (z == null || !z.Reality1Enabled) sb.Append("reality1=off (server without modules.reality1.v0.json: zonio-observer-disabled); ");
                        break;
                    case "upstreamLive":
                        string conn = z != null && z.LatestState != null ? z.LatestState.connectionState : "(no state)";
                        if (conn != "live") sb.Append("upstream connectionState=").Append(conn).Append("; ");
                        break;
                    case "canAssemble":
                        if (z == null || z.Capabilities == null || !z.Capabilities.canAssemble)
                            sb.Append("canAssemble=false rejectReason=").Append(z != null && z.Capabilities != null ? z.Capabilities.rejectReason : "-").Append("; ");
                        break;
                    default: sb.Append("unknown requirement '").Append(reqs[i]).Append("'; "); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Deliberately broken client (test-the-test: a check that cannot fail checks nothing).
        ///   spawn-broken (run-lab.ps1 still validates the older name create-no-listener, accepted as an alias): the //spawn handler is swapped for one that
        ///       swallows the command - it answers nothing and sends no POST, so every check that needs a unit must FAIL;
        ///   cover-popup (alias cover-build-panel, the old name run-lab.ps1 validates): an invisible raycast blocker over the whole screen - a click on the popup must be reported as covered.
        /// </summary>
        bool ApplyMutant(string mutant, out string detail)
        {
            detail = "";
            if (string.IsNullOrEmpty(mutant)) return true;
            if (mutant == "spawn-broken" || mutant == "create-no-listener")
            {
                if (Boot.Console == null || !Boot.Console.Registry.Replace("spawn", c => { /* MUTANT: swallowed, no reply, no request */ }))
                { detail = "mutant target missing: console command //spawn"; return false; }
                detail = "MUTANT spawn-broken applied (//spawn swallows the command)";
            }
            else if (mutant == "cover-popup" || mutant == "cover-build-panel")
            {
                var go = new GameObject("OracleMutantCover");
                var c = go.AddComponent<Canvas>(); c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = 1000;
                go.AddComponent<GraphicRaycaster>();
                var img = new GameObject("Blocker").AddComponent<Image>();
                img.transform.SetParent(go.transform, false);
                img.color = new Color(0f, 0f, 0f, 0f);
                var rt = img.rectTransform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
                detail = "MUTANT cover-popup applied (invisible blocker over the screen)";
            }
            else if (mutant == "kart-track-none")
            {
                Boot.SuppressKartTrack = true;
                detail = "MUTANT kart-track-none applied (KartTrack will not be built)";
            }
            else if (mutant == "kart-enter-ignored")
            {
                if (Boot.KartHost == null) { detail = "mutant target missing: KartHost"; return false; }
                Boot.KartHost.SetMutantEnterIgnored(true);
                detail = "MUTANT kart-enter-ignored applied (F enter ignored)";
            }
            else if (mutant == "kart-autopilot-off")
            {
                _mutantAutopilotOff = true;
                detail = "MUTANT kart-autopilot-off applied (the kartAutopilot step does nothing)";
            }
            else if (mutant == "kart-camera-wide")
            {
                if (!(Boot.KartHost is IKartAutopilotHost mh)) { detail = "mutant target missing: kart host"; return false; }
                mh.SetMutantWideCameraSphere(true);
                detail = "MUTANT kart-camera-wide applied (kart camera collision sphere 0.35 m, as before WI-082)";
            }
            else if (mutant == "kart-track-flat")
            {
                Boot.FlattenKartTrack = true;
                detail = "MUTANT kart-track-flat applied (all centerlineY = 0, no bridges, no barriers)";
            }
            else if (mutant == "placement-ignore-slot" || mutant == "values-ignore-telemetry" || mutant == "dash-empty" || mutant == "empty-data" || mutant == "catalog-altg-broken" || mutant == "blind-ignore-stop" || mutant == "fixture-wrong-window")
            {
                detail = "MUTANT " + mutant + " delegated via WHATIF_ORACLE_MUTANT";
            }
            else { detail = "unknown mutant '" + mutant + "' (spawn-broken | cover-popup | kart-track-none | kart-track-flat | kart-enter-ignored | kart-autopilot-off | kart-camera-wide | placement-ignore-slot | values-ignore-telemetry | dash-empty; old names create-no-listener | cover-build-panel | empty-data)"; return false; }
            WorkshopUiLog.Warn("oracle", detail);
            return true;
        }

        void MarkClick()
        {
            var z = Boot.Zonio;
            _reqIdAtClick = z != null && z.LatestRequest != null ? z.LatestRequest.requestId : "";
            _postsAtClick = WorkshopUiLog.PostCount;
            _srvLogPosAtClick = FileLength(Boot.Options.OracleServerLog);
            _uiLogPosAtClick = FileLength(WorkshopUiLog.FilePath);
            _chatAtClick = Boot.Console != null ? Boot.Console.Chat.Total : 0;
        }

        int _chatAtClick;

        /// <summary>Oracle step <c>key</c>: one key to the console, through the same <see cref="ConsoleView.HandleKey"/> the keyboard uses. Marks the baselines like a click (a command is the action).</summary>
        void StepKey(OracleStepDef st)
        {
            if (string.Equals(st.key, "Alt+G", StringComparison.OrdinalIgnoreCase))
            {
                if (Boot.CatalogModal == null) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "no catalog modal in this client"; return; }
                MarkClick();
                bool ok = Boot.CatalogModal.HandleAltG();
                _stepDetail = "key Alt+G " + (ok ? "handled" : "ignored") + " (catalogOpen=" + Boot.CatalogModal.IsOpen + " cursor=" + Cursor.lockState + ")";
                if (st.expectBlocked && ok) { _stepOutcome = StepOutcome.Fail; _stepDetail = "expected Alt+G to be ignored, it succeeded"; }
                else if (!st.expectBlocked && !ok) { _stepOutcome = StepOutcome.Fail; _stepDetail = "Alt+G ignored"; }
                return;
            }
            if (string.Equals(st.key, "Mouse0", StringComparison.OrdinalIgnoreCase) || string.Equals(st.key, "FirePlacement", StringComparison.OrdinalIgnoreCase))
            {
                if (Boot.Placement == null) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "no placement controller in this client"; return; }
                MarkClick();
                bool ok = Boot.Placement.HandleFireInput();
                _stepDetail = "key " + st.key + " " + (ok ? "handled" : "ignored") + " (held=" + Boot.Placement.ActiveHeldUnitId + " aim=" + Boot.Placement.AimedSlotId + ")";
                if (st.expectBlocked && ok) { _stepOutcome = StepOutcome.Fail; _stepDetail = "expected " + st.key + " to be ignored, it succeeded"; }
                else if (!st.expectBlocked && !ok) { _stepOutcome = StepOutcome.Fail; _stepDetail = st.key + " ignored"; }
                return;
            }

            KeyCode k;
            try { k = (KeyCode)Enum.Parse(typeof(KeyCode), st.key ?? "", true); }
            catch (ArgumentException) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "unknown key '" + st.key + "'"; return; }

            if (k == KeyCode.Escape && Boot.CatalogModal != null && Boot.CatalogModal.IsOpen)
            {
                MarkClick();
                Boot.CatalogModal.Close();
                _stepDetail = "key Escape closed catalog modal (cursor=" + Cursor.lockState + ")";
                return;
            }

            var con = Boot.Console;
            if (k == KeyCode.F && Boot.KartHost != null && Boot.KartHost.HasKart && (con == null || !con.IsOpen))
            {
                MarkClick();
                bool ok = Boot.KartHost.IsDriving ? Boot.KartHost.TryExitKart() : Boot.KartHost.TryEnterKart();
                _stepDetail = "kart key F " + (ok ? "handled" : "ignored") + " (driving=" + Boot.KartHost.IsDriving + ", near=" + Boot.KartHost.IsNearKart + ")";
                if (st.expectBlocked && ok) { _stepOutcome = StepOutcome.Fail; _stepDetail = "expected kart F to be ignored, it succeeded"; }
                else if (!st.expectBlocked && !ok) { _stepOutcome = StepOutcome.Fail; _stepDetail = "kart F ignored (near=" + Boot.KartHost.IsNearKart + ")"; }
                return;
            }

            if (con == null) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "no console in this client"; return; }
            MarkClick();
            string before = "open=" + con.IsOpen + " popup=" + con.PopupOpen;
            bool used = con.HandleKey(k);
            _stepDetail = "key " + k + " " + (used ? "handled" : "ignored") + " (" + before + " -> open=" + con.IsOpen + " popup=" + con.PopupOpen + " cursor=" + Cursor.lockState + ")";
            if (st.expectBlocked && used) { _stepOutcome = StepOutcome.Fail; _stepDetail = "expected the console to ignore " + k + ", it handled it"; }
            else if (!st.expectBlocked && !used) { _stepOutcome = StepOutcome.Fail; _stepDetail = "console ignored " + k + " (" + before + ")"; }
        }

        /// <summary>Oracle step <c>type</c>: text into the console input line (it must be open: a player cannot type into a closed console).</summary>
        void StepType(OracleStepDef st)
        {
            var con = Boot.Console;
            if (con == null) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "no console in this client"; return; }
            bool missing = false;
            string text = Fill(Fill(Fill(Fill(st.text ?? "", "{lastUnit}", con.LastUnitId, ref missing), "{prevUnit}", con.PrevUnitId, ref missing), "{lastLink}", con.LastLinkId, ref missing), "{lastSlot}", con.LastSlot, ref missing);
            text = ReplaceFixtureAndFamilyPlaceholders(text, ref missing);
            if (missing) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "placeholder without value in '" + st.text + "' (no previous command answered that id)"; return; }
            if (Boot.CatalogModal != null && Boot.CatalogModal.IsOpen)
            {
                Boot.CatalogModal.SetQuery(text);
                _stepDetail = "catalog search \"" + text + "\"";
                return;
            }
            bool typed = con.TypeText(text);
            if (st.expectBlocked)
            {
                if (typed) { _stepOutcome = StepOutcome.Fail; _stepDetail = "expected the closed console to refuse input, it accepted \"" + text + "\""; }
                else _stepDetail = "refused as expected (open=" + con.IsOpen + " popup=" + con.PopupOpen + ")";
                return;
            }
            if (!typed) { _stepOutcome = StepOutcome.Fail; _stepDetail = "console is not open for input (open=" + con.IsOpen + " popup=" + con.PopupOpen + "): a player cannot type"; return; }
            _stepDetail = "typed \"" + text + "\"";
        }

        static string Fill(string text, string key, string value, ref bool missing)
        {
            if (text.IndexOf(key, StringComparison.Ordinal) < 0) return text;
            if (string.IsNullOrEmpty(value)) { missing = true; return text; }
            return text.Replace(key, value);
        }

        /// <summary>Oracle step <c>teleport</c>: puts the player at x,z on the current floor looking along yaw/pitch (for screenshots of a place, e.g. the lab beacon).</summary>
        void StepTeleport(OracleStepDef st)
        {
            float y = Boot.Floor != null ? (float)Boot.Floor.elevation : 0f;
            Boot.Walker.Teleport(new Vector3(st.x, y, st.z), st.yaw, st.pitch);
            _stepDetail = "teleport (" + st.x.ToString("F1", CultureInfo.InvariantCulture) + "," + st.z.ToString("F1", CultureInfo.InvariantCulture) + ") yaw=" + st.yaw.ToString("F0", CultureInfo.InvariantCulture);
        }

        /// <summary>Oracle step <c>walk</c>: walks the player using CharacterController collision toward (x, z) until within 0.35 m or timeout.</summary>
        IEnumerator StepWalk(OracleStepDef st)
        {
            float timeout = st.timeoutS > 0f ? st.timeoutS : 15f;
            var target = new Vector2(st.x, st.z);
            Boot.Walker.AutoWalkTarget = target;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < timeout)
            {
                Vector3 p = Boot.Walker.Feet;
                if (Vector2.Distance(new Vector2(p.x, p.z), target) <= 0.35f)
                {
                    Boot.Walker.AutoWalkTarget = null;
                    _stepDetail = "walked to (" + p.x.ToString("F2", CultureInfo.InvariantCulture) + "," + p.z.ToString("F2", CultureInfo.InvariantCulture) + ")";
                    yield break;
                }
                yield return null;
            }
            Boot.Walker.AutoWalkTarget = null;
            Vector3 end = Boot.Walker.Feet;
            _stepOutcome = StepOutcome.Fail;
            _stepDetail = "walk to (" + st.x.ToString("F1", CultureInfo.InvariantCulture) + "," + st.z.ToString("F1", CultureInfo.InvariantCulture)
                + ") timed out at (" + end.x.ToString("F2", CultureInfo.InvariantCulture) + "," + end.z.ToString("F2", CultureInfo.InvariantCulture) + ")";
        }

        /// <summary>Oracle step <c>elevator</c>: rides the nearest elevator in reach through ElevatorPanel.Go(floor).</summary>
        void StepElevator(OracleStepDef st)
        {
            if (Boot.Panel == null || Boot.Panel.Shaft == null)
            {
                _stepOutcome = StepOutcome.Fail;
                _stepDetail = "elevator panel not active (player not within door reach)";
                return;
            }
            MarkClick();
            Boot.Panel.Target = st.floor;
            Boot.Panel.Go(st.floor);
            _stepDetail = "elevator " + Boot.Panel.Shaft.id + " -> floor " + st.floor;
        }

        static long FileLength(string path)
        {
            if (string.IsNullOrEmpty(path)) return 0;
            try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch (IOException) { return 0; }
        }

        static string ReadFrom(string path, long pos)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (pos > 0 && pos <= fs.Length) fs.Seek(pos, SeekOrigin.Begin);
                using (var sr = new StreamReader(fs, Encoding.UTF8)) return sr.ReadToEnd();
            }
        }

        ClickOutcome TryClick(OracleStepDef st, out string detail)
        {
            string rawPath = st.path ?? "";
            var con = Boot.Console;
            if (con != null)
            {
                bool missing = false;
                rawPath = Fill(Fill(rawPath, "{lastUnit}", con.LastUnitId, ref missing), "{prevUnit}", con.PrevUnitId, ref missing);
                if (missing) { detail = "placeholder without value in click path '" + st.path + "'"; return ClickOutcome.NotFound; }
            }
            var b = FindButton(rawPath, st.nth, out string why);
            if (b == null) { detail = why; return ClickOutcome.NotFound; }
            string p = WorkshopUiLog.HierarchyPath(b.transform);
            if (!b.gameObject.activeInHierarchy) { detail = "inactive/hidden: " + p; return ClickOutcome.Blocked; }
            if (!b.IsInteractable()) { detail = "interactable=false: " + p; return ClickOutcome.Blocked; }
            // with a locked cursor Unity's input module sends no pointer events to the UI: the player must press Tab first (defect U2)
            if (Cursor.lockState != CursorLockMode.None) { detail = "cursor " + Cursor.lockState + ": a player cannot click " + p; return ClickOutcome.Blocked; }
            var es = EventSystem.current;
            if (es == null) { detail = "no EventSystem"; return ClickOutcome.Blocked; }
            var rt = (RectTransform)b.transform;
            var canvas = b.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 screen = RectTransformUtility.WorldToScreenPoint(cam, rt.TransformPoint(rt.rect.center));
            string at = "(" + screen.x.ToString("F0", CultureInfo.InvariantCulture) + "," + screen.y.ToString("F0", CultureInfo.InvariantCulture) + ")";
            if (screen.x < 0f || screen.y < 0f || screen.x >= Screen.width || screen.y >= Screen.height) { detail = "off-screen " + at + ": " + p; return ClickOutcome.Blocked; }

            var ped = new PointerEventData(es) { position = screen, button = PointerEventData.InputButton.Left };
            _hits.Clear();
            es.RaycastAll(ped, _hits);
            if (_hits.Count == 0) { detail = "nothing under the centre " + at + " (canvas hidden?): " + p; return ClickOutcome.Blocked; }
            GameObject top = _hits[0].gameObject;
            GameObject handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(top);
            if (handler != b.gameObject)
            {
                detail = "covered/unreachable at " + at + ": top=" + WorkshopUiLog.HierarchyPath(top.transform) + " instead of " + p;
                return ClickOutcome.Blocked;
            }

            // the same down/up/click sequence StandaloneInputModule sends for one left mouse click at that point
            ped.pointerCurrentRaycast = _hits[0];
            ped.pointerPressRaycast = _hits[0];
            ped.pressPosition = screen;
            ped.eligibleForClick = true;
            ped.clickCount = 1;
            ped.clickTime = Time.unscaledTime;
            ped.rawPointerPress = top;
            GameObject down = ExecuteEvents.ExecuteHierarchy(top, ped, ExecuteEvents.pointerDownHandler);
            ped.pointerPress = down != null ? down : handler;
            ExecuteEvents.Execute(ped.pointerPress, ped, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(handler, ped, ExecuteEvents.pointerClickHandler);
            detail = "clicked " + p + " at " + at + " label=\"" + WorkshopUiLog.Label(b) + "\"";
            return ClickOutcome.Clicked;
        }

        /// <summary>Button whose hierarchy path equals <paramref name="path"/> or ends with "/"+path; nth is 1-based in hierarchy order, 0 = must be unique.</summary>
        static Button FindButton(string path, int nth, out string why)
        {
            why = "";
            if (string.IsNullOrEmpty(path)) { why = "click step without path"; return null; }
            var all = FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var keys = new List<string>();
            var map = new Dictionary<string, Button>();
            for (int i = 0; i < all.Length; i++)
            {
                string full = WorkshopUiLog.HierarchyPath(all[i].transform);
                if (full != path && !full.EndsWith("/" + path, StringComparison.Ordinal)) continue;
                string key = SiblingKey(all[i].transform) + "#" + all[i].GetInstanceID();
                keys.Add(key); map[key] = all[i];
            }
            keys.Sort(StringComparer.Ordinal);
            if (keys.Count == 0) { why = "no Button at path '" + path + "'"; return null; }
            if (nth <= 0)
            {
                if (keys.Count > 1) { why = "ambiguous path '" + path + "': " + keys.Count + " buttons, set nth (1-based)"; return null; }
                return map[keys[0]];
            }
            if (nth > keys.Count) { why = "nth=" + nth + " but only " + keys.Count + " buttons at '" + path + "'"; return null; }
            return map[keys[nth - 1]];
        }

        static string SiblingKey(Transform t)
        {
            string k = "";
            for (var x = t; x != null; x = x.parent) k = x.GetSiblingIndex().ToString("D4", CultureInfo.InvariantCulture) + "." + k;
            return k;
        }

        int ActiveUnits()
        {
            var units = Boot.Zonio.Units; int n = 0;
            for (int i = 0; i < units.Count; i++)
                if (units[i] != null && !string.Equals(units[i].lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }

        int ActiveLinks()
        {
            var links = Boot.Zonio.Links; int n = 0;
            for (int i = 0; i < links.Count; i++)
                if (links[i] != null && !string.Equals(links[i].state, "removed", StringComparison.OrdinalIgnoreCase)) n++;
            return n;
        }

        IEnumerator StepExpect(OracleStepDef st)
        {
            float timeout = st.timeoutS > 0f ? st.timeoutS : 10f;
            float t0 = Time.realtimeSinceStartup;
            if (st.checks == null || st.checks.Length == 0) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "expect without checks"; yield break; }
            var report = new StringBuilder();
            while (true)
            {
                report.Length = 0;
                bool all = true;
                for (int i = 0; i < st.checks.Length; i++)
                {
                    int r = EvalCheck(st.checks[i], out string actual);
                    if (r < 0) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "check '" + st.checks[i] + "' cannot be evaluated: " + actual; yield break; }
                    if (r == 0) all = false;
                    report.Append(r == 1 ? "[ok] " : "[--] ").Append(st.checks[i]).Append(" (actual ").Append(actual).Append("); ");
                }
                if (all) { _stepDetail = report.ToString(); yield break; }
                if (Time.realtimeSinceStartup - t0 >= timeout)
                {
                    _stepOutcome = StepOutcome.Fail;
                    _stepDetail = "not met within " + timeout.ToString("F0", CultureInfo.InvariantCulture) + " s: " + report;
                    yield break;
                }
                yield return new WaitForSecondsRealtime(0.25f);
            }
        }

        /// <summary>1 = met, 0 = not (yet) met, -1 = cannot be evaluated (INVALID RUN). Syntax: key op value, op in = != &gt;= &lt;= ~ (contains).</summary>
        int EvalCheck(string expr, out string actual)
        {
            actual = "";
            if (string.IsNullOrEmpty(expr)) { actual = "empty check"; return -1; }
            int from = expr.StartsWith("text(", StringComparison.Ordinal) ? Math.Max(0, expr.IndexOf(')')) : 0;
            int opAt = -1; string op = null;
            string[] ops = { ">=", "<=", "!=", "~", "=" };
            for (int i = from; i < expr.Length && opAt < 0; i++)
                foreach (var cand in ops)
                    if (string.CompareOrdinal(expr, i, cand, 0, cand.Length) == 0) { opAt = i; op = cand; break; }
            if (opAt <= 0) { actual = "no operator"; return -1; }
            string key = expr.Substring(0, opAt).Trim();
            string val = expr.Substring(opAt + op.Length).Trim();
            var z = Boot.Zonio;

            switch (key)
            {
                case "unitsDelta": return CmpInt(z != null ? ActiveUnits() - _baseUnits : int.MinValue, op, val, out actual);
                case "linksDelta": return CmpInt(z != null ? ActiveLinks() - _baseLinks : int.MinValue, op, val, out actual);
                case "units": return CmpInt(z != null ? ActiveUnits() : int.MinValue, op, val, out actual);
                case "links": return CmpInt(z != null ? ActiveLinks() : int.MinValue, op, val, out actual);
                case "postsSinceClick": return CmpInt(WorkshopUiLog.PostCount - _postsAtClick, op, val, out actual);
                case "lastPostStatus":
                    if (WorkshopUiLog.PostCount == _postsAtClick) { actual = "(no POST since click)"; return 0; }
                    return CmpInt((int)WorkshopUiLog.LastPostStatus, op, val, out actual);
                case "requestStatus":
                case "requestOperation":
                case "requestErrorCode":
                    {
                        var r = z != null ? z.LatestRequest : null;
                        if (r == null || r.requestId == _reqIdAtClick) { actual = "(no new request since click)"; return 0; }
                        string f = key == "requestStatus" ? r.status : (key == "requestOperation" ? r.operation : r.errorCode);
                        return CmpStr(f, op, val, out actual);
                    }
                case "lastCommandError": return CmpStr(z != null ? z.LastCommandError : "", op, val, out actual);
                case "connection": return CmpStr(z != null && z.LatestState != null ? z.LatestState.connectionState : "", op, val, out actual);
                case "canAssemble": return CmpStr(z != null && z.Capabilities != null && z.Capabilities.canAssemble ? "true" : "false", op, val, out actual);
                case "reality1": return CmpStr(z != null && z.Reality1Enabled ? "true" : "false", op, val, out actual);
                case "cursor": return CmpStr(Cursor.lockState == CursorLockMode.None ? "unlocked" : "locked", op, val, out actual);
                case "consoleOpen": return CmpStr(Boot.Console != null && Boot.Console.IsOpen ? "true" : "false", op, val, out actual);
                case "catalogOpen": return CmpStr(Boot.CatalogModal != null && Boot.CatalogModal.IsOpen ? "true" : "false", op, val, out actual);
                case "heldUnit":
                    {
                        string expected = val ?? "";
                        if (Boot.Console != null)
                        {
                            expected = expected.Replace("{lastUnit}", Boot.Console.LastUnitId ?? "").Replace("{prevUnit}", Boot.Console.PrevUnitId ?? "");
                        }
                        return CmpStr(Boot.Placement != null ? Boot.Placement.ActiveHeldUnitId : "", op, expected, out actual);
                    }
                case "heldSpawnId": return CmpStr(Boot.Placement != null ? Boot.Placement.ActiveHeldSpawnId : "", op, val, out actual);
                case "aimedSlot": return CmpStr(Boot.Placement != null ? Boot.Placement.AimedSlotId : "", op, val, out actual);
                case "aimedTarget": return CmpStr(Boot.Placement != null ? Boot.Placement.AimedTargetId : "", op, ReplaceUnitPlaceholders(val), out actual);
                case "aimedTargetKind": return CmpStr(Boot.Placement != null ? Boot.Placement.AimedTargetKind : "", op, val, out actual);
                case "aimedCompatible": return CmpStr(Boot.Placement != null && Boot.Placement.AimedTargetCompatible ? "true" : "false", op, val, out actual);
                case "fixtureCount":
                    return CmpInt(z != null && z.CurrentMounts != null && z.CurrentMounts.fixtures != null ? z.CurrentMounts.fixtures.Length : 0, op, val, out actual);
                case "popupOpen": return CmpStr(Boot.Console != null && Boot.Console.PopupOpen ? "true" : "false", op, val, out actual);
                case "popupTitle": return CmpStr(Boot.Console != null ? Boot.Console.PopupTitle : "", op, val, out actual);
                case "inputText": return CmpStr(Boot.Console != null ? Boot.Console.InputText : "", op, val, out actual);
                case "consolePending": return CmpInt(Boot.Console != null ? Boot.Console.Pending : int.MinValue, op, val, out actual);
                case "commands": return CmpInt(Boot.Console != null ? Boot.Console.CommandsRun : int.MinValue, op, val, out actual);
                case "floor": return CmpInt(Boot.CurrentIndex, op, val, out actual);
                case "kartTrack": return CmpStr(Boot.CurrentTrack != null ? "true" : "false", op, val, out actual);
                case "driving": return CmpStr(Boot.KartHost != null && Boot.KartHost.IsDriving ? "true" : "false", op, val, out actual);
                case "kartStuck": return CmpStr(Boot.KartHost != null && Boot.KartHost.StuckTriggered ? "true" : "false", op, val, out actual);
                case "kartLaps": return CmpInt(Boot.KartHost is IKartAutopilotHost lh && Boot.KartHost.HasKart ? lh.LapsCompleted : int.MinValue, op, val, out actual);
                case "kartCamDistance":
                    {
                        Camera cam = Camera.main;
                        float dist = float.NaN;
                        if (cam != null && Boot.KartHost != null && Boot.KartHost.TryGetKartBoundsCenter(out Vector3 kc)) dist = Vector3.Distance(cam.transform.position, kc);
                        return CmpFloat(dist, op, val, out actual);
                    }
                case "kartMaxY": return CmpFloat(KartYRelativeToFloor(true), op, val, out actual);
                case "kartMinY": return CmpFloat(KartYRelativeToFloor(false), op, val, out actual);
                case "kartDistance": return CmpFloat(Boot.KartHost != null ? Boot.KartHost.DistanceAlongTrackMeters : float.NaN, op, val, out actual);
                case "kartOnScreen":
                    {
                        Camera cam = Camera.main;
                        bool onScreen = false;
                        string vpInfo = "(no kart/cam)";
                        if (cam != null && Boot.KartHost != null && Boot.KartHost.TryGetKartBoundsCenter(out Vector3 center))
                        {
                            Vector3 vp = cam.WorldToViewportPoint(center);
                            onScreen = vp.z > 0f && vp.x >= 0.2f && vp.x <= 0.8f && vp.y >= 0.2f && vp.y <= 0.8f;
                            vpInfo = string.Format(CultureInfo.InvariantCulture, "vp=({0:F2},{1:F2},{2:F2})", vp.x, vp.y, vp.z);
                        }
                        int res = CmpStr(onScreen ? "true" : "false", op, val, out actual);
                        actual = (onScreen ? "true" : "false") + " " + vpInfo;
                        return res;
                    }
                case "popup":
                    {
                        if (Boot.Console == null) { actual = "no console"; return -1; }
                        if (op != "~") { actual = "popup supports only ~"; return -1; }
                        bool hit = Boot.Console.PopupContains(ReplaceUnitPlaceholders(val));
                        actual = hit ? "found" : (Boot.Console.PopupOpen ? "not in " + Boot.Console.PopupLineCount + " popup lines" : "(no popup open)");
                        return hit ? 1 : 0;
                    }
                case "chat":
                    {
                        // only lines written since the last key/click step: an old "OK" must not satisfy a new command
                        if (Boot.Console == null) { actual = "no console"; return -1; }
                        if (op != "~") { actual = "chat supports only ~"; return -1; }
                        int fresh = Math.Min(ConsoleChat.Capacity, Boot.Console.Chat.Total - _chatAtClick);
                        bool hit = Boot.Console.Chat.Contains(ReplaceUnitPlaceholders(val), fresh);
                        actual = hit ? "found" : "not in " + fresh + " new chat lines";
                        return hit ? 1 : 0;
                    }
                case "serverLog":
                    {
                        string p = Boot.Options.OracleServerLog;
                        if (string.IsNullOrEmpty(p) || !File.Exists(p)) { actual = "server log not available (--oracle-server-log " + (p ?? "unset") + ")"; return -1; }
                        if (op != "~") { actual = "serverLog supports only ~"; return -1; }
                        string tail = ReadFrom(p, _srvLogPosAtClick);
                        bool hit = tail.IndexOf(ReplaceUnitPlaceholders(val), StringComparison.Ordinal) >= 0;
                        actual = hit ? "found" : "not in " + tail.Length + " new bytes";
                        return hit ? 1 : 0;
                    }
                case "uiLog":
                    {
                        string p = WorkshopUiLog.FilePath;
                        if (string.IsNullOrEmpty(p) || !File.Exists(p)) { actual = "UI log not available"; return -1; }
                        if (op != "~") { actual = "uiLog supports only ~"; return -1; }
                        string tail = ReadFrom(p, _uiLogPosAtClick);
                        bool hit = tail.IndexOf(ReplaceUnitPlaceholders(val), StringComparison.Ordinal) >= 0;
                        actual = hit ? "found" : "not in " + tail.Length + " new bytes";
                        return hit ? 1 : 0;
                    }
            }
            if (key.StartsWith("posInRect(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string inner = key.Substring(10, key.Length - 11);
                string[] parts = inner.Split(',');
                if (parts.Length != 4
                    || !float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float rx0)
                    || !float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float rz0)
                    || !float.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float rx1)
                    || !float.TryParse(parts[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float rz1))
                {
                    actual = "invalid posInRect(x0,z0,x1,z1)";
                    return -1;
                }
                Vector3 p = Boot.Walker.Feet;
                bool inside = p.x >= rx0 && p.x <= rx1 && p.z >= rz0 && p.z <= rz1;
                int res = CmpStr(inside ? "true" : "false", op, val, out actual);
                actual = (inside ? "true" : "false") + " at (" + p.x.ToString("F2", CultureInfo.InvariantCulture) + "," + p.z.ToString("F2", CultureInfo.InvariantCulture) + ")";
                return res;
            }
            if (key.StartsWith("unitState(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                var u = ResolveOracleUnit(key.Substring(10, key.Length - 11), out string why);
                if (u == null) { actual = why; return 0; }
                return CmpStr(u.lifecycleState, op, val, out actual);
            }
            if (key.StartsWith("unitReason(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                var u = ResolveOracleUnit(key.Substring(11, key.Length - 12), out string why);
                if (u == null) { actual = why; return 0; }
                return CmpStr(u.readinessReason, op, val, out actual);
            }
            if (key.StartsWith("unitSpawnId(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                var u = ResolveOracleUnit(key.Substring(12, key.Length - 13), out string why);
                if (u == null) { actual = why; return 0; }
                return CmpStr(u.spawnId, op, val, out actual);
            }
            if (key.StartsWith("unitRevision(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                var u = ResolveOracleUnit(key.Substring(13, key.Length - 14), out string why);
                if (u == null) { actual = why; return 0; }
                return CmpInt((int)u.revision, op, val, out actual);
            }
            if (key.StartsWith("unitPlacementState(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                var u = ResolveOracleUnit(key.Substring(19, key.Length - 20), out string why);
                if (u == null) { actual = why; return 0; }
                return CmpStr(u.placementState, op, val, out actual);
            }
            if (key.StartsWith("fixtureState(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string id = ReplaceUnitPlaceholders(key.Substring(13, key.Length - 14));
                var fx = z != null ? z.FindFixture(id) : null;
                if (fx == null) { actual = "fixture '" + id + "' not found"; return 0; }
                return CmpStr(fx.placementState, op, val, out actual);
            }
            if (key.StartsWith("fixtureOpening(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string id = ReplaceUnitPlaceholders(key.Substring(15, key.Length - 16));
                var fx = z != null ? z.FindFixture(id) : null;
                if (fx == null) { actual = "fixture '" + id + "' not found"; return 0; }
                return CmpStr(fx.openingId, op, val, out actual);
            }
            if (key.StartsWith("unitMount(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string id = ReplaceUnitPlaceholders(key.Substring(10, key.Length - 11));
                if (z == null || !z.TryGetUnitMount(id, out var m) || m == null) { actual = "no mount for '" + id + "'"; return 0; }
                return CmpStr(m.mountId, op, ReplaceUnitPlaceholders(val), out actual);
            }
            if (key.StartsWith("unitParent(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string id = ReplaceUnitPlaceholders(key.Substring(11, key.Length - 12));
                if (z == null || !z.TryGetUnitMount(id, out var m) || m == null) { actual = "no parent for '" + id + "'"; return 0; }
                return CmpStr(m.parentSpawnId, op, ReplaceUnitPlaceholders(val), out actual);
            }
            if (key.StartsWith("blindPos(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string id = ReplaceUnitPlaceholders(key.Substring(9, key.Length - 10));
                if (Boot.Placement == null || Boot.Placement.FixtureManager == null
                    || !Boot.Placement.FixtureManager.TryGetBlindVisualState(id, out float vPos, out _, out _, out _, out _, out _))
                {
                    actual = "no blind state for '" + id + "'";
                    return 0;
                }
                return CmpFloat(vPos, op, val, out actual);
            }
            if (key.StartsWith("blindConfirmedPos(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string id = ReplaceUnitPlaceholders(key.Substring(18, key.Length - 19));
                if (Boot.Placement == null || Boot.Placement.FixtureManager == null
                    || !Boot.Placement.FixtureManager.TryGetBlindVisualState(id, out _, out float cPos, out _, out _, out _, out _))
                {
                    actual = "no blind state for '" + id + "'";
                    return 0;
                }
                return CmpFloat(cPos, op, val, out actual);
            }
            if (key.StartsWith("blindMotion(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                string id = ReplaceUnitPlaceholders(key.Substring(12, key.Length - 13));
                if (Boot.Placement == null || Boot.Placement.FixtureManager == null
                    || !Boot.Placement.FixtureManager.TryGetBlindVisualState(id, out _, out _, out _, out string mot, out _, out _))
                {
                    actual = "no blind state for '" + id + "'";
                    return 0;
                }
                return CmpStr(mot, op, val, out actual);
            }
            if (key.StartsWith("text(", StringComparison.Ordinal) && key.EndsWith(")", StringComparison.Ordinal))
            {
                // several Texts may share a path (the build panel has five "SelText" rows): met when ANY of them matches
                string tp = key.Substring(5, key.Length - 6);
                var texts = FindObjectsByType<Text>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                int found = 0; string firstActual = null;
                for (int i = 0; i < texts.Length; i++)
                {
                    string full = WorkshopUiLog.HierarchyPath(texts[i].transform);
                    if (full != tp && !full.EndsWith("/" + tp, StringComparison.Ordinal)) continue;
                    found++;
                    int r = CmpStr(texts[i].text.Replace('\n', ' '), op, val, out string a);
                    if (r != 0) { actual = a; return r; }
                    if (firstActual == null) firstActual = a;
                }
                actual = found == 0 ? "no active Text at '" + tp + "'" : (found > 1 ? found + " texts, none matches, first " : "") + firstActual;
                return 0;
            }
            actual = "unknown key '" + key + "'";
            return -1;
        }

        readonly List<string> _trackedWins = new List<string>();
        readonly List<string> _trackedLums = new List<string>();
        readonly List<string> _trackedTouches = new List<string>();
        readonly List<string> _trackedBlinds = new List<string>();
        readonly List<string> _trackedLights = new List<string>();

        void RefreshTrackedIds()
        {
            var z = Boot != null ? Boot.Zonio : null;
            if (z == null) return;
            if (z.CurrentMounts != null && z.CurrentMounts.fixtures != null)
            {
                for (int i = 0; i < z.CurrentMounts.fixtures.Length; i++)
                {
                    var f = z.CurrentMounts.fixtures[i];
                    if (f == null || string.IsNullOrEmpty(f.spawnId)) continue;
                    if (string.Equals(f.kind, "window", StringComparison.Ordinal) && !_trackedWins.Contains(f.spawnId)) _trackedWins.Add(f.spawnId);
                    else if (string.Equals(f.kind, "luminaire", StringComparison.Ordinal) && !_trackedLums.Contains(f.spawnId)) _trackedLums.Add(f.spawnId);
                    else if (string.Equals(f.kind, "touch_anchor", StringComparison.Ordinal) && !_trackedTouches.Contains(f.spawnId)) _trackedTouches.Add(f.spawnId);
                }
            }
            for (int i = 0; i < z.Units.Count; i++)
            {
                var u = z.Units[i];
                if (u == null || string.IsNullOrEmpty(u.unitId) || string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(u.family, "blind", StringComparison.OrdinalIgnoreCase) && !_trackedBlinds.Contains(u.unitId)) _trackedBlinds.Add(u.unitId);
                else if (string.Equals(u.family, "light", StringComparison.OrdinalIgnoreCase) && !_trackedLights.Contains(u.unitId)) _trackedLights.Add(u.unitId);
            }
        }

        string ReplaceFixtureAndFamilyPlaceholders(string text, ref bool missing)
        {
            RefreshTrackedIds();
            string s = text;
            s = Fill(s, "{win1}", _trackedWins.Count >= 1 ? _trackedWins[0] : "", ref missing);
            s = Fill(s, "{win2}", _trackedWins.Count >= 2 ? _trackedWins[1] : "", ref missing);
            s = Fill(s, "{lum1}", _trackedLums.Count >= 1 ? _trackedLums[0] : "", ref missing);
            s = Fill(s, "{touch1}", _trackedTouches.Count >= 1 ? _trackedTouches[0] : "", ref missing);
            s = Fill(s, "{blind1}", _trackedBlinds.Count >= 1 ? _trackedBlinds[0] : "", ref missing);
            s = Fill(s, "{light1}", _trackedLights.Count >= 1 ? _trackedLights[0] : "", ref missing);
            return s;
        }

        string ReplaceUnitPlaceholders(string raw)
        {
            string s = raw ?? "";
            var con = Boot != null ? Boot.Console : null;
            if (con != null)
            {
                s = s.Replace("{lastUnit}", con.LastUnitId ?? "").Replace("{prevUnit}", con.PrevUnitId ?? "");
            }
            bool ignored = false;
            return ReplaceFixtureAndFamilyPlaceholders(s, ref ignored);
        }

        ZonioUnitDescriptor ResolveOracleUnit(string rawId, out string why)
        {
            why = "";
            var z = Boot.Zonio;
            if (z == null) { why = "no Zonio client"; return null; }
            string id = ReplaceUnitPlaceholders(rawId);
            if (string.IsNullOrEmpty(id)) { why = "empty unit id"; return null; }
            for (int i = 0; i < z.Units.Count; i++)
            {
                if (z.Units[i] != null && string.Equals(z.Units[i].unitId, id, StringComparison.Ordinal))
                    return z.Units[i];
            }
            why = "unit '" + id + "' not found";
            return null;
        }

        static int CmpInt(int a, string op, string val, out string actual)
        {
            actual = a == int.MinValue ? "(no Zonio client)" : a.ToString(CultureInfo.InvariantCulture);
            if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)) { actual = "value '" + val + "' is not an integer"; return -1; }
            if (a == int.MinValue) return 0;
            bool ok = op == "=" ? a == b : op == "!=" ? a != b : op == ">=" ? a >= b : op == "<=" ? a <= b : false;
            if (op == "~") { actual = "~ is not defined for numbers"; return -1; }
            return ok ? 1 : 0;
        }

        static int CmpFloat(float a, string op, string val, out string actual)
        {
            actual = float.IsNaN(a) ? "(no kart)" : a.ToString("F2", CultureInfo.InvariantCulture);
            if (!float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float b)) { actual = "value '" + val + "' is not a number"; return -1; }
            if (float.IsNaN(a)) return 0;
            if (op == "~") { actual = "~ is not defined for numbers"; return -1; }
            bool ok = op == "=" ? Mathf.Approximately(a, b) : op == "!=" ? !Mathf.Approximately(a, b) : op == ">=" ? a >= b : op == "<=" ? a <= b : false;
            return ok ? 1 : 0;
        }

        bool _mutantAutopilotOff;

        /// <summary>Highest / lowest kart Y since the last enter, relative to the floor surface (m); NaN without a kart. WI-081 uses it for the overpass.</summary>
        float KartYRelativeToFloor(bool max)
        {
            if (!(Boot.KartHost is IKartAutopilotHost h) || !Boot.KartHost.HasKart || Boot.Floor == null) return float.NaN;
            float y = max ? h.KartMaxY : h.KartMinY;
            return float.IsNaN(y) ? float.NaN : y - (float)Boot.Floor.elevation;
        }

        /// <summary>
        /// Oracle step <c>kartAutopilot</c> (WI-082): the kart drives itself along the track centerline (the player has no such control, only the oracle).
        /// Ends when <c>laps</c> laps are completed (the lap is the track length +-5 %) or the distance along the track reaches <c>distance</c> m;
        /// <c>action: "release"</c> switches the autopilot off at once (manual <c>hold</c> steps drive again); <c>pauseAtEnd</c> brakes the kart to a standstill at the end (autopilot stays engaged, so a screenshot shows a standing kart); without it the autopilot keeps driving.
        /// FAIL on stuck (&lt; 0.5 m/s for 3 s, the same detector as a manual drive) and on <c>timeoutS</c>.
        /// </summary>
        IEnumerator StepKartAutopilot(OracleStepDef st)
        {
            if (_mutantAutopilotOff) { _stepDetail = "MUTANT kart-autopilot-off: step did nothing"; yield break; }
            var h = Boot.KartHost as IKartAutopilotHost;
            if (h == null || !Boot.KartHost.HasKart) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "no kart autopilot in this client"; yield break; }
            if (!Boot.KartHost.IsDriving) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "kartAutopilot needs a driving kart (enter with F first)"; yield break; }
            if (st.action == "release")
            {
                h.SetAutopilot(false, false);   // the kart is the player's again (oracle holds / keys steer it)
                _stepDetail = "autopilot released at dist=" + Boot.KartHost.DistanceAlongTrackMeters.ToString("F1", CultureInfo.InvariantCulture) + " m";
                yield break;
            }
            if (st.laps <= 0 && st.distance <= 0f) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "kartAutopilot needs laps >= 1 or distance > 0"; yield break; }
            h.SetAutopilot(true, false);
            float t0 = Time.realtimeSinceStartup;
            float timeout = st.timeoutS > 0f ? st.timeoutS : 120f;
            var ci = CultureInfo.InvariantCulture;
            while (true)
            {
                bool lapsDone = st.laps > 0 && h.LapsCompleted >= st.laps;
                bool distDone = st.distance > 0f && Boot.KartHost.DistanceAlongTrackMeters >= st.distance;
                if (lapsDone || distDone) break;
                if (!Boot.KartHost.IsDriving) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "kart left driving during the autopilot"; yield break; }
                if (Boot.KartHost.StuckTriggered)
                {
                    h.SetAutopilot(true, true);
                    _stepOutcome = StepOutcome.Fail;
                    _stepDetail = "kart stuck: dist=" + Boot.KartHost.DistanceAlongTrackMeters.ToString("F1", ci) + " m laps=" + h.LapsCompleted + " speed=" + Boot.KartHost.KartSpeedMetersPerSec.ToString("F2", ci);
                    yield break;
                }
                if (Time.realtimeSinceStartup - t0 > timeout)
                {
                    h.SetAutopilot(true, true);
                    _stepOutcome = StepOutcome.Fail;
                    _stepDetail = "autopilot timeout " + timeout.ToString("F0", ci) + " s: dist=" + Boot.KartHost.DistanceAlongTrackMeters.ToString("F1", ci) + " m of " + h.TrackLengthMeters.ToString("F1", ci) + " laps=" + h.LapsCompleted;
                    yield break;
                }
                yield return null;
            }
            if (st.pauseAtEnd) h.SetAutopilot(true, true);
            _stepDetail = "autopilot done in " + (Time.realtimeSinceStartup - t0).ToString("F1", ci) + " s: dist=" + Boot.KartHost.DistanceAlongTrackMeters.ToString("F1", ci)
                + " m laps=" + h.LapsCompleted + " track=" + h.TrackLengthMeters.ToString("F1", ci) + " m" + (st.pauseAtEnd ? " (paused)" : "");
        }

        IEnumerator StepHold(OracleStepDef st)
        {
            if (Boot.KartHost == null) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "no KartHost in this client"; yield break; }
            string raw = st.key ?? "";
            string[] parts = raw.Split(new[] { '+', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) { _stepOutcome = StepOutcome.Invalid; _stepDetail = "hold requires key"; yield break; }
            var keys = new KeyCode[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!Enum.TryParse(parts[i].Trim(), true, out keys[i]))
                {
                    _stepOutcome = StepOutcome.Invalid;
                    _stepDetail = "unknown key '" + parts[i].Trim() + "'";
                    yield break;
                }
            }
            for (int i = 0; i < keys.Length; i++) Boot.KartHost.SetHeldKey(keys[i], true);
            float dur = Mathf.Max(0f, st.timeoutS);
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < dur) yield return null;
            for (int i = 0; i < keys.Length; i++) Boot.KartHost.SetHeldKey(keys[i], false);
            _stepDetail = "held " + raw + " for " + dur.ToString("F2", CultureInfo.InvariantCulture) + " s (dist="
                + Boot.KartHost.DistanceAlongTrackMeters.ToString("F2", CultureInfo.InvariantCulture) + "m, stuck=" + Boot.KartHost.StuckTriggered + ")";
        }

        static int CmpStr(string a, string op, string val, out string actual)
        {
            a = a ?? "";
            actual = "'" + (a.Length > 160 ? a.Substring(0, 160) + "..." : a) + "'";
            switch (op)
            {
                case "=": return string.Equals(a, val, StringComparison.Ordinal) ? 1 : 0;
                case "!=": return !string.Equals(a, val, StringComparison.Ordinal) ? 1 : 0;
                case "~": return a.IndexOf(val, StringComparison.Ordinal) >= 0 ? 1 : 0;
                default: actual = op + " is not defined for text"; return -1;
            }
        }
        #endregion
    }

    [Serializable]
    public sealed class OracleScenarioDef
    {
        public string schema = "";
        public string name = "";
        public string description = "";
        public float timeoutS = 240f;
        public string[] requires = new string[0];
        public OracleStepDef[] steps = new OracleStepDef[0];
    }

    [Serializable]
    public sealed class OracleStepDef
    {
        public string type = "";
        public string path = "";
        public int nth;
        public bool expectBlocked;
        public string action = "";
        public float timeoutS;
        public string[] checks = new string[0];
        public string name = "";
        public string note = "";
        public string key = "";      // WI-056 step "key"
        public string text = "";     // WI-056 step "type"
        public float x, z, yaw, pitch;   // WI-056 step "teleport" / WI-078 step "walk"
        public int floor;                // WI-078 step "elevator"
        public int laps;                 // WI-082 step "kartAutopilot": complete this many laps
        public float distance;           // WI-082 step "kartAutopilot": or reach this distance along the track (m)
        public bool pauseAtEnd;          // WI-082 step "kartAutopilot": brake to a standstill at the end
    }

    /// <summary>
    /// WI-082: oracle-only autopilot of the kart, implemented by <c>WorkshopKartBridge</c> in <c>Assembly-CSharp</c>. A separate interface next to <see cref="IKartHost"/>
    /// (the bridge implements both), so the oracle can ask for laps and heights without changing the WI-079 contract.
    /// </summary>
    public interface IKartAutopilotHost
    {
        bool AutopilotOn { get; }
        int LapsCompleted { get; }
        float TrackLengthMeters { get; }
        float KartMaxY { get; }
        float KartMinY { get; }
        /// <summary>on=false releases the controls; pause=true brakes to a standstill while engaged.</summary>
        void SetAutopilot(bool on, bool pause);
        /// <summary>Oracle mutant kart-camera-wide: the kart camera keeps the default 0.35 m collision sphere (the pre-WI-082 behaviour).</summary>
        void SetMutantWideCameraSphere(bool on);
    }

    [Serializable]
    public sealed class OracleStepResult
    {
        public int index;
        public string type = "";
        public string result = "";
        public string detail = "";
        public float tS;
    }

    [Serializable]
    public sealed class OracleClientResult
    {
        public string schema = "wi055-oracle-client-1";
        public string scenario = "";
        public string scenarioFile = "";
        public string verdict = "";
        public string reason = "";
        public int failedStep = -1;
        public string mutant = "";
        public string startedUtc = "";
        public string finishedUtc = "";
        public string resolution = "";
        public string screenshot = "";
        public string uiLog = "";
        public string serverLog = "";
        public string playerLog = "";
        public int clicks;
        public int posts;
        public int zonioPosts;           // WI-082: POSTs to /v0/zonio/... only (posts also counts local ones such as /v0/elevator/request)
        public int baselineUnits;
        public int baselineLinks;
        public int finalUnits;
        public int finalLinks;
        public OracleStepResult[] steps = new OracleStepResult[0];
    }
}
