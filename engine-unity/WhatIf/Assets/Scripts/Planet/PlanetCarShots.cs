using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NightRacer.Game;
using NightRacer.Physics;
using NightRacer.PlanetViewer;
using NightRacer.StreamingRuntime;
using UnityEngine;
using WhatIf.Planet;
using Debug = UnityEngine.Debug;
using PVec3 = WhatIf.Planet.Vec3;
using UPhysics = UnityEngine.Physics;

namespace NightRacer.Kn5Test
{
    // RG-192 rework 1: scripted chase-camera shots with the car (the KN5 car when --car-kn5 is given) for the side-by-side with Gunsai.
    //   --stream-run manual --planet-spawn p2road --planet-script chase [--planet-shot-w 1920]: the car stands on the spawn, shot "c1-rest"; 2.5 s of gentle throttle, shot "c2-roll"; the run then ends.
    // RG-192 rework 2: agent-port diagnostics (collider/wheel/clearance log, grass -> road crossing stations, collision contact logger) and non-seed-1 spawn lookup.
    public sealed partial class Kn5TestRunner
    {
        IEnumerator PlanetChaseScript()
        {
            string dir = Path.Combine(reportDir, "shots-" + series); Directory.CreateDirectory(dir);
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            string sp = Arg("--planet-spawn", "p1");
            shotW = (int)SF("--planet-shot-w", 960f); shotH = shotW * 9 / 16;
            yield return PlayerWait(6f);
            yield return PlanetWalkShot(dir, "c1-rest-" + sp);
            float t = 0; while (t < 2.5f && !AgentQuitRequested) { adapter.Input = new DriverInput { Throttle = 0.6f }; yield return null; t += Time.unscaledDeltaTime; }
            adapter.Input = default(DriverInput);
            yield return PlanetWalkShot(dir, "c2-roll-" + sp);
            prep.rows.Add("chase shots at " + sp + " in " + dir + ", car visual " + (car != null && car.GetComponent<Kn5CarVisual>() != null ? "present" : "absent"));
            walkDone = true;
        }

        IEnumerator PlanetJunctionShotScript()
        {
            string dir = Path.Combine(reportDir, "shots-" + series); Directory.CreateDirectory(dir);
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            shotW = (int)SF("--planet-shot-w", 1920f); shotH = shotW * 9 / 16;
            yield return PlayerWait(6f);
            float t = 0; while (t < 2.2f && !AgentQuitRequested) { adapter.Input = new DriverInput { Throttle = 0.55f }; yield return null; t += Time.unscaledDeltaTime; }
            t = 0; while (t < 0.8f && !AgentQuitRequested) { adapter.Input = new DriverInput { Brake = 0.6f }; yield return null; t += Time.unscaledDeltaTime; }
            adapter.Input = default(DriverInput);
            yield return PlayerWait(0.3f);
            Shader.SetGlobalFloat("_PlanetFlatPatch", 1f);
            yield return null;
            yield return PlanetWalkShot(dir, "j1-before-p1");
            Shader.SetGlobalFloat("_PlanetFlatPatch", 0f);
            yield return null;
            yield return PlanetWalkShot(dir, "j2-after-p1");
            prep.rows.Add("junction shots at p1 in " + dir);
            walkDone = true;
        }

        void PlanetFixCarCollider()
        {
            if (Arg("--planet-raw-kn5-box", "0") == "1") return;
            if (car == null || carPrefab == null || profile == null || profile.Dto == null || profile.Dto.model == null) return;
            Transform col = car.transform.Find(profile.Dto.model.colliderNode);
            Transform prefCol = carPrefab.transform.Find(profile.Dto.model.colliderNode);
            MeshCollider mc = col != null ? col.GetComponent<MeshCollider>() : null;
            MeshCollider prefMc = prefCol != null ? prefCol.GetComponent<MeshCollider>() : null;
            if (mc != null && prefMc != null && prefMc.sharedMesh != null && mc.sharedMesh != prefMc.sharedMesh)
            {
                mc.sharedMesh = prefMc.sharedMesh;
                rep.notes.Add("RG-192 rework 2: restored beveled COL_body hull on planet car (KN5 body box had min.y=0.124 m -> 5 mm clearance under suspension sag)");
            }
        }

