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
            string startMode = Arg("--reentry-start", "orbit").ToLowerInvariant();
            if (startMode != "orbit" && startMode != "ground") { Refuse("--reentry-start must be orbit or ground"); yield break; }
            bool isScripted = script == "check" || script == "reentry";

            prep.resolution = Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode;
            double rebaseM = SF("--planet-rebase-m", 1000f);

            // Find a straight road leg near pspawn for target city & landing (same inland corridor as PlaneScriptLand)
            StraightRoadLeg leg = default;
            yield return FindStraightRoadLeg(pspawn.Dir, 5000.0, 900.0, 3.0, l => leg = l);
            PVec3 targetDir = (leg.Found ? leg.StartDir : pspawn.Dir).Normalized();
            PVec3 roadFwdDir = (leg.Found ? leg.ForwardDir : pheading).Normalized();

            // Approach from the continent side (~130 deg SE across land/mountains toward coastal P1 & landing strip)
            PlanetNavigation.TangentNorthEast(targetDir, out PVec3 tEast, out PVec3 tNorth);
            double appRad = 130.0 * Math.PI / 180.0;
            PVec3 approachFwd = (tEast * Math.Sin(appRad) + tNorth * Math.Cos(appRad)).Normalized();

            var planeGo = new GameObject("NightRacerSpaceplane");
            var plane = planeGo.AddComponent<PlaneController>();
            plane.Init(pview, pSeed, !isScripted, startMode == "ground" ? 0.0f : 0f, startMode == "ground", 0f, useSpaceplane: true);
            plane.GodMode = Arg("--plane-god", isScripted ? "0" : "1") == "1";

            var pcam = cam.gameObject.AddComponent<PlaneCamera>();
            pcam.BoomDistance = 18.5f;
            pcam.BoomHeight = 3.2f;
            pcam.ManualOrbitEnabled = !isScripted;
            pcam.Attach(cam, plane, AdaptCamera, PlaneController.PlaneLayer);
            plane.PlaneCam = pcam;

            var globeMap = gameObject.AddComponent<PlanetGlobeMap>();
            globeMap.Init(plane, pview, pSeed, cam, !isScripted);
            pcam.SuppressManualOrbit = () => globeMap.IsGlobeOpen || globeMap.CursorUnlocked;

            var hud = gameObject.AddComponent<FlightNavHud>();
            hud.Plane = plane;
            hud.PView = pview;
            hud.GlobeMap = globeMap;
            hud.Cam = cam;
            hud.Seed = pSeed;
            hud.ShowControlsHint = !isScripted;
            hud.ReentryHudActive = startMode == "orbit";
            hud.StreamInfo = "seed " + pSeed + "  reentry " + startMode + " " + (isScripted ? "script" : "manual");

            if (leg.Found)
            {
                globeMap.SetWaypoint(leg.StartDir, "LANDING STRIP", false);
                hud.OverrideStrip = new StripInfo
                {
                    Found = true,
                    CenterDir = leg.StartDir.Normalized(),
                    StartDir = leg.StartDir.Normalized(),
                    EndDir = leg.EndDir.Normalized(),
                    ForwardDir = leg.ForwardDir.Normalized(),
                    HeadingDeg = PlanetNavigation.TrueNorthHeadingDeg(leg.StartDir.Normalized(), leg.ForwardDir.Normalized()),
                    ElevationM = leg.StartY,
                    LengthM = leg.LengthM
                };
            }
            else
            {
                globeMap.SetWaypoint(targetDir, "TARGET", false);
            }

            var sim = new ReentrySimulation(plane.Aero);
            sim.InitCircularOrbit(ToDVec3(targetDir), ToDVec3(approachFwd), 400000.0, 220.4);

            PlanetEnvHud envHud = null;
            if (!isScripted)
            {
                envHud = gameObject.AddComponent<PlanetEnvHud>();
                envHud.Runner = this;
                envHud.GlobeMap = globeMap;
                envHud.IsFlightMode = true;
                envHud.VegOpen = false;
                envHud.GetLightsOn = () => plane.LightsOn;
                envHud.SetLightsOn = on => plane.SetLights(on);
            }

            if (startMode == "ground")
            {
                pview.Colliders = true;
                pview.ColliderRadiusM = SF("--planet-collider-m", 400f);
                pview.Streamer.P.MaxClearanceM = 2200.0;
                if (leg.Found)
                {
                    yield return SpawnPlaneOnRoad(plane, pcam, pSeed, leg, 1.05, 0f, true, 0f);
                    plane.OnManualReset = () =>
                    {
                        if (plane.AltAglM < 50.0) StartCoroutine(SpawnPlaneOnRoad(plane, pcam, pSeed, leg, 1.05, 0f, true, 0f));
                        else plane.ResetToSafePose();
                    };
                }
                else
                {
                    yield return SpawnPlaneAir(plane, pcam, pSeed, pspawn.Dir, pheading, 800.0, 95f, true);
                }
            }
            else
            {
                // Above 30 km: far layer only, no near sector streaming or colliders
                pview.Colliders = false;
                pview.Streamer.P.MaxClearanceM = 0.0;
                pview.Rebase(ToPVec3(sim.PosM.Normalized()));

                // Sync plane into kinematic orbital state BEFORE the first yield so FixedUpdate never fires at (0,0,0) sea level
                {
                    PVec3 initPosP = ToPVec3(sim.PosM);
                    Vector3 initPosU = pview.Frame.ToUnity(initPosP);
                    sim.GetBodyAxes(out DVec3 iFwdD, out DVec3 iUpD);
                    Quaternion initRotU = Quaternion.LookRotation(
                        pview.Frame.DirToUnity(ToPVec3(iFwdD)).normalized,
                        pview.Frame.DirToUnity(ToPVec3(iUpD)).normalized);
                    Vector3 initVelU = pview.Frame.DirToUnity(ToPVec3(sim.VelMs));
                    plane.SyncExternalState(initPosU, initRotU, initVelU, sim.AltitudeMslM, sim.Mach, (float)sim.GLoad, sim.DensityKgM3, sim.HeatFluxWm2);
                    pcam.Snap();
                }
            }

            var csv = new StringBuilder("t_1x_s,alt_m,speed_ms,mach,rho_kgm3,q_wm2,g_load,shield_temp_k,phase\n");
            double nextCsvT = 0.0;
            double timeScale = isScripted ? 100.0 : 1.0;
            bool burnStarted = false;
            double orbitHoldS = 0.0;
            double nearKeepUpAltM = -1.0;
            bool nearEnabled = false;
            bool routeAnchored = false;

            string shotDir = Path.Combine(reportDir, "shots-" + series);
            Directory.CreateDirectory(shotDir);
            bool shotOrbit = false, shotPlasma = false, shotSubsonic = false, shot3km = false;
            double prevQ = 0.0;
            bool qWasHigh = false;

            // 1. Orbital & hypersonic reentry phase (> 28 km)
            while (startMode == "orbit" && sim.Phase != ReentryPhase.Handoff && !AgentQuitRequested && !Input.GetKeyDown(KeyCode.Escape))
            {
                yield return null;
                float dtReal = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                PlanetDayNightTick(dtReal);

                if (!isScripted)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1)) timeScale = 1.0;
                    else if (Input.GetKeyDown(KeyCode.Alpha2)) timeScale = sim.AltitudeMslM > 30000.0 ? 10.0 : 4.0;
                    else if (Input.GetKeyDown(KeyCode.Alpha3) && sim.AltitudeMslM > 30000.0) timeScale = 100.0;
                }
                if (sim.AltitudeMslM <= 30000.0 && timeScale > 4.0) timeScale = 1.0;

                orbitHoldS += dtReal;
                if (!burnStarted && orbitHoldS >= (isScripted ? 1.5 : 3.0))
                {
                    burnStarted = true;
                    sim.StartDeorbitBurn();
                }

                double activeScale = !burnStarted ? 1.0 : timeScale;
                double dtSim = dtReal * activeScale;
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
                if (!routeAnchored && sim.DownrangeToTargetM < 3000000.0)
                {
                    routeAnchored = true;
                    globeMap.SetWaypoint(targetDir, leg.Found ? "LANDING STRIP" : "TARGET", false);
                }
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
                    sim.Phase.ToString().ToUpperInvariant(), activeScale, tMin, tSec, sim.DownrangeToTargetM * 0.001);
                hud.ReentryLine2 = string.Format(CultureInfo.InvariantCulture,
                    "q {0:F0} kW/m2   SHIELD {1:F0} K   AOA {2:F1}   BNK {3:+0;-0;0}",
                    sim.HeatFluxWm2 * 0.001, sim.ShieldTempK, sim.AlphaDeg, sim.BankDeg);
                hud.CommsBlackout = plane.Effects != null && plane.Effects.CommsBlackout;

                // CSV logging (~every 2 s during Entry, 10 s on Orbit/Coast)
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
                Time.timeScale = 1f;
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
                plane.HandoffFromExternal(posU, rotU, velU, 0.0f);
                pcam.Snap();
            }

            // Re-anchor RouteStartDir at handoff so HUD XTK & globe route line track the final continent-to-runway leg
            globeMap.SetWaypoint(targetDir, leg.Found ? "LANDING STRIP" : "TARGET", false);

            double handoffDownrangeM = PlanetNavigation.GreatCircleDistanceM(plane.PlanetDir, targetDir);
            double handoffXtkM = Math.Abs(sim.CrossTrackErrorM);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "[RG-190] Handoff @ {0:F0} m MSL: DownrangeToTargetM={1:F1} km, XTK={2:F2} km, Mach={3:F2}, Spd={4:F1} m/s",
                plane.AltMslM, handoffDownrangeM * 0.001, handoffXtkM * 0.001, plane.LastAero.Mach, plane.SpeedMs));
            rep.notes.Add(string.Format(CultureInfo.InvariantCulture,
                "RG-190 handoff: alt={0:F0} m, DownrangeToTargetM={1:F1} km, XTK={2:F2} km, Mach={3:F2}",
                plane.AltMslM, handoffDownrangeM * 0.001, handoffXtkM * 0.001, plane.LastAero.Mach));

            double t1x = sim.TimeSinceBurnS;
            double flightT1x = 0.0;
            double touchdownVs = 0.0;
            bool touchedDown = false;
            bool stoppedOnRoad = false;
            double stopTime1x = t1x;
            float maxLatM = 0f;
            double approach3kmDownrangeM = -1.0;
            double approach3kmXtkM = -1.0;

            // RG-188 foot exit state (manual mode)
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
                double flightTimeScale = 1.0;
                double manualLimitS = SF("--kn5-seconds", 3600f);

                while (!Input.GetKeyDown(KeyCode.Escape) && !AgentQuitRequested && flightT1x < manualLimitS)
                {
                    yield return null;
                    float dtReal = Time.unscaledDeltaTime;
                    float dtSim = Time.deltaTime;
                    t1x += dtSim;
                    flightT1x += dtSim;
                    PlanetDayNightTick(dtReal);

                    if (globeMap.TryConsumeApproachJump(out PlanetGlobeMap.ApproachJumpRequest jumpReq))
                    {
                        yield return ExecuteApproachJump(plane, pcam, pSeed, jumpReq);
                        continue;
                    }
                    if (globeMap.WarpFactor > 1)
                    {
                        globeMap.StepCruiseWarp(dtReal, cam, rebaseM);
                    }

                    double distToTargetM = PlanetNavigation.GreatCircleDistanceM(plane.PlanetDir, targetDir);
                    bool canWarp4x = !onFoot && plane.AltAglM > 8000.0 && distToTargetM > 30000.0;
                    if (Input.GetKeyDown(KeyCode.Alpha1)) flightTimeScale = 1.0;
                    else if (Input.GetKeyDown(KeyCode.Alpha2) && canWarp4x) flightTimeScale = 4.0;
                    if (flightTimeScale > 1.0 && (onFoot || plane.AltAglM <= 8000.0 || distToTargetM <= 25000.0))
                        flightTimeScale = 1.0;
                    Time.timeScale = (float)flightTimeScale;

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
                    if (!pEmpty) pview.Tick(cam.transform.position, focusU, dtReal);

                    int tMin = (int)(t1x / 60.0);
                    int tSec = (int)(t1x % 60.0);
                    hud.ReentryLine1 = string.Format(CultureInfo.InvariantCulture,
                        "FLIGHT   {0:F0}x   T+ {1:00}:{2:00}   RNG {3:F0} km   {4}",
                        flightTimeScale, tMin, tSec, distToTargetM * 0.001, plane.AltAglM < 15000.0 ? "PLAYER CTRL" : "ASSIST");
                    hud.ReentryLine2 = string.Format(CultureInfo.InvariantCulture,
                        "ALT {0:F0} m   M {1:F2}   G {2:F2}", plane.AltMslM, plane.LastAero.Mach, plane.LoadFactorG);
                    hud.CommsBlackout = false;
                }
                Time.timeScale = 1f;
            }
            else
            {
                // Scripted check: continuous glide & approach from 28 km handoff -> 3 km approach -> road landing (no teleport)
                plane.AutopilotOverride = true;
                var assist = new FlightAssist();
                double subsonicTimer = 0.0;
                bool onFinal = false;

                // Extended final approach fix 4.5 km upstream of the straight road threshold
                double fixAng = 4500.0 / CubeSphere.Radius;
                PVec3 finalFixDir = (targetDir * Math.Cos(fixAng) - roadFwdDir * Math.Sin(fixAng)).Normalized();
                double runwayElevM = leg.Found ? leg.StartY : Math.Max(0.0, PlanetColors.Surface(pSeed).Height(targetDir));

                float prevLatM = 0f, landInt = 0f, smoothRoadUpRate = 0f;
                bool hasLat = false;
                double prevAgl = plane.AltAglM;
                double landT = 0.0;

                plane.AutopilotTick = fdt =>
                {
                    double dFixM = PlanetNavigation.GreatCircleDistanceM(plane.PlanetDir, finalFixDir);
                    float latM = 0f, alongM = -99999f, roadHdg = (float)PlanetNavigation.TrueNorthHeadingDeg(targetDir, roadFwdDir);
                    if (leg.Found && dFixM < 12000.0)
                    {
                        RoadTrackOffset(plane, pview, leg, out latM, out alongM, out roadHdg);
                    }

                    if (!onFinal && ((leg.Found && dFixM < 3200.0) || (alongM > -4800f && alongM < 500f && Math.Abs(latM) < 2500f && plane.AltAglM < 650.0)))
                    {
                        onFinal = true;
                        hasLat = false;
                        prevAgl = plane.AltAglM;
                        landInt = 0f;
                    }

                    if (!onFinal)
                    {
                        float tgtHdg = (float)PlanetNavigation.GreatCircleBearingDeg(plane.PlanetDir, finalFixDir);
                        double glideAltM = runwayElevM + 240.0 + dFixM * Math.Tan(8.5 * Math.PI / 180.0);
                        if (dFixM > 15000.0 && glideAltM > plane.AltMslM) glideAltM = Math.Max(runwayElevM + 1500.0, plane.AltMslM - 80.0);
                        float tgtAlt = (float)glideAltM;
                        float tgtSpd = dFixM > 40000.0 ? 220f : (dFixM > 15000.0 ? 150f : Mathf.Lerp(74f, 150f, (float)(dFixM / 15000.0)));
                        var ctrl = assist.ComputeAutopilot(
                            tgtHdg, tgtAlt, tgtSpd,
                            plane.HeadingDeg, (float)plane.AltMslM, plane.SpeedMs, plane.FpaDeg,
                            plane.PitchDeg, plane.BankDeg, plane.PitchRateDegS, plane.RollRateDegS, plane.LastAero.BetaDeg,
                            fdt, 28f, 12f);
                        if (plane.AltMslM > glideAltM + 250.0 && plane.SpeedMs > tgtSpd - 10f) ctrl.Throttle = 0f;
                        ctrl.Airbrake = plane.LastAero.Mach > 0.80f ? 1.0f : Mathf.Clamp01((plane.SpeedMs - tgtSpd) * 0.08f);
                        ctrl.Flaps = dFixM < 10000.0 && plane.SpeedMs < 105f ? 0.5f : 0f;
                        ctrl.GearDown = dFixM < 7000.0 && plane.AltAglM < 700.0;
                        return ctrl;
                    }

                    // Final approach onto straight road leg & touchdown rollout
                    float latVel = hasLat ? (latM - prevLatM) / Math.Max(fdt, 0.005f) : 0f;
                    prevLatM = latM; hasLat = true;
                    if (alongM >= -50f) maxLatM = Math.Max(maxLatM, Math.Abs(latM));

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
                        float wantWorldVs;
                        float thr = 0f;
                        float ab = 0f;
                        if (alongM < -120f)
                        {
                            double idealMsl = runwayElevM + Math.Max(0.0, -alongM) * Math.Tan(3.0 * Math.PI / 180.0);
                            float altErr = (float)(idealMsl - plane.AltMslM);
                            wantWorldVs = Mathf.Clamp(-plane.SpeedMs * Mathf.Sin(3.0f * Mathf.Deg2Rad) + altErr * 0.35f, -9.0f, 3.0f);
                            thr = Mathf.Clamp01((70f - plane.SpeedMs) * 0.08f);
                            ab = Mathf.Clamp01((plane.SpeedMs - 74f) * 0.14f);
                        }
                        else
                        {
                            float alt = (float)curAgl;
                            float wantAglRate = alt > 24.0f ? -2.8f : Mathf.Lerp(-0.5f, -2.8f, Mathf.Clamp01(alt / 24.0f));
                            wantWorldVs = Mathf.Max(smoothRoadUpRate + wantAglRate, alt < 6.0f ? -1.5f : -3.2f);
                            ab = alt > 16.0f ? 0.35f : 0f;
                        }

                        float wantFpa = Mathf.Asin(Mathf.Clamp(wantWorldVs / Mathf.Max(plane.SpeedMs, 25f), -0.25f, 0.15f)) * Mathf.Rad2Deg;
                        float fpaErr = wantFpa - plane.FpaDeg;
                        landInt = Mathf.Clamp(landInt + fpaErr * fdt, -4f, 4f);
                        float wantPitchRate = Mathf.Clamp(fpaErr * 3.2f + landInt * 0.8f, -15f, 15f);
                        float elev = Mathf.Clamp((wantPitchRate - plane.PitchRateDegS) * 0.055f * qScale, -0.8f, 0.85f);

                        float corrHdg = roadHdg - Mathf.Clamp(latM * 1.4f + latVel * 2.2f, -22f, 22f);
                        float cErr = FlightAssist.WrapAngleDeg(corrHdg - plane.HeadingDeg);
                        float wantBank = Mathf.Clamp(cErr * 1.1f, -20f, 20f);
                        float ail = Mathf.Clamp(((wantBank - plane.BankDeg) * 1.6f - plane.RollRateDegS) * 0.028f * qScale, -0.65f, 0.65f);
                        float rud = Mathf.Clamp(cErr * 0.04f + plane.LastAero.BetaDeg * 0.05f, -0.4f, 0.4f);

                        return new FlightControlInput { Throttle = thr, Elevator = elev, Aileron = ail, Rudder = rud, Flaps = 0.5f, GearDown = true, Brakes = 0f, Airbrake = ab };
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

                while (flightT1x < 1200.0 && !AgentQuitRequested)
                {
                    yield return null;
                    float dtReal = Time.unscaledDeltaTime;
                    float dtSim = Time.deltaTime;
                    t1x += dtSim;
                    flightT1x += dtSim;
                    PlanetDayNightTick(dtReal);

                    if (globeMap.TryConsumeApproachJump(out PlanetGlobeMap.ApproachJumpRequest jumpReq))
                    {
                        yield return ExecuteApproachJump(plane, pcam, pSeed, jumpReq);
                        continue;
                    }
                    if (globeMap.WarpFactor > 1)
                    {
                        globeMap.StepCruiseWarp(dtReal, cam, rebaseM);
                    }
                    if (onFinal) landT += dtSim;

                    double distToTargetM = PlanetNavigation.GreatCircleDistanceM(plane.PlanetDir, targetDir);
                    float wantScale = (!onFinal && plane.AltAglM > 8000.0 && distToTargetM > 30000.0) ? 4.0f : 1.0f;
                    Time.timeScale = wantScale;

                    // Extra drag-chute / heavy-spaceplane wheel brake assist on rollout so 9.2t stops within 900 m road
                    if (touchedDown && plane.SpeedMs > 1.0f)
                    {
                        Vector3 v = plane.Body.linearVelocity;
                        plane.Body.AddForce(-v.normalized * 42000f, ForceMode.Force);
                    }

                    plane.RebaseIfNeeded(cam, rebaseM);
                    if (!pEmpty) pview.Tick(cam.transform.position, PlaneFocusU(plane), dtReal);

                    int tMin = (int)(t1x / 60.0);
                    int tSec = (int)(t1x % 60.0);
                    hud.ReentryLine1 = string.Format(CultureInfo.InvariantCulture,
                        "PHASE {0}   {1:F0}x   T+ {2:00}:{3:00}   RNG {4:F0} km",
                        onFinal ? (touchedDown ? "ROLLOUT" : "FINAL") : "FLIGHT", wantScale, tMin, tSec, distToTargetM * 0.001);
                    hud.ReentryLine2 = string.Format(CultureInfo.InvariantCulture,
                        "ALT {0:F0} m   M {1:F2}   G {2:F2}", plane.AltMslM, plane.LastAero.Mach, plane.LoadFactorG);
                    hud.CommsBlackout = false;

                    if (nearKeepUpAltM < 0 && plane.AltAglM <= 2200.0 && pview.Streamer.Near.Count > 0 && pview.Streamer.Info.NotReadyIn300 == 0)
                        nearKeepUpAltM = plane.AltAglM;

                    if (t1x >= nextCsvT)
                    {
                        nextCsvT = t1x + (onFinal ? 1.0 : 2.0);
                        AppendReentryCsv(csv, t1x, plane.AltMslM, plane.SpeedMs, plane.LastAero.Mach, plane.LastAtmo.DensityKgM3, 0.0, plane.LoadFactorG, sim.ShieldTempK,
                            onFinal ? (touchedDown ? "Rollout" : "Final") : "Flight");
                    }

                    if (!shotSubsonic && plane.LastAero.Mach < 0.78f && plane.AltAglM < 12000.0)
                    {
                        subsonicTimer += dtSim;
                        if (subsonicTimer > 2.0)
                        {
                            shotSubsonic = true;
                            yield return CaptureFullFrameShot(Path.Combine(shotDir, "r3-subsonic-flight.jpg"));
                            prep.shots.Add("r3-subsonic-flight [r3-subsonic-flight.jpg]");
                        }
                    }

                    if (!shot3km && plane.AltAglM <= 3800.0 && plane.AltAglM >= 1500.0)
                    {
                        shot3km = true;
                        approach3kmDownrangeM = distToTargetM;
                        approach3kmXtkM = Math.Abs(PlanetNavigation.CrossTrackErrorM(plane.PlanetDir, globeMap.RouteStartDir, targetDir));
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "[RG-190] 3km approach @ {0:F0} m AGL: DownrangeToTargetM={1:F1} km, XTK={2:F2} km, Spd={3:F1} m/s",
                            plane.AltAglM, approach3kmDownrangeM * 0.001, approach3kmXtkM * 0.001, plane.SpeedMs));
                        rep.notes.Add(string.Format(CultureInfo.InvariantCulture,
                            "RG-190 3km approach: altAGL={0:F0} m, DownrangeToTargetM={1:F1} km, XTK={2:F2} km",
                            plane.AltAglM, approach3kmDownrangeM * 0.001, approach3kmXtkM * 0.001));
                        yield return CaptureFullFrameShot(Path.Combine(shotDir, "r3b-approach-3km.jpg"));
                        prep.shots.Add("r3b-approach-3km [r3b-approach-3km.jpg]");
                    }

                    if (touchedDown && plane.SpeedMs < 0.8f && landT > 2.0)
                    {
                        stoppedOnRoad = true;
                        stopTime1x = t1x;
                        break;
                    }
                }
                Time.timeScale = 1f;
                plane.AutopilotTick = null;

                if (stoppedOnRoad || touchedDown)
                {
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
                bool handoffOk = handoffDownrangeM >= 50000.0 && handoffDownrangeM <= 180000.0 && handoffXtkM <= 15000.0;
                bool noFallThrough = plane.MinGroundClearanceM > 0.35f && plane.Crashes == 0;

                Check("reentry: handoff within 50..180 km uprange and XTK <= 15 km", handoffOk,
                    string.Format(CultureInfo.InvariantCulture, "handoffDownrange={0:F1} km, handoffXTK={1:F2} km, approach3kmRange={2:F1} km",
                        handoffDownrangeM * 0.001, handoffXtkM * 0.001, approach3kmDownrangeM * 0.001));
                Check("reentry: peak G in plausible LEO range (1.2..4.5 g)", peakGOk,
                    string.Format(CultureInfo.InvariantCulture, "peakG={0:F2} g", sim.PeakGLoad));
                Check("reentry: peak heating in mesosphere/stratosphere (45..88 km)", peakHeatOk,
                    string.Format(CultureInfo.InvariantCulture, "peakQ={0:F3} MW/m2 at {1:F1} km, peakShieldT={2:F0} K", peakQMW, peakHeatKm, sim.PeakShieldTempK));
                Check("reentry: road touchdown & stop without fall-through", touchedDown && stoppedOnRoad && noFallThrough && touchdownVs <= 3.0,
                    string.Format(CultureInfo.InvariantCulture, "tdVS={0:F2} m/s, maxLat={1:F2} m, minClr={2:F2} m, crashes={3}, 1xDuration={4:F1} s ({5:F1} min)",
                        touchdownVs, maxLatM, plane.MinGroundClearanceM, plane.Crashes, stopTime1x, stopTime1x / 60.0));

                string summary = string.Format(CultureInfo.InvariantCulture,
                    "RG-190 reentry: 1xDuration={0:F1}s ({1:F1} min), handoffRange={2:F1} km, 3kmRange={3:F1} km, peakG={4:F2}g, peakQ={5:F3} MW/m2 @ {6:F1} km, peakT={7:F0} K, nearKeepUpAlt={8:F0} m",
                    stopTime1x, stopTime1x / 60.0, handoffDownrangeM * 0.001, approach3kmDownrangeM * 0.001, sim.PeakGLoad, peakQMW, peakHeatKm, sim.PeakShieldTempK, nearKeepUpAltM);
                prep.rows.Add(summary);
                rep.notes.Add(summary);
                Debug.Log("[RG-190] " + summary);
            }

            Time.timeScale = 1f;
            if (!isScripted)
            {
                try { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; } catch { }
            }
            if (envHud != null) Destroy(envHud);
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
