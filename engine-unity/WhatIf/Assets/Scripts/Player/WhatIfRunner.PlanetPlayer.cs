using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NightRacer.Game;
using NightRacer.Physics;
using UnityEngine;
using PVec3 = WhatIf.Planet.Vec3;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Kn5Test
{
    // RG-188 (What If demo 3): the player on foot in the planet viewer's manual run (--stream-run manual).
    //   F = exit the car (beside the driver door, handbrake on, car frozen) / enter it again within 4 m;  R on foot = back to the last road checkpoint of the car.
    //   --planet-script walk   scripted check: exit, walk 100 m, back, enter, drive 200 m, exit, long walk (--planet-walk-s, default 300) across sector borders + rebases; JPG per step in <report>/shots-<series>/
    public sealed partial class Kn5TestRunner
    {
        PlanetPlayer pplayer; bool onFoot, walkDone; InputController pctl; CameraRig prig; float carMass; Vector3 carCom, carInertia; Quaternion carInertiaRot;
        const float EnterRangeM = 4f;

        void PlayerInit(InputController ctl, CameraRig rig)
        {
            pctl = ctl; prig = rig; carMass = rb.mass; carCom = rb.centerOfMass; carInertia = rb.inertiaTensor; carInertiaRot = rb.inertiaTensorRotation;
            Renderer r = car.GetComponentInChildren<Renderer>();
            pplayer = PlanetPlayer.Create(cam, r != null ? r.sharedMaterial : null);
            pplayer.transform.SetParent(null);
        }

        void PlayerDestroy()
        {
            if (pplayer != null) { pplayer.Leave(); Destroy(pplayer.gameObject); pplayer = null; }
            if (onFoot) { RestoreCarBody(); onFoot = false; }
        }

        float CarDistance() { return pplayer == null ? 999f : Vector3.Distance(pplayer.transform.position, car.transform.position); }

        string PlayerHint()
        {
            if (pplayer == null) return "";
            if (!onFoot) return "[F] exit car";
            float distance = CarDistance();
            return distance < EnterRangeM ? "[F] enter car" : "On foot · " + F1(distance) + " m from the car · [R] back to road";
        }

        // back from the foot freeze: dynamic again, mass properties from the VehicleSpec re-applied, plugin wheel/contact state restarted from rest
        void RestoreCarBody()
        {
            rb.isKinematic = false;
            rb.mass = carMass; rb.centerOfMass = carCom; rb.inertiaTensor = carInertia; rb.inertiaTensorRotation = carInertiaRot;
            rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.WakeUp();
            adapter.RequestTeleport(rb.position, rb.rotation, Vector3.zero, Vector3.zero);
        }

        // scripted steering probe: ~3 s full throttle straight, ~3 s full steer; returns the yaw change (deg) of the steering phase
        IEnumerator SteerProbe(Action<float> done)
        {
            pctl.enabled = false; float t = 0;
            while (t < 3f && !AgentQuitRequested) { adapter.Input = new DriverInput { Throttle = 1f }; yield return null; t += Time.unscaledDeltaTime; }
            float yaw = 0, last = car.transform.eulerAngles.y; t = 0;
            while (t < 3f && !AgentQuitRequested)
            {
                adapter.Input = new DriverInput { Throttle = 0.6f, Steer = 1f }; yield return null; t += Time.unscaledDeltaTime;
                float y = car.transform.eulerAngles.y; yaw += Mathf.DeltaAngle(last, y); last = y;
            }
            adapter.Input = new DriverInput { Brake = 1f }; yield return PlayerWait(3f); adapter.Input = default(DriverInput);
            pctl.enabled = true; done(Mathf.Abs(yaw));
        }

        /// <summary>F: toggle between the car and the character. Returns false when the switch was refused (too far from the car, no ground at the exit spot).</summary>
        bool ToggleFoot()
        {
            if (pplayer == null) return false;
            if (!onFoot)
            {
                Vector3 p = car.transform.position - car.transform.right * 1.7f; RaycastHit h; Vector3 feet;
                if (UPhysics.Raycast(p + Vector3.up * 3f, Vector3.down, out h, 12f, ~0, QueryTriggerInteraction.Ignore)) feet = h.point + Vector3.up * 0.05f;
                else return false;
                rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; rb.isKinematic = true;   // not constraints: changing them makes PhysX recompute the mass distribution (RG-188 rework: steering lost)
                if (pctl != null) pctl.enabled = false;
                adapter.Input = new DriverInput { Handbrake = 1f };
                if (prig != null) prig.enabled = false;
                Vector3 f = car.transform.forward; f.y = 0;
                onFoot = true; pplayer.Enter(feet, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg);
                return true;
            }
            if (CarDistance() >= EnterRangeM) return false;
            EnterPlanetCar();
            return true;
        }

        void EnterPlanetCar()
        {
            pplayer.Leave(); onFoot = false; RestoreCarBody();
            adapter.Input = default(DriverInput);
            if (pctl != null) pctl.enabled = true;
            if (prig != null) { prig.enabled = true; prig.Attach(car.transform); }
        }

        /// <summary>Per frame (before the streamer tick): F toggle, R respawn on foot. <paramref name="rollFeet"/> = last road checkpoint (Unity position of the car there).</summary>
        void PlayerFrame(Vector3 rollFeet)
        {
            if (pplayer == null) return;
            if (UnityEngine.Input.GetKeyDown(KeyCode.F) || UnityEngine.Input.GetKeyDown(KeyCode.JoystickButton3)) ToggleFoot();
            if (onFoot && UnityEngine.Input.GetKeyDown(KeyCode.R))
            {
                RaycastHit h; Vector3 feet = rollFeet;
                if (UPhysics.Raycast(rollFeet + Vector3.up * 200f, Vector3.down, out h, 400f, ~0, QueryTriggerInteraction.Ignore)) feet = h.point + Vector3.up * 0.05f;
                pplayer.Enter(feet, UnityEngine.Random.Range(0f, 360f)); prep.resets++;
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- scripted check
        IEnumerator PlanetWalkShot(string dir, string name)
        {
            for (int i = 0; i < 4; i++) yield return null;
            Color32[] px = null; yield return RenderShot(c => px = c);
            string file = name + ".jpg"; SaveShot(Path.Combine(dir, file), px); prep.shots.Add(name + " [" + file + "]");
        }

        IEnumerator PlayerWait(float s) { float t = 0; while (t < s && !AgentQuitRequested) { yield return null; t += Time.unscaledDeltaTime; } }

        // walk to a planet-frame point (re-converted every frame: survives rebases); done(true) when within stopM
        IEnumerator WalkTo(PVec3 target, float stopM, float timeoutS, bool run, Action<bool> done)
        {
            float t = 0; pplayer.ScriptActive = true; pplayer.ScriptRun = run; pplayer.ScriptYawSet = true;
            while (t < timeoutS && !AgentQuitRequested)
            {
                Vector3 to = pview.Frame.ToUnity(target) - pplayer.transform.position; to.y = 0;
                if (to.magnitude < stopM) { pplayer.ScriptMove = Vector2.zero; done(true); yield break; }
                pplayer.ScriptYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg; pplayer.ScriptMove = new Vector2(0, 1);
                yield return null; t += Time.unscaledDeltaTime;
            }
            pplayer.ScriptMove = Vector2.zero; done(false);
        }

        IEnumerator PlanetWalkScript()
        {
            string dir = Path.Combine(reportDir, "shots-" + series); Directory.CreateDirectory(dir);
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            float walkS = SF("--planet-walk-s", 300f); string region0 = pview.Streamer.Info.CameraRegion + "";
            var regions = new HashSet<string>(); int rebases0 = pview.Rebases, sectors0 = pview.SectorBuilds;
            yield return PlayerWait(3f);
            yield return PlanetWalkShot(dir, "w1-in-car");
            float yawBefore = 0; Vector3 comBefore = rb.centerOfMass, inBefore = rb.inertiaTensor;
            yield return SteerProbe(v => yawBefore = v); yield return PlayerWait(1f);
            bool ok = ToggleFoot(); Check("walk: exit car (F)", ok && onFoot, ok ? "beside the driver door" : "refused");
            if (!ok) { walkDone = true; yield break; }
            yield return PlayerWait(1.5f); yield return PlanetWalkShot(dir, "w2-exited");
            Check("walk: ground under the character", pplayer.GroundReady, "collider below the exit spot");
            // leg 1: 100 m ahead of the car (heading of the car), run
            Vector3 fwd = car.transform.forward; fwd.y = 0; fwd.Normalize(); Vector3 start = pplayer.transform.position;
            PVec3 carP = pview.Frame.FromUnity(car.transform.position), tgt1 = pview.Frame.FromUnity(start + fwd * 100f); bool reached = false;
            yield return WalkTo(tgt1, 2f, 60f, true, v => reached = v);
            float leg1 = Vector3.Distance(new Vector3(pplayer.transform.position.x, 0, pplayer.transform.position.z), new Vector3(start.x, 0, start.z));
            regions.Add(pview.Streamer.Info.CameraRegion + "");
            Check("walk: 100 m ahead", reached, F1(leg1) + " m walked, region " + pview.Streamer.Info.CameraRegion + " (start " + region0 + ")");
            yield return PlanetWalkShot(dir, "w3-100m");
            reached = false; yield return WalkTo(carP, 2.5f, 60f, true, v => reached = v);
            Check("walk: back at the car", reached && CarDistance() < EnterRangeM, F1(CarDistance()) + " m from the car");
            pplayer.ScriptMove = Vector2.zero; yield return PlayerWait(0.5f); yield return PlanetWalkShot(dir, "w4-at-car");
            pplayer.ScriptActive = false;
            ok = ToggleFoot(); Check("walk: enter car (F)", ok && !onFoot, ok ? "" : "refused");
            if (!ok) { walkDone = true; yield break; }
            yield return PlayerWait(1.5f); yield return PlanetWalkShot(dir, "w5-entered");
            float yawAfter = 0; yield return SteerProbe(v => yawAfter = v);
            Check("walk: steering after re-enter", yawAfter >= 0.7f * yawBefore, "yaw change " + F1(yawAfter) + " deg after enter vs " + F1(yawBefore) + " deg before exit (3 s full steer)");
            Check("walk: mass properties restored", (rb.centerOfMass - comBefore).magnitude < 1e-3f && (rb.inertiaTensor - inBefore).magnitude < 1e-3f,
                "COM " + comBefore.ToString("F3") + " -> " + rb.centerOfMass.ToString("F3") + ", inertia " + inBefore.ToString("F2") + " -> " + rb.inertiaTensor.ToString("F2"));
            // drive 200 m: scripted throttle (the input controller is bypassed), straight
            pctl.enabled = false; Vector3 d0 = car.transform.position; float t = 0, tshot = 0; bool shot6 = false;
            while (t < 60f && Vector3.Distance(d0, car.transform.position) < 200f && !AgentQuitRequested)
            {
                adapter.Input = new DriverInput { Throttle = 1f }; yield return null; t += Time.unscaledDeltaTime; tshot += Time.unscaledDeltaTime;
                if (!shot6 && Vector3.Distance(d0, car.transform.position) > 100f) { shot6 = true; yield return PlanetWalkShot(dir, "w6-driving"); }
            }
            float drove = Vector3.Distance(d0, car.transform.position); adapter.Input = new DriverInput { Brake = 1f, Handbrake = 1f };
            Check("walk: drove 200 m", drove >= 200f, F1(drove) + " m in " + F1(t) + " s"); yield return PlayerWait(2f); yield return PlanetWalkShot(dir, "w7-after-drive");
            pctl.enabled = true;
            // long walk across sectors + rebases (run), turning away from obstacles
            ok = ToggleFoot(); Check("walk: exit car again", ok, "");
            if (!ok) { walkDone = true; yield break; }
            yield return PlayerWait(1f);
            pplayer.ScriptActive = true; pplayer.ScriptRun = true; pplayer.ScriptYawSet = true; pplayer.ScriptYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg; pplayer.ScriptMove = new Vector2(0, 1);
            float wt = 0, check = 0, nextShot = walkS / 4f; Vector3 last = pplayer.transform.position; PVec3 lastP = pview.Frame.FromUnity(last); double total = 0; int turns = 0, shotNo = 8;
            while (wt < walkS && !AgentQuitRequested)
            {
                yield return null; float dt = Time.unscaledDeltaTime; wt += dt; check += dt; regions.Add(pview.Streamer.Info.CameraRegion + "");
                if (check > 3f)
                {
                    PVec3 nowP = pview.Frame.FromUnity(pplayer.transform.position); double step = (nowP - lastP).Length; total += step; lastP = nowP; check = 0;
                    if (step < 3.0) { pplayer.ScriptYaw += 70f; pplayer.ScriptJump = true; turns++; }   // stuck against slope / water edge: turn and hop
                }
                if (wt > nextShot) { nextShot += walkS / 4f; yield return PlanetWalkShot(dir, "w" + (shotNo++) + "-walk"); }
            }
            pplayer.ScriptMove = Vector2.zero;
            yield return PlanetWalkShot(dir, "w" + shotNo + "-end");
            float minH = pplayer.MinHeightAboveGround == float.MaxValue ? 0f : pplayer.MinHeightAboveGround;
            Check("walk: no fall-through (min feet height above the collider >= -0.1 m)", minH >= -0.1f, "min " + F3(minH) + " m over " + pplayer.FramesOnFoot + " on-foot frames");
            int newSectors = pview.SectorBuilds - sectors0; Check("walk: crossed sector borders (new sectors streamed in)", newSectors >= 10, newSectors + " sectors built during the script");
            Check("walk: crossed rebases", pview.Rebases > rebases0, (pview.Rebases - rebases0) + " rebases during the script");
            prep.rows.Add("rg188 walk: " + F1(wt) + " s long walk, path ~" + F1(total) + " m, " + turns + " stuck turns, min feet height above collider " + F3(minH) + " m, " + pplayer.FramesWaitingForGround + " frames waiting for ground, " + (pview.SectorBuilds - sectors0) + " sectors streamed, " + (pview.Rebases - rebases0) + " rebases");
            Destroy(shotRt); Destroy(shotTex); walkDone = true;
        }
    }
}
