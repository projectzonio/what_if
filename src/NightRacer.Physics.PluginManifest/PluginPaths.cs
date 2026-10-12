using System;
using System.IO;

namespace NightRacer.Physics.PluginManifest
{
    /// <summary>
    /// Path rules for everything a manifest points at. Only relative, forward-slash paths that stay inside the plugin folder are accepted;
    /// nothing is ever searched for or taken from another folder.
    /// </summary>
    public static class PluginPaths
    {
        private static readonly string[] Reserved =
        {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// <summary>
        /// Syntax-only check of a declared path. Returns null if acceptable, otherwise a reason; a reason starting with "traversal" means
        /// the path tries to leave the plugin folder (absolute, drive/UNC, "..").
        /// </summary>
        public static string CheckRelative(string path, string requiredExtension)
        {
            if (string.IsNullOrEmpty(path)) return "path is empty";
            if (path.Length > 200) return "path is longer than 200 characters";
            foreach (char c in path)
                if (c < ' ' || c == 0x7f) return "path contains a control character";
            if (path.IndexOf('\\') >= 0) return "traversal/format: backslash is not allowed, use '/' separators";
            if (path[0] == '/') return "traversal: absolute path";
            if (path.IndexOf(':') >= 0) return "traversal: ':' (drive letter, stream or URL) is not allowed";
            if (path.IndexOfAny(new[] { '<', '>', '"', '|', '?', '*' }) >= 0) return "path contains a character that is invalid on Windows";

            foreach (string seg in path.Split('/'))
            {
                if (seg.Length == 0) return "path has an empty segment";
                if (seg == ".") return "path contains '.' segment";
                if (seg == "..") return "traversal: '..' segment";
                if (seg[seg.Length - 1] == '.' || seg[seg.Length - 1] == ' ') return "segment '" + seg + "' ends with '.' or space";
                int dot = seg.IndexOf('.');
                string stem = dot >= 0 ? seg.Substring(0, dot) : seg;
                foreach (string r in Reserved)
                    if (string.Equals(stem, r, StringComparison.OrdinalIgnoreCase)) return "segment '" + seg + "' is a reserved device name";
            }

            if (requiredExtension != null && !path.EndsWith(requiredExtension, StringComparison.OrdinalIgnoreCase))
                return "path must end with " + requiredExtension;
            return null;
        }

        /// <summary>
        /// Resolves an already syntax-checked relative path against <paramref name="folderFull"/> (a full path) and verifies that the result is
        /// an existing regular file inside the folder, with no symbolic link / junction on the way. Returns null on success, else a reason.
        /// </summary>
        public static string ResolveFile(string folderFull, string relative, out string fileFull, out bool missing)
        {
            fileFull = null;
            missing = false;
            string root = folderFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return "traversal: resolves outside the plugin folder";

            // Walk component by component: refuse reparse points (symlinks, junctions), which could point out of the folder.
            string current = root.TrimEnd(Path.DirectorySeparatorChar);
            string[] segs = full.Substring(root.Length).Split(Path.DirectorySeparatorChar);
            for (int i = 0; i < segs.Length; i++)
            {
                current = Path.Combine(current, segs[i]);
                bool last = i == segs.Length - 1;
                if (last ? !File.Exists(current) : !Directory.Exists(current))
                {
                    if (!last && File.Exists(current)) return "a path component is a file, not a folder";
                    missing = true;
                    if (last && Directory.Exists(current)) return "path is a folder, not a file";
                    return "file does not exist";
                }
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return "traversal: '" + segs[i] + "' is a symbolic link or junction";
            }
            fileFull = full;
            return null;
        }
    }
}
