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
    // RG-225 rework 1: --stream-run grass-shots. The same three poses for each grass level (1920x1080, preset max, camera 1.2 m):
    //   meadow  = the densest grass spot within 300 m of p1 (probed on a grid, level high), pitch 6 deg down
    //   verge   = spawn p2road, along the road, verge in view
    //   forest  = a forest point with grass within 300 m of p2road (not the cube vertex of p2)
    // Files: <level>-<pose>.jpg in shots-<series>/. PlaceAt / PlanetStable / RenderShot / SaveShot come from Kn5TestRunner.PlanetShots.cs.
    public sealed partial class Kn5TestRunner
    {
        const double GrassProbeRangeM = 240.0, GrassProbeStepM = 60.0;

        IEnumerator PlanetGrassShotsRun()
        {
            string dir = Path.Combine(reportDir, "shots-" + series); Directory.CreateDirectory(dir);
            shotW = 1920; shotH = 1080;
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            cam.aspect = 16f / 9f;
            if (pview.Grass == null) { Check("RG-225 grass-shots: grass layer present", false, "pview.Grass is null (--planet-grass 0 or a low preset)"); Destroy(shotRt); Destroy(shotTex); yield break; }

            GrassLevel startLevel = PlanetGrassQuality.Level;
            PlanetGrassQuality.Set(GrassLevel.High);   // probing level: dense enough, below the Ultra cap

            // 1) p1 meadow
            PlanetSpawn p1; PlanetSpawn.Find("p1", out p1); PVec3 d1 = p1.Dir.Normalized(), h1 = p1.Heading();
            pview.Rebase(d1); MagentaOn(false);
            PVec3 meadowDir = d1; int meadowScore = -1; int probes = 0;
            yield return GrassProbe(d1, h1, false, (pd, sc, n) => { meadowDir = pd; meadowScore = sc; probes = n; });
            prep.rows.Add("RG-225 meadow: best of " + probes + " probes " + DirText(meadowDir) + ", " + meadowScore + " tufts within 25 m (level high)");

            // 2) p2road verge + p2 forest
            PlanetSpawn p2r; PlanetSpawn.Find("p2road", out p2r); PVec3 d2 = p2r.Dir.Normalized(), h2 = p2r.Heading();
            pview.Rebase(d2); MagentaOn(false);
            PVec3 forestDir = d2; int forestScore = -1; int fprobes = 0;
            yield return GrassProbe(d2, h2, true, (pd, sc, n) => { forestDir = pd; forestScore = sc; fprobes = n; });
            prep.rows.Add("RG-225 forest: best of " + fprobes + " probes " + DirText(forestDir) + ", " + forestScore + " tufts within 25 m (level high)");

            var poses = new List<object[]>
            {
                new object[] { "p1-meadow", d1, meadowDir, h1, 1.2, 6.0 },
                new object[] { "p2road-verge", d2, d2, h2, 1.2, 4.0 },
                new object[] { "p2-forest", d2, forestDir, h2, 1.2, 4.0 },
            };
            int shots = 0; string lastCentre = "";
            foreach (object[] e in poses)
            {
                string name = (string)e[0]; PVec3 centre = (PVec3)e[1], pd = (PVec3)e[2], hd = (PVec3)e[3]; double alt = (double)e[4], pitch = (double)e[5];
                if (DirText(centre) != lastCentre) { pview.Rebase(centre); lastCentre = DirText(centre); }
                MagentaOn(false);
                PVec3 hh = (hd - pd * PVec3.Dot(hd, pd)).Normalized();
                PlaceAt(pd, hh, alt, pitch); double st = -1; yield return PlanetStable(240, 12, v => st = v);
                for (int q = 0; q < 6; q++) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                double th;
                if (pview.TerrainH(pd, out th))   // stand on the benched mesh (the natural height is underground in a road cut)
                {
                    double pr = pitch * Math.PI / 180.0;
                    PlaceCamera(pd * (CubeSphere.Radius + th + alt), hh * Math.Cos(pr) - pd * Math.Sin(pr));
                }
                for (GrassLevel lv = GrassLevel.Low; lv <= GrassLevel.Ultra; lv++)
                {
                    PlanetGrassQuality.Set(lv);
                    yield return GrassSettle(60);
                    Color32[] px = null; yield return RenderShot(c => px = c);
                    string file = PlanetGrassQuality.Table[(int)lv].Name + "-" + name + ".jpg";
                    SaveShot(Path.Combine(dir, file), px); shots++;
                    string row = "RG-225 " + file + ": tufts " + pview.Grass.Instances + " (<25 m " + pview.Grass.NearCount + "), grass tris " + pview.Grass.Triangles + ", settle " + (st < 0 ? "TIMEOUT" : F1(st) + " s") + " [" + file + "]";
                    prep.shots.Add(row); prep.rows.Add(row);
                }
            }
            PlanetGrassQuality.Set(startLevel);
            Check("RG-225 grass-shots: 12 shots (4 levels x 3 poses)", shots == 12, shots + " shots in " + dir);
            Destroy(shotRt); Destroy(shotTex);
        }

        static string DirText(PVec3 d) { return "(" + d.X.ToString("R", CultureInfo.InvariantCulture) + ", " + d.Y.ToString("R", CultureInfo.InvariantCulture) + ", " + d.Z.ToString("R", CultureInfo.InvariantCulture) + ")"; }

        // frames until the grass worker caches are built and the tuft count has stopped changing (or the frame limit)
        IEnumerator GrassSettle(int maxFrames)
        {
            int last = -1, same = 0; var sw = Stopwatch.StartNew();
            for (int k = 0; k < maxFrames * 4 && sw.Elapsed.TotalSeconds < 25.0; k++)   // worker builds take wall time, not frames
            {
                pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null;
                bool ok = pview.Grass.Ready && pview.Grass.Instances == last;
                same = ok ? same + 1 : 0; last = pview.Grass.Instances;
                if (same >= 6) yield break;
            }
        }

        // grid of probe points (+-240 m, 60 m step) around centre; score = tufts within 25 m of the camera. forest: forest cover >= 0.5, else forest < 0.2
        IEnumerator GrassProbe(PVec3 centre, PVec3 heading, bool forest, Action<PVec3, int, int> done)
        {
            var surf = PlanetColors.Surface(pSeed, pProfile);
            PVec3 n0 = centre.Normalized(), e, nn; CubeSphere.TangentAxes(SectorId.At(n0).Face, n0, out e, out nn);
            PVec3 best = n0; int bestScore = -1, count = 0;
            for (double dy = -GrassProbeRangeM; dy <= GrassProbeRangeM + 0.1; dy += GrassProbeStepM)
                for (double dx = -GrassProbeRangeM; dx <= GrassProbeRangeM + 0.1; dx += GrassProbeStepM)
                {
                    if (dx * dx + dy * dy > 300.0 * 300.0) continue;
                    PVec3 pd = (n0 + (e * dx + nn * dy) / CubeSphere.Radius).Normalized();
                    var s = surf.Sample(pd);
                    if (s.HeightM < 4.0) continue;
                    if (forest ? s.Forest < 0.5 : s.Forest > 0.2) continue;
                    PVec3 hh = (heading - pd * PVec3.Dot(heading, pd)).Normalized();
                    PlaceAt(pd, hh, 1.2, 6.0);
                    yield return PlanetStable(40, 3, v => { });
                    yield return GrassSettle(40);
                    count++;
                    int sc = pview.Grass.NearCount;
                    if (sc > bestScore) { bestScore = sc; best = pd; }
                }
            done(best, bestScore, count);
        }
    }
}