        void PlanetAdjustSpawn(ulong seed, bool isAgentPort)
        {
            if (seed != 1UL)
            {
                var probe = new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258);
                var list = pview.Anchors.Field.Within(probe, 500000.0, 1, 2);
                if (list.Count == 0) list = pview.Anchors.Field.Within(probe, 500000.0, 0, 2);
                if (list.Count > 0)
                {
                    list.Sort((a, b) => WhatIf.Planet.Anchors.SettlementField.Gc(probe, a.Dir).CompareTo(WhatIf.Planet.Anchors.SettlementField.Gc(probe, b.Dir)));
                    int pick = pspawn.Name == "p1" && list.Count > 1 ? 1 : 0;
                    pspawn.Dir = list[pick].Dir; pheading = pspawn.Heading();
                    UnityEngine.Debug.Log("[planet-diag] seed " + seed + " spawn adjusted to settlement " + list[pick].Id + " (" + list[pick].Class + ") dir=" + pspawn.Dir);
                }
                return;
            }
            if (pspawn.Name == "p2road" && Arg("--planet-script", "") != "chase")
            {
                var p2 = new PVec3(0.5773502691896258, 0.5773502691896258, 0.5773502691896258);
                var reg = CubeSphere.RegionOf(p2, SectorId.RegionLevel);
                foreach (var l in pview.Anchors.LinksNear(reg))
                {
                    var r = pview.Anchors.Route(l); if (r == null || r.C.LengthM < 3000) continue;
                    int n = r.C.X.Length; if (n < 12) continue;
                    // Pick a station ~60 m before the corridor enters the settlement in F0.L10.r1023.c1023 (where the user stopped in ride 2)
                    int pick = -1;
                    for (int k = n - 6; k >= n / 2; k--)
                    {
                        PVec3 dk = r.C.Chart.ToDir(r.C.X[k], r.C.Z[k]).Normalized();
                        if (CubeSphere.RegionOf(dk, SectorId.RegionLevel).ToString() == "F0.L10.r1023.c1023") { pick = k; break; }
                    }
                    if (pick < 0)
                    {
                        for (int k = 5; k < n / 2; k++)
                        {
                            PVec3 dk = r.C.Chart.ToDir(r.C.X[k], r.C.Z[k]).Normalized();
                            if (CubeSphere.RegionOf(dk, SectorId.RegionLevel).ToString() == "F0.L10.r1023.c1023") { pick = k; break; }
                        }
                    }
                    if (pick >= 0 && pick + 2 < n)
                    {
                        PVec3 d0 = r.C.Chart.ToDir(r.C.X[pick], r.C.Z[pick]).Normalized();
                        PVec3 d1 = r.C.Chart.ToDir(r.C.X[pick + 2], r.C.Z[pick + 2]).Normalized();
                        PVec3 t = (d1 - d0 - d0 * PVec3.Dot(d1 - d0, d0)).Normalized();
                        pspawn.Dir = d0; pheading = t; pspawn.HeadingDeg = HeadingDegOf(d0, t); prep.headingDeg = pspawn.HeadingDeg;
                        Debug.Log("[planet-diag] p2road moved to F0.L10.r1023.c1023 station " + pick + "/" + n + " heading=" + pspawn.HeadingDeg.ToString("F1", CultureInfo.InvariantCulture));
                        break;
                    }
                }
            }
        }

        void PlanetAgentInit(CameraRig rig)
        {
#if !NIGHTRACER_RETAIL
            agentRig = rig; agentDrive = true;
#endif
            var diag = car.AddComponent<PlanetCarDiag>();
            diag.Init(car, adapter, rb, pview);
            StartCoroutine(PlanetLogStationsDelayed());
        }

