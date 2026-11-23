using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NightRacer.PlanetViewer;
using UnityEngine;
using PVec3 = WhatIf.Planet.Vec3;
using WhatIf.Planet;

namespace NightRacer.Kn5Test
{
    // RG-230 vegetation lab (wiki/concept/veg-lab.md):
    //   --planet-veg-lab [lab.json]      any planet car run (agent / manual / drive): the planet scatter is replaced by the lab layout of tools/veg-lab/lab.json,
    //                                    the car spawns at the lab spawn pose (road strip at the meadow edge, heading into the dense forest). veg.* agent port commands.
    //   --planet-veg-lab-bench [lab.json] (= --stream-run veg-lab-bench): fixed poses x layer configurations (+ a per-species pass), CSV + JSON in the report dir,
    //                                    one 1080p JPG per pose (configuration "all") in shots-<series>/. Exclusive fullscreen like the other measured planet runs.
    public sealed partial class Kn5TestRunner
    {
        bool vegLab; VegLabConfig vegLabCfg; PVec3 vegLabAnchor; string vegLabPath, vegLabNote; PlanetVegLab vegLabComp; double vegLabStartS;

        /// <summary>Before the spawn is adjusted: reads lab.json, picks the anchor, moves the spawn to the lab spawn pose. False = refused.</summary>
        bool PlanetVegLabPrepare()
        {
            vegLab = Has("--planet-veg-lab") || Has("--planet-veg-lab-bench");
            if (!vegLab) return true;
            vegLabStartS = Time.realtimeSinceStartup;
            string a = Arg("--planet-veg-lab") ?? Arg("--planet-veg-lab-bench");
            if (a == null || a.StartsWith("--", StringComparison.Ordinal) || a == "1") a = "tools/veg-lab/lab.json";
            string root = VegLabConfigIO.RepoRoot();
            vegLabPath = VegLabConfigIO.Resolve(a, root);
            string err;
            if (!PlanetVegLab.Prepare(vegLabPath, pSeed, pProfile, out vegLabCfg, out vegLabAnchor, out vegLabNote, out err)) { Refuse("RG-230 veg lab: " + err); return false; }
            // spawn = lab pose spawn_pose (lab coordinates -> planet direction + heading in the anchor's face axes)
            PVec3 e, n; CubeSphere.TangentAxes(SectorId.At(vegLabAnchor).Face, vegLabAnchor, out e, out n);
            VegLabPose sp = null;
            foreach (var p in vegLabCfg.poses) if (p != null && p.name == vegLabCfg.spawn_pose) sp = p;
            double sx = sp != null ? sp.x : 0, sz = sp != null ? sp.z : 0, yaw = sp != null ? sp.yaw : 0;
            pspawn.Dir = (vegLabAnchor + (e * sx + n * sz) / CubeSphere.Radius).Normalized();
            pspawn.HeadingDeg = 90.0 - yaw;   // PlanetSpawn heading: east = 0, ccw; lab yaw: north = 0, cw
            pspawn.AltitudeM = 2;
            pheading = pspawn.Heading();
            prep.spawn = "veg-lab"; prep.headingDeg = pspawn.HeadingDeg;
            rep.notes.Add("RG-230 veg lab " + vegLabPath + ": " + vegLabNote + "; spawn pose " + vegLabCfg.spawn_pose + " (" + sx + ", " + sz + ") heading " + F1(pspawn.HeadingDeg) + " deg");
            return true;
        }

        /// <summary>In place of the planet scatter: same distance / shadow configuration as EnableScatter, then the lab component.</summary>
        void PlanetVegLabEnable()
        {
            string preset = Has("--graphics-lab") ? Path.GetFileNameWithoutExtension(Arg("--graphics-lab")) : null;
            NightRacer.StreamingRuntime.WorldGenScatter.ConfigureDistances(prep.preset, Arg("--planet-scatter-dist"));
            PlanetVegetation.ConfigureDistances(preset);
            PlanetVegetationSeasonal.ConfigureDistances(preset);
            PlanetSeasonalVegState.InitFromArgs();
            vegLabComp = gameObject.AddComponent<PlanetVegLab>();
            vegLabComp.AnchorNote = vegLabNote;
            vegLabComp.Init(pview, cam, pSeed, pProfile, vegLabPath, vegLabCfg, vegLabAnchor, PlanetGround.FindDir());
            rep.notes.Add("RG-230 veg lab on: planet scatter off, " + vegLabComp.Species.Length + " species, " + vegLabComp.InstanceCount + " lab instances, tree distances " + PlanetVegetationSeasonal.DistNote + ", grass " + PlanetGrassQuality.Current.Name + (pview.Grass == null ? " (grass layer off: low preset / --planet-grass 0)" : ""));
            StartCoroutine(PlanetVegLabFirstFrame());
        }

