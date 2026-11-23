using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NightRacer.Game;
using NightRacer.PlanetViewer;
using NightRacer.Physics;
using UnityEngine;
using Debug = UnityEngine.Debug;
using PVec3 = WhatIf.Planet.Vec3;
using UPhysics = UnityEngine.Physics;
using WhatIf.Planet;

namespace NightRacer.Kn5Test
{
    // RG-179: What If planet viewer v0 (docs/what-if-planet-viewer.md). Dispatched from RunStreamKn5 (--stream-map planet).
    //   --stream-run fly      camera along a great circle at --planet-altitude (default 50 m; 1000 m for p3) at --stream-speed (default 120 m/s): frame CSV + summary
    //   --stream-run drive    the bot drives the real car along the same great circle (--stream-speed default 30 m/s)
    //   --stream-run manual   keyboard / gamepad drive, R = last rolling checkpoint, Esc exits
    //   --stream-run agent|shots   scripted shots + magenta seam counts at the named spawns (v4 / v5), JPGs in <report>/shots-<series>/
    //   --stream-run orbit    (RG-183) camera descends from the spawn altitude (orbit spawn: 20 000 km) to --planet-altitude (default 50 m) over P1 on a log-altitude path in --planet-descent-s (default 120 s), then holds; frame CSV + spike log
    //   --stream-run fly-plane (RG-195) aeroplane over the planet (--plane-start air|road, --plane-alt-m 800, --plane-speed 150, --plane-script trim|cruise|low|takeoff|land|shots)
    //   --stream-run reentry (RG-190) spaceplane orbital reentry from 400 km -> plasma -> flight -> landing (--reentry-script check)
    //   --planet-spawn p1|p1c|p2|p2e|p3|p3k|fc|orbit   --planet-heading <deg east=0 ccw>   --planet-emit own|shared   --planet-bake thread|main (default thread since RG-183)   --planet-upload-ms 1.5
    //   --planet-rebase-m 1000   --planet-collider-m 200   --planet-far 0|1   --planet-empty 1 (baseline: no planet objects)   --planet-magenta 1 (clear colour magenta)
    //   --planet-colliders 0|1 (default: on for drive/manual)   --warmup / --duration (seconds)   --resolution WxH
    public sealed partial class Kn5TestRunner
    {
        [Serializable]
        public sealed class PlanetReport
        {
            public string spawn, run, emit, bake, preset, resolution; public double altitudeM, speedMs, headingDeg;
            public int frames; public double durationS, frameP50, frameP95, frameP99, frameMax, frameMean;
            public double settleS, firstSectorS; public int settleTimeouts;
            public string sectorCost, meshOnly, colliderCost, farCost, updateCost, syncCost, rebaseCost;
            public int rebases, reEmitted, reprepared, sectorsBuilt, farBuilds, drawsMax, drawsAvg; public long trisMax; public double privateMiBStart, privateMiBPeak, managedMiBEnd;
            public int resets, stuckResets; public double distanceM, maxRebaseJumpM;
            public int spikes16, spikes33; public double descentS;
            public List<string> seam = new List<string>(), shots = new List<string>(), rows = new List<string>();
        }

        PlanetView pview; PlanetReport prep; Transform planetRoot; Material planetMat; PlanetSpawn pspawn; PVec3 pheading;
        double pAlt, pSpeed; string pRun; bool pEmpty;
        bool pMountainSpawn;
        ulong pSeed = 1UL;
        WhatIf.Planet.Surface.PlanetTerrainProfile pProfile = WhatIf.Planet.Surface.PlanetTerrainProfile.V1;

        string F1(double v) { return v.ToString("F1", CultureInfo.InvariantCulture); }
        string F3(double v) { return v.ToString("F3", CultureInfo.InvariantCulture); }

        // ---------------------------------------------------------------------------------------------------------------- entry
        IEnumerator RunStreamPlanet()
        {
            srep.map = "planet";
            pRun = Arg("--stream-run", "fly");
            if (Has("--planet-veg-lab-bench")) pRun = "veg-lab-bench";   // RG-230
            prep = new PlanetReport { run = pRun };
            if (Has("--planet-demo") && !PlanetDemoOptions()) yield break;
            string pVerArg = Arg("--planet-version", "1");
            if (pVerArg == "1") pProfile = WhatIf.Planet.Surface.PlanetTerrainProfile.V1;
            else if (pVerArg == "2") pProfile = WhatIf.Planet.Surface.PlanetTerrainProfile.V2;
            else { Refuse("--planet-version must be 1 or 2"); yield break; }
            PlanetColors.ActiveProfile = pProfile;
            string defaultSeedStr = pProfile == WhatIf.Planet.Surface.PlanetTerrainProfile.V2
                ? WhatIf.Planet.Surface.Planet2Spawns.DefaultSeedV2.ToString(CultureInfo.InvariantCulture)
                : "1";
            pSeed = ulong.Parse(Arg("--planet-seed", defaultSeedStr), CultureInfo.InvariantCulture);
            PlanetColors.ActiveSeed = pSeed;

            pMountainSpawn = false;
            string spawnArg = Arg("--planet-spawn", pProfile == WhatIf.Planet.Surface.PlanetTerrainProfile.V2 ? "p20_city" : "p1");
            if (pRun == "fly-plane" && string.Equals(spawnArg, "mountain", StringComparison.OrdinalIgnoreCase))
            {
                pMountainSpawn = true;
                spawnArg = "p1";
            }
            if (!PlanetSpawn.Find(spawnArg, out pspawn)) { Refuse("--planet-spawn unknown (p1|p1c|p2|p2e|p3|p3k|fc|orbit|mountain|p20_city|p20_mountains|p20_canyon|p20_river|p20_desert|p20_orbit)"); yield break; }
            if (pProfile == WhatIf.Planet.Surface.PlanetTerrainProfile.V2 && spawnArg.StartsWith("p20_", StringComparison.OrdinalIgnoreCase) && pSeed != WhatIf.Planet.Surface.Planet2Spawns.DefaultSeedV2)
            {
                var v2sp = WhatIf.Planet.Surface.Planet2Spawns.FindSpawns(PlanetColors.Surface(pSeed, pProfile));
                for (int i = 0; i < v2sp.Length; i++)
                    if (string.Equals(v2sp[i].Id, spawnArg, StringComparison.OrdinalIgnoreCase)) { pspawn.Dir = v2sp[i].Dir; pspawn.AltitudeM = v2sp[i].AltitudeMslM - v2sp[i].GroundM; break; }
            }
            if (pRun != "orbit" && pRun != "fly" && pRun != "drive" && pRun != "manual" && pRun != "agent" && pRun != "shots" && pRun != "fly-plane" && pRun != "reentry" && pRun != "veg-season-check" && pRun != "grass-shots" && pRun != "veg-lab-bench") { Refuse("--stream-run " + pRun + " is not available for --stream-map planet (fly|drive|manual|agent|shots|orbit|fly-plane|reentry|veg-season-check|grass-shots|veg-lab-bench)"); yield break; }
            if (pspawn.Name == "p1" && Arg("--planet-heading") == null && (pRun == "fly" || pRun == "drive")) pspawn.HeadingDeg = 45;   // 45 deg: no sea within 30 km (the user ride heads for the sea at 158 deg)
            if (Arg("--planet-heading") != null) pspawn.HeadingDeg = double.Parse(Arg("--planet-heading"), CultureInfo.InvariantCulture);
            pAlt = Arg("--planet-altitude") != null ? double.Parse(Arg("--planet-altitude"), CultureInfo.InvariantCulture) : (pRun == "fly" ? (pspawn.AltitudeM > 100 ? pspawn.AltitudeM : 50.0) : pspawn.AltitudeM);
            pSpeed = SF("--stream-speed", pRun == "fly" ? 120f : 30f);
            pEmpty = Arg("--planet-empty", "0") == "1";
            pheading = pspawn.Heading();
            prep.spawn = pspawn.Name; prep.altitudeM = pAlt; prep.speedMs = pSpeed; prep.headingDeg = pspawn.HeadingDeg;
            prep.emit = Arg("--planet-emit", "own"); prep.bake = Arg("--planet-bake", "thread"); prep.preset = Has("--graphics-lab") ? Path.GetFileNameWithoutExtension(Arg("--graphics-lab")) : "none";
            if (prep.emit != "own" && prep.emit != "shared") { Refuse("--planet-emit own|shared"); yield break; }
            Shader sh = Resources.Load<Shader>("Planet/PlanetTerrain");
            if (sh == null) { Refuse("Resources/Planet/PlanetTerrain shader missing from the player"); yield break; }
            planetMat = new Material(sh) { name = "planet terrain" };
            planetRoot = new GameObject("PlanetRoot").transform;
            rep.kn5File = "planet anchors v" + pVerArg + " seed " + pSeed + ", spawn " + pspawn.Name + " (" + pspawn.Why + ")";
            Phase("planet: setup");
            yield return null;

            // resolution + preset (measured runs: 1920x1080 exclusive like the stream measure; shots / manual keep the window)
            bool measured = pRun == "fly" || pRun == "drive" || pRun == "orbit" || pRun == "veg-lab-bench";
            if (measured && Arg("--planet-windowed", "0") != "1")
            {
                string[] res = Arg("--resolution", "1920x1080").Split('x'); int rw = int.Parse(res[0]), rh = int.Parse(res[1]); prep.resolution = res[0] + "x" + res[1];
                TakeForeground(); Screen.SetResolution(rw, rh, FullScreenMode.ExclusiveFullScreen);
                yield return WaitForResolution(rw, rh);
                if (Screen.width != rw || Screen.height != rh || Screen.fullScreenMode != FullScreenMode.ExclusiveFullScreen)
                {
                    rep.status = "fail"; rep.exitCode = 2; rep.error = "requested " + rw + "x" + rh + " exclusive fullscreen, got " + Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode;
                    Check("render resolution applied", false, rep.error); Finish(); yield break;
                }
            }
            else prep.resolution = Screen.width + "x" + Screen.height + " (window)";
            yield return AttachStreamGraphicsLab();
            if (rep.status == "fail" || rep.exitCode != 0) yield break;
            cam.nearClipPlane = 0.3f; cam.farClipPlane = (float)SF("--planet-far-clip", 400000f);
            PlanetLookInit();   // RG-192: keeps the preset sky (was: always a flat blue)
            if (Arg("--planet-magenta", "0") == "1") MagentaOn(true);
            if (Arg("--planet-fog", "-") != "-") RenderSettings.fog = Arg("--planet-fog") == "1";
            origFog = RenderSettings.fog;
            origFogDensity = RenderSettings.fogDensity;
            origFogStart = RenderSettings.fogStartDistance;
            origFogEnd = RenderSettings.fogEndDistance;

            // the planet layer
            bool isAgentPort = pRun == "agent" && Has("--agent-port");
            bool cols = Arg("--planet-colliders", (pRun == "drive" || pRun == "manual" || isAgentPort || pRun == "fly-plane") ? "1" : "0") == "1";
            pview = new PlanetView(pSeed, planetRoot, planetMat, pProfile)
            {
                Mode = prep.emit == "shared" ? EmitMode.Shared : EmitMode.Own, Colliders = cols, BakeThread = prep.bake == "thread", UploadBudgetMs = SF("--planet-upload-ms", 1.5f),
                ColliderRadiusM = SF("--planet-collider-m", 200f), FarOn = Arg("--planet-far", "1") != "0"
            };
            if (!PlanetVegLabPrepare()) yield break;   // RG-230: lab anchor + spawn pose (no road snap)
            double requestedHeading = pspawn.HeadingDeg;
            if (!vegLab && (pRun == "drive" || pRun == "manual" || isAgentPort)) PlanetAdjustSpawn(pSeed, isAgentPort);
            if (pRun == "manual" && pspawn.Name == "p2road" && Has("--planet-heading"))
            {
                prep.headingDeg = pspawn.HeadingDeg = requestedHeading;
                pheading = pspawn.Heading();
            }
            pview.SetFrame(pspawn.Dir);
            // RG-186: planet scatter (trees, bushes, houses, street trees, rocks), --planet-scatter 0|1 (default 1), --planet-scatter-dist a,b,c,d (tree LOD1, tree far, bush, house)
            if (vegLab && !pEmpty) PlanetVegLabEnable();   // RG-230: lab layout instead of the planet scatter
            else if (Arg("--planet-scatter", "1") == "1" && !pEmpty) { NightRacer.StreamingRuntime.WorldGenScatter.ConfigureDistances(prep.preset, Arg("--planet-scatter-dist")); pview.EnableScatter(cam); rep.notes.Add("RG-186 planet scatter on: " + NightRacer.StreamingRuntime.WorldGenScatter.DistNote); }
            if (!pEmpty) { pview.CreateWater(); pview.Streamer.PrebuildFar(3); }
            procBaseMiB = (double)Mem().PrivateUsage / MiB; prep.privateMiBStart = procBaseMiB;
            rep.notes.Add("RG-179 planet viewer: run " + pRun + ", spawn " + pspawn.Name + ", emit " + prep.emit + ", bake " + prep.bake + ", colliders " + cols + ", upload budget " + F1(pview.UploadBudgetMs) + " ms, empty " + pEmpty);

            if (!AttachAgentPortPlanet()) yield break;
            if (demoHud != null)
            {
                yield return PlanetDemoDescent();
                if (!demoQuit) yield return PlanetCar(true);
                if (demoScript) Check("demo: scripted tour completed", demoComplete && !demoQuit, "orbit, drive, walk, four destinations, return to orbit");
                Destroy(demoHud);
                PlanetFinish();
                yield break;
            }
            // RG-195: aeroplane over the planet
            if (pRun == "fly-plane") { yield return PlanetPlaneRun(); PlanetFinish(); yield break; }
            // RG-190: spaceplane orbital reentry -> flight -> landing
            if (pRun == "reentry") { yield return PlanetReentryRun(); PlanetFinish(); yield break; }
            if (pRun == "fly") yield return PlanetFly();
            else if (pRun == "orbit") yield return PlanetOrbit();
            else if (pRun == "drive" || pRun == "manual" || isAgentPort) yield return PlanetCar(pRun == "manual" || isAgentPort);
            // RG-202
            else if (pRun == "veg-season-check") yield return PlanetVegSeasonCheckRun();
            else if (pRun == "grass-shots") yield return PlanetGrassShotsRun();
            else if (pRun == "veg-lab-bench") yield return PlanetVegLabBench();   // RG-230
            else yield return PlanetShotsRun();
            PlanetFinish();
        }

