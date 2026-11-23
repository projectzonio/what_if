using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-193: reader for nightracer.mesh.v1 (.nrm), species sidecar JSON and PNG textures from assets/thirdparty/polyhaven-*/files/derivatives/.
    /// File I/O and binary parsing run once on a worker thread (BeginLoad); Unity Mesh and Texture2D creation (with coverage-preserving mipmaps for cutout foliage) run on the main thread.
    /// </summary>
    public static class PlanetVegetationLoader
    {
        public const int FirTree = 0, FirSapling = 1, TreeSmall = 2, Jacaranda = 3, Shrub03 = 4, ShrubSorrel = 5, Fern02 = 6, SpeciesCount = 7;
        public static readonly string[] SpeciesIds = { "fir_tree_01", "fir_sapling", "tree_small_02", "jacaranda_tree", "shrub_03", "shrub_sorrel_01", "fern_02" };
        public const string GrassId = "grass_medium_02";

        const uint MagicNrm1 = 0x314D524EU;   // "NRM1" little-endian
        const int MaxVertices = 1 << 24;

        [Serializable]
        public sealed class SwitchDistances { public float lod0_max_m, lod1_max_m, impostor_beyond_m, cull_m; }
        [Serializable]
        public sealed class LodEntry { public int level, tris; public string file; }
        [Serializable]
        public sealed class ImpostorInfo { public string file, texture; public float size_m, centre_y_m; public int views; }
        [Serializable]
        public sealed class TuftInfo { public int tuft; public string file; public float width_m, height_m, card_side_m; }
        [Serializable]
        public sealed class SpeciesSidecar
        {
            public string species, kind, source_asset;
            public float height_m, radius_m;
            public SwitchDistances switch_distances_suggested;
            public LodEntry[] lods;
            public ImpostorInfo impostor;
            public TuftInfo[] tufts;
        }

        public struct Submesh { public int Start, Count, Slot; }

        public sealed class NrmData
        {
            public Submesh[] Submeshes;
            public Vector3[] Pos, Nrm;
            public Vector2[] Uv;
            public Color32[] Col;
            public int[] Indices;
            public Bounds Bounds;
            public uint Flags;

            public Mesh ToUnityMesh(string name)
            {
                var m = new Mesh { name = name };
                if (Pos.Length > 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(Pos);
                m.SetNormals(Nrm);
                m.SetUVs(0, Uv);
                m.SetColors(Col);
                m.subMeshCount = Submeshes.Length;
                for (int s = 0; s < Submeshes.Length; s++)
                {
                    int c = Submeshes[s].Count;
                    var sub = new int[c];
                    Array.Copy(Indices, Submeshes[s].Start, sub, 0, c);
                    m.SetTriangles(sub, s, false);
                }
                m.bounds = Bounds;
                m.UploadMeshData(true);
                return m;
            }
        }

        public sealed class SpeciesRaw
        {
            public string Id;
            public SpeciesSidecar Sidecar;
            public NrmData Lod0, Lod1, Impostor;
            public byte[] BarkPng, FoliagePng, ImpostorPng;
        }

        public sealed class GrassRaw
        {
            public SpeciesSidecar Sidecar;
            public NrmData[] Tufts;
            public byte[] FoliagePng;
        }

        public sealed class PackRaw
        {
            public string Dir;
            public bool Ok;
            public string Error;
            public SpeciesRaw[] Species;
            public GrassRaw Grass;
            public double ReadMs;
            public List<string> Skipped = new List<string>();   // RG-230 tolerant (lab) loads: species that failed, "id: reason"
        }

        /// <summary>RG-230: LOD / fade distances of one species (m). Lod1M 0 = no LOD1 (SkipLod1).</summary>
        public struct VegDist { public float Lod0M, Lod1M, FarM; public bool SkipLod1, CastShadows, HasImpostor; }

        /// <summary>
        /// RG-230: one vegetation species as data (was: hard-coded arrays indexed by species in PlanetVegetation*). Dir = the RG-191 derivatives directory
        /// (&lt;id&gt;.json sidecar + &lt;id&gt;_lod0.nrm, optional _lod1.nrm, _foliage.png, _bark.png, _impostor.nrm/.png; grass kind: tufts[]).
        /// PlanetDefaults() reproduces the planet's 7 species and their distance / tint / blossom / wind / shadow values bit for bit.
        /// </summary>
        public sealed class SpeciesDef
        {
            public string Id, Kind = "tree", Variant = "", Dir, Label;
            public bool IsTree;                       // tree layer (cull height 6 m); false = shrub layer (shrubs, ferns, grass tufts)
            public bool Evergreen;
            public VegDist Low, Max;
            public Color Tint = new Color(0.84f, 0.86f, 0.78f, 1f);
            public Color BlossomColor = Color.white; public float BlossomStrength;
            public float WindAmp = -1f;               // < 0: keep the material default
            public float ShadowMinR;                  // canopy shadow blob min radius (m); 0 = no blob
            public float FoliageCutoff = 0.45f, ImpostorCutoff = 0.42f;
            public SpeciesDef Clone() { return (SpeciesDef)MemberwiseClone(); }
        }

        /// <summary>The planet's 7 species (values of RG-193 / RG-202 / RG-214, unchanged).</summary>
        public static SpeciesDef[] PlanetDefaults(string thirdpartyDir)
        {
            var white = Color.white; var pink = new Color(0.98f, 0.88f, 0.92f, 1f);
            var d = new[]
            {
                new SpeciesDef { Id = "fir_tree_01", Label = "fir", IsTree = true, Evergreen = true, Tint = new Color(0.78f, 0.82f, 0.74f, 1f), ShadowMinR = 2.6f,
                    Max = new VegDist { Lod0M = 36f, Lod1M = 82f,  FarM = 300f, SkipLod1 = false, CastShadows = true,  HasImpostor = true },
                    Low = new VegDist { Lod0M = 24f, Lod1M = 75f,  FarM = 260f, SkipLod1 = false, CastShadows = false, HasImpostor = true } },
                new SpeciesDef { Id = "fir_sapling", Label = "sapling", IsTree = true, Evergreen = true, Tint = new Color(0.78f, 0.82f, 0.74f, 1f),
                    Max = new VegDist { Lod0M = 12f, Lod1M = 28f,  FarM = 80f,  SkipLod1 = false, CastShadows = false, HasImpostor = true },
                    Low = new VegDist { Lod0M = 12f, Lod1M = 28f,  FarM = 70f,  SkipLod1 = false, CastShadows = false, HasImpostor = true } },
                new SpeciesDef { Id = "tree_small_02", Label = "small", IsTree = true, Tint = new Color(0.84f, 0.86f, 0.78f, 1f), BlossomColor = pink, BlossomStrength = 0.65f, ShadowMinR = 2.0f,
                    Max = new VegDist { Lod0M = 36f, Lod1M = 0f,   FarM = 260f, SkipLod1 = true,  CastShadows = true,  HasImpostor = true },
                    Low = new VegDist { Lod0M = 20f, Lod1M = 0f,   FarM = 240f, SkipLod1 = true,  CastShadows = false, HasImpostor = true } },
                new SpeciesDef { Id = "jacaranda_tree", Label = "jacaranda", IsTree = true, Tint = new Color(0.84f, 0.84f, 0.80f, 1f), BlossomColor = new Color(0.74f, 0.50f, 0.92f, 1f), BlossomStrength = 0.85f, ShadowMinR = 6.0f,
                    Max = new VegDist { Lod0M = 38f, Lod1M = 0f,   FarM = 300f, SkipLod1 = true,  CastShadows = true,  HasImpostor = true },
                    Low = new VegDist { Lod0M = 28f, Lod1M = 0f,   FarM = 260f, SkipLod1 = true,  CastShadows = false, HasImpostor = true } },
                new SpeciesDef { Id = "shrub_03", Label = "shrub03", Kind = "plant", Tint = new Color(0.85f, 0.88f, 0.80f, 1f), BlossomColor = pink, BlossomStrength = 0.70f, WindAmp = 0.03f,
                    Max = new VegDist { Lod0M = 20f, Lod1M = 0f,   FarM = 28f,  SkipLod1 = true,  CastShadows = false, HasImpostor = false },
                    Low = new VegDist { Lod0M = 16f, Lod1M = 0f,   FarM = 24f,  SkipLod1 = true,  CastShadows = false, HasImpostor = false } },
                new SpeciesDef { Id = "shrub_sorrel_01", Label = "sorrel", Kind = "plant", Tint = new Color(0.85f, 0.88f, 0.80f, 1f), WindAmp = 0.03f,
                    Max = new VegDist { Lod0M = 6f,  Lod1M = 12f,  FarM = 15f,  SkipLod1 = false, CastShadows = false, HasImpostor = false },
                    Low = new VegDist { Lod0M = 6f,  Lod1M = 10f,  FarM = 14f,  SkipLod1 = false, CastShadows = false, HasImpostor = false } },
                new SpeciesDef { Id = "fern_02", Label = "fern", Kind = "plant", Tint = new Color(0.84f, 0.89f, 0.78f, 1f), WindAmp = 0.03f,
                    Max = new VegDist { Lod0M = 12f, Lod1M = 24f,  FarM = 34f,  SkipLod1 = false, CastShadows = false, HasImpostor = false },
                    Low = new VegDist { Lod0M = 10f, Lod1M = 22f,  FarM = 32f,  SkipLod1 = false, CastShadows = false, HasImpostor = false } },
            };
            for (int i = 0; i < d.Length; i++)
            {
                if (d[i].BlossomStrength <= 0f) d[i].BlossomColor = white;
                d[i].Dir = string.IsNullOrEmpty(thirdpartyDir) ? null : Path.Combine(thirdpartyDir, "polyhaven-" + d[i].Id, "files", "derivatives");
            }
            return d;
        }

        public sealed class SpeciesGpu : IDisposable
        {
            public string Id;
            public SpeciesSidecar Sidecar;
            public Mesh Lod0, Lod1, Impostor, ShadowProxy;
            public int[] Lod0Slots, Lod1Slots;
            public Texture2D BarkTex, FoliageTex, ImpostorTex;
            public Material BarkMat, FoliageMat, ImpostorMat;
            public float HeightM, Lod0M, Lod1M, FarM;
            public bool SkipLod1, HasImpostor;
            // RG-230 overdraw estimate inputs: card areas (m^2 at scale 1) and alpha coverage of the foliage / impostor textures
            public float Lod0BarkM2, Lod0FolM2, Lod1BarkM2, Lod1FolM2, ImpM2, FolCoverage = 1f, ImpCoverage = 1f;

            public void Dispose()
            {
                if (Lod0 != null) UnityEngine.Object.Destroy(Lod0);
                if (Lod1 != null) UnityEngine.Object.Destroy(Lod1);
                if (Impostor != null) UnityEngine.Object.Destroy(Impostor);
                if (ShadowProxy != null) UnityEngine.Object.Destroy(ShadowProxy);
                if (BarkTex != null) UnityEngine.Object.Destroy(BarkTex);
                if (FoliageTex != null) UnityEngine.Object.Destroy(FoliageTex);
                if (ImpostorTex != null) UnityEngine.Object.Destroy(ImpostorTex);
                if (BarkMat != null) UnityEngine.Object.Destroy(BarkMat);
                if (FoliageMat != null) UnityEngine.Object.Destroy(FoliageMat);
                if (ImpostorMat != null) UnityEngine.Object.Destroy(ImpostorMat);
            }
        }

        public sealed class GrassGpu : IDisposable
        {
            public NrmData[] Tufts;
            public Texture2D AtlasTex;
            public void Dispose() { if (AtlasTex != null) UnityEngine.Object.Destroy(AtlasTex); }
        }

        static Task<PackRaw> sharedTask;
        static readonly object gate = new object();

        /// <summary>Starts reading all RG-191 vegetation files on a worker thread once per session (no-op if already started).</summary>
        public static Task<PackRaw> BeginLoad()
        {
            lock (gate)
            {
                if (sharedTask != null) return sharedTask;
                string dir = PlanetGround.FindDir();
                sharedTask = Task.Run(() => LoadFromDisk(dir));
                return sharedTask;
            }
        }

        public static NrmData ReadNrm(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            using (var ms = new MemoryStream(bytes, false))
            using (var br = new BinaryReader(ms))
            {
                if (bytes.Length < 48) throw new InvalidDataException("NRM1 shorter than 48-byte header: " + path);
                uint magic = br.ReadUInt32();
                if (magic != MagicNrm1) throw new InvalidDataException("Bad NRM1 magic in " + path);
                uint ver = br.ReadUInt32();
                if (ver != 1u) throw new InvalidDataException("Unsupported NRM1 version " + ver + " in " + path);
                uint nv = br.ReadUInt32(), ni = br.ReadUInt32(), ns = br.ReadUInt32();
                if (nv > MaxVertices || (ni % 3) != 0) throw new InvalidDataException("Implausible NRM1 counts in " + path);
                long expected = 48L + 12L * ns + 36L * nv + 4L * ni;
                if (bytes.Length != expected) throw new InvalidDataException("NRM1 length " + bytes.Length + " != expected " + expected + " in " + path);

                var bmin = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                var bmax = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                uint flags = br.ReadUInt32();

                var subs = new Submesh[ns];
                uint prevEnd = 0;
                for (int s = 0; s < (int)ns; s++)
                {
                    uint start = br.ReadUInt32(), count = br.ReadUInt32(), slot = br.ReadUInt32();
                    if (start != prevEnd || (count % 3) != 0 || slot > 2) throw new InvalidDataException("Invalid NRM1 submesh table in " + path);
                    prevEnd = start + count;
                    subs[s] = new Submesh { Start = (int)start, Count = (int)count, Slot = (int)slot };
                }
                if (prevEnd != ni) throw new InvalidDataException("NRM1 submeshes do not cover all indices in " + path);

                var pos = new Vector3[nv]; var nrm = new Vector3[nv]; var uv = new Vector2[nv]; var col = new Color32[nv];
                for (int i = 0; i < (int)nv; i++)
                {
                    pos[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    nrm[i] = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                    uv[i] = new Vector2(br.ReadSingle(), br.ReadSingle());
                    col[i] = new Color32(br.ReadByte(), br.ReadByte(), br.ReadByte(), br.ReadByte());
                }
                var idx = new int[ni];
                for (int i = 0; i < (int)ni; i++)
                {
                    uint v = br.ReadUInt32();
                    if (v >= nv) throw new InvalidDataException("NRM1 index out of range in " + path);
                    idx[i] = (int)v;
                }
                var bnd = new Bounds();
                bnd.SetMinMax(bmin, bmax);
                return new NrmData { Submeshes = subs, Pos = pos, Nrm = nrm, Uv = uv, Col = col, Indices = idx, Bounds = bnd, Flags = flags };
            }
        }

        static PackRaw LoadFromDisk(string thirdpartyDir)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (string.IsNullOrEmpty(thirdpartyDir) || !Directory.Exists(thirdpartyDir))
                return new PackRaw { Dir = thirdpartyDir, Ok = false, Error = "assets/thirdparty directory not found" };
            try
            {
                SpeciesDef[] defs = PlanetDefaults(thirdpartyDir);
                var list = new SpeciesRaw[SpeciesCount];
                for (int i = 0; i < SpeciesCount; i++)
                {
                    string err;
                    list[i] = ReadSpecies(defs[i], out err);
                    if (list[i] == null) return new PackRaw { Dir = thirdpartyDir, Ok = false, Error = err };
                }
                GrassRaw gr = null;
                string gder = Path.Combine(thirdpartyDir, "polyhaven-" + GrassId, "files", "derivatives");
                string gjp = Path.Combine(gder, GrassId + ".json");
                if (File.Exists(gjp))
                {
                    var gsc = JsonUtility.FromJson<SpeciesSidecar>(File.ReadAllText(gjp));
                    string gfp = Path.Combine(gder, GrassId + "_foliage.png");
                    if (gsc != null && gsc.tufts != null && gsc.tufts.Length > 0 && File.Exists(gfp))
                    {
                        var tufts = new NrmData[gsc.tufts.Length];
                        for (int t = 0; t < tufts.Length; t++) tufts[t] = ReadNrm(Path.Combine(gder, gsc.tufts[t].file));
                        gr = new GrassRaw { Sidecar = gsc, Tufts = tufts, FoliagePng = File.ReadAllBytes(gfp) };
                    }
                }
                return new PackRaw { Dir = thirdpartyDir, Ok = true, Species = list, Grass = gr, ReadMs = sw.Elapsed.TotalMilliseconds };
            }
            catch (Exception e)
            {
                return new PackRaw { Dir = thirdpartyDir, Ok = false, Error = e.Message, ReadMs = sw.Elapsed.TotalMilliseconds };
            }
        }

        /// <summary>
        /// One species from its derivatives directory. Missing sidecar / foliage -> null + error; a broken .nrm throws (the planet pack fails as a whole, as before).
        /// RG-230: a grass-kind species without _lod0.nrm takes its first tuft (tufts[0]) as LOD0.
        /// </summary>
        public static SpeciesRaw ReadSpecies(SpeciesDef def, out string error)
        {
            error = null;
            string id = def.Id, der = def.Dir ?? "";
            string jp = Path.Combine(der, id + ".json");
            if (!File.Exists(jp)) { error = "missing sidecar " + jp; return null; }
            var sc = JsonUtility.FromJson<SpeciesSidecar>(File.ReadAllText(jp));
            var sr = new SpeciesRaw { Id = id, Sidecar = sc };
            string l0p = Path.Combine(der, id + "_lod0.nrm");
            if (!File.Exists(l0p) && sc != null && sc.tufts != null && sc.tufts.Length > 0) l0p = Path.Combine(der, sc.tufts[0].file);
            sr.Lod0 = ReadNrm(l0p);
            string l1p = Path.Combine(der, id + "_lod1.nrm");
            if (File.Exists(l1p)) sr.Lod1 = ReadNrm(l1p);
            string folp = Path.Combine(der, id + "_foliage.png");
            if (!File.Exists(folp)) { error = "missing foliage png " + folp; return null; }
            sr.FoliagePng = File.ReadAllBytes(folp);
            if (sc.kind == "tree")
            {
                string bp = Path.Combine(der, id + "_bark.png");
                if (File.Exists(bp)) sr.BarkPng = File.ReadAllBytes(bp);
                string ip = Path.Combine(der, id + "_impostor.nrm");
                string itp = Path.Combine(der, id + "_impostor.png");
                if (File.Exists(ip) && File.Exists(itp)) { sr.Impostor = ReadNrm(ip); sr.ImpostorPng = File.ReadAllBytes(itp); }
            }
            return sr;
        }

        /// <summary>RG-230 (lab): reads a species list on a worker thread; a species that fails stays null in Species[] and is listed in Skipped (no fallback of the whole pack).</summary>
        public static Task<PackRaw> BeginLoadSpecies(SpeciesDef[] defs)
        {
            var copy = (SpeciesDef[])defs.Clone();
            return Task.Run(() =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var pack = new PackRaw { Dir = "lab species list (" + copy.Length + ")", Ok = true, Species = new SpeciesRaw[copy.Length] };
                for (int i = 0; i < copy.Length; i++)
                {
                    try
                    {
                        string err;
                        pack.Species[i] = ReadSpecies(copy[i], out err);
                        if (pack.Species[i] == null) pack.Skipped.Add(copy[i].Id + ": " + err);
                    }
                    catch (Exception e) { pack.Species[i] = null; pack.Skipped.Add(copy[i].Id + ": " + e.Message); }
                }
                pack.ReadMs = sw.Elapsed.TotalMilliseconds;
                return pack;
            });
        }

        /// <summary>Triangle area (mesh units^2) of the bark (slot 0) and foliage (slot != 0) submeshes: input of the RG-230 overdraw estimate.</summary>
        public static void CardAreas(NrmData d, out float barkM2, out float foliageM2)
        {
            barkM2 = 0f; foliageM2 = 0f;
            if (d == null) return;
            for (int s = 0; s < d.Submeshes.Length; s++)
            {
                double a = 0;
                int st = d.Submeshes[s].Start, en = st + d.Submeshes[s].Count;
                for (int i = st; i + 2 < en; i += 3)
                {
                    Vector3 p0 = d.Pos[d.Indices[i]], p1 = d.Pos[d.Indices[i + 1]], p2 = d.Pos[d.Indices[i + 2]];
                    a += 0.5 * Vector3.Cross(p1 - p0, p2 - p0).magnitude;
                }
                if (d.Submeshes[s].Slot == 0) barkM2 += (float)a; else foliageM2 += (float)a;
            }
        }

        /// <summary>Builds a DXT5 RGBA texture with alpha-coverage-preserving mipmaps so distant alpha-tested cards do not thin out.</summary>
        public static Texture2D LoadCutoutTexture(byte[] pngBytes, float cutoff, TextureWrapMode wrap, string name)
        {
            float coverage;
            return LoadCutoutTexture(pngBytes, cutoff, wrap, name, out coverage);
        }

        /// <summary>As above; coverage = share of mip-0 texels that pass the cutoff (RG-230 overdraw estimate: covered vs rasterised card area).</summary>
        public static Texture2D LoadCutoutTexture(byte[] pngBytes, float cutoff, TextureWrapMode wrap, string name, out float coverage)
        {
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            if (!ImageConversion.LoadImage(src, pngBytes, false)) { UnityEngine.Object.Destroy(src); throw new InvalidDataException("PNG decode failed: " + name); }
            int w = src.width, h = src.height;
            Color32[] m0 = src.GetPixels32(0);
            UnityEngine.Object.Destroy(src);

            var dst = new Texture2D(w, h, TextureFormat.RGBA32, true, false) { name = name, wrapMode = wrap, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            dst.SetPixels32(m0, 0);

            byte cutByte = (byte)Mathf.Clamp(Mathf.RoundToInt(cutoff * 255f), 1, 254);
            int pass0 = 0;
            for (int i = 0; i < m0.Length; i++) if (m0[i].a >= cutByte) pass0++;
            double cov0 = m0.Length > 0 ? (double)pass0 / m0.Length : 0.0;
            coverage = (float)cov0;

            Color32[] prev = m0;
            int pw = w, ph = h;
            int mips = dst.mipmapCount;
            for (int mip = 1; mip < mips; mip++)
            {
                int mw = Math.Max(1, pw >> 1), mh = Math.Max(1, ph >> 1);
                var cur = new Color32[mw * mh];
                for (int y = 0; y < mh; y++)
                {
                    int y0 = Math.Min(ph - 1, y * 2), y1 = Math.Min(ph - 1, y0 + 1);
                    for (int x = 0; x < mw; x++)
                    {
                        int x0 = Math.Min(pw - 1, x * 2), x1 = Math.Min(pw - 1, x0 + 1);
                        Color32 a = prev[y0 * pw + x0], b = prev[y0 * pw + x1], c = prev[y1 * pw + x0], d = prev[y1 * pw + x1];
                        int wa = a.a + 1, wb = b.a + 1, wc = c.a + 1, wd = d.a + 1, ws = wa + wb + wc + wd;
                        cur[y * mw + x] = new Color32(
                            (byte)((a.r * wa + b.r * wb + c.r * wc + d.r * wd) / ws),
                            (byte)((a.g * wa + b.g * wb + c.g * wc + d.g * wd) / ws),
                            (byte)((a.b * wa + b.b * wb + c.b * wc + d.b * wd) / ws),
                            (byte)((a.a + b.a + c.a + d.a) >> 2));
                    }
                }
                if (cov0 > 0.001 && cur.Length >= 4)
                {
                    float lo = 1f, hi = 2.4f;
                    for (int it = 0; it < 10; it++)
                    {
                        float mid = 0.5f * (lo + hi);
                        int pcnt = 0;
                        for (int i = 0; i < cur.Length; i++) if (cur[i].a * mid >= cutByte) pcnt++;
                        if ((double)pcnt / cur.Length < cov0) lo = mid; else hi = mid;
                    }
                    float scale = 0.5f * (lo + hi);
                    for (int i = 0; i < cur.Length; i++) cur[i].a = (byte)Math.Min(255, Mathf.RoundToInt(cur[i].a * scale));
                }
                dst.SetPixels32(cur, mip);
                prev = cur; pw = mw; ph = mh;
            }
            dst.Apply(false, false);
            dst.Compress(false);
            dst.Apply(false, true);
            return dst;
        }

        public static Texture2D LoadOpaqueTexture(byte[] pngBytes, TextureWrapMode wrap, string name)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = name, wrapMode = wrap, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            if (!ImageConversion.LoadImage(t, pngBytes, false)) { UnityEngine.Object.Destroy(t); throw new InvalidDataException("PNG decode failed: " + name); }
            t.Apply(true, false);
            t.Compress(false);
            t.Apply(false, true);
            return t;
        }

        /// <summary>
        /// RG-214: pre-baked soft radial ground canopy shadow quad (2 tris, multiplicative blend, zero shadow-map cost)
        /// replacing expensive cutout ShadowCaster on tree foliage cards.
        /// </summary>
        public static Mesh BuildCanopyShadowProxy(int speciesIndex, SpeciesSidecar sidecar)
        {
            float minR = speciesIndex == FirTree ? 2.6f : (speciesIndex == Jacaranda ? 6.0f : (speciesIndex == TreeSmall ? 2.0f : 0f));
            return BuildCanopyShadowProxy(sidecar, minR);
        }

        /// <summary>RG-230: the same blob from the species data (ShadowMinR; 0 = none).</summary>
        public static Mesh BuildCanopyShadowProxy(SpeciesSidecar sidecar, float minR)
        {
            if (sidecar == null || minR <= 0f) return null;
            float r = Mathf.Max(minR, sidecar.radius_m * 1.15f);

            const float y = 0.08f;
            var mesh = new Mesh { name = sidecar.species + "_shadow_blob" };
            mesh.SetVertices(new[]
            {
                new Vector3(-r, y, -r),
                new Vector3(-r, y,  r),
                new Vector3( r, y,  r),
                new Vector3( r, y, -r),
            });
            mesh.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0, true);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
