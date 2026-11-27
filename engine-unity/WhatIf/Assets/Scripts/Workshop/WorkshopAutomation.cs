using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Evidence modes of the Workshop client (WI-015), started only by command-line options (see WorkshopOptions):
    ///   --workshop-shot   one screenshot of whatever is on screen after 2 s (the error screen without a server), then quit;
    ///   --workshop-demo   floor 0 at the elevator, ride to 5 (hall), ride to 107, screenshots of each, then quit; the rides use the same request path as a player;
    ///   --workshop-measure  frame-time series: N s at floor 0, ride to 5, N s there, JSON with P50/P95/P99/max, then quit. The camera turns 20 deg/s so the
    ///                       whole floor is sampled. VSync is switched off for the measurement (player-local, not a project setting).
    /// </summary>
    public sealed class WorkshopAutomation : MonoBehaviour
    {
        public WorkshopBootstrap Boot;

        IEnumerator Start()
        {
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
            string dashUrl = Boot.ZonioHud != null ? Boot.ZonioHud.ActiveDashboardUrl : "";
            string dashRejected = Boot.ZonioHud != null ? Boot.ZonioHud.LastRejectedDashboardUrl : "";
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
              .Append(", \"latency_definition\": \"Stopwatch delta from WS/HTTP sample receipt to ZonioHudPanel Update consumption\"")
              .Append(" }");
        }
    }
}