        double procBaseMiB; bool origFog; float origFogDensity, origFogStart, origFogEnd;

        /// <summary>RG-183: near / far clip planes and fog follow the altitude (depth precision at the coast from 1000 km; fog would swallow the globe from orbit).</summary>
        void AdaptCamera(double altM)
        {
            cam.nearClipPlane = altM < 20 ? 0.3f : (altM < 300 ? 1f : (altM < 2000 ? 3f : (float)(altM * 0.01)));
            cam.farClipPlane = (float)Math.Max(SF("--planet-far-clip", 400000f), altM < 2000 ? 0 : (altM + 2 * CubeSphere.Radius) * 1.1);
            if (pRun == "fly-plane" || pRun == "reentry")
            {
                float fogScale = 1f;
                if (altM > 200.0)
                {
                    float altFade = Mathf.Clamp((float)(200.0 / altM), 0.02f, 1.0f);
                    float topFade = 1f - Smooth(1800.0, 3000.0, altM);
                    fogScale = altFade * topFade;
                }
                RenderSettings.fog = origFog && fogScale > 0.002f && !planetMagenta;
                RenderSettings.fogDensity = origFogDensity * fogScale;
                if (fogScale > 0.002f)
                {
                    RenderSettings.fogStartDistance = origFogStart / fogScale;
                    RenderSettings.fogEndDistance = origFogEnd / fogScale;
                }
            }
            else
            {
                RenderSettings.fog = origFog && altM < 3000 && !planetMagenta;
            }
            PlanetSkyAdapt(altM);
        }

        // RG-183 spike log: a frame slower than 16.7 ms is attributed to the streamer events of the previous Tick (the frame time of frame N includes the Update of frame N-1)
        int[] evPrev; System.Text.StringBuilder spikeLog = new System.Text.StringBuilder(); readonly int[] spikeTally = new int[PlanetView.EventNames.Length + 1];
        void SpikeCheck(double t, double dt)
        {
            if (pview == null) return; int[] cur = pview.EventCounters();
            if (evPrev != null && dt * 1000.0 > 16.7)
            {
                prep.spikes16++; if (dt * 1000.0 > 33.4) prep.spikes33++;
                var sb = new System.Text.StringBuilder(); bool any = false;
                for (int i = 0; i < cur.Length; i++) { int d = cur[i] - evPrev[i]; if (d > 0) { any = true; spikeTally[i]++; sb.Append(" ").Append(PlanetView.EventNames[i]).Append(" +").Append(d).Append(";"); } }
                if (!any) { spikeTally[cur.Length]++; sb.Append(" no streamer event;"); }
                spikeLog.Append("t ").Append(F3(t)).Append(" s, frame ").Append(F1(dt * 1000.0)).Append(" ms:").Append(sb).Append('\n');
            }
            evPrev = cur;
        }
        void SpikeSummary()
        {
            var parts = new List<string>(); for (int i = 0; i < spikeTally.Length; i++) if (spikeTally[i] > 0) parts.Add((i < PlanetView.EventNames.Length ? PlanetView.EventNames[i] : "no streamer event") + " in " + spikeTally[i]);
            prep.rows.Add("spikes: " + prep.spikes16 + " frames > 16.7 ms, " + prep.spikes33 + " frames > 33.4 ms; attribution (spike frames with the event): " + (parts.Count > 0 ? string.Join(", ", parts.ToArray()) : "none"));
            try { File.WriteAllText(Path.Combine(reportDir, "planet-" + series + "-spikes.txt"), spikeLog.ToString()); } catch (Exception e) { rep.notes.Add("spike log: " + e.Message); }
        }
        bool AttachAgentPortPlanet() { return AttachAgentPort(); }

        void MagentaOn(bool on)
        {
            planetMagenta = on;
            if (on) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(1f, 0f, 1f); RenderSettings.fog = false; RenderSettings.skybox = null; }
            else { RenderSettings.fog = origFog && planetAlt < 3000; PlanetSkyAdapt(planetAlt); }   // RG-192: back to the preset sky
            var urp = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (urp != null && on) urp.renderPostProcessing = false;
        }

