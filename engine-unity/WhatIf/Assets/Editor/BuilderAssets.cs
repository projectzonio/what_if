using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Idempotent asset writes for the batch builders (GameBuilder, CameraBuilder, Kn5Builder). A rerun of any Setup must leave `git status` clean when nothing changed:
//  - AssetDatabase.CreateAsset over an existing path replaces the asset, so every Setup rewrote the committed materials and scenes;
//  - a new scene gets random local fileIDs, so a byte compare always differs.
// SaveMaterial copies the new values into the existing asset (same GUID, no rewrite when equal). SaveScene saves to a temporary scene and replaces the committed file
// only when the content differs after masking local fileIDs; references to other assets (guid) are still compared.
public static class BuilderAssets
{
    public static Material SaveMaterial(Material m, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        // the URP shader GUI fills RenderType, the disabled MOTIONVECTORS pass and the legacy _Color when Unity validates a material; do it here, or the committed
        // (validated) asset and the fresh one always differ
        var editor = (MaterialEditor)Editor.CreateEditor(m);
        editor.customShaderGUI?.ValidateMaterial(m);
        Object.DestroyImmediate(editor);
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
        EditorUtility.CopySerialized(m, existing);
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(m);
        return existing;
    }

    public static void SaveScene(Scene scene, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (!File.Exists(path))
        {
            if (!EditorSceneManager.SaveScene(scene, path)) throw new System.Exception("scene save failed: " + path);
            return;
        }
        string tmp = Path.Combine(Path.GetDirectoryName(path), "_builder_tmp.unity").Replace('\\', '/');
        if (!EditorSceneManager.SaveScene(scene, tmp)) throw new System.Exception("scene save failed: " + tmp);
        bool same = Canonical(File.ReadAllText(tmp)) == Canonical(File.ReadAllText(path));
        if (!same) File.Copy(tmp, path, true);   // the committed .meta (scene GUID) stays
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);   // release the temporary scene before deleting it
        AssetDatabase.DeleteAsset(tmp);
        if (!same) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        Debug.Log((same ? "scene unchanged: " : "scene updated: ") + path);
    }

    static readonly Regex Anchor = new Regex(@"&-?\d+");
    static readonly Regex LocalRef = new Regex(@"\{fileID: -?[1-9]\d*\}");

    // Order-independent form of a Unity YAML file: local fileIDs masked, documents sorted (Unity orders documents by fileID).
    static string Canonical(string yaml)
    {
        var docs = new List<string>();
        foreach (string d in Regex.Split(yaml.Replace("\r\n", "\n"), @"(?m)^--- ")) docs.Add(LocalRef.Replace(Anchor.Replace(d, "&"), "{fileID: L}"));
        docs.Sort(System.StringComparer.Ordinal);
        return string.Join("\n--- ", docs);
    }
}
