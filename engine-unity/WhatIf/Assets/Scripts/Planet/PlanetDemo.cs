using System;
using System.Collections;
using System.IO;
using NightRacer.Flight;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.PlanetViewer;
using UnityEngine;
using WhatIf.Planet;
using PVec3 = WhatIf.Planet.Vec3;
using SurfaceKind = WhatIf.Planet.Surface.SurfaceKind;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Kn5Test
{
    public sealed partial class Kn5TestRunner
    {
        static readonly string[] demoSpawns = { "p1", "p1c", "p2", "p2road" };
        static readonly string[] demoPlaces = { "City", "Coast", "Forest", "Forest road · tile border" };
        static readonly KeyCode[] demoKeys = { KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.O };
        PlanetDemoHud demoHud;
        bool demoScript, demoQuit, demoComplete;
        int demoRequest = -1, demoSelected, demoMoveCount;

        bool PlanetDemoOptions()
        {
            if (pRun != "manual" || Arg("--planet-version", "1") != "1" || Arg("--planet-seed", "1") != "1" ||
                Arg("--planet-spawn", "p1") != "p1" || Arg("--planet-colliders", "1") != "1" ||
                Arg("--planet-empty", "0") != "0" || Has("--car-kn5") || Has("--car"))
            {
                Refuse("--planet-demo requires the V1 seed 1 city start, colliders and the original car");
                return false;
            }
            demoHud = gameObject.AddComponent<PlanetDemoHud>();
            demoScript = Has("--planet-demo-check");
            return true;
        }

        // The RG-183 orbit shot and the demo share the logarithmic descent and camera pitch.
        double PlanetOrbitPose(PVec3 dir, PVec3 heading, double ground, double start, double end, double progress)
        {
            double altitude = progress >= 1 ? end : Math.Exp(Math.Log(start) + (Math.Log(end) - Math.Log(start)) * progress);
            double u = Math.Max(0, Math.Min(1, (Math.Log(altitude) - Math.Log(end)) / (Math.Log(start) - Math.Log(end))));
            double pitch = Math.Max(0, Math.Min(1, (u - 0.2) / 0.7));
            pitch = pitch * pitch * (3 - 2 * pitch);
            double down = (8 + 82 * pitch) * Math.PI / 180;
            AdaptCamera(altitude);
            PlaceCamera(dir * (CubeSphere.Radius + Math.Max(ground, 0) + altitude), heading * Math.Cos(down) - dir * Math.Sin(down));
            return altitude;
        }

        IEnumerator PlanetDemoDescent()
        {
            PlanetSpawn.Find("p1", out PlanetSpawn city);
            PVec3 dir = city.Dir.Normalized(), heading = city.Heading();
            double ground = PlanetColors.Surface(pSeed, pProfile).Height(dir);
            const float hold = 3f;
            const float seconds = 21f;
            float time = 0;
            double altitude = 2e7;
            bool captureOrbit = demoScript && demoMoveCount == 0;
            demoHud.Altitude = () => altitude + ground;
            demoHud.Message = "";
            demoHud.Descending = true;
            while (time < hold + seconds)
            {
                if (UnityEngine.Input.GetKeyDown(KeyCode.Escape)) { demoQuit = true; yield break; }
                float progress = Mathf.Clamp01((time - hold) / seconds);
                demoHud.Stage = progress == 0 ? "Orbit" : "Descending to the city";
                altitude = PlanetOrbitPose(dir, heading, ground, 2e7, 50, progress);
                float dt = Time.unscaledDeltaTime;
                pview.Tick(cam.transform.position, cam.transform.position, dt, progress == 0);
                if (captureOrbit && time >= 2f)
                {
                    captureOrbit = false;
                    yield return CaptureFullFrameShot(Path.Combine(reportDir, "01-orbit.jpg"));
                    double orbitHeight = pview.Frame.FromUnity(cam.transform.position).Length - CubeSphere.Radius - ground;
                    Check("demo: whole-planet orbit camera", Math.Abs(orbitHeight - 2e7) < 10, F1(orbitHeight / 1000) + " km above the city");
                }
                yield return null;
                // Texture uploads can stall initial frames. Advance only while the camera is rendering the tour.
                time += Mathf.Min(Time.unscaledDeltaTime, 0.08f);
            }
            PlanetOrbitPose(dir, heading, ground, 2e7, 50, 1);
            double finalAltitude = pview.Frame.FromUnity(cam.transform.position).Length - CubeSphere.Radius - ground;
            Check("demo: orbit descent", Math.Abs(finalAltitude - 50) < 0.5, F1(finalAltitude) + " m above the city");
            demoHud.Stage = "Preparing city streets";
            demoHud.Descending = false;
            AdaptCamera(0);
        }

        double PlanetDemoElevation()
        {
            Vector3 position = onFoot ? pplayer.transform.position : rb.position;
            return pview.Frame.FromUnity(position).Length - CubeSphere.Radius;
        }

        bool PlanetDemoDestination(bool mapOpen, out PlanetSpawn spawn, out bool orbit)
        {
            spawn = default;
            orbit = false;
            if (mapOpen) return false;
            int selected = demoRequest;
            demoRequest = -1;
            if (!demoScript)
            {
                for (int i = 0; i < demoKeys.Length; i++)
                    if (UnityEngine.Input.GetKeyDown(demoKeys[i])) { selected = i; break; }
            }
            if (selected < 0) return false;
            orbit = selected == demoSpawns.Length;
            demoSelected = orbit ? 0 : selected;
            PlanetSpawn.Find(demoSpawns[demoSelected], out spawn);
            if (spawn.Name == "p2road")
            {
                PlanetSpawn previous = pspawn;
                PVec3 previousHeading = pheading;
                double previousReportHeading = prep.headingDeg;
                pspawn = spawn;
                PlanetAdjustSpawn(pSeed, false);
                spawn = pspawn;
                spawn.HeadingDeg = 38.2; // The verified RG-211 ride faces the settlement approach.
                pspawn = previous;
                pheading = previousHeading;
                prep.headingDeg = previousReportHeading;
            }
            return true;
        }

        bool PlanetDemoSurface(PVec3 dir, out RaycastHit result)
        {
            result = default;
            SurfaceKind kind = PlanetColors.Surface(pSeed, pProfile).Kind(dir);
            if (kind != SurfaceKind.Land && kind != SurfaceKind.Beach) return false;
            float nearest = float.PositiveInfinity;
            foreach (RaycastHit hit in UPhysics.RaycastAll(Vector3.up * 4000f, Vector3.down, 8000f, ~0, QueryTriggerInteraction.Ignore))
            {
                string name = hit.collider.gameObject.name;
                if ((name != "road" && name != "sector") || hit.normal.y < 0.8f || hit.distance >= nearest) continue;
                if (pview.Frame.FromUnity(hit.point).Length <= CubeSphere.Radius) continue;
                nearest = hit.distance;
                result = hit;
            }
            return result.collider != null;
        }

        // Run the same vehicle, walking and destination paths as the interactive demo.
        IEnumerator PlanetDemoCheck(PlanetGlobeMap map)
        {
            yield return PlayerWait(2);
            float deadline = Time.unscaledTime + 25;
            while (!map.CarRoadReady(pview.Frame.U) && Time.unscaledTime < deadline) yield return null;
            Check("demo: city road map ready", map.CarRoadReady(pview.Frame.U), "see player log for bundle/cache source");
            Vector3 start = rb.position;
            pctl.enabled = false;
            adapter.Input = new DriverInput { Throttle = 0.32f };
            yield return PlayerWait(2);
            float distance = Vector3.Distance(start, rb.position);
            Check("demo: car drives on loaded ground", distance > 2 && LastStep != null && LastStep.WheelsInContact >= 2,
                F1(distance) + " m; " + (LastStep?.WheelsInContact ?? 0) + " wheels in contact");
            yield return CaptureFullFrameShot(Path.Combine(reportDir, "02-city-drive.jpg"));
            CameraRig demoRig = cam.GetComponent<CameraRig>();
            if (demoRig != null && demoRig.Solver != null)
            {
                CameraProfileKind startKind = demoRig.Solver.Kind;
                var cycle = new CameraProfileKind[4];
                for (int k = 0; k < 4; k++) { demoRig.NextProfile(); cycle[k] = demoRig.Solver.Kind; }
                Check("demo: camera cycles chase -> bumper -> freeLook -> cockpit -> chase",
                    startKind == CameraProfileKind.Chase
                    && cycle[0] == CameraProfileKind.Bumper
                    && cycle[1] == CameraProfileKind.FreeLook
                    && cycle[2] == CameraProfileKind.Cockpit
                    && cycle[3] == CameraProfileKind.Chase,
                    string.Join(" -> ", cycle));
            }
            adapter.Input = new DriverInput { Brake = 1, Handbrake = 1 };
            yield return PlayerWait(1.5f);
            pctl.enabled = true;

            if (!ToggleFoot())
            {
                Check("demo: leave car on safe ground", false, "exit refused");
                walkDone = true;
                yield break;
            }
            Vector3 feet = pplayer.transform.position;
            pplayer.ScriptActive = true;
            pplayer.ScriptMove = Vector2.up;
            yield return PlayerWait(2);
            pplayer.ScriptMove = Vector2.zero;
            float walked = Vector3.Distance(feet, pplayer.transform.position);
            Check("demo: walk without falling", walked > 2 && pplayer.MinHeightAboveGround >= -0.05f,
                F1(walked) + " m; minimum feet clearance " + F3(pplayer.MinHeightAboveGround) + " m");
            yield return CaptureFullFrameShot(Path.Combine(reportDir, "03-city-walk.jpg"));
            pplayer.ScriptActive = false;

            string[] shots = { "04-coast.jpg", "05-forest.jpg", "06-tile-border-road.jpg" };
            for (int i = 1; i <= demoSpawns.Length; i++)
            {
                int previous = demoMoveCount;
                demoRequest = i;
                while (demoMoveCount == previous) yield return null;
                yield return PlayerWait(2);
                Check("demo: grounded after " + demoPlaces[demoSelected], !onFoot && LastStep != null &&
                    LastStep.WheelsInContact >= 2 && Mathf.Abs(rb.linearVelocity.y) < 1.5f,
                    (LastStep?.WheelsInContact ?? 0) + " wheels in contact; vertical speed " + F3(rb.linearVelocity.y) + " m/s");
                if (i == demoSpawns.Length - 1)
                    Check("demo: border spawn is on the road", UPhysics.Raycast(rb.position + Vector3.up, Vector3.down,
                        out RaycastHit road, 5, ~(1 << VehiclePhysicsAdapter.CarLayer), QueryTriggerInteraction.Ignore) &&
                        road.collider.name == "road", "P2road");
                if (i < demoSpawns.Length)
                    yield return CaptureFullFrameShot(Path.Combine(reportDir, shots[i - 1]));
            }
            demoComplete = true;
            walkDone = true;
        }
    }
}