        // ---------------------------------------------------------------------------------------------------------------- shared helpers
        sealed class PlanetPath
        {
            public PVec3 D0, H0; public double Speed;
            public void At(double s, out PVec3 dir, out PVec3 head) { double a = s / CubeSphere.Radius; dir = D0 * Math.Cos(a) + H0 * Math.Sin(a); head = H0 * Math.Cos(a) - D0 * Math.Sin(a); }
        }

        void PlaceCamera(PVec3 pos, PVec3 fwd)
        {
            PlanetFrame f = pview.Frame; Vector3 u = f.ToUnity(pos);
            cam.transform.SetPositionAndRotation(u, Quaternion.LookRotation(f.DirToUnity(fwd), f.DirToUnity(pos.Normalized())));
        }

        // Fill until the area around the camera is integrated (cold start); returns the seconds it took, -1 on timeout
        IEnumerator PlanetSettle(Func<Vector3> focus, double radiusM, double timeoutS, int needFrames, Action<double> done, bool waitForFar = true)
        {
            var sw = Stopwatch.StartNew(); int stable = 0; double last = Time.unscaledDeltaTime; double first = -1;
            while (sw.Elapsed.TotalSeconds < timeoutS)
            {
                Vector3 fu = focus();
                pview.Tick(cam.transform.position, fu, Math.Max(0.001, Time.unscaledDeltaTime), true);
                if (first < 0 && pview.SectorObjects > 0) first = sw.Elapsed.TotalSeconds;
                bool ok = pview.Settled(fu, radiusM) && (!waitForFar || pview.Streamer.Info.FarRequests == 0);
                stable = ok ? stable + 1 : 0;
                if (stable >= needFrames) { prep.firstSectorS = first; done(sw.Elapsed.TotalSeconds); yield break; }
                yield return null;
            }
            prep.firstSectorS = first; prep.settleTimeouts++; done(-1);
        }

        // ---------------------------------------------------------------------------------------------------------------- fly
        IEnumerator PlanetFly()
        {
            var path = new PlanetPath { D0 = pspawn.Dir.Normalized(), H0 = pheading, Speed = pSpeed };
            PVec3 dir, head; path.At(0, out dir, out head);
            double ground = PlanetColors.Surface(pSeed, pProfile).Height(dir);
            PVec3 pos = dir * (CubeSphere.Radius + ground + pAlt);
            PlaceCamera(pos, head);
            double settle = -1;
            if (!pEmpty) { yield return PlanetSettle(() => cam.transform.position, 300, 240, 30, v => settle = v); prep.settleS = settle; Check("planet: first fill settled (sectors within 300 m integrated, far requests drained)", settle >= 0, settle >= 0 ? F1(settle) + " s" : "timeout 240 s"); }
            double warm = SF("--warmup", 10f), dur = SF("--duration", 300f), rebaseM = SF("--planet-rebase-m", 1000f);
            var frameMs = new List<double>(40000); var csv = new System.Text.StringBuilder("t_s,frame_ms,update_ms,sync_ms,draws,tris,sectors,far,rebases,private_mib\n");
            double t = 0, s = 0, smoothGround = ground; double peakPriv = 0, nextMem = 0; int drawsMax = 0, drawsSum = 0; long trisMax = 0; int recorded = 0;
            Check("planet: fly started", true, "great circle from " + pspawn.Name + ", heading " + F1(pspawn.HeadingDeg) + " deg, " + F1(pAlt) + " m above ground, " + F1(pSpeed) + " m/s, warm-up " + F1(warm) + " s, window " + F1(dur) + " s");
            while (t < warm + dur && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime; t += dt; s += pSpeed * dt; if (t > warm) SpikeCheck(t - warm, dt);
                path.At(s, out dir, out head);
                double h = PlanetColors.Surface(pSeed, pProfile).Height(dir); smoothGround += (h - smoothGround) * (1.0 - Math.Exp(-dt / 1.0));
                pos = dir * (CubeSphere.Radius + smoothGround + pAlt);
                Vector3 cu = pview.Frame.ToUnity(pos);
                if (new Vector2(cu.x, cu.z).magnitude > rebaseM) pview.Rebase(dir);
                PlaceCamera(pos, head);
                if (!pEmpty) pview.Tick(cam.transform.position, cam.transform.position, dt);
                if (t > warm)
                {
                    recorded++; frameMs.Add(dt * 1000.0);
                    int dr = pview.Draws; long tr = pview.Triangles; drawsMax = Math.Max(drawsMax, dr); drawsSum += dr; trisMax = Math.Max(trisMax, tr);
                    if (pview.UpdateCost.Count > 0 && recorded % 3 == 0)
                        csv.Append(F3(t - warm)).Append(',').Append(F3(dt * 1000.0)).Append(',').Append(F3(pview.UpdateCost.Ms[pview.UpdateCost.Count - 1])).Append(',').Append(F3(pview.SyncCost.Ms[pview.SyncCost.Count - 1])).Append(',').Append(dr).Append(',').Append(tr).Append(',').Append(pview.SectorObjects).Append(',').Append(pview.FarObjects).Append(',').Append(pview.Rebases).Append(',').Append(F1((double)Mem().PrivateUsage / MiB)).Append('\n');
                    if (t > nextMem) { nextMem = t + 1; peakPriv = Math.Max(peakPriv, (double)Mem().PrivateUsage / MiB); }
                }
            }
            prep.distanceM = s; FillFrameStats(frameMs, drawsMax, drawsSum, trisMax, peakPriv, recorded);
            try { File.WriteAllText(Path.Combine(reportDir, "planet-" + series + "-frames.csv"), csv.ToString()); } catch (Exception e) { rep.notes.Add("frame csv: " + e.Message); }
        }

        // ---------------------------------------------------------------------------------------------------------------- orbit descent (RG-183)
        IEnumerator PlanetOrbit()
        {
            PVec3 d = pspawn.Dir.Normalized(), hd = pspawn.Heading(); double a0 = pspawn.AltitudeM > 1e6 ? pspawn.AltitudeM : 2e7, a1 = Arg("--planet-altitude") != null ? pAlt : 50.0;
            double descent = SF("--planet-descent-s", 120f), hold = SF("--planet-hold-s", 20f), warm = SF("--warmup", 2f), ground = PlanetColors.Surface(pSeed, pProfile).Height(d); prep.descentS = descent;
            PlanetOrbitPose(d, hd, ground, a0, a1, 0);
            double w0 = 0; while (w0 < warm) { yield return null; w0 += Time.unscaledDeltaTime; if (!pEmpty) pview.Tick(cam.transform.position, cam.transform.position, Time.unscaledDeltaTime, true); }
            var frameMs = new List<double>(20000); var csv = new System.Text.StringBuilder("t_s,alt_m,frame_ms,update_ms,sync_ms,draws,tris,sectors,far,nodes,private_mib\n");
            double t = 0, peakPriv = 0, nextMem = 0; int drawsMax = 0, drawsSum = 0, recorded = 0; long trisMax = 0;
            Check("planet: orbit descent started", true, F1(a0 / 1000.0) + " km -> " + F1(a1) + " m over " + pspawn.Name + " in " + F1(descent) + " s, hold " + F1(hold) + " s");
            while (t < descent + hold && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime; t += dt; SpikeCheck(t, dt);
                double a = PlanetOrbitPose(d, hd, ground, a0, a1, Math.Min(1, t / descent));
                if (!pEmpty) pview.Tick(cam.transform.position, cam.transform.position, dt);
                recorded++; frameMs.Add(dt * 1000.0); int dr = pview.Draws; long tr = pview.Triangles; drawsMax = Math.Max(drawsMax, dr); drawsSum += dr; trisMax = Math.Max(trisMax, tr);
                if (pview.UpdateCost.Count > 0 && recorded % 3 == 0)
                    csv.Append(F3(t)).Append(',').Append(F1(a)).Append(',').Append(F3(dt * 1000.0)).Append(',').Append(F3(pview.UpdateCost.Ms[pview.UpdateCost.Count - 1])).Append(',').Append(F3(pview.SyncCost.Ms[pview.SyncCost.Count - 1])).Append(',').Append(dr).Append(',').Append(tr).Append(',').Append(pview.SectorObjects).Append(',').Append(pview.FarObjects).Append(',').Append(pview.Streamer.Selection.Nodes.Count).Append(',').Append(F1((double)Mem().PrivateUsage / MiB)).Append('\n');
                if (t > nextMem) { nextMem = t + 1; peakPriv = Math.Max(peakPriv, (double)Mem().PrivateUsage / MiB); }
            }
            FillFrameStats(frameMs, drawsMax, drawsSum, trisMax, peakPriv, recorded);
            try { File.WriteAllText(Path.Combine(reportDir, "planet-" + series + "-frames.csv"), csv.ToString()); } catch (Exception e) { rep.notes.Add("frame csv: " + e.Message); }
        }

        void FillFrameStats(List<double> ms, int drawsMax, int drawsSum, long trisMax, double peakPriv, int n)
        {
            ms.Sort(); Func<double, double> pct = q => ms.Count == 0 ? 0 : ms[Math.Max(0, Math.Min(ms.Count - 1, (int)Math.Ceiling(q * ms.Count) - 1))];
            double sum = 0; foreach (double x in ms) sum += x;
            prep.frames = ms.Count; prep.frameP50 = pct(0.5); prep.frameP95 = pct(0.95); prep.frameP99 = pct(0.99); prep.frameMax = ms.Count > 0 ? ms[ms.Count - 1] : 0; prep.frameMean = ms.Count > 0 ? sum / ms.Count : 0;
            prep.drawsMax = drawsMax; prep.drawsAvg = n > 0 ? drawsSum / n : 0; prep.trisMax = trisMax; prep.privateMiBPeak = peakPriv;
            double over = 0; foreach (double x in ms) if (x > 33.4) over++;
            Check("v2: frames recorded", ms.Count > 100, ms.Count + " frames; P50 " + F2(prep.frameP50) + " / P95 " + F2(prep.frameP95) + " / P99 " + F2(prep.frameP99) + " / max " + F2(prep.frameMax) + " ms; " + over + " frames > 33.4 ms");
        }

