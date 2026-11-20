using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NightRacer.PlanetViewer;
using UnityEngine;
using PVec3 = WhatIf.Planet.Vec3;
using WhatIf.Planet;

namespace NightRacer.Kn5Test
{
    // RG-179: scripted shots of the planet viewer: v4 seam dropouts (magenta clear colour, both emit modes) and v5 far layer shots at P3 (+ P1 / P2 shots for the repo).
    //   --stream-run shots|agent  [--planet-do seams|shots|all (default all)]  [--planet-seam-sites fc,p2,p2e]  [--planet-seam-alts 5,120,600]  [--planet-shot-w 960]
    public sealed partial class Kn5TestRunner
    {
        RenderTexture shotRt; Texture2D shotTex; int shotW = 960, shotH = 540;

        IEnumerator PlanetShotsRun()
        {
            string dir = Path.Combine(reportDir, "shots-" + series); Directory.CreateDirectory(dir);
            string what = Arg("--planet-do", "all");
            shotW = int.Parse(Arg("--planet-shot-w", "960"), CultureInfo.InvariantCulture); shotH = shotW * 9 / 16;
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            cam.aspect = 16f / 9f;
            if (what == "seams" || what == "all") yield return PlanetSeams(dir);
            if (what == "shots" || what == "all") yield return PlanetFarShots(dir);
            if (what == "orbit" || what == "all") yield return PlanetOrbitShots(dir);
            if (what == "roads") yield return PlanetRoadShots(dir);
            if (what == "roadcheck") yield return PlanetRoadCheckRun(dir);
            if (what == "houses") yield return PlanetHouseShots(dir);
            Destroy(shotRt); Destroy(shotTex);
        }

        // wait until the streamer has nothing left to fetch around the camera
        IEnumerator PlanetStable(double timeoutS, int frames, Action<double> done)
        {
            var sw = Stopwatch.StartNew(); int stable = 0;
            while (sw.Elapsed.TotalSeconds < timeoutS)
            {
                pview.Tick(cam.transform.position, cam.transform.position, Math.Max(0.001, Time.unscaledDeltaTime), true);
                var i = pview.Streamer.Info;
                bool ok = i.NotReadyIn600 == 0 && i.FarRequests == 0 && i.WaitingForRegion600 == 0 && pview.Streamer.Near.Count == pview.SectorObjects;
                stable = ok ? stable + 1 : 0;
                if (stable >= frames) { done(sw.Elapsed.TotalSeconds); yield break; }
                yield return null;
            }
            prep.settleTimeouts++; done(-1);
        }

        void PlaceAt(PVec3 dir, PVec3 heading, double altM, double pitchDeg)
        {
            double g = PlanetColors.Surface(pSeed, pProfile).Height(dir.Normalized()); PVec3 d = dir.Normalized();
            PVec3 pos = d * (CubeSphere.Radius + Math.Max(g, 0.0) + altM);
            double p = pitchDeg * Math.PI / 180.0; PVec3 fwd = heading * Math.Cos(p) - d * Math.Sin(p);
            AdaptCamera(altM);
            PlaceCamera(pos, fwd);
        }

        IEnumerator RenderShot(Action<Color32[]> got)
        {
            yield return new WaitForEndOfFrame();
            cam.targetTexture = shotRt; cam.Render(); cam.targetTexture = null;
            RenderTexture.active = shotRt; shotTex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0); shotTex.Apply(false); RenderTexture.active = null;
            got(shotTex.GetPixels32());
        }

        void SaveShot(string path, Color32[] px)
        {
            var small = new Texture2D(1920, 1080, TextureFormat.RGBA32, false); small.SetPixels32(px); small.Apply(false);
            var rt = RenderTexture.GetTemporary(shotW, shotH, 0); Graphics.Blit(small, rt); var prev = RenderTexture.active; RenderTexture.active = rt;
            var t2 = new Texture2D(shotW, shotH, TextureFormat.RGB24, false); t2.ReadPixels(new Rect(0, 0, shotW, shotH), 0, 0); t2.Apply(false); RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(path, ImageConversion.EncodeToJPG(t2, 82)); Destroy(small); Destroy(t2);
        }

