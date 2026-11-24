using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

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

        IEnumerator Measure(string dir, float seconds)
        {
            Directory.CreateDirectory(dir);
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            var sb = new StringBuilder();
            sb.Append("{\n  \"schema\": \"wi015-frametime-1\",\n");
            sb.Append("  \"gpu\": \"").Append(SystemInfo.graphicsDeviceName).Append("\", \"cpu\": \"").Append(SystemInfo.processorType).Append("\",\n");
            sb.Append("  \"resolution\": \"").Append(Screen.width).Append("x").Append(Screen.height).Append("\", \"vsync\": ").Append(QualitySettings.vSyncCount).Append(",\n");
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
            var ms = new List<float>(8192);
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < seconds)
            {
                w.Yaw += 20f * Time.deltaTime;
                ms.Add(Time.unscaledDeltaTime * 1000f);
                yield return null;
            }
            ms.Sort();
            float mean = 0f; foreach (var v in ms) mean += v; mean /= Mathf.Max(1, ms.Count);
            Func<float, float> pct = q => ms[Mathf.Clamp((int)Math.Ceiling(q * ms.Count) - 1, 0, ms.Count - 1)];
            var ci = CultureInfo.InvariantCulture;
            sb.Append("    { \"floor\": ").Append(floor).Append(", \"band\": \"").Append(Boot.Floor.bandId).Append("\", \"frames\": ").Append(ms.Count)
              .Append(", \"mean_ms\": ").Append(mean.ToString("F3", ci)).Append(", \"p50_ms\": ").Append(pct(0.50f).ToString("F3", ci))
              .Append(", \"p95_ms\": ").Append(pct(0.95f).ToString("F3", ci)).Append(", \"p99_ms\": ").Append(pct(0.99f).ToString("F3", ci))
              .Append(", \"max_ms\": ").Append(ms[ms.Count - 1].ToString("F3", ci)).Append(" }");
        }
    }
}