        // ---------------------------------------------------------------------------------------------------------------- car (drive = bot, manual = input)
        IEnumerator PlanetCar(bool manual)
        {
            PVec3 d0 = pspawn.Dir.Normalized();
            PlaceCamera(d0 * (CubeSphere.Radius + PlanetColors.Surface(pSeed, pProfile).Height(d0) + 3.0), pheading);
            double settle = -1;
            yield return PlanetSettle(() => Vector3.zero, demoHud != null ? 280 : 160, 240, 20, v => settle = v, waitForFar: demoHud == null);
            prep.settleS = settle; Check("planet: spawn area integrated + colliders ready", settle >= 0, settle >= 0 ? F1(settle) + " s" : "timeout 240 s");
            if (settle < 0) { rep.status = "fail"; rep.exitCode = 1; yield break; }
            RaycastHit hit;
            bool hasGround = demoHud != null ? PlanetDemoSurface(d0, out hit) : UPhysics.Raycast(new Vector3(0, 4000f, 0), Vector3.down, out hit, 8000f);
            if (!hasGround) { Check("planet: ground under the spawn", false, "no safe collider hit"); rep.status = "fail"; rep.exitCode = 1; yield break; }
            Vector3 headU = pview.Frame.DirToUnity(pheading); headU.y = 0; headU.Normalize();
            Vector3 spawn = hit.point + Vector3.up * 0.4f; Quaternion rot = Quaternion.LookRotation(headU, Vector3.up);
            if (!SpawnCar(spawn, rot)) { rep.status = "fail"; rep.exitCode = 1; yield break; }
            PlanetFixCarCollider();
            QualitySettings.vSyncCount = manual ? 1 : 0;
            CameraRig rig = cam.GetComponent<CameraRig>() ?? cam.gameObject.AddComponent<CameraRig>();
            adapter.Input = default(DriverInput);
            InputController ctl = null;
            bool isAgent = pRun == "agent" && Has("--agent-port");
            if (manual && !isAgent)
            {
                InputSettingsResult settings = InputSettingsLoader.LoadDefaultLocations();
                // J and L already control Drive Jump and headlights in the planet player.
                settings.Settings.keyboard.lookLeft = PlanetLookBindings(settings.Settings.keyboard.lookLeft);
                settings.Settings.keyboard.lookRight = PlanetLookBindings(settings.Settings.keyboard.lookRight);
                settings.Settings.keyboard.lookUp = PlanetLookBindings(settings.Settings.keyboard.lookUp);
                settings.Settings.keyboard.lookDown = PlanetLookBindings(settings.Settings.keyboard.lookDown);
                ctl = car.AddComponent<InputController>(); ctl.Init(adapter, InputPipeline.Create(settings.Settings)); ctl.SetResetPose(spawn, rot);
                FrameCap.ApplyForDrive(gameObject, "kn5-planet-manual");
            }
            rig.Attach(car.transform);
            var hud = gameObject.AddComponent<PlanetHud>();
            NightRacer.Kn5Test.CspLights.CspHeadlights carHeadlights = null;
            NightRacer.Flight.PlanetGlobeMap carGlobeMap = null;
            NightRacer.Flight.FlightNavHud carNavHud = null;
            HudController carHud = null;
            PlanetEnvHud carEnvHud = null;
            if (isAgent) PlanetAgentInit(rig);
            else if (manual)
            {
                PlayerInit(ctl, rig);
                string sc = Arg("--planet-script", "");
                if (sc == "walk") StartCoroutine(PlanetWalkScript());
                else if (sc == "chase") StartCoroutine(PlanetChaseScript());
                else if (sc == "jshot") StartCoroutine(PlanetJunctionShotScript());

                carHeadlights = new GameObject("PlanetCarHeadlights").AddComponent<NightRacer.Kn5Test.CspLights.CspHeadlights>();
                carHeadlights.Init(car.transform);
                carHeadlights.gameObject.SetActive(planetLightsOn);

                carGlobeMap = gameObject.AddComponent<NightRacer.Flight.PlanetGlobeMap>();
                carGlobeMap.PrepareCarMap = SI("--planet-map-prewarm", 1) != 0;
                carGlobeMap.ConfigureRoadCache(Arg("--planet-map-cache", ""), Arg("--planet-map-bundle", ""));
                carGlobeMap.InitCar(pview, pSeed, cam, true,
                    () => pview.Frame.FromUnity(onFoot && pplayer != null ? pplayer.transform.position : rb.position).Normalized(),
                    () => pview.Frame.DirFromUnity(onFoot && pplayer != null ? pplayer.transform.forward : car.transform.forward),
                    () => {
                        PVec3 d = pview.Frame.FromUnity(car.transform.position).Normalized();
                        Vector3 f = car.transform.forward; f.y = 0f;
                        if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
                        return (float)WhatIf.Planet.Surface.PlanetNavigation.TrueNorthHeadingDeg(d, pview.Frame.DirFromUnity(f.normalized));
                    });

                carNavHud = gameObject.AddComponent<NightRacer.Flight.FlightNavHud>();
                carNavHud.CarNavMode = true;
                carNavHud.PView = pview;
                carNavHud.GlobeMap = carGlobeMap;
                carNavHud.Cam = cam;
                carNavHud.Seed = pSeed;
                carNavHud.ExternalDir = carGlobeMap.ExternalDir;
                carNavHud.ExternalHeadingDeg = carGlobeMap.ExternalHeadingDeg;
                carNavHud.ExternalSpeedMs = () => rb != null ? rb.linearVelocity.magnitude : 0f;
                carNavHud.CarHint = () => carGlobeMap.CarJumpStatus ?? PlayerHint();

                carHud = gameObject.AddComponent<HudController>();
                carHud.Attach(adapter, adapter.Plugin as HudTelemetryTap, ctl, null, rig);
                carHud.Notice = pluginNotice;
                hud.CarHud = carHud;

                carEnvHud = gameObject.AddComponent<PlanetEnvHud>();
                carEnvHud.Runner = this;
                carEnvHud.GlobeMap = carGlobeMap;
                carEnvHud.IsFlightMode = false;
                carEnvHud.VegOpen = PlanetSeasonalVegState.Enabled;
                carEnvHud.GetLightsOn = () => planetLightsOn;
                carEnvHud.SetLightsOn = on => { planetLightsOn = on; if (carHeadlights != null) carHeadlights.gameObject.SetActive(on); };
                if (sc == "car-nav") StartCoroutine(PlanetCarNavCheck(carGlobeMap, carHud));
                if (sc == "car-map") StartCoroutine(PlanetCarMapCheck(carGlobeMap, carHud));
                if (sc == "car-map-bridge") StartCoroutine(PlanetCarBridgeCheck(carGlobeMap));
                string bakeRoadMap = Arg("--planet-map-bake", "");
                if (!string.IsNullOrEmpty(bakeRoadMap)) StartCoroutine(carGlobeMap.BakeRoadBundle(bakeRoadMap));
            }   // RG-188; RG-192 rework 1/2: chase + junction shots
            PVec3 rollPos = pview.Frame.FromUnity(spawn), rollFwd = pheading; double rollT = 0;
            var path = new PlanetPath { D0 = d0, H0 = pheading, Speed = pSpeed };
            PVec3 pn = PVec3.Cross(d0, pheading).Normalized();
            double warm = SF("--warmup", 10f), dur = manual ? SF("--kn5-seconds", 1800f) : SF("--duration", 300f), rebaseM = SF("--planet-rebase-m", 1000f);
            var frameMs = new List<double>(40000); double t = 0, stuckS = 0, peakPriv = 0, nextMem = 0, travelled = 0; int drawsMax = 0, drawsSum = 0, recorded = 0; long trisMax = 0;
            Vector3 lastPos = spawn; bool restoreInterp = false; RigidbodyInterpolation interp = rb.interpolation; int resets = ctl != null ? ctl.ResetsRequested : 0; double maxJump = 0;
            hud.Text = () => "planet " + pspawn.Name + (carHud == null ? "  " + F1(rb.linearVelocity.magnitude * 3.6) + " km/h" : "") + "  alt " + F1(pview.LastAltitudeM) + " m  sectors " + pview.SectorObjects + " far " + pview.FarObjects + "  rebases " + pview.Rebases + "  " + pview.Streamer.Info.CameraRegion + (pview.Streamer.Info.CameraRegionReady ? "" : " (region pending)");
            hud.TextWidth = carHud != null ? Mathf.Max(0f, (Screen.width - 420f) * 0.5f - 20f) : 1500f;
            Check("planet: car spawned", true, "at " + F1(spawn.y) + " m above sea, " + (manual ? "manual (R = rolling checkpoint, Esc exits)" : "bot at " + F1(pSpeed) + " m/s"));
            if (demoHud != null)
            {
                hud.Text = null;
                demoHud.Stage = "City";
                demoHud.Altitude = PlanetDemoElevation;
                if (demoScript)
                {
                    Check("demo: camera input attached at first drive", rig.TargetInput == ctl && ctl != null,
                        "CameraNext is available before leaving or teleporting the car");
                    StartCoroutine(PlanetDemoCheck(carGlobeMap));
                }
            }
            while (!UnityEngine.Input.GetKeyDown(KeyCode.Escape) && !AgentQuitRequested && !walkDone && !demoQuit && t < (manual ? dur : warm + dur))
            {
                yield return null;
                float dt = Time.unscaledDeltaTime; t += dt; if (!manual && t > warm) SpikeCheck(t - warm, dt);
                PlanetDayNightTick(dt);
                if (demoHud != null && PlanetDemoDestination(carGlobeMap.IsGlobeOpen, out PlanetSpawn destination, out bool orbit))
                {
                    string previousStage = demoHud.Stage;
                    demoHud.Stage = orbit ? "Orbit" : "Preparing " + demoPlaces[demoSelected];
                    yield return PlanetDriveJump(destination.Dir, carGlobeMap, ctl, rig, landed =>
                    {
                        demoHud.Stage = landed ? demoPlaces[demoSelected] : previousStage;
                        demoHud.Altitude = PlanetDemoElevation;
                        demoHud.Message = landed ? "" : "Destination unavailable. Try another stop.";
                        demoMoveCount++;
                        Check("demo: safe landing " + demoPlaces[demoSelected], landed, destination.Name);
                        if (!landed) return;
                        rollPos = pview.Frame.FromUnity(rb.position);
                        rollFwd = pview.Frame.DirFromUnity(car.transform.forward);
                        lastPos = rb.position;
                        rollT = 0;
                    }, destination, orbit);
                }
                if (manual && !isAgent && UnityEngine.Input.GetKeyDown(KeyCode.L))
                {
                    planetLightsOn = !planetLightsOn;
                    if (carHeadlights != null) carHeadlights.gameObject.SetActive(planetLightsOn);
                }
                if (manual && carGlobeMap != null && carGlobeMap.TryConsumeCarJump(out PVec3 jumpDir))
                {
                    yield return PlanetDriveJump(jumpDir, carGlobeMap, ctl, rig, landed =>
                    {
                        if (!landed) return;
                        rollPos = pview.Frame.FromUnity(rb.position);
                        rollFwd = pview.Frame.DirFromUnity(car.transform.forward);
                        lastPos = rb.position;
                        rollT = 0;
                    });
                }
                if (restoreInterp) { rb.interpolation = interp; restoreInterp = false; }
                // rebase when the car is rebaseM away from the origin (horizontal)
                PlayerFrame(pview.Frame.ToUnity(rollPos) + Vector3.up * 0.6f);   // RG-188: F / R
                if (carHud != null) carHud.enabled = !onFoot && !carGlobeMap.IsGlobeOpen;
                rig.AcceptViewInput = carGlobeMap == null || !carGlobeMap.IsGlobeOpen;
                Vector3 cp = onFoot ? pplayer.transform.position : rb.position;
                if (new Vector2(cp.x, cp.z).magnitude > rebaseM)
                {
                    PlanetFrame old = pview.Frame; PVec3 pc = old.FromUnity(rb.position), pfoc = old.FromUnity(cp), pcam = old.FromUnity(cam.transform.position); Quaternion camR = cam.transform.rotation;
                    Vector3 lv = rb.linearVelocity, av = rb.angularVelocity; Quaternion rr = rb.rotation;
                    pview.Rebase(pfoc.Normalized()); PlanetFrame nf = pview.Frame; Quaternion q = PlanetFrame.Between(old, nf);
                    rb.interpolation = RigidbodyInterpolation.None; restoreInterp = true;
                    Vector3 np = nf.ToUnity(pc); rb.position = np; rb.rotation = q * rr; rb.linearVelocity = q * lv; rb.angularVelocity = q * av;
                    car.transform.SetPositionAndRotation(np, q * rr); cam.transform.SetPositionAndRotation(nf.ToUnity(pcam), q * camR); UPhysics.SyncTransforms();
                    rig.Snap();
                    maxJump = Math.Max(maxJump, (nf.FromUnity(np) - pc).Length);   // exactness of the carried position (planet frame, m)
                    if (onFoot) pplayer.Rebased(nf.ToUnity(pfoc)); else rollPos = pc;
                    lastPos = nf.ToUnity(pfoc);
                }
                cp = onFoot ? pplayer.transform.position : rb.position; travelled += (cp - lastPos).magnitude; lastPos = cp;
                if (!pEmpty) pview.Tick(cam.transform.position, cp, dt);
                // rolling checkpoint (planet coordinates, safe against a rebase) every 4 s while upright and moving
                rollT += dt;
                if (rollT > 4 && rb.linearVelocity.magnitude > 4f && Vector3.Dot(rb.transform.up, Vector3.up) > 0.8f) { rollT = 0; rollPos = pview.Frame.FromUnity(cp); rollFwd = pview.Frame.DirFromUnity(rb.transform.forward); }
                if (ctl != null)
                {
                    Vector3 rp = pview.Frame.ToUnity(rollPos) + Vector3.up * 0.6f; Vector3 rf = pview.Frame.DirToUnity(rollFwd); rf.y = 0; if (rf.sqrMagnitude < 1e-4f) rf = Vector3.forward;
                    ctl.SetResetPose(rp, Quaternion.LookRotation(rf.normalized, Vector3.up));
                    if (ctl.ResetsRequested != resets) { resets = ctl.ResetsRequested; prep.resets++; }
                }
                else if (!isAgent)
                {
                    Vector3 v = rb.linearVelocity; PVec3 dN = pview.Frame.FromUnity(cp).Normalized();
                    PVec3 th = PVec3.Cross(pn, dN).Normalized(); Vector3 tu = pview.Frame.DirToUnity(th); tu.y = 0; Vector3 fu = rb.transform.forward; fu.y = 0;
                    float err = tu.sqrMagnitude > 1e-6f && fu.sqrMagnitude > 1e-6f ? Vector3.SignedAngle(fu, tu, Vector3.up) : 0f;
                    float speed = v.magnitude, target = (float)pSpeed;
                    adapter.Input = new DriverInput { Steer = Mathf.Clamp(err / 25f, -1f, 1f), Throttle = Mathf.Clamp01((target - speed) * 0.4f), Brake = speed > target + 4f ? 0.4f : 0f };
                    stuckS = speed < 0.6f && t > 6 ? stuckS + dt : 0; bool flipped = Vector3.Dot(rb.transform.up, Vector3.up) < 0.25f;
                    if (stuckS > 4 || flipped)
                    {
                        stuckS = 0; prep.stuckResets++;
                        Vector3 rp = pview.Frame.ToUnity(rollPos); RaycastHit h2; Vector3 rf = pview.Frame.DirToUnity(rollFwd); rf.y = 0; if (rf.sqrMagnitude < 1e-4f) rf = tu.sqrMagnitude > 0 ? tu : Vector3.forward;
                        if (UPhysics.Raycast(rp + Vector3.up * 200f, Vector3.down, out h2, 400f)) rp = h2.point;
                        adapter.RequestTeleport(rp + Vector3.up * 0.6f, Quaternion.LookRotation(rf.normalized, Vector3.up), Vector3.zero, Vector3.zero);
                    }
                }
                if (!manual && t > warm)
                {
                    recorded++; frameMs.Add(dt * 1000.0); int dr = pview.Draws; long tr = pview.Triangles; drawsMax = Math.Max(drawsMax, dr); drawsSum += dr; trisMax = Math.Max(trisMax, tr);
                    if (t > nextMem) { nextMem = t + 1; peakPriv = Math.Max(peakPriv, (double)Mem().PrivateUsage / MiB); }
                }
            }
            if (isAgent) PlanetAgentEnd();
            if (carEnvHud != null) Destroy(carEnvHud);
            if (carHud != null) Destroy(carHud);
            if (carNavHud != null) Destroy(carNavHud);
            if (carGlobeMap != null) Destroy(carGlobeMap);
            if (carHeadlights != null) Destroy(carHeadlights.gameObject);
            Destroy(hud); PlayerDestroy();
            prep.distanceM = travelled; prep.maxRebaseJumpM = maxJump;
            if (!manual) FillFrameStats(frameMs, drawsMax, drawsSum, trisMax, peakPriv, recorded);
            else rep.notes.Add("planet manual drive: " + prep.resets + " resets (R), " + pview.Rebases + " rebases; user verdict is recorded separately");
        }