        // start -> lab vegetation loaded and every tile pushed (the "first frame of the lab")
        IEnumerator PlanetVegLabFirstFrame()
        {
            var sw = Stopwatch.StartNew();
            while (vegLabComp != null && !(vegLabComp.Veg.LoadDone && vegLabComp.TilesPending == 0 && vegLabComp.Veg.Rebuilds > 0) && sw.Elapsed.TotalSeconds < 600) yield return null;
            double s = Time.realtimeSinceStartup - vegLabStartS;
            Check("RG-230 veg lab: vegetation loaded and all tiles placed", vegLabComp != null && vegLabComp.AllPushed, "start (lab prepare) to lab complete " + F1(s) + " s, process start to lab complete " + F1(Time.realtimeSinceStartup) + " s; " + (vegLabComp != null ? vegLabComp.Describe() : "lab gone"));
            UnityEngine.Debug.Log("RG-230 veg lab complete: " + F1(Time.realtimeSinceStartup) + " s after process start");
        }

        // ------------------------------------------------------------------------------------------------ bench
        [Serializable]
        public sealed class VegLabRow
        {
            public string pose, config, species = "";
            public int frames; public double frameP50, frameP95, frameP99, frameMax, gpuP50, gpuP95, cpuP50, cpuP95;
            public int vegCalls, vegInstances, vegTris, grassInstances, grassTris, planetDraws; public long planetTris;
            public double odLeaf, odLeafCovered, odBark, odImpostor;
            public int[] layerCalls, layerTris;
        }
        [Serializable]
        public sealed class VegLabBenchReport
        {
            public string lab, anchor, preset, grassLevel, treeDist, resolution, gpuSource; public double startToLabS, processToLabS, benchS;
            public List<VegLabRow> rows = new List<VegLabRow>(); public List<string> species = new List<string>(), notes = new List<string>();
        }

        IEnumerator PlanetVegLabBench()
        {
            var total = Stopwatch.StartNew();
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            string dir = Path.Combine(reportDir, "shots-" + series); Directory.CreateDirectory(dir);
            shotW = 1920; shotH = 1080;
            shotRt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32); shotTex = new Texture2D(1920, 1080, TextureFormat.RGBA32, false);
            var lab = vegLabComp; var cfg = lab.Config.bench;
            var br = new VegLabBenchReport { lab = vegLabPath, anchor = vegLabNote, preset = prep.preset, grassLevel = PlanetGrassQuality.Current.Name, treeDist = PlanetVegetationSeasonal.DistNote, resolution = Screen.width + "x" + Screen.height + " " + Screen.fullScreenMode };

            // first fill around the spawn pose, then the lab must be complete
            PVec3 pos, fwd; VegLabPose pp;
            lab.PoseOf(lab.Config.spawn_pose, out pos, out fwd, out pp);
            PlaceCamera(pos, fwd);
            double settle = -1;
            yield return PlanetSettle(() => cam.transform.position, 300, 240, 20, v => settle = v);
            var wait = Stopwatch.StartNew();
            while (!(lab.Veg.LoadDone && lab.TilesPending == 0) && wait.Elapsed.TotalSeconds < 120) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
            br.processToLabS = Time.realtimeSinceStartup; br.startToLabS = Time.realtimeSinceStartup - vegLabStartS;
            Check("RG-230 bench: lab complete before the bench", lab.AllPushed && lab.Veg.IsReady, "settle " + F1(settle) + " s, lab complete " + F1(br.startToLabS) + " s after prepare; " + lab.Describe());
            if (!lab.Veg.IsReady) { Destroy(shotRt); Destroy(shotTex); yield break; }
            for (int s = 0; s < lab.Species.Length; s++) br.species.Add(lab.Species[s].Id + " placed " + lab.PerSpeciesPlaced[s] + (lab.Veg.GpuOf(s) == null ? " (NOT LOADED)" : ""));

