using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace NightRacer.PlanetViewer
{
    /// <summary>
    /// RG-202: seasonal vegetation loader.
    /// Reuses RG-193 Poly Haven 7 tree/shrub/fern species directly via PlanetVegetationLoader.BeginLoad(),
    /// and loads only RG-200 meadow_grass (artifacts/rg200/runtime/meadow_grass/) for seasonal flowering grass.
    /// </summary>
    public static class PlanetVegetationSeasonalLoader
    {
        public const int MeadowGrass = 4, SeasonalSpeciesCount = 5;
        public const string MeadowGrassId = "meadow_grass";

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
            public byte[] AlbedoPng, PhenoPng;
        }

        public sealed class SeasonalPackRaw
        {
            public string Dir;
            public bool Ok;
            public string Error;
            public SeasonalSpeciesRaw[] Species;
            public double ReadMs;
        }

        static Task<SeasonalPackRaw> sharedGrassTask;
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

        /// <summary>Starts loading RG-193 Poly Haven tree/shrub/fern assets on a worker thread (reuses PlanetVegetationLoader.BeginLoad).</summary>
        public static Task<PlanetVegetationLoader.PackRaw> BeginTreeLoad() => PlanetVegetationLoader.BeginLoad();

        /// <summary>Starts loading RG-200 meadow_grass seasonal assets on a worker thread (without loading RG-200 tree/shrub files).</summary>
        public static Task<SeasonalPackRaw> BeginLoad()
        {
            lock (gate)
            {
                if (sharedGrassTask != null) return sharedGrassTask;
                string dir = FindSeasonalDir();
                sharedGrassTask = Task.Run(() => LoadMeadowGrassFromDisk(dir));
                return sharedGrassTask;
            }
        }

        static SeasonalPackRaw LoadMeadowGrassFromDisk(string dir)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return new SeasonalPackRaw { Dir = dir, Ok = false, Error = "artifacts/rg200/runtime directory not found" };

            try
            {
                string sdir = Path.Combine(dir, MeadowGrassId);
                string jp = Path.Combine(sdir, MeadowGrassId + ".json");
                if (!File.Exists(jp))
                    return new SeasonalPackRaw { Dir = dir, Ok = false, Error = "missing meadow_grass manifest " + jp };

                var sc = JsonUtility.FromJson<SeasonalSidecar>(File.ReadAllText(jp));
                var sr = new SeasonalSpeciesRaw { Id = MeadowGrassId, Sidecar = sc };
                StageEntry[] entries = { sc.stages.g0, sc.stages.g1, sc.stages.g2 };
                sr.Stages = new PlanetVegetationLoader.NrmData[entries.Length];
                sr.StageGrowths = new float[entries.Length];
                for (int st = 0; st < entries.Length; st++)
                {
                    sr.Stages[st] = PlanetVegetationLoader.ReadNrm(Path.Combine(sdir, entries[st].file));
                    sr.StageGrowths[st] = entries[st].growth;
                }
                sr.AlbedoPng = File.ReadAllBytes(Path.Combine(sdir, MeadowGrassId + "_foliage_albedo.png"));
                sr.PhenoPng = File.ReadAllBytes(Path.Combine(sdir, MeadowGrassId + "_foliage_pheno.png"));

                var list = new SeasonalSpeciesRaw[SeasonalSpeciesCount];
                list[MeadowGrass] = sr;
                return new SeasonalPackRaw { Dir = dir, Ok = true, Species = list, ReadMs = sw.Elapsed.TotalMilliseconds };
            }
            catch (Exception e)
            {
                return new SeasonalPackRaw { Dir = dir, Ok = false, Error = e.Message, ReadMs = sw.Elapsed.TotalMilliseconds };
            }
        }

        /// <summary>Builds a linear DXT5 RGBA texture with alpha-coverage-preserving mipmaps for _foliage_pheno.</summary>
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
            gpuBytes = (long)(w * h * 4L / 3L);
            return dst;
        }
    }
}