        // RG-183: magenta pixels where the view ray hits the sea-level sphere (exact: angle between the ray and the nadir < asin(R / D) minus 0.15 deg). The v0 count compared against a straight horizon row (+6 px),
        // but the horizon is a circle on screen and drops towards the image edges: the 2868 px "holes" of RG-179 p3 5000 m (and 3.4-3.6 k px at 5 km in o1) were that artefact.
        int CountMagenta(Color32[] px, double altAboveSeaM, double pitchDeg)
        {
            PVec3 c0 = new PVec3(0, 0, 0); Vector3 centre = pview.Frame.ToUnity(c0); Vector3 camP = cam.transform.position; Vector3 nadir = (centre - camP).normalized; double D = (centre - camP).magnitude;
            double r = CubeSphere.Radius; double lim = Math.Asin(Math.Min(1.0, r / Math.Max(D, r))) - 0.15 * Math.PI / 180.0; double cosLim = Math.Cos(lim);
            double halfFov = cam.fieldOfView * 0.5 * Math.PI / 180.0; int h = 1080, w = 1920, n = 0; double f = h * 0.5 / Math.Tan(halfFov);
            Vector3 right = cam.transform.right, up = cam.transform.up, fwd = cam.transform.forward;
            for (int y = 0; y < h; y++)
            {
                int o = y * w; double dy = (y + 0.5 - h * 0.5) / f;
                for (int x = 0; x < w; x++)
                {
                    Color32 c = px[o + x]; if (!(c.r > 200 && c.b > 200 && c.g < 70)) continue;
                    double dx = (x + 0.5 - w * 0.5) / f; Vector3 ray = (right * (float)dx + up * (float)dy + fwd).normalized;
                    if (Vector3.Dot(ray, nadir) >= cosLim) n++;
                }
            }
            return n;
        }

