using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NightRacer.Physics.PluginManifest
{
    /// <summary>
    /// Validates one plugin folder against the host (RG-021). Never throws: a missing, corrupt or incompatible plugin yields
    /// <see cref="PluginValidationResult.Ok"/> == false with readable issues, and the caller simply does not load it.
    /// The checks (declared entry, hash, API/capabilities) detect mistakes and corruption; they are not a sandbox, because a loaded DLL is executable code.
    /// </summary>
    public static class PluginFolderValidator
    {
        public static PluginValidationResult Validate(string pluginFolder, ApiVersion hostApi, PhysicsCapabilities hostRequires = PhysicsCapabilities.None)
        {
            var r = new PluginValidationResult { Folder = pluginFolder ?? "" };
            try
            {
                ValidateCore(pluginFolder, hostApi, hostRequires, r);
            }
            catch (Exception ex)
            {
                // IO races, access denied, path too long, ...: reject, never crash the game.
                r.Add(PluginIssueCode.InternalError, "", ex.GetType().Name + ": " + ex.Message);
                r.EntryAssemblyPath = null;
                r.ConfigFilePath = null;
            }
            return r;
        }

        private static void ValidateCore(string pluginFolder, ApiVersion hostApi, PhysicsCapabilities hostRequires, PluginValidationResult r)
        {
            if (string.IsNullOrEmpty(pluginFolder) || !Directory.Exists(pluginFolder))
            {
                r.Add(PluginIssueCode.FolderMissing, "", "plugin folder does not exist");
                return;
            }
            string folderFull = Path.GetFullPath(pluginFolder);
            if ((File.GetAttributes(folderFull) & FileAttributes.ReparsePoint) != 0)
            {
                r.Add(PluginIssueCode.PathTraversal, "", "the plugin folder itself is a symbolic link or junction");
                return;
            }

            string manifestPath = Path.Combine(folderFull, PluginManifestData.FileName);
            if (!File.Exists(manifestPath))
            {
                r.Add(PluginIssueCode.ManifestMissing, PluginManifestData.FileName, "no " + PluginManifestData.FileName + " in the folder (a DLL without a manifest is never loaded)");
                return;
            }
            if ((File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) != 0)
            {
                r.Add(PluginIssueCode.PathTraversal, PluginManifestData.FileName, "the manifest is a symbolic link");
                return;
            }
            long length = new FileInfo(manifestPath).Length;
            if (length > ManifestParser.MaxManifestBytes)
            {
                r.Add(PluginIssueCode.ManifestTooLarge, PluginManifestData.FileName, length + " bytes exceeds the limit of " + ManifestParser.MaxManifestBytes);
                return;
            }

            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(manifestPath));
                if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
            {
                r.Add(PluginIssueCode.ManifestUnreadable, PluginManifestData.FileName, ex.Message);
                return;
            }

            if (!ManifestParser.TryParse(text, out PluginManifestData m, r.Issues)) return;
            r.Manifest = m;

            string folderName = Path.GetFileName(folderFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (!string.Equals(folderName, m.Id, StringComparison.OrdinalIgnoreCase))
                r.Add(PluginIssueCode.FolderNameMismatch, "id", "folder is named '" + folderName + "' but the manifest id is '" + m.Id + "'");

            // Compatibility through the SDK rule (same major, plugin minor <= host minor, required capabilities).
            switch (PhysicsSdk.CheckCompatibility(hostApi, hostRequires, m.ToPluginInfo()))
            {
                case CompatibilityResult.MajorMismatch:
                    r.Add(PluginIssueCode.ApiMajorMismatch, "apiVersion", "plugin needs API " + m.ApiVersion + ", this game provides " + hostApi + " (different major version)");
                    break;
                case CompatibilityResult.PluginRequiresNewerMinor:
                    r.Add(PluginIssueCode.ApiMinorTooNew, "apiVersion", "plugin needs API " + m.ApiVersion + ", this game provides only " + hostApi + " (update the game or use an older plugin)");
                    break;
                case CompatibilityResult.MissingCapabilities:
                    r.Add(PluginIssueCode.CapabilityMissing, "capabilities", "the game requires " + (hostRequires & ~m.Capabilities) + " which the plugin does not declare");
                    break;
            }

            string why = PluginPaths.ResolveFile(folderFull, m.EntryAssembly, out string entryFull, out bool missing);
            if (why != null)
                r.Add(missing ? PluginIssueCode.EntryMissing : PluginIssueCode.PathTraversal, "entry.assembly", "'" + m.EntryAssembly + "': " + why);
            else
            {
                string actual = Sha256Hex(entryFull);
                if (!string.Equals(actual, m.Sha256, StringComparison.Ordinal))
                    r.Add(PluginIssueCode.HashMismatch, "sha256", "'" + m.EntryAssembly + "' has SHA-256 " + actual + ", the manifest declares " + m.Sha256);
            }

            string configFull = null;
            if (m.ConfigPath != null)
            {
                why = PluginPaths.ResolveFile(folderFull, m.ConfigPath, out configFull, out missing);
                if (why != null) r.Add(missing ? PluginIssueCode.ConfigMissing : PluginIssueCode.PathTraversal, "config", "'" + m.ConfigPath + "': " + why);
            }

            if (r.Ok)
            {
                r.EntryAssemblyPath = entryFull;
                r.ConfigFilePath = configFull;
            }
        }

        /// <summary>Lower-case hex SHA-256 of a file; use it to fill the manifest's "sha256" when packaging a plugin.</summary>
        public static string Sha256Hex(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                var sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