            var poseNames = new List<string>(cfg.poses != null && cfg.poses.Length > 0 ? cfg.poses : new string[0]);
            if (poseNames.Count == 0) foreach (var p in lab.Config.poses) if (p != null) poseNames.Add(p.name);
            int shots = 0;
            foreach (string pn in poseNames)
            {
                if (!lab.PoseOf(pn, out pos, out fwd, out pp)) { br.notes.Add("pose missing: " + pn); continue; }
                pview.Rebase(pos.Normalized()); MagentaOn(false);
                lab.PoseOf(pn, out pos, out fwd, out pp);   // heights from the new frame's sectors when integrated
                PlaceCamera(pos, fwd); AdaptCamera(pp.h);
                double st = -1; yield return PlanetStable(120, 10, v => st = v);
                wait.Reset(); wait.Start();
                while (lab.TilesPending > 0 && wait.Elapsed.TotalSeconds < 30) { pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null; }
                lab.PoseOf(pn, out pos, out fwd, out pp); PlaceCamera(pos, fwd);
                lab.ApplyConfig("all"); lab.Veg.OnlySpecies = -1;
                yield return VegLabSettleGrass(90);
                Color32[] px = null; yield return RenderShot(c => px = c);
                SaveShot(Path.Combine(dir, "veglab-" + pn + ".jpg"), px); shots++;
                prep.shots.Add("RG-230 veglab-" + pn + ".jpg: settle " + F1(st) + " s, veg " + lab.Veg.InstancesLast + " inst / " + lab.Veg.TrianglesLast + " tris, grass " + (pview.Grass != null ? pview.Grass.Instances : 0));
                foreach (string c in cfg.configs)
                {
                    if (!lab.ApplyConfig(c)) { br.notes.Add("config unknown: " + c); continue; }
                    yield return VegLabHold(pn, c, "", cfg.warm_s, cfg.hold_s, br);
                }
                if (!string.IsNullOrEmpty(cfg.species_pose) && pn == cfg.species_pose)
                {
                    lab.ApplyConfig("no_grass");
                    for (int s = 0; s < lab.Species.Length; s++)
                    {
                        if (lab.Veg.GpuOf(s) == null || lab.PerSpeciesPlaced[s] == 0) continue;
                        lab.Veg.OnlySpecies = s; lab.Veg.MarkDirty();
                        yield return VegLabHold(pn, "only", lab.Species[s].Id, cfg.warm_s, cfg.species_hold_s, br);
                    }
                    lab.Veg.OnlySpecies = -1; lab.ApplyConfig("all");
                }
            }
            lab.ApplyConfig("all");
            br.benchS = total.Elapsed.TotalSeconds;
            br.gpuSource = "ProfilerRecorder 'GPU Frame Time' (FrameTimingManager fallback); -1 = not reported by the driver";
            br.notes.AddRange(lab.Notes);
            WriteVegLabBench(br);
            int expect = poseNames.Count;
            Check("RG-230 bench: rows written", br.rows.Count >= expect * cfg.configs.Length, br.rows.Count + " rows, " + shots + " pose shots, " + F1(br.benchS) + " s");
            Check("RG-230 bench: within the 5 min budget", br.benchS <= 300.0, F1(br.benchS) + " s");
            Destroy(shotRt); Destroy(shotTex);
        }

        IEnumerator VegLabSettleGrass(int maxFrames)
        {
            var sw = Stopwatch.StartNew(); int last = -1, same = 0;
            for (int k = 0; k < maxFrames && sw.Elapsed.TotalSeconds < 20.0; k++)
            {
                pview.Tick(cam.transform.position, cam.transform.position, 0.016, true); yield return null;
                int nGrass = pview.Grass != null ? pview.Grass.Instances : 0;
                bool ok = (pview.Grass == null || pview.Grass.Ready) && nGrass == last && vegLabComp.Veg.Rebuilds > 0;
                same = ok ? same + 1 : 0; last = nGrass;
                if (same >= 8) yield break;
            }
        }

