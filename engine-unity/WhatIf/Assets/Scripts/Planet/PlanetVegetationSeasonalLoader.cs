using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-202: reader for RG-200 seasonal vegetation runtime packs (artifacts/rg200/runtime/&lt;species&gt;/).
    /// Loads multi-stage NRM1 meshes (g0..g3, g3_lod1, impostor) and linear _pheno / _normal + sRGB _albedo / _bark textures
    /// once on a worker thread, then builds DXT5 coverage-preserved Texture2Ds on the main thread.
    /// </summary>
    public static class PlanetVegetationSeasonalLoader
    {
        public const int PineConifer = 0, OakDeciduous = 1, CherryBlossom = 2, BerryShrub = 3, MeadowGrass = 4, SeasonalSpeciesCount = 5;
        public static readonly string[] SeasonalSpeciesIds = { "pine_conifer", "oak_deciduous", "cherry_blossom", "berry_shrub", "meadow_grass" };

        [Serializable]
        public sealed class StageEntry { public string file; public float growth; public int tris; }

        [Serializable]
        public sealed class StageMap { public StageEntry g0, g1, g2, g3, g3_lod1; }

        [Serializable]
        public sealed class ImpostorEntry { public string file, albedo, pheno; public float size_m, centre_y_m; public int views, cols, rows; }

        [Serializable]
        public sealed class SeasonalSidecar
        {
            public string schema, species, kind, rig_preset;
            public float height_m, radius_m;
            public StageMap stages;
            public ImpostorEntry impostor;
        }

        public sealed class SeasonalSpeciesRaw
        {
            public string Id;
            public SeasonalSidecar Sidecar;
            public PlanetVegetationLoader.NrmData[] Stages;
            public float[] StageGrowths;
            public PlanetVegetationLoader.NrmData Lod1, Impostor;
            public byte[] BarkPng, AlbedoPng, NormalPng, PhenoPng, ImpAlbedoPng, ImpPhenoPng;
        }

        public sealed class SeasonalPackRaw
        {
            public string Dir;
            public bool Ok;
            public string Error;
            public SeasonalSpeciesRaw[] Species;
            public double ReadMs;
        }

        public sealed class SeasonalSpeciesGpu : IDisposable
        {
            public string Id;
            public SeasonalSidecar Sidecar;
            public bool IsEvergreen, HasImpostor;
            public int StageCount;
            public float[] StageGrowths;
            public Mesh[] StageMeshes;
            public int[][] StageSlots;
            public Mesh Lod1, Impostor;
            public int[] Lod1Slots;
            public Texture2D BarkTex, AlbedoTex, NormalTex, PhenoTex, ImpAlbedoTex, ImpPhenoTex;
            public Material[] StageFoliageMats0, StageFoliageMats1;
            public Material[] StageBarkMats0, StageBarkMats1;
            public Material Lod1FoliageMat, Lod1BarkMat, ImpostorMat;
            public long TexBytes;

            public void Dispose()
            {
                if (StageMeshes != null) for (int i = 0; i < StageMeshes.Length; i++) if (StageMeshes[i] != null) UnityEngine.Object.Destroy(StageMeshes[i]);
                if (Lod1 != null) UnityEngine.Object.Destroy(Lod1);
                if (Impostor != null) UnityEngine.Object.Destroy(Impostor);
                if (BarkTex != null) UnityEngine.Object.Destroy(BarkTex);
                if (AlbedoTex != null) UnityEngine.Object.Destroy(AlbedoTex);
                if (NormalTex != null) UnityEngine.Object.Destroy(NormalTex);
                if (PhenoTex != null) UnityEngine.Object.Destroy(PhenoTex);
                if (ImpAlbedoTex != null) UnityEngine.Object.Destroy(ImpAlbedoTex);
                if (ImpPhenoTex != null) UnityEngine.Object.Destroy(ImpPhenoTex);
                DestroyMats(StageFoliageMats0); DestroyMats(StageFoliageMats1);
                DestroyMats(StageBarkMats0); DestroyMats(StageBarkMats1);
                if (Lod1FoliageMat != null) UnityEngine.Object.Destroy(Lod1FoliageMat);
                if (Lod1BarkMat != null) UnityEngine.Object.Destroy(Lod1BarkMat);
                if (ImpostorMat != null) UnityEngine.Object.Destroy(ImpostorMat);
            }

            static void DestroyMats(Material[] mats)
            {
                if (mats == null) return;
                for (int i = 0; i < mats.Length; i++) if (mats[i] != null) UnityEngine.Object.Destroy(mats[i]);
            }
        }

        static Task<SeasonalPackRaw> sharedTask;
        static readonly object gate = new object();

        public static string FindSeasonalDir()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--veg-seasonal-dir" && Directory.Exists(args[i + 1])) return args[i + 1];

            string p = Application.dataPath;
            for (int k = 0; k < 10 && !string.IsNullOrEmpty(p); k++)
            {
                string c = Path.Combine(p, "artifacts", "rg200", "runtime");
                if (Directory.Exists(c)) return c;
                string c2 = Path.Combine(p, "assets", "original", "whatif-vegetation-rig", "runtime");
                if (Directory.Exists(c2)) return c2;
                p = Path.GetDirectoryName(p);
            }
            return null;
        }

        public static Task<SeasonalPackRaw> BeginLoad()
        {
            lock (gate)
            {
                if (sharedTask != null) return sharedTask;
                string dir = FindSeasonalDir();
                sharedTask = Task.Run(() => LoadFromDisk(dir));
                return sharedTask;
            }
        }

        static SeasonalPackRaw LoadFromDisk(string dir)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return new SeasonalPackRaw { Dir = dir, Ok = false, Error = "artifacts/rg200/runtime directory not found" };

            try
            {
                var list = new SeasonalSpeciesRaw[SeasonalSpeciesCount];
                for (int i = 0; i < SeasonalSpeciesCount; i++)
                {
                    string id = SeasonalSpeciesIds[i];
                    string sdir = Path.Combine(dir, id);
                    string jp = Path.Combine(sdir, id + ".json");
                    if (!File.Exists(jp))
                        return new SeasonalPackRaw { Dir = dir, Ok = false, Error = "missing seasonal manifest " + jp };

                    var sc = JsonUtility.FromJson<SeasonalSidecar>(File.ReadAllText(jp));
                    var sr = new SeasonalSpeciesRaw { Id = id, Sidecar = sc };

                    bool hasG3 = sc.stages != null && sc.stages.g3 != null && !string.IsNullOrEmpty(sc.stages.g3.file);
                    int nStages = hasG3 ? 4 : 3;
                    sr.Stages = new PlanetVegetationLoader.NrmData[nStages];
                    sr.StageGrowths = new float[nStages];
                    StageEntry[] entries = hasG3
                        ? new[] { sc.stages.g0, sc.stages.g1, sc.stages.g2, sc.stages.g3 }
                        : new[] { sc.stages.g0, sc.stages.g1, sc.stages.g2 };

                    for (int st = 0; st < nStages; st++)
                    {
                        sr.Stages[st] = PlanetVegetationLoader.ReadNrm(Path.Combine(sdir, entries[st].file));
                        sr.StageGrowths[st] = entries[st].growth;
                    }
                    if (sc.stages != null && sc.stages.g3_lod1 != null && !string.IsNullOrEmpty(sc.stages.g3_lod1.file))
                    {
                        string l1p = Path.Combine(sdir, sc.stages.g3_lod1.file);
                        if (File.Exists(l1p)) sr.Lod1 = PlanetVegetationLoader.ReadNrm(l1p);
                    }

                    sr.AlbedoPng = File.ReadAllBytes(Path.Combine(sdir, id + "_foliage_albedo.png"));
                    sr.NormalPng = File.ReadAllBytes(Path.Combine(sdir, id + "_foliage_normal.png"));
                    sr.PhenoPng = File.ReadAllBytes(Path.Combine(sdir, id + "_foliage_pheno.png"));
                    string bp = Path.Combine(sdir, id + "_bark.png");
                    if (File.Exists(bp)) sr.BarkPng = File.ReadAllBytes(bp);

                    if (sc.impostor != null && !string.IsNullOrEmpty(sc.impostor.file))
                    {
                        string ip = Path.Combine(sdir, sc.impostor.file);
                        string iap = Path.Combine(sdir, sc.impostor.albedo);
                        string ipp = Path.Combine(sdir, sc.impostor.pheno);
                        if (File.Exists(ip) && File.Exists(iap) && File.Exists(ipp))
                        {
                            sr.Impostor = PlanetVegetationLoader.ReadNrm(ip);
                            sr.ImpAlbedoPng = File.ReadAllBytes(iap);
                            sr.ImpPhenoPng = File.ReadAllBytes(ipp);
                        }
                    }
                    list[i] = sr;
                }
                return new SeasonalPackRaw { Dir = dir, Ok = true, Species = list, ReadMs = sw.Elapsed.TotalMilliseconds };
            }
            catch (Exception e)
            {
                return new SeasonalPackRaw { Dir = dir, Ok = false, Error = e.Message, ReadMs = sw.Elapsed.TotalMilliseconds };
            }
        }

        /// <summary>Builds a linear DXT5 RGBA texture with alpha-coverage-preserving mipmaps for _foliage_pheno / _impostor_pheno.</summary>
        public static Texture2D LoadPhenoTexture(byte[] pngBytes, float cutoff, TextureWrapMode wrap, string name, out long gpuBytes)
        {
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (!ImageConversion.LoadImage(src, pngBytes, false)) { UnityEngine.Object.Destroy(src); throw new InvalidDataException("PNG decode failed: " + name); }
            int w = src.width, h = src.height;
            Color32[] m0 = src.GetPixels32(0);
            UnityEngine.Object.Destroy(src);

            var dst = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = name, wrapMode = wrap, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            dst.SetPixels32(m0, 0);

            byte cutByte = (byte)Mathf.Clamp(Mathf.RoundToInt(cutoff * 255f), 1, 254);
            int pass0 = 0;
            for (int i = 0; i < m0.Length; i++) if (m0[i].a >= cutByte) pass0++;
            double cov0 = m0.Length > 0 ? (double)pass0 / m0.Length : 0.0;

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
                        // Pick dominant opaque sample for R (organ_id) and G (phase) to avoid interpolating organ classes across mip edges.
                        Color32 dom = a;
                        if (b.a > dom.a) dom = b;
                        if (c.a > dom.a) dom = c;
                        if (d.a > dom.a) dom = d;
                        int wa = a.a + 1, wb = b.a + 1, wc = c.a + 1, wd = d.a + 1, ws = wa + wb + wc + wd;
                        cur[y * mw + x] = new Color32(
                            dom.r,
                            dom.g,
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
            gpuBytes = (long)(w * h * 4L / 3L);   // DXT5 ~1 B/px * 1.33 mips
            return dst;
        }

        public static Texture2D LoadLinearTexture(byte[] pngBytes, TextureWrapMode wrap, string name, out long gpuBytes)
        {
            var t = new Texture2D(2, 2, TextureFormat.RGB24, true, true) { name = name, wrapMode = wrap, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            if (!ImageConversion.LoadImage(t, pngBytes, false)) { UnityEngine.Object.Destroy(t); throw new InvalidDataException("PNG decode failed: " + name); }
            int w = t.width, h = t.height;
            t.Apply(true, false);
            t.Compress(false);
            t.Apply(false, true);
            gpuBytes = (long)(w * h * 2L / 3L);   // DXT1 0.5 B/px * 1.33 mips
            return t;
        }
    }
}