        IEnumerator PlanetSeams(string dir)
        {
            string[] sites = Arg("--planet-seam-sites", "fc,p2,p2e").Split(','); var alts = new List<double>();
            foreach (string a in Arg("--planet-seam-alts", "5,120,600").Split(',')) alts.Add(double.Parse(a, CultureInfo.InvariantCulture));
            double pitch = 6.0; MagentaOn(true); int total = 0, bad = 0;
            foreach (string sname in sites)
            {
                PlanetSpawn sp; if (!PlanetSpawn.Find(sname.Trim(), out sp)) { prep.seam.Add("site " + sname + " unknown"); continue; }
                PVec3 d = sp.Dir.Normalized(), hd = sp.Heading();
                pview.Rebase(d);
                PlaceAt(d, hd, alts[0], pitch);
                double st = -1; yield return PlanetStable(240, 12, v => st = v);
                prep.seam.Add("site " + sp.Name + " (" + sp.Why + "): settled " + (st >= 0 ? F1(st) + " s" : "TIMEOUT") + ", sectors " + pview.SectorObjects + ", far nodes " + pview.FarObjects);
                foreach (EmitMode mode in new[] { EmitMode.Own, EmitMode.Shared })
                {
                    pview.SetMode(mode);
                    foreach (double alt in alts)
                    {
                        PlaceAt(d, hd, alt, pitch); double st2 = -1; yield return PlanetStable(120, 8, v => st2 = v);
                        for (int k = 0; k < 4; k++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                        Color32[] px = null; yield return RenderShot(c => px = c);
                        double sea = (pview.CamPlanet.Length - CubeSphere.Radius); int n = CountMagenta(px, sea, pitch); total++; if (n > 0) bad++;
                        string tag = sp.Name + "-" + mode.ToString().ToLowerInvariant() + "-" + ((int)alt) + "m"; string file = n > 0 || alt == alts[alts.Count - 1] ? "seam-" + tag + ".jpg" : null;
                        if (file != null) SaveShot(Path.Combine(dir, file), px);
                        prep.seam.Add("v4 " + tag + ": " + n + " magenta px below the horizon" + (st2 < 0 ? " (settle timeout)" : "") + (file != null ? " [" + file + "]" : ""));
                    }
                }
                pview.SetMode(prep.emit == "shared" ? EmitMode.Shared : EmitMode.Own);
            }
            MagentaOn(false);
            Check("v4: seam dropouts (magenta clear colour) = 0 on " + total + " captures", bad == 0, bad + " of " + total + " captures with magenta pixels below the horizon");
        }

        /// <summary>One-off diagnostic for the cube-vertex hole: near set vs wanted vs integrated, far node masks by level (read-only on the library state).</summary>
        string PlanetDiag()
        {
            var sb = new System.Text.StringBuilder();
            var near = pview.Streamer.Near.Sectors; int wanted = 0, wantedNear = 0, missing = 0; var ids = new List<string>();
            foreach (var w in pview.Streamer.Wanted) { wanted++; if (near.Contains(w.Id)) wantedNear++; }
            sb.Append("Near.Count " + near.Count + ", Wanted " + wanted + " (in Near " + wantedNear + "), sector objects " + pview.SectorObjects + ", prepared " + pview.PreparedCount);
            foreach (var id in near) { if (ids.Count < 24) ids.Add(id.ToString()); }
            sb.Append("; near ids [" + string.Join(" ", ids) + "]");
            var nodes = pview.Streamer.Selection.Nodes; var masks = new Dictionary<string, int>(); int full = 0, partial = 0, unbuilt = 0;
            for (int i = 0; i < nodes.Count; i++) { if (!nodes[i].Node.Built) unbuilt++; else if (nodes[i].Mask == 0xFFFF) full++; else partial++; string k = "0x" + nodes[i].Mask.ToString("X4"); int c; masks.TryGetValue(k, out c); masks[k] = c + 1; }
            sb.Append("; far nodes " + nodes.Count + " (hidden by full mask " + full + ", drawn " + partial + ", unbuilt " + unbuilt + "); masks:");
            foreach (var kv in masks) sb.Append(" " + kv.Key + "x" + kv.Value);
            return sb.ToString();
        }

        // RG-183 o1: the planet from orbit down to the ground, over P1 and P2. Altitudes in km above ground; nadir view from 2000 km up, then the pitch falls.
        IEnumerator PlanetOrbitShots(string dir)
        {
            double[] altKm = { 20000, 2000, 200, 20, 5, 1 }; double[] pitch = { 90, 90, 70, 45, 30, 20 }; int total = 0, bad = 0;
            foreach (string sn in new[] { "p1", "p2" })
            {
                PlanetSpawn sp; PlanetSpawn.Find(sn, out sp); PVec3 d = sp.Dir.Normalized(), hd = sp.Heading(); pview.Rebase(d);
                for (int k = 0; k < altKm.Length; k++)
                {
                    double alt = altKm[k] * 1000.0; string tag = "orbit-" + sn + "-" + (altKm[k] >= 1 ? ((int)altKm[k]) + "km" : "x");
                    MagentaOn(false);
                    PlaceAt(d, hd, alt, pitch[k]); double st = -1; yield return PlanetStable(300, 12, v => st = v);
                    for (int q = 0; q < 4; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                    int nodes = pview.Streamer.Selection.Nodes.Count, draws = pview.Draws; long tris = pview.Triangles; double sea = pview.CamPlanet.Length - CubeSphere.Radius;
                    Color32[] px = null; yield return RenderShot(c => px = c); SaveShot(Path.Combine(dir, tag + ".jpg"), px);
                    MagentaOn(true); yield return null; Color32[] mp = null; yield return RenderShot(c => mp = c); MagentaOn(false);
                    int holes = CountMagenta(mp, sea, pitch[k]); total++; if (holes > 0) bad++;
                    string row = "o1 " + tag + ": alt " + F1(alt / 1000.0) + " km, pitch " + F1(pitch[k]) + ", nodes " + nodes + ", draws " + draws + " (sectors " + pview.SectorObjects + " + far " + pview.FarObjects + "), tris " + tris + ", magenta px " + holes + (st < 0 ? " [settle timeout]" : "") + " [" + tag + ".jpg]";
                    prep.shots.Add(row); prep.rows.Add(row);
                    if (holes > 1000) prep.rows.Add("o1 diag " + tag + ": " + PlanetDiag());
                }
            }
            Check("o1: orbit shots without magenta (holes) on " + total + " captures", bad == 0, bad + " of " + total + " captures with magenta pixels");
        }

        // RG-183 r1: road shots: the city street at P1 (street level + air), and the middle of a routed corridor
        IEnumerator PlanetRoadShots(string dir)
        {
            PlanetSpawn sp; PlanetSpawn.Find("p1", out sp); PVec3 d = sp.Dir.Normalized(), hd = sp.Heading(); pview.Rebase(d);
            var list = new List<object[]> { new object[] { "r1-p1-street", d, hd, 1.7, 0.0 }, new object[] { "r1-p1-air50", d, hd, 50.0, 25.0 }, new object[] { "r1-p1-air200", d, hd, 200.0, 40.0 } };
            PVec3 cd, ch; bool ok = pview.CorridorSpot(d, out cd, out ch);
            if (ok) { list.Add(new object[] { "r1-corridor-street", cd, ch, 1.7, 0.0 }); list.Add(new object[] { "r1-corridor-air60", cd, ch, 60.0, 15.0 }); list.Add(new object[] { "r1-corridor-air300", cd, ch, 300.0, 45.0 }); }
            else prep.rows.Add("r1: no routed corridor > 3 km found near P1");
            foreach (object[] e in list)
            {
                string name = (string)e[0]; PVec3 pd = (PVec3)e[1], ph = (PVec3)e[2]; double alt = (double)e[3], pitch = (double)e[4];
                pview.Rebase(pd); MagentaOn(false);
                PlaceAt(pd, ph, alt, pitch); double st = -1; yield return PlanetStable(240, 12, v => st = v);
                for (int q = 0; q < 4; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                Color32[] px = null; yield return RenderShot(c => px = c); SaveShot(Path.Combine(dir, name + ".jpg"), px);
                string row = "r1 " + name + ": alt " + F1(alt) + " m, pitch " + F1(pitch) + (st < 0 ? " [settle timeout]" : "") + " [" + name + ".jpg]"; prep.shots.Add(row); prep.rows.Add(row);
            }
        }

        // RG-187 rework 1: the road check without a ride + the shots of the rework: P1 street / air, a routed corridor at driver height and from the air (P1 and P2: the forest road), the shore of a lake near P1 and P2.
        // Rows: PlanetRoad.Summary (bake costs, bench, lakes), pview.RoadCheck (wheel-track steps, terrain above the ribbon), lake counts. Poses are logged as planet directions so a spawn can be added.
        static double HeadingDegOf(PVec3 d, PVec3 h) { PVec3 n = d.Normalized(), e, nn; CubeSphere.TangentAxes(SectorId.At(n).Face, n, out e, out nn); return Math.Atan2(PVec3.Dot(h, nn), PVec3.Dot(h, e)) * 180.0 / Math.PI; }

        IEnumerator PlanetRoadCheckRun(string dir)
        {
            bool origCols = pview.Colliders, origBake = pview.BakeThread;
            pview.Colliders = true; pview.BakeThread = false;
            var list = new List<object[]>(); int checkedSites = 0, failSites = 0; long checkSamples = 0; string failText = "";
            foreach (string sn in new[] { "p1", "p2" })
            {
                PlanetSpawn sp; PlanetSpawn.Find(sn, out sp); PVec3 d = sp.Dir.Normalized(), hd = sp.Heading();
                list.Add(new object[] { "r1-" + sn + "-street", d, hd, 1.7, 0.0 }); list.Add(new object[] { "r1-" + sn + "-air50", d, hd, 50.0, 25.0 });
                PVec3 cd, ch; if (pview.CorridorSpot(d, out cd, out ch)) { list.Add(new object[] { "r1-" + sn + "-corridor-driver", cd, ch, 1.7, 0.0 }); list.Add(new object[] { "r1-" + sn + "-corridor-air60", cd, ch, 60.0, 15.0 }); }
                else prep.rows.Add("r1: no routed corridor > 3 km in the region of " + sn);
                PVec3 ld, lh; if (pview.LakeSpot(d, 30000, out ld, out lh)) { list.Add(new object[] { "r1-" + sn + "-lake-shore", ld, lh, 1.7, 0.0 }); list.Add(new object[] { "r1-" + sn + "-lake-air25", ld, lh, 25.0, 12.0 }); }
                else prep.rows.Add("r1: no lake within 30 km of " + sn);
            }
            PlanetSpawn p2r; if (PlanetSpawn.Find("p2road", out p2r)) { list.Add(new object[] { "r1-p2road-closeup", p2r.Dir.Normalized(), p2r.Heading(), 1.7, 0.0 }); list.Add(new object[] { "r1-p2road-forest-300m", p2r.Dir.Normalized(), p2r.Heading(), 120.0, 22.0 }); }
            PlanetSpawn p2s; if (PlanetSpawn.Find("p2", out p2s)) { list.Add(new object[] { "r1-p2-forest-air300", p2s.Dir.Normalized(), p2s.Heading(), 300.0, 25.0 }); }
            PVec3 od, oh;
            if (pview.OverpassSpot(new RegionId(2, 10, 605, 684), out od, out oh))
            {
                list.Add(new object[] { "r1-p1-overpass-driver", od, oh, 1.7, 0.0 });
                list.Add(new object[] { "r1-p1-overpass-air45", od, oh, 45.0, 22.0 });
            }
            else prep.rows.Add("r1 RG-206: no overpass bridge found in F2.L10.r605.c684");
            foreach (object[] e in list)
            {
                string name = (string)e[0]; PVec3 pd = (PVec3)e[1], ph = (PVec3)e[2]; double alt = (double)e[3], pitch = (double)e[4];
                pview.Rebase(pd); MagentaOn(false);
                PlaceAt(pd, ph, alt, pitch); double st = -1; yield return PlanetStable(240, 12, v => st = v);
                for (int q = 0; q < 6; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                double th; if (alt < 5.0 && pview.TerrainH(pd.Normalized(), out th)) { PVec3 dd = pd.Normalized(); double pr = pitch * Math.PI / 180.0; PlaceCamera(dd * (CubeSphere.Radius + th + alt), ph * Math.Cos(pr) - dd * Math.Sin(pr)); for (int q = 0; q < 3; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; } }   // the camera stands on the benched mesh (PlaceAt uses the natural height: under a road cut that is underground)
                Color32[] px = null; yield return RenderShot(c => px = c); SaveShot(Path.Combine(dir, name + ".jpg"), px);
                string vegInfo = ", draws " + pview.Draws + " (veg " + pview.VegDraws + "), tris " + pview.Triangles + " (veg " + pview.VegTriangles + ")";
                string row = "r1 " + name + ": dir (" + pd.X.ToString("R", CultureInfo.InvariantCulture) + ", " + pd.Y.ToString("R", CultureInfo.InvariantCulture) + ", " + pd.Z.ToString("R", CultureInfo.InvariantCulture) + ") heading (" + ph.X.ToString("F4", CultureInfo.InvariantCulture) + ", " + ph.Y.ToString("F4", CultureInfo.InvariantCulture) + ", " + ph.Z.ToString("F4", CultureInfo.InvariantCulture) + "), heading deg " + HeadingDegOf(pd, ph).ToString("F1", CultureInfo.InvariantCulture) + ", alt " + F1(alt) + " m, pitch " + F1(pitch) + vegInfo + (st < 0 ? " [settle timeout]" : "") + " [" + name + ".jpg]";
                prep.shots.Add(row); prep.rows.Add(row);
                // the check runs at every site, over the sectors integrated there (maps accumulate, the samples are counted once per run: the last run covers the union that is still loaded)
                bool pass; int smp; string rc = pview.RoadCheck(out pass, out smp); prep.rows.Add("r1 check at " + name + ": " + rc);
                if (smp > 0) { checkedSites++; checkSamples += smp; if (!pass) { failSites++; failText += name + ": " + rc + " | "; } }
            }
            prep.rows.Add("r1 " + PlanetRoad.Summary());
            Check("r1: road feel (wheel-track step < 0.20 m, terrain never above the ribbon) on " + checkedSites + " sites with samples", checkedSites > 0 && failSites == 0, checkedSites + " sites, " + checkSamples + " samples, failing sites " + failSites + " " + failText);
            Check("r1 RG-192: lake cells: 0 non-lake vertices below the water level - 0.05 m", PlanetRoad.ShoreN > 0 && PlanetRoad.ShoreMinM >= -0.05, PlanetRoad.ShoreN + " shore-ring vertices, lowest " + PlanetRoad.ShoreMinM.ToString("F3", CultureInfo.InvariantCulture) + " m vs the level; bed lowered by the clamp " + PlanetRoad.BedLowered + " vertices");
            Check("r1: lake bed below the water surface on every lake vertex", PlanetRoad.LakeBad == 0 && PlanetRoad.LakeVerts > 0, PlanetRoad.LakeVerts + " lake vertices, " + PlanetRoad.LakeBad + " with the bed at or above the level");
            pview.Colliders = origCols; pview.BakeThread = origBake;
        }

        IEnumerator PlanetFarShots(string dir)
        {
            // name, spawn, altitude (m above ground), pitch down (deg), heading override (deg, NaN = spawn heading)
            var list = new List<object[]>
            {
                new object[] { "p1-street", "p1", 1.7, 0.0, double.NaN }, new object[] { "p1-air50", "p1", 50.0, 4.0, double.NaN },
                new object[] { "p2-ground", "p2", 1.7, 0.0, double.NaN }, new object[] { "p2-air50", "p2", 50.0, 4.0, double.NaN },
                new object[] { "p3-1.2m", "p2", 1.2, 0.0, double.NaN }, new object[] { "p3-50m", "p2", 50.0, 3.0, double.NaN },
                new object[] { "p3-1000m", "p2", 1000.0, 8.0, double.NaN }, new object[] { "p3-5000m", "p2", 5000.0, 14.0, double.NaN },
            };
            string lastSpawn = "";
            foreach (object[] e in list)
            {
                string name = (string)e[0], sn = (string)e[1]; double alt = (double)e[2], pitch = (double)e[3];
                PlanetSpawn sp; PlanetSpawn.Find(sn, out sp); PVec3 d = sp.Dir.Normalized(), hd = sp.Heading();
                if (sn != lastSpawn) { pview.Rebase(d); lastSpawn = sn; }
                MagentaOn(false);
                PlaceAt(d, hd, alt, pitch); double st = -1; yield return PlanetStable(240, 12, v => st = v);
                // frame time with the planet layer running: 90 frames
                var ms = new List<double>(); for (int k = 0; k < 90; k++) { yield return null; pview.Tick(cam.transform.position, cam.transform.position, Time.unscaledDeltaTime, false); ms.Add(Time.unscaledDeltaTime * 1000.0); }
                ms.Sort(); double mean = 0; foreach (double x in ms) mean += x; mean /= ms.Count;
                int nodes = pview.Streamer.Selection.Nodes.Count, draws = pview.Draws; long tris = pview.Triangles; double sea = pview.CamPlanet.Length - CubeSphere.Radius;
                Color32[] px = null; yield return RenderShot(c => px = c); SaveShot(Path.Combine(dir, name + ".jpg"), px);
                MagentaOn(true); yield return null; Color32[] mp = null; yield return RenderShot(c => mp = c); int holes = CountMagenta(mp, sea, pitch); MagentaOn(false);
                string row = "v5 " + name + ": alt " + F1(alt) + " m, nodes selected " + nodes + ", drawn objects " + draws + " (sectors " + pview.SectorObjects + " + far " + pview.FarObjects + "), triangles " + tris + ", frame mean " + F2(mean) + " ms / P95 " + F2(ms[(int)(ms.Count * 0.95) - 1]) + " ms, holes (magenta px below the horizon) " + holes + (st < 0 ? " [settle timeout]" : "");
                prep.shots.Add(row); prep.rows.Add(row);
                if (holes > 1000) prep.rows.Add("v5 diag " + name + ": " + PlanetDiag());
                if (name.StartsWith("p3")) Check("v5: " + name + " no holes at the near/far border", holes == 0, holes + " magenta px");
            }
        }

        // RG-194: procedural house shots: P1 street at driver height, P1 from 50 m (8+ variants), and a close-up of 3 different houses.
        IEnumerator PlanetHouseShots(string dir)
        {
            PlanetSpawn sp; PlanetSpawn.Find("p1", out sp); PVec3 d = sp.Dir.Normalized(), hd = sp.Heading();
            pview.Rebase(d);
            MagentaOn(false);
            PlaceAt(d, hd, 50.0, 28.0);
            double st = -1; yield return PlanetStable(240, 12, v => st = v);
            for (int q = 0; q < 6; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }

            // 1) P1 from 50 m
            Color32[] px50 = null; yield return RenderShot(c => px50 = c); SaveShot(Path.Combine(dir, "h1-p1-50m.jpg"), px50);
            int hDraws50 = pview.Scatter != null ? pview.Scatter.Houses.DrawCallsLast : 0;
            int hTris50 = pview.Scatter != null ? pview.Scatter.Houses.TrianglesLast : 0;
            int hInst50 = pview.Scatter != null ? pview.Scatter.Houses.InstancesLast : 0;
            string row50 = "h1 h1-p1-50m: alt 50.0 m, houses " + hInst50 + ", house draws " + hDraws50 + ", house tris " + hTris50 + " [h1-p1-50m.jpg]";
            prep.shots.Add(row50); prep.rows.Add(row50);

            // Find houses near the camera to place driver-height street & 3-house close-up poses
            var houses = new List<Vector3>();
            var houseDirs = new List<Vector3>();
            if (pview.Scatter != null)
            {
                var mats = new List<Matrix4x4>();
                pview.Scatter.Houses.GetNearHouses(cam.transform.position, 220f, mats);
                for (int i = 0; i < mats.Count; i++)
                {
                    Vector3 wp = mats[i].GetColumn(3);
                    Vector3 toStreet = mats[i].MultiplyVector(-Vector3.forward);
                    toStreet.y = 0f;
                    houses.Add(wp);
                    houseDirs.Add(toStreet.sqrMagnitude > 1e-4f ? toStreet.normalized : Vector3.forward);
                }
            }

            // 2) P1 street at driver height (1.7 m) with clear view along houses
            Vector3 streetCam = cam.transform.position;
            Vector3 streetFwd = cam.transform.forward;
            if (houses.Count > 0)
            {
                Vector3 h0 = houses[0], ts = houseDirs[0];
                Vector3 along = Vector3.Cross(Vector3.up, ts).normalized;
                streetCam = h0 + ts * 12f - along * 14f;
                streetCam.y = h0.y + 1.7f;
                streetFwd = ((h0 + Vector3.up * 2.2f) - streetCam).normalized;
            }
            cam.transform.SetPositionAndRotation(streetCam, Quaternion.LookRotation(streetFwd, Vector3.up));
            AdaptCamera(1.7);
            for (int q = 0; q < 6; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
            Color32[] pxSt = null; yield return RenderShot(c => pxSt = c); SaveShot(Path.Combine(dir, "h1-p1-street.jpg"), pxSt);
            int hDrawsSt = pview.Scatter != null ? pview.Scatter.Houses.DrawCallsLast : 0;
            int hTrisSt = pview.Scatter != null ? pview.Scatter.Houses.TrianglesLast : 0;
            string rowSt = "h1 h1-p1-street: alt 1.7 m, house draws " + hDrawsSt + ", house tris " + hTrisSt + " [h1-p1-street.jpg]";
            prep.shots.Add(rowSt); prep.rows.Add(rowSt);

            // 3) Close-up of 3 different houses (find 3 houses closest to each other)
            Vector3 cuCam = streetCam, cuFwd = streetFwd;
            if (houses.Count >= 3)
            {
                int bestA = 0, bestB = 1, bestC = 2; float bestSpan = 1e9f;
                for (int a = 0; a < houses.Count; a++)
                    for (int b = a + 1; b < houses.Count; b++)
                        for (int c = b + 1; c < houses.Count; c++)
                        {
                            float span = (houses[a] - houses[b]).magnitude + (houses[b] - houses[c]).magnitude + (houses[a] - houses[c]).magnitude;
                            if (span < bestSpan) { bestSpan = span; bestA = a; bestB = b; bestC = c; }
                        }
                Vector3 mid = (houses[bestA] + houses[bestB] + houses[bestC]) / 3f;
                Vector3 avgStreet = (houseDirs[bestA] + houseDirs[bestB] + houseDirs[bestC]).normalized;
                if (avgStreet.sqrMagnitude < 0.1f) avgStreet = Vector3.forward;
                cuCam = mid + avgStreet * 26f + Vector3.up * 5.5f;
                cuFwd = (mid + Vector3.up * 2.2f - cuCam).normalized;
            }
            cam.transform.SetPositionAndRotation(cuCam, Quaternion.LookRotation(cuFwd, Vector3.up));
            AdaptCamera(5.5);
            for (int q = 0; q < 6; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
            Color32[] pxCu = null; yield return RenderShot(c => pxCu = c); SaveShot(Path.Combine(dir, "h1-closeup-3houses.jpg"), pxCu);
            int hDrawsCu = pview.Scatter != null ? pview.Scatter.Houses.DrawCallsLast : 0;
            int hTrisCu = pview.Scatter != null ? pview.Scatter.Houses.TrianglesLast : 0;
            string rowCu = "h1 h1-closeup-3houses: house draws " + hDrawsCu + ", house tris " + hTrisCu + " [h1-closeup-3houses.jpg]";
            prep.shots.Add(rowCu); prep.rows.Add(rowCu);
            if (pview.Scatter != null) prep.rows.Add("h1 " + pview.Scatter.Houses.Describe());
        }
    }
}