        static string[] PlanetLookBindings(string[] keys)
        {
            if (keys == null) return null;
            return Array.ConvertAll(keys, key =>
            {
                if (string.Equals(key, "J", StringComparison.OrdinalIgnoreCase)) return "Z";
                if (string.Equals(key, "L", StringComparison.OrdinalIgnoreCase)) return "X";
                return key;
            });
        }

        IEnumerator PlanetDriveJump(PVec3 target, NightRacer.Flight.PlanetGlobeMap map, InputController ctl, CameraRig rig, Action<bool> done,
            PlanetSpawn? demoTarget = null, bool demoOrbit = false)
        {
            // The terrain streamer reports distance to sector centres, up to ~230 m from a corner.
            // Include the containing sector even when the selected road is up to 40 m away.
            const double landingRadiusM = 280;
            // Resolve the same map footprint used by clicks, including when the target came from the globe.
            PVec3 roadDir = default, roadHeading = default;
            float roadHeight = 0;
            bool roadTarget = false;
            if (!demoTarget.HasValue)
            {
                float roadDeadline = Time.unscaledTime + 30f;
                while (!map.CarRoadReady(target) && Time.unscaledTime < roadDeadline) yield return null;
                if (!map.CarRoadReady(target))
                {
                    map.FinishCarJump("Drive Jump unavailable · road map not ready");
                    done(false);
                    yield break;
                }
                roadTarget = map.TryFindCarRoad(target, out roadDir, out roadHeading, out roadHeight);
            }
            // Freeze the vehicle and stream from the destination camera while the new colliders are built.
            if (onFoot) EnterPlanetCar();
            PlanetFrame previousFrame = pview.Frame;
            Vector3 previousCamera = cam.transform.position;
            Quaternion previousCameraRot = cam.transform.rotation;
            Vector3 previousVelocity = rb.linearVelocity, previousSpin = rb.angularVelocity;
            PVec3 heading = previousFrame.DirFromUnity(car.transform.forward);
            RigidbodyInterpolation interpolation = rb.interpolation;
            ctl.enabled = rig.enabled = adapter.enabled = false;
            adapter.Input = default;
            rb.interpolation = RigidbodyInterpolation.None;
            rb.isKinematic = true;

            pview.Rebase(target);
            if (demoOrbit)
            {
                yield return PlanetDemoDescent();
                if (demoQuit) yield break;
            }
            double elevation = PlanetColors.Surface(pSeed, pProfile).Height(target);
            PlaceCamera(target * (CubeSphere.Radius + Math.Max(0, elevation) + 4), pview.Frame.N);
            double settled = -1;
            yield return PlanetSettle(() => Vector3.zero, landingRadiusM, 30, 3, seconds => settled = seconds, waitForFar: false);
            UPhysics.SyncTransforms();

            bool road = false, landed = false;
            RaycastHit hit = default;
            if (settled >= 0)
            {
                if (roadTarget)
                {
                    Vector3 point = pview.Frame.ToUnity(roadDir * CubeSphere.Radius);
                    road = TryDriveJumpSurface(point, roadHeight, out hit);
                    if (road) heading = PVec3.Dot(roadHeading, heading) < 0 ? -roadHeading : roadHeading;
                }
                if (demoTarget.HasValue)
                {
                    landed = PlanetDemoSurface(target, out hit);
                    heading = demoTarget.Value.Heading();
                }
                else landed = roadTarget ? road : TryDriveJumpSurface(Vector3.zero, null, out hit);
            }

            if (landed)
            {
                Vector3 forward = Vector3.ProjectOnPlane(pview.Frame.DirToUnity(heading), hit.normal);
                if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(Vector3.forward, hit.normal);
                Quaternion rotation = Quaternion.LookRotation(forward, hit.normal);
                Vector3 position = hit.point + hit.normal * 0.3f;
                rb.position = position;
                rb.rotation = rotation;
                car.transform.SetPositionAndRotation(position, rotation);
                cam.transform.SetPositionAndRotation(position + hit.normal * 3f - forward.normalized * 6f, rotation);
            }
            else
            {
                // A timeout or missing ground cannot produce a safe pose. Keep the previous world-space pose.
                pview.Rebase(previousFrame.U);
                cam.transform.SetPositionAndRotation(previousCamera, previousCameraRot);
                yield return PlanetSettle(() => rb.position, landingRadiusM, 30, 3, _ => { }, waitForFar: false);
            }

            rb.isKinematic = false;
            rb.mass = carMass; rb.centerOfMass = carCom; rb.inertiaTensor = carInertia; rb.inertiaTensorRotation = carInertiaRot;
            rb.interpolation = interpolation;
            rb.linearVelocity = landed ? Vector3.zero : previousVelocity;
            rb.angularVelocity = landed ? Vector3.zero : previousSpin;
            UPhysics.SyncTransforms();
            adapter.enabled = true;
            if (landed) adapter.RequestTeleport(rb.position, rb.rotation, Vector3.zero, Vector3.zero);
            if (landed) ctl.SetResetPose(rb.position + Vector3.up * 0.6f, rb.rotation);
            ctl.enabled = rig.enabled = true;
            rig.Snap();
            if (!demoTarget.HasValue)
            {
                map.FinishCarJump(landed ? (road ? "Drive Jump · road" : "Drive Jump · terrain") : "Drive Jump unavailable · ground not ready");
                Debug.Log("[NightRacer] " + map.CarJumpStatus);
            }
            done(landed);
        }

