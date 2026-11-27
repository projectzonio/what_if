using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// RG-148: does the Unity PNG importer / ImageConversion honour the gAMA chunk (0.45455) of Poly Haven maps?
// Usage (batchmode): -executeMethod GammaProbe.Run -gammaProbePng <png> -gammaProbeOut <json>
// Imports the PNG with sRGB off, no compression, no mipmaps; reads texels via GetPixels32 and compares them in a separate script (Pillow) with the raw bytes.
public static class GammaProbe
{
    static string Arg(string n) { string[] a = System.Environment.GetCommandLineArgs(); for (int i = 0; i < a.Length - 1; i++) if (a[i] == n) return a[i + 1]; return null; }

    public static void Run()
    {
        string src = Arg("-gammaProbePng"), outp = Arg("-gammaProbeOut");
        string dst = "Assets/GammaProbeTmp/probe.png";
        Directory.CreateDirectory("Assets/GammaProbeTmp");
        File.Copy(src, dst, true);
        AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(dst);
        imp.sRGBTexture = false; imp.textureType = TextureImporterType.Default; imp.textureCompression = TextureImporterCompression.Uncompressed;
        imp.mipmapEnabled = false; imp.isReadable = true; imp.npotScale = TextureImporterNPOTScale.None; imp.maxTextureSize = 8192;
        imp.SaveAndReimport();
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(dst);
        var sb = new StringBuilder();
        sb.Append("{\"src\":\"" + src.Replace("\\", "/") + "\",\"w\":" + tex.width + ",\"h\":" + tex.height + ",\"format\":\"" + tex.format + "\",\"importer\":[");
        Color32[] px = tex.GetPixels32();
        // the same raster via the runtime decoder (what WorldGenGround uses)
        var rt = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
        ImageConversion.LoadImage(rt, File.ReadAllBytes(src), false);
        Color32[] px2 = rt.GetPixels32();
        int n = 0, step = 997;
        var sb2 = new StringBuilder();
        for (int i = 0; i < px.Length && n < 40; i += step, n++)
        {
            int x = i % tex.width, y = i / tex.width;   // GetPixels32: row 0 = bottom
            if (n > 0) { sb.Append(","); sb2.Append(","); }
            sb.Append("[" + x + "," + y + "," + px[i].r + "," + px[i].g + "," + px[i].b + "," + px[i].a + "]");
            sb2.Append("[" + x + "," + y + "," + px2[i].r + "," + px2[i].g + "," + px2[i].b + "," + px2[i].a + "]");
        }
        sb.Append("],\"loadimage\":[" + sb2 + "],\"loadimage_wh\":[" + rt.width + "," + rt.height + "]}");
        File.WriteAllText(outp, sb.ToString());
        AssetDatabase.DeleteAsset("Assets/GammaProbeTmp");
        Debug.Log("GammaProbe: wrote " + outp);
    }
}
