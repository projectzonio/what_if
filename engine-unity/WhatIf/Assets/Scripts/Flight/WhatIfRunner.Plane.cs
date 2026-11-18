using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NightRacer.Flight;
using NightRacer.Game;
using NightRacer.PlanetViewer;
using NightRacer.StreamingRuntime;
using UnityEngine;
using WhatIf.Planet;
using WhatIf.Planet.Anchors;
using PVec3 = WhatIf.Planet.Vec3;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Kn5Test
{
    // RG-195: What If demo 10 — aeroplane over the planet (--stream-run fly-plane).
    //   --plane-start air|road (default air)   --plane-alt-m <m> (default 800 AGL)   --plane-speed <m/s> (default 150)
    //   --plane-script trim|cruise|low|takeoff|land|shots (empty = interactive flight)
    public sealed partial class Kn5TestRunner
    {
        struct StraightRoadLeg
        {
            public bool Found;
            public PVec3 StartDir, EndDir, ForwardDir;
            public double StartY, EndY, LengthM, MaxTurnDeg;
            public string Source;
            public List<PVec3> LineDirs;
        }

        IEnumerator PlanetPlaneRun()
        {
            string startMode = Arg("--plane-start", "air").ToLowerInvariant();
            double startAltM = double.Parse(Arg("--plane-alt-m", "800"), CultureInfo.InvariantCulture);
            float startSpeed = float.Parse(Arg("--plane-speed", "150"), CultureInfo.InvariantCulture);
            string script = Arg("--plane-script", "").ToLowerInvariant();
            bool isScripted = !string.IsNullOrEmpty(script);

            // Update resolution string after GraphicsLab preset was applied
            prep.resolution = Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode;

            ulong pSeed = ulong.Parse(Arg("--planet-seed", "1"), CultureInfo.InvariantCulture);
            double rebaseM = SF("--planet-rebase-m", 1000f);

            var planeGo = new GameObject("NightRacerPlane");
            var plane = planeGo.AddComponent<PlaneController>();
            plane.Init(pview, pSeed, !isScripted, 0.55f, startMode == "road", 0f);

            var pcam = cam.gameObject.AddComponent<PlaneCamera>();
            pcam.ManualOrbitEnabled = !isScripted;
            pcam.Attach(cam, plane, AdaptCamera, PlaneController.PlaneLayer);
            plane.PlaneCam = pcam;

            var hud = gameObject.AddComponent<PlaneHud>();
            hud.Plane = plane;
            hud.ShowControlsHint = !isScripted;
            hud.StreamInfo = "seed " + pSeed + "  " + (isScripted ? "script:" + script : "manual");

            if (isScripted)
            {
                if (script == "trim") yield return PlaneScriptTrim(plane, pcam, pSeed, rebaseM);
                else if (script == "cruise") yield return PlaneScriptCruise(plane, pcam, pSeed, rebaseM);
                else if (script == "low") yield return PlaneScriptLow(plane, pcam, pSeed, rebaseM);
                else if (script == "takeoff") yield return PlaneScriptTakeoff(plane, pcam, pSeed, rebaseM);
                else if (script == "land") yield return PlaneScriptLand(plane, pcam, pSeed, rebaseM);
                else if (script == "shots") yield return PlaneScriptShots(plane, pcam, pSeed, rebaseM);
                else { Refuse("--plane-script must be trim|cruise|low|takeoff|land|shots"); }
            }
            else
            {
                yield return PlaneManualFlight(plane, pcam, pSeed, startMode, startAltM, startSpeed, rebaseM, hud);
            }

            Destroy(hud);
            Destroy(pcam);
            Destroy(planeGo);
        }

        // ---------------------------------------------------------------------------------------------------------------- spawn helpers
        IEnumerator SpawnPlaneAir(PlaneController plane, PlaneCamera pcam, ulong seed, PVec3 dir, PVec3 heading, double aglM, float speedMs, bool settleLocal)
        {
            PVec3 d = dir.Normalized();
            PVec3 h = (heading - d * PVec3.Dot(heading, d)).Normalized();
            pview.Rebase(d);
            double gh = PlanetColors.Surface(seed).Height(d);
            double msl = Math.Max(gh, 0.0) + aglM;
            Vector3 pos = pview.Frame.ToUnity(d * (CubeSphere.Radius + msl));
            Vector3 fwdU = pview.Frame.DirToUnity(h);
            fwdU.y = 0f;
            if (fwdU.sqrMagnitude < 1e-4f) fwdU = Vector3.forward;
            fwdU.Normalize();
            Quaternion rot = Quaternion.LookRotation(fwdU, Vector3.up);

            plane.Place(pos, rot, fwdU * speedMs, false, 0.55f, true);
            plane.SetSafeAirPose(d, h, Math.Max(350.0, aglM), speedMs);
            pcam.Snap();
            AdaptCamera(msl);

            if (settleLocal && !pEmpty)
            {
                plane.Place(pos, rot, Vector3.zero, false, 0.55f, true);
                plane.Body.isKinematic = true;
                pcam.Snap();
                double st = -1;
                yield return PlanetSettle(() => plane.transform.position, aglM < 400 ? 300 : 120, 120, 12, v => st = v);
                prep.settleS = st;
                plane.Place(pos, rot, fwdU * speedMs, false, 0.55f, true);
                pcam.Snap();
            }
        }

        IEnumerator SpawnPlaneOnRoad(PlaneController plane, PlaneCamera pcam, ulong seed, StraightRoadLeg leg, double aboveRoadM, float speedMs, bool gearDown, float flaps)
        {
            PVec3 d = leg.StartDir.Normalized();
            PVec3 h = (leg.ForwardDir - d * PVec3.Dot(leg.ForwardDir, d)).Normalized();
            pview.Rebase(d);
            Vector3 prePos = pview.Frame.ToUnity(d * (CubeSphere.Radius + leg.StartY + 12.0));
            Vector3 fwdU = pview.Frame.DirToUnity(h);
            fwdU.y = 0f;
            if (fwdU.sqrMagnitude < 1e-4f) fwdU = Vector3.forward;
            fwdU.Normalize();
            Quaternion rot = Quaternion.LookRotation(fwdU, Vector3.up);

            plane.Place(prePos, rot, Vector3.zero, gearDown, 0f, true);
            plane.Body.isKinematic = true;
            pcam.Snap();
            AdaptCamera(leg.StartY + aboveRoadM);

            double st = -1;
            yield return PlanetSettle(() => Vector3.zero, 220, 240, 20, v => st = v);
            prep.settleS = st;
            Check("plane: spawn road area settled + colliders ready", st >= 0, st >= 0 ? F1(st) + " s" : "timeout 240 s");

            int mask = ~(1 << PlaneController.PlaneLayer);
            RaycastHit hit;
            float roadY = (float)leg.StartY;
            bool hitRoad = false;
            if (UPhysics.Raycast(new Vector3(0f, (float)leg.StartY + 200f, 0f), Vector3.down, out hit, 600f, mask, QueryTriggerInteraction.Ignore))
            {
                roadY = hit.point.y;
                hitRoad = hit.collider != null && (hit.collider.name == "road" || hit.collider.name == "sector");
            }
            rep.notes.Add("RG-195 road spawn raycast hit=" + (hitRoad ? hit.collider.name : "none") + " roadY=" + F2(roadY));

            Vector3 spawnPos = new Vector3(0f, roadY + (float)aboveRoadM, 0f);
            plane.Place(spawnPos, rot, fwdU * speedMs, gearDown, flaps > 0.5f ? 0f : 0f, true);
            plane.RawInput = new FlightControlInput { GearDown = gearDown, Flaps = flaps };
            plane.SetSafeAirPose(d, h, 350.0, 140f);
            pcam.Snap();
        }

        // Finds the longest straight ground road leg (>= 900 m, heading change < 3 deg) within 5 km of centerDir
        // using PlanetRoad.AllMaps() (WorldGenMap from PlanetRoadMap.cs) and Anchors corridors.
        IEnumerator FindStraightRoadLeg(PVec3 centerDir, double maxDistM, double minLenM, double maxTurnDeg, Action<StraightRoadLeg> done)
        {
            pview.Rebase(centerDir.Normalized());
            double st = -1;
            yield return PlanetSettle(() => Vector3.zero, 200, 120, 8, v => st = v);

            var best = new StraightRoadLeg();
            var fallback = new StraightRoadLeg();

            void EvaluatePolyline(IList<double> xs, IList<double> zs, Func<int, double> getY, Chart ch, string srcName)
            {
                int n = xs.Count;
                if (n < 4) return;
                var dirs = new PVec3[n];
                var segLen = new double[n - 1];
                var segVx = new double[n - 1];
                var segVz = new double[n - 1];
                for (int i = 0; i < n; i++) dirs[i] = ch.ToDir(xs[i], zs[i]).Normalized();
                for (int i = 0; i < n - 1; i++)
                {
                    double dx = xs[i + 1] - xs[i], dz = zs[i + 1] - zs[i];
                    double l = Math.Sqrt(dx * dx + dz * dz);
                    segLen[i] = l;
                    if (l > 1e-3) { segVx[i] = dx / l; segVz[i] = dz / l; }
                }

                for (int i = 0; i < n - 1; i++)
                {
                    if (segLen[i] < 0.5) continue;
                    double distFromSpawn = PVec3.Angle(dirs[i], centerDir) * CubeSphere.Radius;
                    if (distFromSpawn > maxDistM) continue;

                    double baseX = segVx[i], baseZ = segVz[i];
                    double len = segLen[i], maxTurn = 0.0;
                    int endJ = i + 1;

                    for (int j = i + 1; j < n - 1; j++)
                    {
                        if (segLen[j] < 0.5) break;
                        double dot = Math.Max(-1.0, Math.Min(1.0, baseX * segVx[j] + baseZ * segVz[j]));
                        double ang = Math.Acos(dot) * 180.0 / Math.PI;
                        if (ang > maxTurnDeg) break;
                        if (ang > maxTurn) maxTurn = ang;
                        len += segLen[j];
                        endJ = j + 1;
                    }

                    void Capture(ref StraightRoadLeg dst)
                    {
                        var line = new List<PVec3>(endJ - i + 1);
                        for (int k = i; k <= endJ; k++) line.Add(dirs[k]);
                        PVec3 f = (dirs[i + 1] - dirs[i]);
                        f = (f - dirs[i] * PVec3.Dot(f, dirs[i])).Normalized();
                        dst = new StraightRoadLeg
                        {
                            Found = true,
                            StartDir = dirs[i],
                            EndDir = dirs[endJ],
                            ForwardDir = f,
                            StartY = getY(i),
                            EndY = getY(endJ),
                            LengthM = len,
                            MaxTurnDeg = maxTurn,
                            Source = srcName,
                            LineDirs = line
                        };
                    }

                    if (len >= minLenM && (!best.Found || len > best.LengthM)) Capture(ref best);
                    if (!fallback.Found || len > fallback.LengthM) Capture(ref fallback);
                }
            }

            // 1. Check loaded WorldGenMaps via PlanetRoad.AllMaps() (PlanetRoadMap)
            foreach (var src in PlanetRoad.AllMaps())
            {
                if (src.Map == null || src.Map.Graph == null) continue;
                foreach (var e in src.Map.Graph.Edges)
                {
                    if (e.Span != "ground" || e.Pts == null || e.Pts.Length < 4) continue;
                    var xs = new double[e.Pts.Length];
                    var zs = new double[e.Pts.Length];
                    for (int k = 0; k < e.Pts.Length; k++) { xs[k] = e.Pts[k].X; zs[k] = e.Pts[k].Z; }
                    EvaluatePolyline(xs, zs, idx => e.H[idx], src.Ch, src.Name + " edge " + e.Id);
                }
            }

            // 2. Also scan routed corridors within 5 km via Anchors (covers corridors outside initial 600 m sector radius)
            var reg = CubeSphere.RegionOf(centerDir.Normalized(), SectorId.RegionLevel);
            foreach (var link in pview.Anchors.LinksNear(reg))
            {
                var rl = pview.Anchors.Route(link);
                if (rl == null || rl.C.X.Length < 10) continue;
                EvaluatePolyline(rl.C.X, rl.C.Z, idx => { int sk = rl.SegOf(Math.Min(idx, rl.C.X.Length - 2)); var seg = rl.Seg(sk); return seg.Y[idx - seg.I0]; }, rl.C.Chart, "corridor " + rl.C.Link.Key);
            }

            StraightRoadLeg picked = best.Found ? best : fallback;
            if (!picked.Found)
            {
                rep.notes.Add("RG-195 FindStraightRoadLeg: no road leg found within " + F1(maxDistM) + " m");
            }
            else
            {
                rep.notes.Add("RG-195 straight road leg: " + picked.Source + ", len " + F1(picked.LengthM) + " m, maxTurn " + F2(picked.MaxTurnDeg) + " deg");
            }
            done(picked);
        }

        static float ComputeHeadingDeg(Vector3 fwdU)
        {
            float h = Mathf.Atan2(fwdU.x, fwdU.z) * Mathf.Rad2Deg;
            return (h % 360f + 360f) % 360f;
        }

        // Cross-track lateral error (m, + = right of leg) and forward progress (m) relative to leg polyline
        static void RoadTrackOffset(PlaneController plane, PlanetView pv, in StraightRoadLeg leg, out float lateralM, out float alongM, out float targetHeadingDeg)
        {
            Vector3 p0 = pv.Frame.ToUnity(leg.StartDir * (CubeSphere.Radius + leg.StartY));
            Vector3 fwd = pv.Frame.DirToUnity(leg.ForwardDir); fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            Vector3 rel = plane.Body.position - p0; rel.y = 0f;
            alongM = Vector3.Dot(rel, fwd);
            lateralM = Vector3.Dot(rel, right);
            targetHeadingDeg = ComputeHeadingDeg(fwd);

            if (leg.LineDirs != null && leg.LineDirs.Count >= 2)
            {
                float bestD2 = float.MaxValue;
                for (int k = 0; k < leg.LineDirs.Count - 1; k++)
                {
                    Vector3 a = pv.Frame.ToUnity(leg.LineDirs[k] * (CubeSphere.Radius + leg.StartY));
                    Vector3 b = pv.Frame.ToUnity(leg.LineDirs[k + 1] * (CubeSphere.Radius + leg.StartY));
                    a.y = 0f; b.y = 0f;
                    Vector3 ab = b - a;
                    float l2 = ab.sqrMagnitude;
                    if (l2 < 1e-3f) continue;
                    Vector3 posXZ = new Vector3(plane.Body.position.x, 0f, plane.Body.position.z);
                    float t = Mathf.Clamp01(Vector3.Dot(posXZ - a, ab) / l2);
                    Vector3 proj = a + ab * t;
                    float d2 = (posXZ - proj).sqrMagnitude;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        Vector3 segF = ab.normalized;
                        Vector3 segR = Vector3.Cross(Vector3.up, segF).normalized;
                        lateralM = Vector3.Dot(posXZ - proj, segR);
                        targetHeadingDeg = ComputeHeadingDeg(segF);
                    }
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- interactive flight
        IEnumerator PlaneManualFlight(PlaneController plane, PlaneCamera pcam, ulong seed, string startMode, double startAltM, float startSpeed, double rebaseM, PlaneHud hud)
        {
            QualitySettings.vSyncCount = 1;
            FrameCap.ApplyForDrive(gameObject, "kn5-planet-plane-manual");
            try { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; } catch { }

            StraightRoadLeg roadLeg = default;
            if (startMode == "road")
            {
                yield return FindStraightRoadLeg(pspawn.Dir, 5000.0, 900.0, 3.0, l => roadLeg = l);
                if (roadLeg.Found)
                {
                    yield return SpawnPlaneOnRoad(plane, pcam, seed, roadLeg, 1.05, 0f, true, 0f);
                    plane.OnManualReset = () =>
                    {
                        if (plane.AltAglM < 50.0) StartCoroutine(SpawnPlaneOnRoad(plane, pcam, seed, roadLeg, 1.05, 0f, true, 0f));
                        else plane.ResetToSafePose();
                    };
                }
                else
                {
                    yield return SpawnPlaneAir(plane, pcam, seed, pspawn.Dir, pheading, startAltM, startSpeed, true);
                }
            }
            else
            {
                yield return SpawnPlaneAir(plane, pcam, seed, pspawn.Dir, pheading, startAltM, startSpeed, true);
            }

            double limit = SF("--kn5-seconds", 1800f);
            double t = 0, travelled = 0;
            Vector3 lastPos = plane.Body.position;
            Check("plane: manual flight started", true, "start=" + startMode + ", assist=" + plane.AssistEnabled + ", Esc exits");

            while (!UnityEngine.Input.GetKeyDown(KeyCode.Escape) && !AgentQuitRequested && t < limit)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                t += dt;
                plane.RebaseIfNeeded(cam, rebaseM);
                Vector3 cp = plane.Body.position;
                travelled += (cp - lastPos).magnitude;
                lastPos = cp;
                if (!pEmpty) pview.Tick(cam.transform.position, cp, dt);
                hud.StreamInfo = pview.Streamer.Info.CameraRegion + "  sec " + pview.SectorObjects + "  reb " + pview.Rebases;
            }

            try { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; } catch { }
            prep.distanceM = travelled;
            prep.maxRebaseJumpM = plane.MaxRebaseJumpM;
            rep.notes.Add("RG-195 manual flight: dist " + F1(travelled) + " m, crashes " + plane.Crashes + ", rebases " + pview.Rebases);
        }

        // ---------------------------------------------------------------------------------------------------------------- script: trim
        IEnumerator PlaneScriptTrim(PlaneController plane, PlaneCamera pcam, ulong seed, double rebaseM)
        {
            yield return SpawnPlaneAir(plane, pcam, seed, pspawn.Dir, pheading, 1500.0, 180f, false);
            plane.AutopilotOverride = true;
            plane.AssistEnabled = true;

            // Trim throttle for 180 m/s cruise at 1500 m
            var rawHandsOff = new FlightControlInput { Throttle = 0.44f, GearDown = false };
            double startMsl = plane.AltMslM;
            double t = 0, settleT = 2.0, dur = double.Parse(Arg("--plane-trim-s", "60"), CultureInfo.InvariantCulture);
            double maxAltDrift = 0, maxBank = 0;
            double pitchSq1 = 0, rollSq1 = 0, pitchSq2 = 0, rollSq2 = 0;
            int n1 = 0, n2 = 0;
            double prevDist = 0;
            PVec3 lastPlanet = pview.Frame.FromUnity(plane.Body.position);

            plane.AutopilotTick = fdt =>
            {
                rawHandsOff.Throttle = Mathf.Clamp01(0.44f + (180f - plane.SpeedMs) * 0.04f);
                return plane.Assist.ApplyAssist(
                    rawHandsOff, plane.SpeedMs, plane.FpaDeg, plane.PitchDeg, plane.BankDeg,
                    plane.PitchRateDegS, plane.RollRateDegS, plane.LastAero.BetaDeg, true, fdt);
            };

            while (t < settleT + dur && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                t += dt;
                plane.RebaseIfNeeded(cam, rebaseM);
                PVec3 curP = pview.Frame.FromUnity(plane.Body.position);
                prevDist += (curP - lastPlanet).Length;
                lastPlanet = curP;
                if (!pEmpty) pview.Tick(cam.transform.position, plane.Body.position, dt);

                if (t > settleT)
                {
                    double e = t - settleT;
                    double drift = Math.Abs(plane.AltMslM - startMsl);
                    maxAltDrift = Math.Max(maxAltDrift, drift);
                    maxBank = Math.Max(maxBank, Math.Abs(plane.BankDeg));
                    if (e <= dur * 0.5) { pitchSq1 += plane.PitchDeg * plane.PitchDeg; rollSq1 += plane.BankDeg * plane.BankDeg; n1++; }
                    else { pitchSq2 += plane.PitchDeg * plane.PitchDeg; rollSq2 += plane.BankDeg * plane.BankDeg; n2++; }
                }
            }

            double pitchRms = Math.Sqrt((pitchSq1 + pitchSq2) / Math.Max(1, n1 + n2));
            double rollRms = Math.Sqrt((rollSq1 + rollSq2) / Math.Max(1, n1 + n2));
            double rms1 = Math.Sqrt((pitchSq1 + rollSq1) / Math.Max(1, n1));
            double rms2 = Math.Sqrt((pitchSq2 + rollSq2) / Math.Max(1, n2));
            bool nonDivergent = rms2 <= Math.Max(rms1 * 1.25, 0.25);

            Check("trim: altitude drift <= +-50 m (assist on, 60 s)", maxAltDrift <= 50.0, "max drift " + F2(maxAltDrift) + " m (start MSL " + F1(startMsl) + " m)");
            Check("trim: bank <= 5 deg (assist on, 60 s)", maxBank <= 5.0, "max bank " + F2(maxBank) + " deg, roll RMS " + F3(rollRms) + " deg");
            Check("trim: no divergent oscillation", nonDivergent, "pitch RMS " + F3(pitchRms) + " deg, roll RMS " + F3(rollRms) + " deg, half1->half2 " + F3(rms1) + "->" + F3(rms2) + " deg");

            // 20 s with assist OFF + doublet probe
            plane.AssistEnabled = false;
            double tOff = 0, peakRate = 0, tailSq = 0;
            double maxBankOff = 0;
            int nTail = 0;
            plane.AutopilotTick = fdt =>
            {
                float doublet = tOff < 0.4 ? 0.25f : (tOff < 0.8 ? -0.25f : 0f);
                return new FlightControlInput
                {
                    Throttle = Mathf.Clamp01(0.44f + (180f - plane.SpeedMs) * 0.04f),
                    Elevator = doublet,
                    Aileron = doublet * 0.8f
                };
            };

            while (tOff < 20.0 && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                tOff += dt;
                plane.RebaseIfNeeded(cam, rebaseM);
                PVec3 curP = pview.Frame.FromUnity(plane.Body.position);
                prevDist += (curP - lastPlanet).Length;
                lastPlanet = curP;
                if (!pEmpty) pview.Tick(cam.transform.position, plane.Body.position, dt);

                float rateMag = Mathf.Sqrt(plane.PitchRateDegS * plane.PitchRateDegS + plane.RollRateDegS * plane.RollRateDegS);
                if (tOff >= 0.8 && tOff <= 3.0) peakRate = Math.Max(peakRate, rateMag);
                if (tOff >= 14.0) { tailSq += rateMag * rateMag; nTail++; }
                maxBankOff = Math.Max(maxBankOff, Math.Abs(plane.BankDeg));
            }
            plane.AutopilotTick = null;
            double tailRms = Math.Sqrt(tailSq / Math.Max(1, nTail));
            bool controllable = peakRate > 1.0 && tailRms < peakRate * 0.45 && maxBankOff < 45.0 && plane.Crashes == 0;
            Check("trim: assist-off 20 s doublet decays & controllable", controllable,
                "peak rate " + F2(peakRate) + " deg/s -> tail RMS " + F2(tailRms) + " deg/s, max bank " + F1(maxBankOff) + " deg, crashes " + plane.Crashes);

            prep.distanceM = prevDist;
            prep.maxRebaseJumpM = plane.MaxRebaseJumpM;
        }

        // ---------------------------------------------------------------------------------------------------------------- script: cruise
        IEnumerator PlaneScriptCruise(PlaneController plane, PlaneCamera pcam, ulong seed, double rebaseM)
        {
            double cruiseAlt = Arg("--plane-alt-m") != null ? double.Parse(Arg("--plane-alt-m"), CultureInfo.InvariantCulture) : 2000.0;
            float cruiseSpeed = Arg("--plane-speed") != null ? float.Parse(Arg("--plane-speed"), CultureInfo.InvariantCulture) : 200f;
            bool magentaMode = Arg("--planet-magenta", "0") == "1";

            // Spawn directly at cruise altitude (MSL) and heading
            pview.Rebase(pspawn.Dir.Normalized());
            PVec3 d0 = pspawn.Dir.Normalized();
            PVec3 h0 = pheading.Normalized();
            Vector3 fwdU0 = pview.Frame.DirToUnity(h0); fwdU0.y = 0f; fwdU0.Normalize();
            float targetHdg = ComputeHeadingDeg(fwdU0);
            Vector3 pos0 = pview.Frame.ToUnity(d0 * (CubeSphere.Radius + cruiseAlt));
            plane.Place(pos0, Quaternion.LookRotation(fwdU0, Vector3.up), fwdU0 * cruiseSpeed, false, 0.55f, true);
            plane.SetSafeAirPose(d0, h0, cruiseAlt, cruiseSpeed);
            pcam.Snap();
            AdaptCamera(cruiseAlt);
            plane.AutopilotOverride = true;

            string shotDir = Path.Combine(reportDir, "shots-" + series);
            if (magentaMode)
            {
                Directory.CreateDirectory(shotDir);
                shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
                shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
                cam.aspect = 16f / 9f;
            }

            double warm = SF("--warmup", 5f), dur = SF("--duration", 300f);
            var frameMs = new List<double>(35000);
            var csv = new System.Text.StringBuilder("t_s,frame_ms,update_ms,sync_ms,draws,tris,sectors,far,queue,rebases,private_mib\n");
            double t = 0, dist = 0, peakPriv = 0, nextMem = 0, nextShot = 30.0;
            int drawsMax = 0, drawsSum = 0, recorded = 0, maxQueue = 0, maxNotReady600 = 0;
            int magentaShots = 0, magentaBad = 0; long magentaTotalPx = 0;
            long trisMax = 0;
            bool skipNextFrame = false;
            PVec3 lastPlanet = pview.Frame.FromUnity(plane.Body.position);
            PVec3 greatNormal = PVec3.Cross(d0, h0).Normalized();

            plane.AutopilotTick = fdt =>
            {
                PVec3 curDir = pview.Frame.FromUnity(plane.Body.position).Normalized();
                PVec3 tang = PVec3.Cross(greatNormal, curDir).Normalized();
                Vector3 tu = pview.Frame.DirToUnity(tang); tu.y = 0f;
                if (tu.sqrMagnitude > 1e-4f) targetHdg = ComputeHeadingDeg(tu.normalized);

                return plane.Assist.ComputeAutopilot(
                    targetHdg, (float)cruiseAlt, cruiseSpeed,
                    plane.HeadingDeg, (float)plane.AltMslM, plane.SpeedMs, plane.FpaDeg,
                    plane.PitchDeg, plane.BankDeg, plane.PitchRateDegS, plane.RollRateDegS, plane.LastAero.BetaDeg,
                    fdt, 20f, 12f);
            };

            while (t < warm + dur && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                t += dt;
                if (t > warm && !skipNextFrame) SpikeCheck(t - warm, dt);

                plane.RebaseIfNeeded(cam, rebaseM);
                Vector3 cp = plane.Body.position;
                PVec3 curP = pview.Frame.FromUnity(cp);
                dist += (curP - lastPlanet).Length;
                lastPlanet = curP;

                if (!pEmpty) pview.Tick(cam.transform.position, cp, dt);

                if (t > warm)
                {
                    double et = t - warm;
                    if (skipNextFrame) { skipNextFrame = false; continue; }
                    recorded++;
                    frameMs.Add(dt * 1000.0);
                    int dr = pview.Draws; long tr = pview.Triangles;
                    drawsMax = Math.Max(drawsMax, dr); drawsSum += dr; trisMax = Math.Max(trisMax, tr);
                    maxQueue = Math.Max(maxQueue, pview.Streamer.Info.Queue);
                    maxNotReady600 = Math.Max(maxNotReady600, pview.Streamer.Info.NotReadyIn600);

                    if (pview.UpdateCost.Count > 0 && recorded % 3 == 0)
                    {
                        csv.Append(F3(et)).Append(',').Append(F3(dt * 1000.0)).Append(',')
                           .Append(F3(pview.UpdateCost.Ms[pview.UpdateCost.Count - 1])).Append(',')
                           .Append(F3(pview.SyncCost.Ms[pview.SyncCost.Count - 1])).Append(',')
                           .Append(dr).Append(',').Append(tr).Append(',')
                           .Append(pview.SectorObjects).Append(',').Append(pview.FarObjects).Append(',')
                           .Append(pview.Streamer.Info.Queue).Append(',').Append(pview.Rebases).Append(',')
                           .Append(F1((double)Mem().PrivateUsage / MiB)).Append('\n');
                    }
                    if (t > nextMem) { nextMem = t + 1; peakPriv = Math.Max(peakPriv, (double)Mem().PrivateUsage / MiB); }

                    if (magentaMode && et >= nextShot)
                    {
                        nextShot += 30.0;
                        Color32[] mp = null;
                        yield return RenderShot(c => mp = c);
                        skipNextFrame = true;
                        double sea = pview.CamPlanet.Length - CubeSphere.Radius;
                        int pxHoles = CountMagenta(mp, sea, 0);
                        magentaShots++;
                        magentaTotalPx += pxHoles;
                        if (pxHoles > 0)
                        {
                            magentaBad++;
                            string fn = "cruise-hole-" + magentaShots + ".jpg";
                            shotW = 960; shotH = 540;
                            SaveShot(Path.Combine(shotDir, fn), mp);
                        }
                        prep.rows.Add("cruise magenta shot " + magentaShots + " at " + F1(et) + " s: " + pxHoles + " magenta px");
                    }
                }
            }
            plane.AutopilotTick = null;

            if (magentaMode)
            {
                Destroy(shotRt); Destroy(shotTex);
                Check("cruise: 0 magenta holes across 30 s shots", magentaBad == 0, magentaShots + " shots, total magenta px " + magentaTotalPx);
            }

            prep.distanceM = dist;
            prep.maxRebaseJumpM = plane.MaxRebaseJumpM;
            FillFrameStats(frameMs, drawsMax, drawsSum, trisMax, peakPriv, recorded);
            SpikeSummary();
            try { File.WriteAllText(Path.Combine(reportDir, "planet-" + series + "-frames.csv"), csv.ToString()); } catch (Exception e) { rep.notes.Add("frame csv: " + e.Message); }

            Check("cruise: distance >= 55 km", dist >= 55000.0, F1(dist / 1000.0) + " km, " + pview.Rebases + " rebases, pending sectors max (Queue=" + maxQueue + ", Streamer.MaxQueue=" + pview.Streamer.MaxQueue + ", NotReady600 max=" + maxNotReady600 + ")");
            if (!magentaMode && prep.preset.Contains("max"))
            {
                Check("cruise: planet-max P95 <= 16.7 ms", prep.frameP95 <= 16.7, "P95 " + F2(prep.frameP95) + " ms (P50 " + F2(prep.frameP50) + " / P99 " + F2(prep.frameP99) + ")");
            }
            prep.rows.Add("cruise near-sector backlog: Streamer.MaxQueue=" + pview.Streamer.MaxQueue + ", Info.Queue max=" + maxQueue + ", NotReadyIn600 max=" + maxNotReady600 + " (MaxClearanceM=" + pview.Streamer.P.MaxClearanceM + " m)");
        }

        // ---------------------------------------------------------------------------------------------------------------- script: low terrain following + 200 m/s AGL sweep
        IEnumerator PlaneScriptLow(PlaneController plane, PlaneCamera pcam, ulong seed, double rebaseM)
        {
            double targetAgl = 150.0;
            float targetSpeed = 150f;
            yield return SpawnPlaneAir(plane, pcam, seed, pspawn.Dir, pheading, targetAgl, targetSpeed, true);
            plane.AutopilotOverride = true;

            string shotDir = Path.Combine(reportDir, "shots-" + series);
            Directory.CreateDirectory(shotDir);
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            cam.aspect = 16f / 9f;

            double warm = SF("--warmup", 5f), dur = SF("--duration", 120f);
            var frameMs = new List<double>(16000);
            var csv = new System.Text.StringBuilder("t_s,frame_ms,agl_m,msl_m,draws,tris,sectors,not_ready_300,not_ready_600,queue,rebases\n");
            double t = 0, dist = 0, peakPriv = 0, nextMem = 0, nextHoleCheck = 20.0;
            int drawsMax = 0, drawsSum = 0, recorded = 0;
            int holeChecks = 0, holeBad = 0, maxNotReady300 = 0, maxNotReady600 = 0, notReady300Frames = 0, maxQueue = 0;
            double minReadyRadius = 9999.0;
            long trisMax = 0, holeTotalPx = 0;
            bool skipNextFrame = false;
            PVec3 lastPlanet = pview.Frame.FromUnity(plane.Body.position);
            PVec3 d0 = pspawn.Dir.Normalized(), h0 = pheading.Normalized();
            PVec3 greatNormal = PVec3.Cross(d0, h0).Normalized();
            var surf = PlanetColors.Surface(seed);

            float ComputeLookaheadGround(PVec3 dir, PVec3 fwdDir)
            {
                double maxG = surf.Height(dir);
                for (double s = 200; s <= 1200; s += 250)
                {
                    PVec3 p = (dir * CubeSphere.Radius + fwdDir * s).Normalized();
                    double hg = surf.Height(p);
                    if (hg > maxG) maxG = hg;
                }
                return (float)Math.Max(maxG, 0.0);
            }

            double activeAgl = targetAgl;
            float activeSpeed = targetSpeed;
            plane.AutopilotTick = fdt =>
            {
                PVec3 curDir = pview.Frame.FromUnity(plane.Body.position).Normalized();
                PVec3 tang = PVec3.Cross(greatNormal, curDir).Normalized();
                Vector3 tu = pview.Frame.DirToUnity(tang); tu.y = 0f;
                float targetHdg = tu.sqrMagnitude > 1e-4f ? ComputeHeadingDeg(tu.normalized) : plane.HeadingDeg;
                float cmdMsl = ComputeLookaheadGround(curDir, tang) + (float)activeAgl;

                return plane.Assist.ComputeAutopilot(
                    targetHdg, cmdMsl, activeSpeed,
                    plane.HeadingDeg, (float)plane.AltMslM, plane.SpeedMs, plane.FpaDeg,
                    plane.PitchDeg, plane.BankDeg, plane.PitchRateDegS, plane.RollRateDegS, plane.LastAero.BetaDeg,
                    fdt, 22f, 18f);
            };

            while (t < warm + dur && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                t += dt;
                plane.RebaseIfNeeded(cam, rebaseM);
                Vector3 cp = plane.Body.position;
                PVec3 curP = pview.Frame.FromUnity(cp);
                dist += (curP - lastPlanet).Length;
                lastPlanet = curP;

                if (!pEmpty) pview.Tick(cam.transform.position, cp, dt);

                if (t > warm)
                {
                    double et = t - warm;
                    if (skipNextFrame) { skipNextFrame = false; continue; }
                    recorded++;
                    frameMs.Add(dt * 1000.0);
                    SpikeCheck(et, dt);
                    var info = pview.Streamer.Info;
                    int dr = pview.Draws; long tr = pview.Triangles;
                    drawsMax = Math.Max(drawsMax, dr); drawsSum += dr; trisMax = Math.Max(trisMax, tr);
                    maxNotReady300 = Math.Max(maxNotReady300, info.NotReadyIn300);
                    maxNotReady600 = Math.Max(maxNotReady600, info.NotReadyIn600);
                    if (info.NotReadyIn300 > 0) notReady300Frames++;
                    maxQueue = Math.Max(maxQueue, info.Queue);

                    double minMissing = 600.0;
                    foreach (var w in pview.Streamer.Wanted)
                    {
                        if (!pview.Streamer.Near.Sectors.Contains(w.Id) && w.DistM < minMissing) minMissing = w.DistM;
                    }
                    if (minMissing < minReadyRadius) minReadyRadius = minMissing;

                    if (recorded % 3 == 0)
                    {
                        csv.Append(F3(et)).Append(',').Append(F3(dt * 1000.0)).Append(',')
                           .Append(F1(plane.AltAglM)).Append(',').Append(F1(plane.AltMslM)).Append(',')
                           .Append(dr).Append(',').Append(tr).Append(',').Append(pview.SectorObjects).Append(',')
                           .Append(info.NotReadyIn300).Append(',').Append(info.NotReadyIn600).Append(',')
                           .Append(info.Queue).Append(',').Append(pview.Rebases).Append('\n');
                    }
                    if (t > nextMem) { nextMem = t + 1; peakPriv = Math.Max(peakPriv, (double)Mem().PrivateUsage / MiB); }

                    if (et >= nextHoleCheck)
                    {
                        nextHoleCheck += 20.0;
                        MagentaOn(true);
                        yield return null;
                        Color32[] mp = null;
                        yield return RenderShot(c => mp = c);
                        MagentaOn(false);
                        skipNextFrame = true;
                        double sea = pview.CamPlanet.Length - CubeSphere.Radius;
                        int pxHoles = CountMagenta(mp, sea, 0);
                        holeChecks++; holeTotalPx += pxHoles;
                        if (pxHoles > 0) { holeBad++; shotW = 960; shotH = 540; SaveShot(Path.Combine(shotDir, "low-hole-" + holeChecks + ".jpg"), mp); }
                    }
                }
            }

            Destroy(shotRt); Destroy(shotTex);
            prep.distanceM = dist;
            prep.maxRebaseJumpM = plane.MaxRebaseJumpM;
            FillFrameStats(frameMs, drawsMax, drawsSum, trisMax, peakPriv, recorded);
            SpikeSummary();
            try { File.WriteAllText(Path.Combine(reportDir, "planet-" + series + "-frames.csv"), csv.ToString()); } catch (Exception e) { rep.notes.Add("frame csv: " + e.Message); }

            // Measure lowest AGL at which near sectors keep up at 200 m/s
            double[] bands = { 150, 300, 500, 800, 1100 };
            double lowestKeepUpAgl = -1;
            var bandNotes = new List<string>();
            activeSpeed = 200f;
            foreach (double bandAgl in bands)
            {
                activeAgl = bandAgl;
                double bt = 0; int nr300 = 0, nr600 = 0, bFrames = 0;
                while (bt < 12.0 && !AgentQuitRequested)
                {
                    yield return null;
                    float dt = Time.unscaledDeltaTime;
                    bt += dt;
                    plane.RebaseIfNeeded(cam, rebaseM);
                    if (!pEmpty) pview.Tick(cam.transform.position, plane.Body.position, dt);
                    if (bt > 4.0)
                    {
                        bFrames++;
                        if (pview.Streamer.Info.NotReadyIn300 > 0) nr300++;
                        if (pview.Streamer.Info.NotReadyIn600 > 0) nr600++;
                    }
                }
                bool keptUp = bFrames > 0 && nr300 == 0;
                if (keptUp && lowestKeepUpAgl < 0) lowestKeepUpAgl = bandAgl;
                bandNotes.Add(((int)bandAgl) + "m:nr300=" + nr300 + "/" + bFrames + ",nr600=" + nr600);
            }
            plane.AutopilotTick = null;

            Check("low: 0 magenta holes in 150 m AGL 120 s run", holeBad == 0, holeChecks + " checks, total magenta px " + holeTotalPx);
            Check("low: terrain following completed without crash", plane.Crashes == 0,
                "P95 " + F2(prep.frameP95) + " ms, pop-in min ready dist " + F1(minReadyRadius) + " m, NotReady300 frames " + notReady300Frames + "/" + recorded + ", maxQueue " + maxQueue);
            prep.rows.Add("low 200 m/s AGL sweep (" + string.Join("; ", bandNotes.ToArray()) + ") -> lowest AGL keeping up within 300 m: "
                + (lowestKeepUpAgl >= 0 ? F1(lowestKeepUpAgl) + " m" : "none <= 1100 m (near sectors off above MaxClearanceM=1500 m)"));
        }

        // ---------------------------------------------------------------------------------------------------------------- script: takeoff
        IEnumerator PlaneScriptTakeoff(PlaneController plane, PlaneCamera pcam, ulong seed, double rebaseM)
        {
            StraightRoadLeg leg = default;
            yield return FindStraightRoadLeg(pspawn.Dir, 5000.0, 900.0, 3.0, l => leg = l);
            Check("takeoff: found straight road leg >= 900 m", leg.Found && leg.LengthM >= 900.0, leg.Found ? leg.Source + " len " + F1(leg.LengthM) + " m" : "none");
            if (!leg.Found) { rep.status = "fail"; rep.exitCode = 1; yield break; }

            yield return SpawnPlaneOnRoad(plane, pcam, seed, leg, 1.05, 0f, true, 0.5f);
            plane.AutopilotOverride = true;

            double t = 0, groundRollM = -1;
            float maxLatM = 0f;
            bool airborne = false;
            PVec3 startPlanet = pview.Frame.FromUnity(plane.Body.position);

            plane.AutopilotTick = fdt =>
            {
                float latM, alongM, roadHdg;
                RoadTrackOffset(plane, pview, leg, out latM, out alongM, out roadHdg);
                double distFromStart = (pview.Frame.FromUnity(plane.Body.position) - startPlanet).Length;
                if (!airborne) maxLatM = Math.Max(maxLatM, Math.Abs(latM));

                float hdgErr = FlightAssist.WrapAngleDeg(roadHdg - plane.HeadingDeg);
                float rud = Mathf.Clamp((hdgErr - latM * 0.8f) * 0.06f, -0.7f, 0.7f);

                if (plane.SpeedMs < 56f && !airborne)
                {
                    return new FlightControlInput
                    {
                        Throttle = 1.0f,
                        Elevator = Mathf.Clamp((0f - plane.PitchDeg) * 0.04f, -0.3f, 0.3f),
                        Aileron = Mathf.Clamp(-plane.BankDeg * 0.05f, -0.3f, 0.3f),
                        Rudder = rud,
                        Flaps = 0.5f,
                        GearDown = true
                    };
                }
                if (!airborne && plane.Gear.GroundedCount == 0 && plane.AltAglM > 1.5)
                {
                    airborne = true;
                    groundRollM = distFromStart;
                }
                float sSpd = Mathf.Max(plane.SpeedMs, 40f);
                float qScale = Mathf.Clamp((60f * 60f) / (sSpd * sSpd), 0.10f, 1.20f);
                float wantFpa = airborne ? (plane.SpeedMs < 65f ? 6.5f : 11.5f) : 5.0f;
                float fpaErr = wantFpa - plane.FpaDeg;
                float wantPitchRate = Mathf.Clamp(fpaErr * 1.5f, -10f, 10f);
                float elev = Mathf.Clamp((wantPitchRate - plane.PitchRateDegS) * 0.055f * qScale, -0.7f, 0.75f);
                float ail = Mathf.Clamp((-plane.BankDeg * 1.4f - plane.RollRateDegS) * 0.028f * qScale, -0.7f, 0.7f);
                return new FlightControlInput
                {
                    Throttle = 1.0f,
                    Elevator = elev,
                    Aileron = ail,
                    Rudder = airborne ? Mathf.Clamp(plane.LastAero.BetaDeg * 0.05f, -0.3f, 0.3f) : rud,
                    Flaps = plane.AltAglM > 80.0 ? 0f : 0.5f,
                    GearDown = plane.AltAglM < 45.0
                };
            };

            double nextLogT = 0;
            while (t < 60.0 && plane.AltAglM < 305.0 && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                t += dt;
                plane.RebaseIfNeeded(cam, rebaseM);
                if (!pEmpty) pview.Tick(cam.transform.position, plane.Body.position, dt);
                if (t >= nextLogT)
                {
                    nextLogT = t + 3.0;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "[RG-195-to] t={0:F1} agl={1:F1} spd={2:F1} vs={3:F1} p={4:F1} b={5:F1} g={6} clr={7:F2} crashes={8}",
                        t, plane.AltAglM, plane.SpeedMs, plane.VerticalSpeedMs, plane.PitchDeg, plane.BankDeg, plane.Gear.GroundedCount, plane.MinGroundClearanceM, plane.Crashes));
                }
            }
            plane.AutopilotTick = null;

            bool noFallThrough = plane.MinGroundClearanceM > 0.35f && plane.Crashes == 0;
            Check("takeoff: ground roll 400-1000 m", groundRollM >= 400.0 && groundRollM <= 1000.0, "ground roll " + F1(groundRollM) + " m");
            Check("takeoff: stays on road ribbon", maxLatM <= 4.0f, "max lateral offset " + F2(maxLatM) + " m");
            Check("takeoff: climbed to 300 m AGL without fall-through", plane.AltAglM >= 295.0 && noFallThrough,
                "final AGL " + F1(plane.AltAglM) + " m, min clearance " + F2(plane.MinGroundClearanceM) + " m, crashes " + plane.Crashes);
            prep.distanceM = groundRollM;
            prep.rows.Add("takeoff: roll " + F1(groundRollM) + " m, max lat " + F2(maxLatM) + " m, end AGL " + F1(plane.AltAglM) + " m");
        }

        // ---------------------------------------------------------------------------------------------------------------- script: land
        IEnumerator PlaneScriptLand(PlaneController plane, PlaneCamera pcam, ulong seed, double rebaseM)
        {
            StraightRoadLeg leg = default;
            yield return FindStraightRoadLeg(pspawn.Dir, 5000.0, 900.0, 3.0, l => leg = l);
            Check("land: found straight road leg >= 900 m", leg.Found && leg.LengthM >= 900.0, leg.Found ? leg.Source + " len " + F1(leg.LengthM) + " m" : "none");
            if (!leg.Found) { rep.status = "fail"; rep.exitCode = 1; yield break; }

            // Spawn 40 m above road start, aligned, 60 m/s, sink -3 m/s, idle, gear down, flaps down
            yield return SpawnPlaneOnRoad(plane, pcam, seed, leg, 40.0 + 1.02, 60f, true, 1.0f);
            Vector3 fwdU = plane.transform.forward;
            Vector3 initVel = fwdU * 59.92f + Vector3.down * 3.0f;
            plane.Place(plane.Body.position, plane.Body.rotation, initVel, true, 0f, true);
            plane.AutopilotOverride = true;

            double t = 0, touchdownVs = 0, stopDistM = -1, touchdownDistM = -1;
            float maxLatM = 0f, landInt = 0f, prevLatM = 0f;
            bool touchedDown = false, hasLat = false;
            PVec3 spawnPlanet = pview.Frame.FromUnity(plane.Body.position);
            double prevAgl = plane.AltAglM;
            float smoothRoadUpRate = 0f;

            plane.AutopilotTick = fdt =>
            {
                float latM, alongM, roadHdg;
                RoadTrackOffset(plane, pview, leg, out latM, out alongM, out roadHdg);
                float latVel = hasLat ? (latM - prevLatM) / Math.Max(fdt, 0.005f) : 0f;
                prevLatM = latM; hasLat = true;
                maxLatM = Math.Max(maxLatM, Math.Abs(latM));
                double distFromSpawn = (pview.Frame.FromUnity(plane.Body.position) - spawnPlanet).Length;

                double curAgl = plane.AltAglM;
                float aglDot = (float)((curAgl - prevAgl) / Math.Max(fdt, 0.005f));
                prevAgl = curAgl;
                float roadUp = Mathf.Clamp(plane.VerticalSpeedMs - aglDot, -3f, 3f);
                smoothRoadUpRate = Mathf.Lerp(smoothRoadUpRate, roadUp, 0.25f);

                if (!touchedDown && plane.Gear.GroundedCount > 0)
                {
                    touchedDown = true;
                    touchdownVs = Math.Abs(plane.VerticalSpeedMs);
                    touchdownDistM = distFromSpawn;
                }

                float hdgErr = FlightAssist.WrapAngleDeg(roadHdg - plane.HeadingDeg);
                float sSpd = Mathf.Max(plane.SpeedMs, 35f);
                float qScale = Mathf.Clamp((60f * 60f) / (sSpd * sSpd), 0.10f, 1.20f);

                if (!touchedDown)
                {
                    float alt = (float)curAgl;
                    float wantAglRate = alt > 10.0f ? -4.2f : Mathf.Lerp(-1.1f, -4.2f, Mathf.Clamp01(alt / 10.0f));
                    float wantWorldVs = smoothRoadUpRate + wantAglRate;
                    float wantFpa = Mathf.Asin(Mathf.Clamp(wantWorldVs / Mathf.Max(plane.SpeedMs, 25f), -0.25f, 0.15f)) * Mathf.Rad2Deg;
                    float fpaErr = wantFpa - plane.FpaDeg;
                    landInt = Mathf.Clamp(landInt + fpaErr * fdt, -6f, 6f);
                    float wantPitchRate = Mathf.Clamp(fpaErr * 4.5f + landInt * 2.0f, -18f, 18f);
                    float elev = Mathf.Clamp((wantPitchRate - plane.PitchRateDegS) * 0.055f * qScale, -0.8f, 0.85f);

                    float corrHdg = roadHdg - Mathf.Clamp(latM * 1.6f + latVel * 2.5f, -18f, 18f);
                    float cErr = FlightAssist.WrapAngleDeg(corrHdg - plane.HeadingDeg);
                    float wantBank = Mathf.Clamp(cErr * 1.1f, -16f, 16f);
                    float ail = Mathf.Clamp(((wantBank - plane.BankDeg) * 1.6f - plane.RollRateDegS) * 0.028f * qScale, -0.65f, 0.65f);
                    float rud = Mathf.Clamp(cErr * 0.04f + plane.LastAero.BetaDeg * 0.05f, -0.4f, 0.4f);

                    return new FlightControlInput
                    {
                        Throttle = 0f,
                        Elevator = elev,
                        Aileron = ail,
                        Rudder = rud,
                        Flaps = 1.0f,
                        GearDown = true,
                        Brakes = 0f
                    };
                }

                float rudRoll = Mathf.Clamp((hdgErr - latM * 1.6f - latVel * 1.5f) * 0.08f, -0.8f, 0.8f);
                return new FlightControlInput
                {
                    Throttle = 0f,
                    Elevator = Mathf.Clamp((-1.0f - plane.PitchDeg) * 0.04f, -0.3f, 0.2f),
                    Aileron = Mathf.Clamp((-plane.BankDeg * 1.4f - plane.RollRateDegS) * 0.028f * qScale, -0.3f, 0.3f),
                    Rudder = rudRoll,
                    Flaps = 1.0f,
                    GearDown = true,
                    Brakes = 1.0f
                };
            };

            double nextLogT = 0;
            while (t < 60.0 && !AgentQuitRequested)
            {
                yield return null;
                float dt = Time.unscaledDeltaTime;
                t += dt;
                plane.RebaseIfNeeded(cam, rebaseM);
                if (!pEmpty) pview.Tick(cam.transform.position, plane.Body.position, dt);
                if (t >= nextLogT)
                {
                    nextLogT = t + 2.0;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "[RG-195-land] t={0:F1} agl={1:F1} spd={2:F1} vs={3:F1} p={4:F1} rUp={5:F2} td={6}",
                        t, plane.AltAglM, plane.SpeedMs, plane.VerticalSpeedMs, plane.PitchDeg, smoothRoadUpRate, touchedDown));
                }

                if (touchedDown && plane.SpeedMs < 0.8f && t > 2.0)
                {
                    stopDistM = (pview.Frame.FromUnity(plane.Body.position) - spawnPlanet).Length;
                    break;
                }
            }
            plane.AutopilotTick = null;

            bool noFallThrough = plane.MinGroundClearanceM > 0.35f && plane.Crashes == 0;
            Check("land: touchdown vertical speed <= 2.5 m/s", touchedDown && touchdownVs <= 2.5,
                touchedDown ? "touchdown VS " + F2(touchdownVs) + " m/s at " + F1(touchdownDistM) + " m" : "never touched down");
            Check("land: stopped on road within 1200 m without fall-through", stopDistM > 0 && stopDistM <= 1200.0 && noFallThrough && maxLatM <= 5.0f,
                "stop dist " + F1(stopDistM) + " m, max lat " + F2(maxLatM) + " m, min clearance " + F2(plane.MinGroundClearanceM) + " m, crashes " + plane.Crashes);
            prep.distanceM = stopDistM;
            prep.rows.Add("land: touchdown VS " + F2(touchdownVs) + " m/s at " + F1(touchdownDistM) + " m, stop " + F1(stopDistM) + " m, max lat " + F2(maxLatM) + " m");
        }

        // ---------------------------------------------------------------------------------------------------------------- script: shots
        IEnumerator PlaneScriptShots(PlaneController plane, PlaneCamera pcam, ulong seed, double rebaseM)
        {
            string dir = Path.Combine(reportDir, "shots-" + series);
            Directory.CreateDirectory(dir);
            shotW = (int)SF("--planet-shot-w", 1280f);
            shotH = shotW * 9 / 16;
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            cam.aspect = 16f / 9f;

            IEnumerator CaptureChaseShot(string tag, float orbitYaw, float orbitPitch, float boomDist)
            {
                pcam.SetOrbit(orbitYaw, orbitPitch, boomDist);
                pcam.Snap();
                for (int k = 0; k < 4; k++) { pview.Tick(cam.transform.position, plane.Body.position, 0.016, true); yield return null; }
                Color32[] px = null;
                yield return RenderShot(c => px = c);
                string file = tag + ".jpg";
                SaveShot(Path.Combine(dir, file), px);
                string row = "shot " + tag + ": alt MSL " + F1(plane.AltMslM) + " m, AGL " + F1(plane.AltAglM) + " m [" + file + "]";
                prep.shots.Add(row);
                prep.rows.Add(row);
            }

            // 1. 500 m over P1 city
            PlanetSpawn sp1; PlanetSpawn.Find("p1", out sp1);
            sp1.HeadingDeg = 335.0; // inland across P1 city center & streets
            yield return SpawnPlaneAir(plane, pcam, seed, sp1.Dir, sp1.Heading(), 500.0, 155f, true);
            plane.Body.isKinematic = true;
            yield return CaptureChaseShot("s1-p1-city-500m", 22f, 25f, 13.5f);

            // 2. 300 m over P2 forest
            PlanetSpawn sp2; PlanetSpawn.Find("p2", out sp2);
            yield return SpawnPlaneAir(plane, pcam, seed, sp2.Dir, sp2.Heading(), 300.0, 145f, true);
            plane.Body.isKinematic = true;
            yield return CaptureChaseShot("s2-p2-forest-300m", -24f, 14f, 13.5f);

            // 3. 10 km altitude (curved horizon)
            yield return SpawnPlaneAir(plane, pcam, seed, sp1.Dir, sp1.Heading(), 10000.0, 190f, false);
            plane.Body.isKinematic = true;
            double st10 = -1;
            yield return PlanetStable(120, 8, v => st10 = v);
            yield return CaptureChaseShot("s3-horizon-10km", 24f, 15f, 14.0f);

            // 4. Taxiing on the road after landing (gear down, on road ribbon)
            PlanetSpawn spRoad; PlanetSpawn.Find("p2road", out spRoad);
            StraightRoadLeg leg = default;
            yield return FindStraightRoadLeg(spRoad.Dir, 5000.0, 900.0, 3.0, l => leg = l);
            if (leg.Found)
            {
                yield return SpawnPlaneOnRoad(plane, pcam, seed, leg, 1.05, 14f, true, 1.0f);
                plane.AutopilotOverride = true;
                plane.ScriptInput = new FlightControlInput { Throttle = 0.2f, Flaps = 1.0f, GearDown = true };
                float rt = 0;
                while (rt < 3.0f)
                {
                    yield return new WaitForFixedUpdate();
                    rt += Time.fixedDeltaTime;
                    plane.RebaseIfNeeded(cam, rebaseM);
                    if (!pEmpty) pview.Tick(cam.transform.position, plane.Body.position, Time.fixedDeltaTime);
                }
                plane.Body.isKinematic = true;
                yield return CaptureChaseShot("s4-road-taxi", 32f, 9f, 12.5f);
            }

            Destroy(shotRt); Destroy(shotTex);
            Check("shots: 4 plane chase captures saved", prep.shots.Count == 4, prep.shots.Count + " shots in " + dir);
        }
    }
}