        IEnumerator PlanetCarNavCheck(NightRacer.Flight.PlanetGlobeMap map, HudController hud)
        {
            yield return null;
            yield return null;
            Check("car-nav: tachometer rendering and telemetry", hud.Shown.Dial && hud.Shown.HasGearbox && hud.Shown.Rpm > 0 &&
                hud.RenderReady && hud.Repaints > 0, $"dial={hud.Shown.Dial}; gear={hud.Shown.Gear}; rpm={hud.Shown.Rpm}; draws={hud.Repaints}");
            yield return CheckLocalStreetMap(map, "car-nav-hud.jpg");

            float warmDeadline = Time.unscaledTime + 40f;
            while (!map.IsWarmRoadViewReady() && Time.unscaledTime < warmDeadline) yield return null;
            bool warm = map.IsWarmRoadViewReady();
            Check("car-nav: P1 road tiles warmed before opening the globe", warm,
                FormattableString.Invariant($"wait {40f - (warmDeadline - Time.unscaledTime):F2} s"));
            map.OpenRoadMapForCheck(map.VehicleDir);
            yield return null;
            yield return null;
            Check("car-nav: first P1 detail frame has resident coverage", map.RoadViewReady, "warm transition");
            if (map.RoadViewReady) yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-nav-p1-map.jpg"));
            map.ToggleGlobe();

            bool found = PlanetSpawn.Find("p2road", out PlanetSpawn remote);
            Check("car-nav: remote road fixture", found, "p2road");
            if (!found) { walkDone = true; yield break; }
            map.OpenRoadMapForCheck(remote.Dir);
            Check("car-nav: cold remote request keeps the globe visible", map.IsGlobeOpen && !map.RoadViewReady, "awaiting remote tiles");
            int roads = 0, streets = 0;
            float until = Time.unscaledTime + 40f;
            bool picked = false;
            while (!(picked = map.TryPickDetailRoadForCheck(out roads, out streets)) && Time.unscaledTime < until)
                yield return null;
            Check("car-nav: remote road map and clicked waypoint", picked, $"corridor triangles={roads}; settlement triangles={streets}");
            if (!picked) { walkDone = true; yield break; }
            PVec3 target = map.WaypointDir;
            double jumpM = map.DistanceToWaypointM;
            yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-nav-map.jpg"));
            map.RequestApproachJump();
            while (map.CarJumpBusy) yield return null;
            double error = WhatIf.Planet.Surface.PlanetNavigation.GreatCircleDistanceM(target, pview.Frame.FromUnity(rb.position));
            float upward = 0;
            for (int i = 0; i < 5; i++)
            {
                yield return new WaitForFixedUpdate();
                upward = Mathf.Max(upward, rb.linearVelocity.y);
            }
            bool roadLanded = jumpM > 1000 && error < 3 && upward < 1.5f && map.CarJumpStatus == "Drive Jump · road";
            Check("car-nav: Drive Jump reaches the remote road at rest", roadLanded,
                $"distance={F1(jumpM)} m; error={F3(error)} m; max upward={F3(upward)} m/s; {map.CarJumpStatus}");
            yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-nav-landing.jpg"));
            if (roadLanded) yield return CheckTerrainJump(map, target);
            if (roadLanded && pSeed == 1 && pProfile == WhatIf.Planet.Surface.PlanetTerrainProfile.V1)
                yield return CheckFormerRoadMapGap(map, remote.Dir);
            walkDone = true;
        }

        IEnumerator CheckLocalStreetMap(NightRacer.Flight.PlanetGlobeMap map, string shot)
        {
            float deadline = Time.unscaledTime + 40f;
            while (!map.StreetCoverageReady && Time.unscaledTime < deadline) yield return null;
            bool visible = map.CheckStreetBoundary(out Vector2 roadPixel, out string area);
            Check("car-map: centered local streets span a fine tile edge", visible,
                FormattableString.Invariant($"{pspawn.Name}; chart {area}; road offset from car ({roadPixel.x - 500:F1}, {500 - roadPixel.y:F1}) m"));
            yield return CaptureFullFrameShot(Path.Combine(reportDir, shot));
        }

