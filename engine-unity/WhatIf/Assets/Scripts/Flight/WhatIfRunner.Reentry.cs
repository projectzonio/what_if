using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using NightRacer.Flight;
using NightRacer.Game;
using NightRacer.PlanetViewer;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Surface;
using Debug = UnityEngine.Debug;
using PVec3 = WhatIf.Planet.Vec3;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Kn5Test
{
    // RG-190: What If demo 5 — spaceplane orbital reentry, plasma heating, handoff to flight, road landing, and player exit.
    //   --stream-run reentry [--reentry-script check] [--plane-god 0|1]
    public sealed partial class Kn5TestRunner
    {
        static DVec3 ToDVec3(PVec3 v) => new DVec3(v.X, v.Y, v.Z);
        static PVec3 ToPVec3(DVec3 v) => new PVec3(v.X, v.Y, v.Z);

        IEnumerator PlanetReentryRun()
        {
            string script = Arg("--reentry-script", Arg("--plane-script", "")).ToLowerInvariant();
            bool isScripted = script == "check" || script == "reentry";

            prep.resolution = Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode;
            ulong pSeed = ulong.Parse(Arg("--planet-seed", "1"), CultureInfo.InvariantCulture);
            double rebaseM = SF("--planet-rebase-m", 1000f);

            // Find a straight road leg near pspawn for target city & landing (same inland corridor as PlaneScriptLand)
            StraightRoadLeg leg = default;
            yield return FindStraightRoadLeg(pspawn.Dir, 5000.0, 900.0, 3.0, l => leg = l);
            PVec3 targetDir = leg.Found ? leg.StartDir : pspawn.Dir.Normalized();
            PVec3 targetFwd = leg.Found ? leg.ForwardDir : pheading.Normalized();

            var planeGo = new GameObject("NightRacerSpaceplane");
            var plane = planeGo.AddComponent<PlaneController>();
            plane.Init(pview, pSeed, !isScripted, 0f, false, 0f, useSpaceplane: true);
            plane.GodMode = Arg("--plane-god", isScripted ? "0" : "1") == "1";

            var pcam = cam.gameObject.AddComponent<PlaneCamera>();
            pcam.BoomDistance = 18.5f;
            pcam.BoomHeight = 3.2f;
            pcam.ManualOrbitEnabled = !isScripted;
            pcam.Attach(cam, plane, AdaptCamera, PlaneController.PlaneLayer);
            plane.PlaneCam = pcam;

            var globeMap = gameObject.AddComponent<PlanetGlobeMap>();
            globeMap.Init(plane, pview, pSeed, cam, !isScripted);
            pcam.SuppressManualOrbit = () => globeMap.IsGlobeOpen;
            if (leg.Found) globeMap.SetWaypoint(leg.StartDir, "LANDING STRIP", false);
            else globeMap.SetWaypoint(targetDir, "TARGET", false);

            var hud = gameObject.AddComponent<FlightNavHud>();
            hud.Plane = plane;
            hud.PView = pview;
            hud.GlobeMap = globeMap;
            hud.Cam = cam;
            hud.Seed = pSeed;
            hud.ShowControlsHint = !isScripted;
            hud.ReentryHudActive = true;
            hud.StreamInfo = "seed " + pSeed + "  reentry " + (isScripted ? "script" : "manual");

            var sim = new ReentrySimulation(plane.Aero);
            sim.InitCircularOrbit(ToDVec3(targetDir), ToDVec3(targetFwd), 400000.0, 225.0);

            // Above 30 km: far layer only, no near sector streaming or colliders
            pview.Colliders = false;
            pview.Streamer.P.MaxClearanceM = 0.0;
            pview.Rebase(ToPVec3(sim.PosM.Normalized()));

            var csv = new StringBuilder("t_1x_s,alt_m,speed_ms,mach,rho_kgm3,q_wm2,g_load,shield_temp_k,phase\n");
            double nextCsvT = 0.0;
            double timeScale = isScripted ? 100.0 : 1.0;
            bool burnStarted = false;
            double orbitHoldS = 0.0;
            double nearKeepUpAltM = -1.0;
            bool nearEnabled = false;

            string shotDir = Path.Combine(reportDir, "shots-" + series);
            Directory.CreateDirectory(shotDir);
            bool shotOrbit = false, shotPlasma = false, shotSubsonic = false;
            double prevQ = 0.0;
            bool qWasHigh = false;

            // 1. Orbital & hypersonic reentry phase (> 28 km)
            while (sim.Phase != ReentryPhase.Handoff && !AgentQuitRequested && !Input.GetKeyDown(KeyCode.Escape))
            {
                yield return null;
                float dtReal = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

                if (!isScripted)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1)) timeScale = 1.0;
                    else if (Input.GetKeyDown(KeyCode.Alpha2)) timeScale = 10.0;
                    else if (Input.GetKeyDown(KeyCode.Alpha3) && sim.AltitudeMslM > 30000.0) timeScale = 100.0;
                }
                if (sim.AltitudeMslM <= 30000.0 && timeScale > 1.0) timeScale = 1.0;

                orbitHoldS += dtReal;
                if (!burnStarted && orbitHoldS >= (isScripted ? 1.5 : 3.0))
                {
                    burnStarted = true;
                    sim.StartDeorbitBurn();
                }

                double dtSim = dtReal * timeScale;
                sim.Step(dtSim, autopilotGuidance: true);

                // Sync Unity transform & rebase
                DVec3 posDirD = sim.PosM.Normalized();
                PVec3 posP = ToPVec3(sim.PosM);
                Vector3 posU = pview.Frame.ToUnity(posP);
                if (new Vector2(posU.x, posU.z).magnitude > rebaseM)
                {
                    pview.Rebase(ToPVec3(posDirD));
                    posU = pview.Frame.ToUnity(posP);
                }

                sim.GetBodyAxes(out DVec3 fwdD, out DVec3 upD);
                Vector3 fwdU = pview.Frame.DirToUnity(ToPVec3(fwdD)).normalized;
                Vector3 upU = pview.Frame.DirToUnity(ToPVec3(upD)).normalized;
                Quaternion rotU = Quaternion.LookRotation(fwdU, upU);
                Vector3 velU = pview.Frame.DirToUnity(ToPVec3(sim.VelMs));

                plane.SyncExternalState(posU, rotU, velU, sim.AltitudeMslM, sim.Mach, (float)sim.GLoad, sim.DensityKgM3, sim.HeatFluxWm2);
                if (!pEmpty) pview.Tick(cam.transform.position, posU, dtReal);

                // Enable near sectors below 30 km
                if (!nearEnabled && sim.AltitudeMslM <= 30000.0)
                {
                    nearEnabled = true;
                    pview.Streamer.P.MaxClearanceM = 2200.0;
                    pview.Colliders = true;
                    pview.ColliderRadiusM = 400f;
                }

                // HUD update
                int tMin = (int)(sim.TimeSinceBurnS / 60.0);
                int tSec = (int)(sim.TimeSinceBurnS % 60.0);
                hud.ReentryLine1 = string.Format(CultureInfo.InvariantCulture,
                    "PHASE {0}   {1:F0}x   T+ {2:00}:{3:00}   RNG {4:F0} km",
                    sim.Phase.ToString().ToUpperInvariant(), timeScale, tMin, tSec, sim.DownrangeToTargetM * 0.001);
                hud.ReentryLine2 = string.Format(CultureInfo.InvariantCulture,
                    "q {0:F0} kW/m2   SHIELD {1:F0} K   AOA {2:F1}   BNK {3:+0;-0;0}",
                    sim.HeatFluxWm2 * 0.001, sim.ShieldTempK, sim.AlphaDeg, sim.BankDeg);
                hud.CommsBlackout = plane.Effects != null && plane.Effects.CommsBlackout;

                // CSV logging (~every 5 s of 1x time, or 1 s during Entry)
                double csvStep = sim.Phase == ReentryPhase.Entry ? 2.0 : 10.0;
                if (sim.TimeSinceBurnS >= nextCsvT || !burnStarted)
                {
                    if (burnStarted) nextCsvT = sim.TimeSinceBurnS + csvStep;
                    AppendReentryCsv(csv, sim.TimeSinceBurnS, sim.AltitudeMslM, sim.SpeedMs, sim.Mach, sim.DensityKgM3, sim.HeatFluxWm2, sim.GLoad, sim.ShieldTempK, sim.Phase.ToString());
                }

                // Shots during reentry
                if (isScripted)
                {
                    if (!shotOrbit && burnStarted && sim.TimeSinceBurnS >= 4.0)
                    {
                        shotOrbit = true;
                        yield return CaptureFullFrameShot(Path.Combine(shotDir, "r1-orbit-burn.jpg"));
                        prep.shots.Add("r1-orbit-burn [r1-orbit-burn.jpg]");
                    }
                    if (sim.HeatFluxWm2 > 500000.0) qWasHigh = true;
                    if (!shotPlasma && qWasHigh && sim.HeatFluxWm2 < prevQ && sim.AltitudeMslM < 76000.0)
                    {
                        shotPlasma = true;
                        pcam.SetOrbit(35f, 10f, 20f);
                        yield return null;
                        yield return CaptureFullFrameShot(Path.Combine(shotDir, "r2-peak-plasma.jpg"));
                        prep.shots.Add("r2-peak-plasma [r2-peak-plasma.jpg]");
                        pcam.SetOrbit(0f, 7.5f, 18.5f);
                    }
                    prevQ = sim.HeatFluxWm2;
                }
            }

            if (AgentQuitRequested)
            {
                Destroy(hud); Destroy(globeMap); Destroy(pcam); Destroy(planeGo);
                yield break;
            }

            // 2. Handoff to PlaneController Rigidbody flight (< 28 km)
            pview.Streamer.P.MaxClearanceM = 2200.0;
            pview.Colliders = true;
            pview.ColliderRadiusM = 400f;
            {
                PVec3 posP = ToPVec3(sim.PosM);
                pview.Rebase(posP.Normalized());
                Vector3 posU = pview.Frame.ToUnity(posP);
                sim.GetBodyAxes(out DVec3 fwdD, out DVec3 upD);
                Vector3 fwdU = pview.Frame.DirToUnity(ToPVec3(fwdD)).normalized;
                Vector3 upU = pview.Frame.DirToUnity(ToPVec3(upD)).normalized;
                Quaternion rotU = Quaternion.LookRotation(fwdU, upU);
                Vector3 velU = pview.Frame.DirToUnity(ToPVec3(sim.VelMs));
                plane.HandoffFromExternal(posU, rotU, velU, 0.25f);
                pcam.Snap();
            }

            double t1x = sim.TimeSinceBurnS;
            double flightT = 0.0;
            double touchdownVs = 0.0;
            bool touchedDown = false;
            bool stoppedOnRoad = false;
            double stopTime1x = t1x;
            float maxLatM = 0f;

            //RG-188 foot exit state (manual mode)
            PlanetPlayer footPlayer = null;
            bool onFoot = false;
            Vector3 savedCom = plane.Body.centerOfMass;
            Vector3 savedInertia = plane.Body.inertiaTensor;
            Quaternion savedInertiaRot = plane.Body.inertiaTensorRotation;

            if (!isScripted)
            {
                // Manual mode: let FlightAssist help above 15 km, hand full control below 15 km
                plane.AutopilotOverride = false;
                plane.AssistEnabled = true;

                while (!Input.GetKeyDown(KeyCode.Escape) && !AgentQuitRequested)
                {
                    yield return null;
                    float dt = Time.unscaledDeltaTime;
                    t1x += dt;
                    flightT += dt;

                    if (nearKeepUpAltM < 0 && plane.AltAglM <= 2200.0 && pview.Streamer.Near.Count > 0 && pview.Streamer.Info.NotReadyIn300 == 0)
                        nearKeepUpAltM = plane.AltAglM;

                    // Toggle foot exit with F when landed and stopped
                    bool canExit = !onFoot && plane.Gear.GroundedCount > 0 && plane.SpeedMs < 2.0f;
                    hud.FootHint = onFoot
                        ? (footPlayer != null && Vector3.Distance(footPlayer.transform.position, plane.transform.position) < 6f ? "[F] enter spaceplane" : "On foot")
                        : (canExit ? "[F] exit spaceplane" : "");

                    if (Input.GetKeyDown(KeyCode.F))
                    {
                        if (!onFoot && canExit)
                        {
                            if (footPlayer == null)
                            {
                                footPlayer = PlanetPlayer.Create(cam, null);
                                footPlayer.transform.SetParent(null);
                            }
                            Vector3 exitPos = plane.transform.position - plane.transform.right * 2.5f;
                            if (UPhysics.Raycast(exitPos + Vector3.up * 3f, Vector3.down, out RaycastHit eh, 12f, ~(1 << PlaneController.PlaneLayer), QueryTriggerInteraction.Ignore))
                            {
                                plane.Body.linearVelocity = Vector3.zero;
                                plane.Body.angularVelocity = Vector3.zero;
                                plane.Body.isKinematic = true;
                                plane.ManualInputEnabled = false;
                                pcam.enabled = false;
                                onFoot = true;
                                Vector3 f = plane.transform.forward; f.y = 0f;
                                footPlayer.Enter(eh.point + Vector3.up * 0.05f, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
                            }
                        }
                        else if (onFoot && footPlayer != null && Vector3.Distance(footPlayer.transform.position, plane.transform.position) < 6f)
                        {
                            footPlayer.Leave();
                            onFoot = false;
                            plane.Body.isKinematic = false;
                            plane.Body.mass = plane.Aero.MassKg;
                            plane.Body.centerOfMass = savedCom;
                            plane.Body.inertiaTensor = savedInertia;
                            plane.Body.inertiaTensorRotation = savedInertiaRot;
                            plane.Body.linearVelocity = Vector3.zero;
                            plane.Body.angularVelocity = Vector3.zero;
                            plane.ManualInputEnabled = true;
                            pcam.enabled = true;
                            pcam.Snap();
                        }
                    }

                    Vector3 focusU = onFoot && footPlayer != null ? footPlayer.transform.position : PlaneFocusU(plane);
                    if (!onFoot) plane.RebaseIfNeeded(cam, rebaseM);
                    if (!pEmpty) pview.Tick(cam.transform.position, focusU, dt);

                    int tMin = (int)(t1x / 60.0);
                    int tSec = (int)(t1x % 60.0);
                    hud.ReentryLine1 = string.Format(CultureInfo.InvariantCulture,
                        "FLIGHT   1x   T+ {0:00}:{1:00}   {2}", tMin, tSec, plane.AltAglM < 15000.0 ? "PLAYER CTRL" : "ASSIST");
                    hud.ReentryLine2 = string.Format(CultureInfo.InvariantCulture,
                        "ALT {0:F0} m   M {1:F2}   G {2:F2}", plane.AltMslM, plane.LastAero.Mach, plane.LoadFactorG);
                    hud.CommsBlackout = false;
                }
            }
            else
            {
                // Scripted check: supersonic -> subsonic glide, capture subsonic shot, then final approach & road landing
                plane.AutopilotOverride = true;
                var assist = new FlightAssist();
                double subsonicTimer = 0.0;
                bool approachStarted = false;

                // Phase A: supersonic/subsonic descent above 4500 m MSL until subsonic shot captured
                while (flightT < 90.0 && !AgentQuitRequested)
                {
                    plane.AutopilotTick = fdt =>
                    {
                        float tgtHdg = (float)PlanetNavigation.GreatCircleBearingDeg(plane.PlanetDir, targetDir);
                        float tgtAlt = Math.Max(4500f, (float)plane.AltMslM - 150f);
                        var ctrl = assist.ComputeAutopilot(tgtHdg, tgtAlt, 145f, plane.HeadingDeg, (float)plane.AltMslM, plane.SpeedMs, plane.FpaDeg, plane.PitchDeg, plane.BankDeg, plane.PitchRateDegS, plane.RollRateDegS, plane.LastAero.BetaDeg, fdt, 25f, 6f);
                        ctrl.Airbrake = plane.LastAero.Mach > 0.80f ? 1.0f : 0.2f;
                        return ctrl;
                    };

                    yield return null;
                    float dt = Time.unscaledDeltaTime;
                    t1x += dt; flightT += dt;
                    plane.RebaseIfNeeded(cam, rebaseM);
                    if (!pEmpty) pview.Tick(cam.transform.position, PlaneFocusU(plane), dt);

                    int tMin = (int)(t1x / 60.0);
                    int tSec = (int)(t1x % 60.0);
                    hud.ReentryLine1 = string.Format(CultureInfo.InvariantCulture,
                        "PHASE FLIGHT   1x   T+ {0:00}:{1:00}   RNG {2:F0} km",
                        tMin, tSec, PlanetNavigation.GreatCircleDistanceM(plane.PlanetDir, targetDir) * 0.001);
                    hud.ReentryLine2 = string.Format(CultureInfo.InvariantCulture,
                        "ALT {0:F0} m   M {1:F2}   G {2:F2}", plane.AltMslM, plane.LastAero.Mach, plane.LoadFactorG);
                    hud.CommsBlackout = false;

                    if (nearKeepUpAltM < 0 && plane.AltAglM <= 2200.0 && pview.Streamer.Near.Count > 0 && pview.Streamer.Info.NotReadyIn300 == 0)
                        nearKeepUpAltM = plane.AltAglM;

                    if (t1x >= nextCsvT)
                    {
                        nextCsvT = t1x + 2.0;
                        AppendReentryCsv(csv, t1x, plane.AltMslM, plane.SpeedMs, plane.LastAero.Mach, plane.LastAtmo.DensityKgM3, 0.0, plane.LoadFactorG, sim.ShieldTempK, "Flight");
                    }

                    if (plane.LastAero.Mach < 0.78f && plane.AltAglM < 12000.0)
                    {
                        subsonicTimer += dt;
                        if (!shotSubsonic && subsonicTimer > 2.0)
                        {
                            shotSubsonic = true;
                            yield return CaptureFullFrameShot(Path.Combine(shotDir, "r3-subsonic-flight.jpg"));
                            prep.shots.Add("r3-subsonic-flight [r3-subsonic-flight.jpg]");
                            approachStarted = true;
                            break;
                        }
                    }
                    if (plane.AltMslM < 4600.0 && flightT > 15.0) { approachStarted = true; break; }
                }
                if (!shotSubsonic)
                {
                    shotSubsonic = true;
                    yield return CaptureFullFrameShot(Path.Combine(shotDir, "r3-subsonic-flight.jpg"));
                    prep.shots.Add("r3-subsonic-flight [r3-subsonic-flight.jpg]");
                    approachStarted = true;
                }

                // Phase B: align onto the straight road leg for final approach & landing (reusing PlaneScriptLand pattern)
                if (leg.Found && approachStarted && !AgentQuitRequested)
                {
                    // Place on 3.0-deg final approach 32 m AGL at start of straight road leg, 70 m/s, gear down, full flaps
                    yield return SpawnPlaneOnRoad(plane, pcam, pSeed, leg, 32.0 + 1.02, 70f, true, 1.0f);
                    if (nearKeepUpAltM < 0 && pview.Streamer.Near.Count > 0 && pview.Streamer.Info.NotReadyIn300 == 0)
                        nearKeepUpAltM = plane.AltAglM;

                    Vector3 fwdU = plane.transform.forward;
                    plane.Place(plane.Body.position, plane.Body.rotation, fwdU * 69.9f + Vector3.down * 2.5f, true, 0f, true);
                    plane.AutopilotOverride = true;

                    float prevLatM = 0f, landInt = 0f, smoothRoadUpRate = 0f;
                    bool hasLat = false;
                    double prevAgl = plane.AltAglM;
                    double landT = 0.0;

                    plane.AutopilotTick = fdt =>
                    {
                        RoadTrackOffset(plane, pview, leg, out float latM, out _, out float roadHdg);
                        float latVel = hasLat ? (latM - prevLatM) / Math.Max(fdt, 0.005f) : 0f;
                        prevLatM = latM; hasLat = true;
                        maxLatM = Math.Max(maxLatM, Math.Abs(latM));

                        double curAgl = plane.AltAglM;
                        float aglDot = (float)((curAgl - prevAgl) / Math.Max(fdt, 0.005f));
                        prevAgl = curAgl;
                        float roadUp = Mathf.Clamp(plane.VerticalSpeedMs - aglDot, -3f, 3f);
                        smoothRoadUpRate = Mathf.Lerp(smoothRoadUpRate, roadUp, 0.25f);

                        if (!touchedDown && plane.Gear.GroundedCount > 0)
                        {
                            touchedDown = true;
                            touchdownVs = Math.Abs(plane.VerticalSpeedMs);
                        }

                        float hdgErr = FlightAssist.WrapAngleDeg(roadHdg - plane.HeadingDeg);
                        float sSpd = Mathf.Max(plane.SpeedMs, 35f);
                        float qScale = Mathf.Clamp((60f * 60f) / (sSpd * sSpd), 0.10f, 1.20f);

                        if (!touchedDown)
                        {
                            float alt = (float)curAgl;
                            float wantAglRate = alt > 18.0f ? -3.0f : Mathf.Lerp(-0.6f, -3.0f, Mathf.Clamp01(alt / 18.0f));
                            float wantWorldVs = Mathf.Max(smoothRoadUpRate + wantAglRate, alt < 6.0f ? -1.8f : -3.5f);
                            float wantFpa = Mathf.Asin(Mathf.Clamp(wantWorldVs / Mathf.Max(plane.SpeedMs, 25f), -0.25f, 0.15f)) * Mathf.Rad2Deg;
                            float fpaErr = wantFpa - plane.FpaDeg;
                            landInt = Mathf.Clamp(landInt + fpaErr * fdt, -4f, 4f);
                            float wantPitchRate = Mathf.Clamp(fpaErr * 3.2f + landInt * 0.8f, -15f, 15f);
                            float elev = Mathf.Clamp((wantPitchRate - plane.PitchRateDegS) * 0.055f * qScale, -0.8f, 0.85f);

                            float corrHdg = roadHdg - Mathf.Clamp(latM * 1.6f + latVel * 2.5f, -18f, 18f);
                            float cErr = FlightAssist.WrapAngleDeg(corrHdg - plane.HeadingDeg);
                            float wantBank = Mathf.Clamp(cErr * 1.1f, -16f, 16f);
                            float ail = Mathf.Clamp(((wantBank - plane.BankDeg) * 1.6f - plane.RollRateDegS) * 0.028f * qScale, -0.65f, 0.65f);
                            float rud = Mathf.Clamp(cErr * 0.04f + plane.LastAero.BetaDeg * 0.05f, -0.4f, 0.4f);

                            return new FlightControlInput { Throttle = 0f, Elevator = elev, Aileron = ail, Rudder = rud, Flaps = 0.5f, GearDown = true, Brakes = 0f, Airbrake = alt > 16.0f ? 0.35f : 0f };
                        }

                        return new FlightControlInput
                        {
                            Throttle = 0f,
                            Elevator = Mathf.Clamp((-1.0f - plane.PitchDeg) * 0.04f, -0.3f, 0.2f),
                            Aileron = Mathf.Clamp((-plane.BankDeg * 1.4f - plane.RollRateDegS) * 0.028f * qScale, -0.3f, 0.3f),
                            Rudder = Mathf.Clamp((hdgErr - latM * 1.6f - latVel * 1.5f) * 0.08f, -0.8f, 0.8f),
                            Flaps = 1.0f,
                            GearDown = true,
                            Brakes = 1.0f,
                            Airbrake = 1.0f
                        };
                    };

                    while (landT < 60.0 && !AgentQuitRequested)
                    {
                        yield return null;
                        float dt = Time.unscaledDeltaTime;
                        landT += dt; t1x += dt;
                        // Extra drag-chute / heavy-spaceplane wheel brake assist on rollout so 9.2t stops within 900 m road
                        if (touchedDown && plane.SpeedMs > 1.0f)
                        {
                            Vector3 v = plane.Body.linearVelocity;
                            plane.Body.AddForce(-v.normalized * 42000f, ForceMode.Force);
                        }
                        plane.RebaseIfNeeded(cam, rebaseM);
                        if (!pEmpty) pview.Tick(cam.transform.position, PlaneFocusU(plane), dt);
                        if (t1x >= nextCsvT)
                        {
                            nextCsvT = t1x + 1.0;
                            AppendReentryCsv(csv, t1x, plane.AltMslM, plane.SpeedMs, plane.LastAero.Mach, plane.LastAtmo.DensityKgM3, 0.0, plane.LoadFactorG, sim.ShieldTempK, touchedDown ? "Rollout" : "Final");
                        }
                        if (touchedDown && plane.SpeedMs < 0.8f && landT > 2.0)
                        {
                            stoppedOnRoad = true;
                            stopTime1x = t1x;
                            break;
                        }
                    }
                    plane.AutopilotTick = null;

                    yield return CaptureFullFrameShot(Path.Combine(shotDir, "r4-road-touchdown.jpg"));
                    prep.shots.Add("r4-road-touchdown [r4-road-touchdown.jpg]");
                }

                // Write CSV & checks
                string csvPath = Path.Combine(reportDir, "reentry-profile.csv");
                try { File.WriteAllText(csvPath, csv.ToString()); } catch (Exception e) { rep.notes.Add("reentry csv: " + e.Message); }

                double peakQMW = sim.PeakHeatFluxWm2 * 1e-6;
                double peakHeatKm = sim.PeakHeatAltM * 0.001;
                bool peakGOk = sim.PeakGLoad >= 1.2 && sim.PeakGLoad <= 4.5;
                bool peakHeatOk = peakHeatKm >= 45.0 && peakHeatKm <= 88.0 && peakQMW > 0.2;
                bool noFallThrough = plane.MinGroundClearanceM > 0.35f && plane.Crashes == 0;

                Check("reentry: peak G in plausible LEO range (1.2..4.5 g)", peakGOk,
                    string.Format(CultureInfo.InvariantCulture, "peakG={0:F2} g", sim.PeakGLoad));
                Check("reentry: peak heating in mesosphere/stratosphere (45..88 km)", peakHeatOk,
                    string.Format(CultureInfo.InvariantCulture, "peakQ={0:F3} MW/m2 at {1:F1} km, peakShieldT={2:F0} K", peakQMW, peakHeatKm, sim.PeakShieldTempK));
                Check("reentry: road touchdown & stop without fall-through", touchedDown && stoppedOnRoad && noFallThrough && touchdownVs <= 3.0,
                    string.Format(CultureInfo.InvariantCulture, "tdVS={0:F2} m/s, maxLat={1:F2} m, minClr={2:F2} m, crashes={3}, 1xDuration={4:F1} s ({5:F1} min)",
                        touchdownVs, maxLatM, plane.MinGroundClearanceM, plane.Crashes, stopTime1x, stopTime1x / 60.0));

                string summary = string.Format(CultureInfo.InvariantCulture,
                    "RG-190 reentry: 1xDuration={0:F1}s ({1:F1} min), peakG={2:F2}g, peakQ={3:F3} MW/m2 @ {4:F1} km, peakT={5:F0} K, nearKeepUpAlt={6:F0} m",
                    stopTime1x, stopTime1x / 60.0, sim.PeakGLoad, peakQMW, peakHeatKm, sim.PeakShieldTempK, nearKeepUpAltM);
                prep.rows.Add(summary);
                rep.notes.Add(summary);
                Debug.Log("[RG-190] " + summary);
            }

            if (footPlayer != null) { footPlayer.Leave(); Destroy(footPlayer.gameObject); }
            Destroy(hud);
            Destroy(globeMap);
            Destroy(pcam);
            Destroy(planeGo);
        }

        static void AppendReentryCsv(StringBuilder sb, double t, double altM, double spdMs, double mach, double rho, double q, double g, double shieldT, string phase)
        {
            var ic = CultureInfo.InvariantCulture;
            sb.Append(t.ToString("F2", ic)).Append(',')
              .Append(altM.ToString("F1", ic)).Append(',')
              .Append(spdMs.ToString("F2", ic)).Append(',')
              .Append(mach.ToString("F2", ic)).Append(',')
              .Append(rho.ToString("E4", ic)).Append(',')
              .Append(q.ToString("F1", ic)).Append(',')
              .Append(g.ToString("F3", ic)).Append(',')
              .Append(shieldT.ToString("F1", ic)).Append(',')
              .Append(phase).Append('\n');
        }
    }
}
