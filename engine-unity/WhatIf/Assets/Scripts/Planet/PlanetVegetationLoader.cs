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
                var list = new SpeciesRaw[SpeciesCount];
                for (int i = 0; i < SpeciesCount; i++)
                {
                    string id = SpeciesIds[i];
                    string der = Path.Combine(thirdpartyDir, "polyhaven-" + id, "files", "derivatives");
                    string jp = Path.Combine(der, id + ".json");
                    if (!File.Exists(jp)) return new PackRaw { Dir = thirdpartyDir, Ok = false, Error = "missing sidecar " + jp };
                    var sc = JsonUtility.FromJson<SpeciesSidecar>(File.ReadAllText(jp));
                    var sr = new SpeciesRaw { Id = id, Sidecar = sc };
                    sr.Lod0 = ReadNrm(Path.Combine(der, id + "_lod0.nrm"));
                    string l1p = Path.Combine(der, id + "_lod1.nrm");
                    if (File.Exists(l1p)) sr.Lod1 = ReadNrm(l1p);
                    string folp = Path.Combine(der, id + "_foliage.png");
                    if (!File.Exists(folp)) return new PackRaw { Dir = thirdpartyDir, Ok = false, Error = "missing foliage png " + folp };
                    sr.FoliagePng = File.ReadAllBytes(folp);
                    if (sc.kind == "tree")
                    {
                        string bp = Path.Combine(der, id + "_bark.png");
                        if (File.Exists(bp)) sr.BarkPng = File.ReadAllBytes(bp);
                        string ip = Path.Combine(der, id + "_impostor.nrm");
                        string itp = Path.Combine(der, id + "_impostor.png");
                        if (File.Exists(ip) && File.Exists(itp)) { sr.Impostor = ReadNrm(ip); sr.ImpostorPng = File.ReadAllBytes(itp); }
                    }
                    list[i] = sr;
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

        /// <summary>Builds a DXT5 RGBA texture with alpha-coverage-preserving mipmaps so distant alpha-tested cards do not thin out.</summary>
        public static Texture2D LoadCutoutTexture(byte[] pngBytes, float cutoff, TextureWrapMode wrap, string name)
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
            if (sidecar == null) return null;
            float r;
            if (speciesIndex == FirTree) r = Mathf.Max(2.6f, sidecar.radius_m * 1.15f);
            else if (speciesIndex == Jacaranda) r = Mathf.Max(6.0f, sidecar.radius_m * 1.15f);
            else if (speciesIndex == TreeSmall) r = Mathf.Max(2.0f, sidecar.radius_m * 1.15f);
            else return null;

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