        IEnumerator PlanetCarMapCheck(NightRacer.Flight.PlanetGlobeMap map, HudController hud)
        {
            yield return CheckLocalStreetMap(map, "car-map-hud.jpg");
            Check("car-map: driving HUD includes tachometer", hud.Shown.Dial && hud.RenderReady && hud.Repaints > 0, "local map and wide radar");
            map.OpenCenteredMapForCheck();
            float until = Time.unscaledTime + 30f;
            while (!map.RoadViewReady && Time.unscaledTime < until) yield return null;
            bool ready = map.RoadViewReady;
            Check("car-map: zoom from car-centered globe opens at car", map.DetailCenteredOnVehicle, pspawn.Name);
            if (ready)
            {
                while (!map.SectorCoverageReady && Time.unscaledTime < until) yield return null;
                Check("car-map: sector overview has resident roads", map.SectorCoverageReady, "shared coarse tiles");
                bool picked = map.TryPickDetailRoadForCheck(out int roads, out int streets);
                Check("car-map: nearby street selected", picked, FormattableString.Invariant(
                    $"road triangles={roads}; street triangles={streets}; waypoint={map.WaypointName}; distance={map.DistanceToWaypointM:F1} m; bearing={WhatIf.Planet.Surface.PlanetNavigation.GreatCircleBearingDeg(map.VehicleDir, map.WaypointDir):F1}°"));
                yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-map-overview.jpg"));
                Check("car-map: sector outline follows pan and zoom", map.PanOverviewForCheck(), "measured in the sector projection");
                yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-map-overview-pan.jpg"));
                Check("car-map: Show me preserves zoom and destination", map.RecenterMapForCheck(), "center hit resolves to the vehicle");
                yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-map-recentered.jpg"));
            }
            walkDone = true;
        }

        IEnumerator PlanetCarBridgeCheck(NightRacer.Flight.PlanetGlobeMap map)
        {
            bool found = pview.OverpassSpot(new RegionId(2, 10, 605, 684), out PVec3 start, out PVec3 heading);
            if (!found)
            {
                Check("car-map: bridge fixture", false, "missing RG-206 overpass");
                walkDone = true;
                yield break;
            }
            PVec3 target = (start * CubeSphere.Radius + heading * 45).Normalized();
            float until = Time.unscaledTime + 40f;
            while (!map.CarRoadReady(target) && Time.unscaledTime < until) yield return null;
            if (!map.TryFindOverpassForCheck(target, out PVec3 crossing) ||
                !map.TryFindCarRoad(crossing, out PVec3 picked, out _, out float height))
            {
                Check("car-map: bridge footprint", false, "no overlapping road footprints near the crossing");
                walkDone = true;
                yield break;
            }
            map.SetWaypoint(picked, "Road waypoint", false);
            map.RequestApproachJump();
            while (map.CarJumpBusy) yield return null;

            Vector3 point = pview.Frame.ToUnity(picked * CubeSphere.Radius);
            double upper = BridgeRoadHeight(point + Vector3.up * (height + 20f));
            // RaycastAll can return just the first surface of a collider sharing both road decks.
            double lower = double.IsNaN(upper) ? double.NaN : BridgeRoadHeight(point + Vector3.up * ((float)upper - 0.5f));
            double error = WhatIf.Planet.Surface.PlanetNavigation.GreatCircleDistanceM(picked, map.VehicleDir);
            Check("car-map: bridge pick lands on upper road above lower road",
                map.CarJumpStatus == "Drive Jump · road" && error < 3 && upper - lower > 1 &&
                Math.Abs(height - upper) < 0.2,
                FormattableString.Invariant($"pick=({picked.X:R},{picked.Y:R},{picked.Z:R}); map={height:F3} m; upper={upper:F3} m; lower={lower:F3} m; error={error:F3} m; {map.CarJumpStatus}"));
            yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-map-bridge.jpg"));
            walkDone = true;
        }

        double BridgeRoadHeight(Vector3 from)
        {
            float nearest = float.PositiveInfinity;
            double height = double.NaN;
            foreach (RaycastHit hit in UPhysics.RaycastAll(from, Vector3.down, 65f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= nearest || hit.normal.y < 0.25f || hit.collider.gameObject.name != "road") continue;
                nearest = hit.distance;
                height = pview.Frame.FromUnity(hit.point).Length - CubeSphere.Radius;
            }
            return height;
        }

        IEnumerator CheckFormerRoadMapGap(NightRacer.Flight.PlanetGlobeMap map, PVec3 focus)
        {
            // West of the P2road focus, the before picture loses this approach to a corridor junction.
            var offset = new Vector2(-2060f, 350f);
            map.OpenRoadMapForCheck(focus);
            float until = Time.unscaledTime + 30f;
            while (!map.RoadViewReady && Time.unscaledTime < until) yield return null;
            if (!map.TryPickDetailOffsetForCheck(offset))
            {
                Check("car-nav: former corridor gap agrees with its road collider", false, "no road waypoint at the probe");
                yield break;
            }
            PVec3 target = map.WaypointDir;
            yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-nav-former-gap-map.jpg"));
            map.RequestApproachJump();
            while (map.CarJumpBusy) yield return null;
            double error = WhatIf.Planet.Surface.PlanetNavigation.GreatCircleDistanceM(target, pview.Frame.FromUnity(rb.position));
            Check("car-nav: former corridor gap agrees with its road collider",
                map.CarJumpStatus == "Drive Jump · road" && error < 3,
                FormattableString.Invariant($"offset ({offset.x}, {offset.y}) m; direction ({target.X:R}, {target.Y:R}, {target.Z:R}); error {error:F3} m; {map.CarJumpStatus}"));
            yield return CaptureFullFrameShot(Path.Combine(reportDir, "car-nav-former-gap-landing.jpg"));
        }

        IEnumerator CheckTerrainJump(NightRacer.Flight.PlanetGlobeMap map, PVec3 road)
        {
            var terrain = PlanetColors.Surface(pSeed, pProfile);
            PlanetFrame local = new PlanetFrame(road);
            for (int degrees = 0; degrees < 360; degrees += 30)
            {
                double radians = degrees * Math.PI / 180.0;
                PVec3 target = (local.O + (local.E * Math.Cos(radians) + local.N * Math.Sin(radians)) * 200).Normalized();
                if (terrain.Height(target) < 1) continue;
                float deadline = Time.unscaledTime + 10f;
                while (!map.CarRoadReady(target) && Time.unscaledTime < deadline) yield return null;
                if (!map.CarRoadReady(target) || map.TryFindCarRoad(target, out _, out _, out _)) continue;

                map.SetWaypoint(target, "Terrain check", false);
                map.RequestApproachJump();
                while (map.CarJumpBusy) yield return null;
                double error = WhatIf.Planet.Surface.PlanetNavigation.GreatCircleDistanceM(target, pview.Frame.FromUnity(rb.position));
                Check("car-nav: Drive Jump reaches terrain at rest", error < 3 && rb.linearVelocity.magnitude < 1.5f &&
                    map.CarJumpStatus == "Drive Jump · terrain",
                    $"error={F3(error)} m; speed={F3(rb.linearVelocity.magnitude)} m/s; {map.CarJumpStatus}");
                yield break;
            }
            Check("car-nav: Drive Jump reaches terrain at rest", false, "no off-road land within 200 m of the street");
        }

        bool TryDriveJumpSurface(Vector3 point, float? roadHeight, out RaycastHit result)
        {
            result = default;
            float nearest = float.PositiveInfinity;
            // Start just above the selected deck or tunnel floor. Verify the matching loaded collider.
            float top = roadHeight.HasValue ? roadHeight.Value + 1f : 6000f;
            float length = roadHeight.HasValue ? 2f : 12000f;
            foreach (RaycastHit hit in UPhysics.RaycastAll(point + Vector3.up * top,
                Vector3.down, length, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= nearest || hit.normal.y < 0.25f) continue;
                string surface = hit.collider.gameObject.name;
                if (roadHeight.HasValue)
                {
                    if (surface != "road") continue;
                    double height = pview.Frame.FromUnity(hit.point).Length - CubeSphere.Radius;
                    if (Math.Abs(height - roadHeight.Value) > 0.2) continue;
                }
                else if (surface != "sector") continue;
                nearest = hit.distance;
                result = hit;
            }
            return result.collider != null;
        }