        void PlanetAgentEnd()
        {
#if !NIGHTRACER_RETAIL
            agentDrive = false;
#endif
        }

        IEnumerator PlanetLogStationsDelayed()
        {
            yield return new WaitForSeconds(0.6f);
            var list = new List<WorldGenMap.EdgeCross>();
            float maxD = (float)Math.Min(pview.ColliderRadiusM - 25.0, 175.0);
            foreach (var src in PlanetRoad.AllMaps())
                src.Map.EdgeCrossings(src.Name, src.Ch, pview.Frame, maxD, list);
            var ic = CultureInfo.InvariantCulture;
            Debug.Log("[planet-diag] region=" + pview.Streamer.Info.CameraRegion + " maps=" + PlanetRoad.AllMaps().Length + " stations=" + list.Count);
            for (int i = 0; i < Math.Min(list.Count, 24); i++)
            {
                var c = list[i];
                Debug.Log(string.Format(ic,
                    "[planet-station] idx={0} edge={1} st={2} side={3} half={4:F2} ol={5:F2} road={6:F2},{7:F2},{8:F2} out={9:F3},{10:F3} start={11:F2},{12:F2},{13:F2} yaw={14:F1} yR={15:F3} yA={16:F3} ySi={17:F3} ySo={18:F3} yG05={19:F3} yG20={20:F3} stSh={21:F3} stAsp={22:F3}",
                    i, c.Edge, c.Station, c.Side, c.Half, c.Ol,
                    c.RoadPos.x, c.RoadPos.y, c.RoadPos.z, c.OutDir.x, c.OutDir.z,
                    c.StartPos.x, c.StartPos.y, c.StartPos.z, c.InwardYaw,
                    c.YRoad, c.YAsphaltEdge, c.YShoulderIn, c.YShoulderOut, c.YGrass05, c.YGrass20,
                    c.YShoulderOut - c.YGrass05, c.YAsphaltEdge - c.YGrass05));
            }
        }
    }

    public sealed class PlanetCarDiag : MonoBehaviour
    {
        GameObject car; VehiclePhysicsAdapter adapter; Rigidbody rb; PlanetView pview;
        bool loggedSettle; float lastHitLog;

        public void Init(GameObject c, VehiclePhysicsAdapter ad, Rigidbody r, PlanetView pv)
        {
            car = c; adapter = ad; rb = r; pview = pv;
            var ic = CultureInfo.InvariantCulture;
            var cols = car.GetComponentsInChildren<Collider>(true);
            var kv = car.GetComponent<Kn5CarVisual>();
            Debug.Log(string.Format(ic, "[planet-diag] car=\"{0}\" visual={1} colliders={2} mass={3:F1} com={4}",
                car.name, kv != null ? kv.Report.status : "none", cols.Length, rb.mass, rb.centerOfMass));
            foreach (var col in cols)
            {
                var mc = col as MeshCollider;
                Bounds mb = mc != null && mc.sharedMesh != null ? mc.sharedMesh.bounds : new Bounds();
                Debug.Log(string.Format(ic, "[planet-diag] col=\"{0}\" layer={1} convex={2} mesh=\"{3}\" verts={4} meshMin=({5:F3},{6:F3},{7:F3}) meshMax=({8:F3},{9:F3},{10:F3}) meshSize=({11:F3},{12:F3},{13:F3})",
                    col.name, col.gameObject.layer, mc != null && mc.convex,
                    mc != null && mc.sharedMesh != null ? mc.sharedMesh.name : "-",
                    mc != null && mc.sharedMesh != null ? mc.sharedMesh.vertexCount : 0,
                    mb.min.x, mb.min.y, mb.min.z, mb.max.x, mb.max.y, mb.max.z, mb.size.x, mb.size.y, mb.size.z));
            }
            if (adapter != null && adapter.Spec != null && adapter.Spec.Wheels != null)
            {
                for (int i = 0; i < adapter.Spec.Wheels.Length; i++)
                {
                    var w = adapter.Spec.Wheels[i];
                    Debug.Log(string.Format(ic, "[planet-diag] wheel[{0}] attach=({1:F3},{2:F3},{3:F3}) r={4:F3} rest={5:F3} travel={6:F3} restBottomY={7:F3}",
                        i, w.AttachmentBody.X, w.AttachmentBody.Y, w.AttachmentBody.Z, w.RadiusM, w.SuspensionRestLengthM, w.SuspensionTravelM,
                        w.AttachmentBody.Y - w.SuspensionRestLengthM - w.RadiusM));
                }
            }
        }

        void Update()
        {
            if (!loggedSettle && adapter != null && rb != null && rb.linearVelocity.magnitude < 0.2f && adapter.SuspensionLengths != null && Time.timeSinceLevelLoad > 1.0f)
            {
                loggedSettle = true;
                var ic = CultureInfo.InvariantCulture;
                int mask = ~(1 << VehiclePhysicsAdapter.CarLayer);
                RaycastHit hit;
                float groundY = UPhysics.Raycast(car.transform.position + Vector3.up * 2f, Vector3.down, out hit, 6f, mask) ? hit.point.y : float.NaN;
                var col = car.GetComponentInChildren<Collider>();
                float colMinY = col != null ? col.bounds.min.y : float.NaN;
                float[] sl = adapter.SuspensionLengths;
                Debug.Log(string.Format(ic, "[planet-diag] settled carY={0:F3} groundY={1:F3} rideHeight={2:F3} colWorldMinY={3:F3} colClearanceM={4:F3} susp=({5:F3},{6:F3},{7:F3},{8:F3})",
                    car.transform.position.y, groundY, car.transform.position.y - groundY, colMinY, colMinY - groundY,
                    sl[0], sl[1], sl[2], sl[3]));
            }
        }

        void OnCollisionEnter(Collision col) { LogHit("enter", col); }
        void OnCollisionStay(Collision col) { if (Time.unscaledTime - lastHitLog > 0.15f) LogHit("stay", col); }

        void LogHit(string kind, Collision col)
        {
            if (col.contactCount == 0) return;
            lastHitLog = Time.unscaledTime;
            var cp = col.GetContact(0);
            Vector3 localPt = car.transform.InverseTransformPoint(cp.point);
            var mc = cp.otherCollider as MeshCollider;
            string otherMesh = mc != null && mc.sharedMesh != null ? mc.sharedMesh.name : "-";
            var myMc = cp.thisCollider as MeshCollider;
            string myMesh = myMc != null && myMc.sharedMesh != null ? myMc.sharedMesh.name : "-";
            int mask = ~(1 << VehiclePhysicsAdapter.CarLayer);
            float roadY = float.NaN, secY = float.NaN;
            foreach (var h in UPhysics.RaycastAll(cp.point + Vector3.up * 5f, Vector3.down, 10f, mask))
            {
                if (h.collider.name == "road") roadY = h.point.y;
                else if (h.collider.name == "sector") secY = h.point.y;
            }
            var ic = CultureInfo.InvariantCulture;
            Debug.Log(string.Format(ic,
                "[planet-hit] kind={0} vKmh={1:F1} relV={2:F2} myCol=\"{3}\" myMesh=\"{4}\" hitCol=\"{5}\" hitLayer={6} hitMesh=\"{7}\" worldPt=({8:F2},{9:F2},{10:F2}) carLocalPt=({11:F3},{12:F3},{13:F3}) nrm=({14:F2},{15:F2},{16:F2}) roadY={17:F3} terrainY={18:F3} hitOverRibbon={19:F3} terrainOverRibbon={20:F3}",
                kind, rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f, col.relativeVelocity.magnitude,
                cp.thisCollider.name, myMesh, cp.otherCollider.name, cp.otherCollider.gameObject.layer, otherMesh,
                cp.point.x, cp.point.y, cp.point.z, localPt.x, localPt.y, localPt.z,
                cp.normal.x, cp.normal.y, cp.normal.z, roadY, secY, cp.point.y - roadY, secY - roadY));
        }
    }
}
