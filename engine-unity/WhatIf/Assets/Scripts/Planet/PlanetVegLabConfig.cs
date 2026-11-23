using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-230: tools/veg-lab/lab.json (schema nightracer.veg-lab.v1) and the lab species list.
    /// Lab coordinates: metres, x = east, z = north of the lab anchor (tangent plane of the anchor's cube face), the lab square is +-size_m/2.
    /// </summary>
    [Serializable]
    public sealed class VegLabConfig
    {
        public string schema = "nightracer.veg-lab.v1";
        public string anchor_dir = "";          // "x,y,z" planet direction; empty = deterministic search (anchor_search_*)
        public string anchor_search_from = "p1";
        public float anchor_search_km = 8f;
        public float size_m = 1000f;
        public float road_half_m = 4f, road_clear_m = 9f;
        public float tile_m = 100f;
        public bool baseline_species = true;     // the planet's 7 Poly Haven species
        public string[] species_indices = new string[0];   // RG-231 index.json files (repo-relative or absolute)
        public VegLabSpeciesOverride[] species = new VegLabSpeciesOverride[0];
        public VegLabZone[] zones = new VegLabZone[0];
        public VegLabPose[] poses = new VegLabPose[0];
        public string spawn_pose = "spawn";
        public VegLabBench bench = new VegLabBench();
    }

    [Serializable]
    public sealed class VegLabSpeciesOverride
    {
        public string id;
        public float lod0 = -1f, lod1 = -1f, far = -1f;   // < 0 keep (sidecar or planet value)
        public float[] tint = new float[0];               // r,g,b
        public int cast_shadows = -1;                     // -1 keep, 0 / 1
        public float shadow_min_r = -1f;
        public float wind = -1f;
    }

    [Serializable]
    public sealed class VegLabMix { public string species; public float w = 1f, s0 = 1f, s1 = 1f; }

    [Serializable]
    public sealed class VegLabZone
    {
        public string name, kind = "scatter";            // scatter | arboretum | meadow (no instances, grass only)
        public float x0, x1, z0, z1;
        public float per_ha = 100f;                       // scatter: instances per hectare (jittered grid)
        public uint seed = 1;
        public VegLabMix[] mix = new VegLabMix[0];
        // arboretum: one row per species (alternating east / west of the road), per_row instances, row_m between rows, spacing_m along a row (at least 2.2 x radius)
        public int per_row = 3;
        public float row_m = 28f, spacing_m = 14f, first_m = 18f;
    }

    [Serializable]
    public sealed class VegLabPose
    {
        public string name, zone = "";
        public float x, z, h = 1.6f, yaw, pitch;          // yaw: degrees clockwise from lab north (0 = north, 90 = east); pitch + = down
    }

    [Serializable]
    public sealed class VegLabBench
    {
        public float warm_s = 1.0f, hold_s = 5.0f;
        public string[] configs = { "all", "no_leaves", "no_grass", "no_shadows", "impostors_only", "nothing" };
        public string[] poses = new string[0];             // empty = every pose
        public string species_pose = "forest_off";         // per-species "only" pass at this pose ("" = none)
        public float species_hold_s = 4.0f;
    }

    /// <summary>RG-231 index entry {id, kind: tree|shrub|grass, variant, dir}.</summary>
    [Serializable]
    public sealed class VegLabIndexEntry { public string id, kind, variant, dir; }
    [Serializable]
    sealed class VegLabIndex { public VegLabIndexEntry[] species = new VegLabIndexEntry[0]; public VegLabIndexEntry[] entries = new VegLabIndexEntry[0]; }

    public static class VegLabConfigIO
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public static VegLabConfig Load(string path, out string error)
        {
            error = null;
            try
            {
                var c = JsonUtility.FromJson<VegLabConfig>(File.ReadAllText(path));
                if (c == null) { error = "empty lab.json"; return null; }
                if (c.size_m < 100f || c.size_m > 4000f) { error = "size_m must be 100..4000"; return null; }
                if (c.tile_m < 20f) c.tile_m = 20f;
                if (c.zones == null) c.zones = new VegLabZone[0];
                if (c.poses == null) c.poses = new VegLabPose[0];
                if (c.species == null) c.species = new VegLabSpeciesOverride[0];
                if (c.species_indices == null) c.species_indices = new string[0];
                if (c.bench == null) c.bench = new VegLabBench();
                return c;
            }
            catch (Exception e) { error = e.Message; return null; }
        }

        public static bool ParseDir(string s, out WhatIf.Planet.Vec3 d)
        {
            d = default(WhatIf.Planet.Vec3);
            if (string.IsNullOrEmpty(s)) return false;
            string[] p = s.Split(',');
            double x, y, z;
            if (p.Length != 3 || !double.TryParse(p[0], NumberStyles.Float, IC, out x) || !double.TryParse(p[1], NumberStyles.Float, IC, out y) || !double.TryParse(p[2], NumberStyles.Float, IC, out z)) return false;
            d = new WhatIf.Planet.Vec3(x, y, z).Normalized();
            return true;
        }

        /// <summary>Repo root = the first parent of the player data path that has a .planning or tools directory (as PlanetGround.FindDir walks up).</summary>
        public static string RepoRoot()
        {
            string p = Application.dataPath;
            for (int k = 0; k < 10 && !string.IsNullOrEmpty(p); k++)
            {
                if (Directory.Exists(Path.Combine(p, "tools")) && Directory.Exists(Path.Combine(p, "assets"))) return p;
                p = Path.GetDirectoryName(p);
            }
            return null;
        }

        public static string Resolve(string path, string root)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (Path.IsPathRooted(path)) return path;
            return root != null ? Path.GetFullPath(Path.Combine(root, path)) : path;
        }

        /// <summary>
        /// The lab species list: (1) the planet's 7 species when baseline_species, (2) every RG-231 index entry that resolves to a directory with a sidecar
        /// (file base name: &lt;id&gt;, &lt;id&gt;_&lt;variant&gt;, the directory name, or the only *.json there). Distances: sidecar switch_distances_suggested,
        /// then lab.json species[] overrides; planet species keep their planet values unless overridden. Notes list what was skipped and why.
        /// </summary>
        public static PlanetVegetationLoader.SpeciesDef[] BuildSpecies(VegLabConfig c, string thirdpartyDir, string root, List<string> notes)
        {
            var list = new List<PlanetVegetationLoader.SpeciesDef>();
            if (c.baseline_species)
                foreach (var d in PlanetVegetationLoader.PlanetDefaults(thirdpartyDir)) list.Add(d);
            foreach (string ip in c.species_indices)
            {
                string idx = Resolve(ip, root);
                if (string.IsNullOrEmpty(idx) || !File.Exists(idx)) { notes.Add("species index not present: " + ip); continue; }
                VegLabIndexEntry[] entries;
                try
                {
                    string txt = File.ReadAllText(idx).Trim();
                    if (txt.StartsWith("[", StringComparison.Ordinal)) txt = "{\"species\":" + txt + "}";
                    var w = JsonUtility.FromJson<VegLabIndex>(txt);
                    entries = (w.species != null && w.species.Length > 0) ? w.species : (w.entries ?? new VegLabIndexEntry[0]);
                }
                catch (Exception e) { notes.Add("species index unreadable " + idx + ": " + e.Message); continue; }
                string baseDir = Path.GetDirectoryName(idx);
                foreach (var e in entries)
                {
                    if (e == null || string.IsNullOrEmpty(e.id)) continue;
                    string dir = string.IsNullOrEmpty(e.dir) ? Path.Combine(baseDir, e.id + (string.IsNullOrEmpty(e.variant) ? "" : "_" + e.variant)) : e.dir;
                    if (!Path.IsPathRooted(dir)) dir = Directory.Exists(Path.Combine(baseDir, dir)) ? Path.Combine(baseDir, dir) : Resolve(dir, root);
                    if (!Directory.Exists(dir)) { notes.Add("species dir missing: " + e.id + " " + e.variant + " -> " + dir); continue; }
                    string name = SidecarName(dir, e);
                    if (name == null) { notes.Add("no sidecar in " + dir); continue; }
                    PlanetVegetationLoader.SpeciesSidecar sc;
                    try { sc = JsonUtility.FromJson<PlanetVegetationLoader.SpeciesSidecar>(File.ReadAllText(Path.Combine(dir, name + ".json"))); }
                    catch (Exception ex) { notes.Add("sidecar unreadable " + name + ": " + ex.Message); continue; }
                    list.Add(FromSidecar(name, e, dir, sc));
                }
            }
            foreach (var o in c.species)
            {
                if (o == null || string.IsNullOrEmpty(o.id)) continue;
                bool hit = false;
                foreach (var d in list)
                {
                    if (!string.Equals(d.Id, o.id, StringComparison.OrdinalIgnoreCase) && !string.Equals(d.Label, o.id, StringComparison.OrdinalIgnoreCase)) continue;
                    hit = true;
                    Apply(ref d.Low, o); Apply(ref d.Max, o);
                    if (o.tint != null && o.tint.Length >= 3) d.Tint = new Color(o.tint[0], o.tint[1], o.tint[2], 1f);
                    if (o.shadow_min_r >= 0f) d.ShadowMinR = o.shadow_min_r;
                    if (o.wind >= 0f) d.WindAmp = o.wind;
                }
                if (!hit) notes.Add("lab.json species override without a species: " + o.id);
            }
            if (list.Count > 255) { notes.Add("more than 255 species, cut to 255"); list.RemoveRange(255, list.Count - 255); }
            return list.ToArray();
        }

        static void Apply(ref PlanetVegetationLoader.VegDist d, VegLabSpeciesOverride o)
        {
            if (o.lod0 >= 0f) d.Lod0M = o.lod0;
            if (o.lod1 >= 0f) { d.Lod1M = o.lod1; d.SkipLod1 = o.lod1 <= 0f; }
            if (o.far >= 0f) d.FarM = o.far;
            if (o.cast_shadows >= 0) d.CastShadows = o.cast_shadows == 1;
        }

        static string SidecarName(string dir, VegLabIndexEntry e)
        {
            string[] cands = { e.id, e.id + "_" + e.variant, Path.GetFileName(dir.TrimEnd('/', '\\')) };
            foreach (string c in cands) if (!string.IsNullOrEmpty(c) && File.Exists(Path.Combine(dir, c + ".json"))) return c;
            string[] js = Directory.GetFiles(dir, "*.json");
            return js.Length == 1 ? Path.GetFileNameWithoutExtension(js[0]) : null;
        }

        /// <summary>A species from its sidecar: distances from switch_distances_suggested (low = max x 0.8 for LOD0), tree = kind "tree".</summary>
        public static PlanetVegetationLoader.SpeciesDef FromSidecar(string name, VegLabIndexEntry e, string dir, PlanetVegetationLoader.SpeciesSidecar sc)
        {
            string kind = !string.IsNullOrEmpty(e.kind) ? e.kind : (sc.kind ?? "tree");
            bool tree = kind == "tree";
            var sd = sc.switch_distances_suggested;
            float l0 = sd != null && sd.lod0_max_m > 0f ? sd.lod0_max_m : (tree ? 36f : 12f);
            float l1 = sd != null && sd.lod1_max_m > 0f ? sd.lod1_max_m : 0f;
            bool imp = tree && sc.impostor != null && !string.IsNullOrEmpty(sc.impostor.file);
            float far = tree ? (imp ? 280f : Mathf.Max(l1, l0) * 1.5f) : (sd != null && sd.cull_m > 0f ? Mathf.Min(sd.cull_m, 40f) : 30f);
            if (!imp && l1 <= 0f) far = Mathf.Max(far, l0);
            var max = new PlanetVegetationLoader.VegDist { Lod0M = l0, Lod1M = l1, FarM = far, SkipLod1 = l1 <= 0f, CastShadows = tree && sc.height_m > 3f, HasImpostor = imp };
            var low = max; low.Lod0M = l0 * 0.8f; low.CastShadows = false;
            return new PlanetVegetationLoader.SpeciesDef
            {
                Id = name, Label = name, Kind = kind, Variant = e.variant ?? "", Dir = dir, IsTree = tree, Evergreen = false,
                Max = max, Low = low, ShadowMinR = tree && sc.height_m > 3f ? Mathf.Max(1.5f, sc.radius_m) : 0f, WindAmp = tree ? -1f : 0.03f
            };
        }
    }
}