        IEnumerator VegLabHold(string pose, string config, string species, double warmS, double holdS, VegLabBenchReport br)
        {
            var lab = vegLabComp;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < warmS) { pview.Tick(cam.transform.position, cam.transform.position, Math.Max(0.001, Time.unscaledDeltaTime)); yield return null; }
            var fr = new List<double>(2048); var gp = new List<double>(2048); var cp = new List<double>(2048);
            var row = new VegLabRow { pose = pose, config = config, species = species, layerCalls = new int[PlanetVegetationSeasonal.LayerCount], layerTris = new int[PlanetVegetationSeasonal.LayerCount] };
            sw.Reset(); sw.Start();
            yield return null;
            while (sw.Elapsed.TotalSeconds < holdS)
            {
                pview.Tick(cam.transform.position, cam.transform.position, Math.Max(0.001, Time.unscaledDeltaTime));
                yield return null;
                fr.Add(Time.unscaledDeltaTime * 1000.0);
                if (lab.LastGpuMs >= 0) gp.Add(lab.LastGpuMs);
                if (lab.LastCpuMs >= 0) cp.Add(lab.LastCpuMs);
                row.vegCalls = Math.Max(row.vegCalls, lab.Veg.DrawCallsLast); row.vegInstances = Math.Max(row.vegInstances, lab.Veg.InstancesLast); row.vegTris = Math.Max(row.vegTris, lab.Veg.TrianglesLast);
                row.grassInstances = Math.Max(row.grassInstances, lab.GrassOn && pview.Grass != null ? pview.Grass.Instances : 0);
                row.grassTris = Math.Max(row.grassTris, lab.GrassOn && pview.Grass != null ? pview.Grass.Triangles : 0);
                row.planetDraws = Math.Max(row.planetDraws, pview.Draws); row.planetTris = Math.Max(row.planetTris, pview.Triangles);
                for (int i = 0; i < PlanetVegetationSeasonal.LayerCount; i++) { row.layerCalls[i] = Math.Max(row.layerCalls[i], lab.Veg.LayerCalls[i]); row.layerTris[i] = (int)Math.Max(row.layerTris[i], lab.Veg.LayerTris[i]); }
            }
            row.frames = fr.Count;
            row.frameP50 = PlanetVegLab.Pct(fr, 0.5); row.frameP95 = PlanetVegLab.Pct(fr, 0.95); row.frameP99 = PlanetVegLab.Pct(fr, 0.99); row.frameMax = fr.Count > 0 ? fr[fr.Count - 1] : -1;
            row.gpuP50 = PlanetVegLab.Pct(gp, 0.5); row.gpuP95 = PlanetVegLab.Pct(gp, 0.95); row.cpuP50 = PlanetVegLab.Pct(cp, 0.5); row.cpuP95 = PlanetVegLab.Pct(cp, 0.95);
            double scr = lab.ScreenPx;
            row.odLeaf = lab.Veg.OverdrawLeafPx / scr; row.odLeafCovered = lab.Veg.OverdrawLeafCoveredPx / scr; row.odBark = lab.Veg.OverdrawBarkPx / scr; row.odImpostor = lab.Veg.OverdrawImpPx / scr;
            br.rows.Add(row);
        }

        void WriteVegLabBench(VegLabBenchReport br)
        {
            var IC = CultureInfo.InvariantCulture;
            var sb = new StringBuilder("pose,config,species,frames,frame_p50_ms,frame_p95_ms,frame_p99_ms,frame_max_ms,gpu_p50_ms,gpu_p95_ms,cpu_main_p50_ms,cpu_main_p95_ms,veg_calls,veg_instances,veg_tris,grass_instances,grass_tris,planet_draws,planet_tris,od_leaf,od_leaf_covered,od_bark,od_impostor");
            foreach (string l in PlanetVegetationSeasonal.LayerNames) sb.Append(",calls_").Append(l).Append(",tris_").Append(l);
            sb.Append('\n');
            foreach (var r in br.rows)
            {
                sb.Append(r.pose).Append(',').Append(r.config).Append(',').Append(r.species).Append(',').Append(r.frames);
                foreach (double v in new[] { r.frameP50, r.frameP95, r.frameP99, r.frameMax, r.gpuP50, r.gpuP95, r.cpuP50, r.cpuP95 }) sb.Append(',').Append(v.ToString("F3", IC));
                sb.Append(',').Append(r.vegCalls).Append(',').Append(r.vegInstances).Append(',').Append(r.vegTris).Append(',').Append(r.grassInstances).Append(',').Append(r.grassTris).Append(',').Append(r.planetDraws).Append(',').Append(r.planetTris);
                foreach (double v in new[] { r.odLeaf, r.odLeafCovered, r.odBark, r.odImpostor }) sb.Append(',').Append(v.ToString("F3", IC));
                for (int i = 0; i < PlanetVegetationSeasonal.LayerCount; i++) sb.Append(',').Append(r.layerCalls[i]).Append(',').Append(r.layerTris[i]);
                sb.Append('\n');
            }
            try
            {
                File.WriteAllText(Path.Combine(reportDir, "veglab-" + series + ".csv"), sb.ToString());
                File.WriteAllText(Path.Combine(reportDir, "veglab-" + series + ".json"), JsonUtility.ToJson(br, true));
            }
            catch (Exception e) { rep.notes.Add("veg lab bench write: " + e.Message); }
        }
    }
}