        sealed class PlanetHud : MonoBehaviour
        {
            public Func<string> Text; public bool ShowVegSliders; public float TextWidth = 1500f; public HudController CarHud; GUIStyle st;
            void OnGUI()
            {
                if (Text != null)
                {
                    if (st == null) { st = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold }; st.normal.textColor = Color.white; }
                    float top = 10f;
                    if (CarHud != null && CarHud.enabled && CarHud.Settings.enabled)
                        top = 58f * Mathf.Max(0.25f, Screen.height / 720f * CarHud.Settings.scale);
                    GUI.BeginGroup(new Rect(14, top, TextWidth, 28));
                    GUI.Label(new Rect(0, 0, TextWidth, 28), Text(), st);
                    GUI.EndGroup();
                }
                if (!ShowVegSliders) return;
                // RG-202: compact top-right seasonal vegetation controls (stand-age heights remain generator-driven)
                float w = 296f, x = Screen.width - w - 14f, y = 10f;
                GUI.Box(new Rect(x, y, w, 104f), "Vegetation (RG-202)");
                bool autoMode = PlanetSeasonalVegState.SeasonAuto;
                bool nextAuto = GUI.Toggle(new Rect(x + 10f, y + 24f, 160f, 20f), autoMode, " Planetary Auto");
                if (nextAuto != autoMode) PlanetSeasonalVegState.SetAuto(true, nextAuto);
                if (nextAuto)
                {
                    float day = PlanetSeasonalVegState.YearPhase * 365f;
                    GUI.Label(new Rect(x + 10f, y + 48f, w - 20f, 20f), "Year Day: " + day.ToString("F0", CultureInfo.InvariantCulture) + " / 365");
                    float nd = GUI.HorizontalSlider(new Rect(x + 10f, y + 70f, w - 20f, 18f), day, 0f, 365f);
                    if (Mathf.Abs(nd - day) > 0.25f) PlanetSeasonalVegState.SetYearPhase(nd / 365f);
                }
                else
                {
                    float s = PlanetSeasonalVegState.SeasonOverride;
                    GUI.Label(new Rect(x + 10f, y + 48f, w - 20f, 20f), "Season: " + s.ToString("F2", CultureInfo.InvariantCulture) + " (" + PlanetSeasonalVegState.SeasonStageName(s) + ")");
                    float ns = GUI.HorizontalSlider(new Rect(x + 10f, y + 70f, w - 20f, 18f), s, 0.0f, 4.99f);
                    if (Mathf.Abs(ns - s) > 0.005f) PlanetSeasonalVegState.SetSeasonManual(ns);
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- finish
        void PlanetFinish()
        {
            Time.timeScale = 1f;
            RenderSettings.fog = origFog;
            RenderSettings.fogDensity = origFogDensity;
            RenderSettings.fogStartDistance = origFogStart;
            RenderSettings.fogEndDistance = origFogEnd;
            AgentPortFinish();
            if (pview != null)
            {
                prep.sectorCost = pview.SectorCost.Summary; prep.meshOnly = pview.MeshOnly.Summary; prep.colliderCost = pview.ColliderCost.Summary; prep.farCost = pview.FarCost.Summary;
                prep.updateCost = pview.UpdateCost.Summary; prep.syncCost = pview.SyncCost.Summary; prep.rebaseCost = pview.RebaseCost.Summary;
                prep.rebases = pview.Rebases; prep.reEmitted = pview.ReEmitted; prep.reprepared = pview.Reprepared; prep.sectorsBuilt = pview.SectorBuilds; prep.farBuilds = pview.FarBuilds;
                prep.managedMiBEnd = GC.GetTotalMemory(false) / (double)MiB;
                double s95 = pview.SectorCost.Pct(0.95);
                prep.rows.Add("v1 sector integration (mesh upload + collider cook when on main): " + pview.SectorCost.Summary + "; mesh only " + pview.MeshOnly.Summary + "; collider assign " + pview.ColliderCost.Summary);
                prep.rows.Add("v1 split: place " + pview.PlaceCost.Summary + "; SetActive " + pview.ActiveCost.Summary + " (bounds now computed on the worker thread)");
                prep.rows.Add("v1 far node build + upload: " + pview.FarCost.Summary);
                prep.rows.Add("v6 rebase: " + pview.RebaseCost.Summary + "; " + pview.Rebases + " rebases; re-emitted sectors " + pview.ReEmitted + "; max carried position error " + F3(prep.maxRebaseJumpM) + " m");
                if (!Has("--planet-demo") && pview.SectorCost.Count > 0)
                {
                    double sectorP95LimitMs = prep.preset == "planet-max" ? 2.0 : 1.0;
                    Check("v1: sector integration P95 <= " + F1(sectorP95LimitMs) + " ms", s95 <= sectorP95LimitMs,
                        "P95 " + F3(s95) + " ms, max " + F3(pview.SectorCost.Max) + " ms over " + pview.SectorCost.Count + " sectors");
                }
                if (pview.Scatter != null) prep.rows.Add("RG-186 " + pview.Scatter.Describe());
                pview.Dispose();
            }
            if (pRun == "fly" || pRun == "drive" || pRun == "orbit") SpikeSummary();
            foreach (string r in prep.rows) rep.notes.Add("RG-179 " + r);
            foreach (string r in prep.seam) rep.notes.Add("RG-179 seam: " + r);
            try { File.WriteAllText(Path.Combine(reportDir, "planet-" + series + ".json"), JsonUtility.ToJson(prep, true)); } catch (Exception e) { rep.notes.Add("planet report: " + e.Message); }
            rep.memoryAtEnd = Snapshot();
            Finish();
        }

        // RG-202: single-session scripted verification for continuous Growth (0.15, 0.55, 1.0), 5-stage Season (0.4, 1.5, 2.35, 3.6, 4.45), and Planetary Auto mode.
        IEnumerator PlanetVegSeasonCheckRun()
        {
            string dir = Path.Combine(reportDir, "shots-" + series);
            Directory.CreateDirectory(dir);
            shotW = int.Parse(Arg("--planet-shot-w", "960"), CultureInfo.InvariantCulture);
            shotH = shotW * 9 / 16;
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            cam.aspect = 16f / 9f;

            var sites = new[] { new { Name = "p1", Alt = 8.0, Pitch = 6.0 }, new { Name = "p2", Alt = 18.0, Pitch = 8.0 } };
            var growthVals = new[] { 0.15f, 0.55f, 1.0f };
            var seasonVals = new[] { 0.4f, 1.5f, 2.35f, 3.6f, 4.45f };
            var seasonTags = new[] { "s04_bare", "s15_buds", "s235_blossoms", "s36_fruits", "s445_autumn" };

            double p1P95 = 0.0, p2P95 = 0.0;
            int totalShots = 0;

            foreach (var site in sites)
            {
                PlanetSpawn sp;
                if (!PlanetSpawn.Find(site.Name, out sp)) continue;
                PVec3 d = sp.Dir.Normalized(), hd = sp.Heading();
                pview.Rebase(d);
                MagentaOn(false);
                PlaceAt(d, hd, site.Alt, site.Pitch);
                double st = -1;
                yield return PlanetStable(240, 12, v => st = v);

                // Growth sweep at Season 2.35 (blossoms)
                for (int gi = 0; gi < growthVals.Length; gi++)
                {
                    PlanetSeasonalVegState.SetSeasonManual(2.35f);
                    PlanetSeasonalVegState.SetGrowthManual(growthVals[gi]);
                    for (int q = 0; q < 4; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                    string tag = "veg-" + site.Name + "-g" + Mathf.RoundToInt(growthVals[gi] * 100f).ToString("D3", CultureInfo.InvariantCulture);
                    Color32[] px = null; yield return RenderShot(c => px = c); SaveShot(Path.Combine(dir, tag + ".jpg"), px);
                    totalShots++;
                    prep.shots.Add("RG-202 " + tag + ": vegDraws " + pview.VegDraws + ", vegTris " + pview.VegTriangles + " [" + tag + ".jpg]");
                }

                // 5-Stage Season sweep at Growth 1.0
                for (int si = 0; si < seasonVals.Length; si++)
                {
                    PlanetSeasonalVegState.SetGrowthManual(1.0f);
                    PlanetSeasonalVegState.SetSeasonManual(seasonVals[si]);
                    for (int q = 0; q < 4; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                    string tag = "veg-" + site.Name + "-" + seasonTags[si];
                    Color32[] px = null; yield return RenderShot(c => px = c); SaveShot(Path.Combine(dir, tag + ".jpg"), px);
                    totalShots++;
                    prep.shots.Add("RG-202 " + tag + ": vegDraws " + pview.VegDraws + ", vegTris " + pview.VegTriangles + " [" + tag + ".jpg]");
                }

                // Planetary Auto mode + 90-frame P95 perf sample
                PlanetSeasonalVegState.SetAuto(true, true);
                for (int q = 0; q < 4; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                var ms = new List<double>(90);
                for (int k = 0; k < 90; k++) { yield return null; pview.Tick(cam.transform.position, cam.transform.position, Time.unscaledDeltaTime, false); ms.Add(Time.unscaledDeltaTime * 1000.0); }
                ms.Sort();
                double p95 = ms[(int)(ms.Count * 0.95) - 1];
                if (site.Name == "p1") p1P95 = p95; else p2P95 = p95;
                string autoTag = "veg-" + site.Name + "-auto";
                Color32[] apx = null; yield return RenderShot(c => apx = c); SaveShot(Path.Combine(dir, autoTag + ".jpg"), apx);
                totalShots++;
                string aRow = "RG-202 " + autoTag + ": P95 " + F2(p95) + " ms, draws " + pview.Draws + " (veg " + pview.VegDraws + "), tris " + pview.Triangles + " (veg " + pview.VegTriangles + ") [" + autoTag + ".jpg]";
                prep.shots.Add(aRow); prep.rows.Add(aRow);
            }

            long vramB = (pview.Scatter != null && pview.Scatter.VegSeasonal != null ? pview.Scatter.VegSeasonal.SeasonalVramBytes : 0)
                       + (pview.Grass != null ? pview.Grass.SeasonalVramBytes : 0);
            long totalVramB = vramB + (pview.Scatter != null && pview.Scatter.VegSeasonal != null ? pview.Scatter.VegSeasonal.BaseTexBytes : 0);
            double vramMiB = vramB / (1024.0 * 1024.0);
            double totalVramMiB = totalVramB / (1024.0 * 1024.0);
            Check("RG-202: seasonal vegetation active and captured", PlanetSeasonalVegState.Enabled && totalShots == 18, totalShots + " shots captured, delta VRAM " + F1(vramMiB) + " MiB (total veg tex " + F1(totalVramMiB) + " MiB)");
            Check("RG-202: seasonal vegetation VRAM <= 60 MiB", vramMiB <= 60.0, F1(vramMiB) + " MiB delta (" + F1(totalVramMiB) + " MiB total)");
            Check("RG-202: seasonal scene p1 P95 <= 16.7 ms", p1P95 <= 16.7, "p1 P95 " + F2(p1P95) + " ms (p2 dense forest P95 " + F2(p2P95) + " ms)");

            Destroy(shotRt); Destroy(shotTex);
        }
    }
}
