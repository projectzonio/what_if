using System;
using System.Collections.Generic;
using System.IO;

namespace NightRacer.Physics.PluginManifest
{
    /// <summary>Result of scanning a plugins root: accepted plugins and a rejection report per folder. Rejections never stop the scan.</summary>
    public sealed class PluginScanResult
    {
        public List<PluginValidationResult> Accepted { get; } = new List<PluginValidationResult>();
        public List<PluginValidationResult> Rejected { get; } = new List<PluginValidationResult>();
        /// <summary>Problems with the root itself (missing, unreadable).</summary>
        public List<PluginIssue> RootIssues { get; } = new List<PluginIssue>();
    }

    public static class PluginDiscovery
    {
        /// <summary>
        /// Looks at the direct sub-folders of <paramref name="pluginsRoot"/> only. Every sub-folder is validated on its own; a loose DLL, a nested
        /// folder or a folder without plugin.json is never picked up. Duplicate ids: the first in ordinal folder order wins, the rest are rejected.
        /// </summary>
        public static PluginScanResult Scan(string pluginsRoot, ApiVersion hostApi, PhysicsCapabilities hostRequires = PhysicsCapabilities.None)
        {
            var scan = new PluginScanResult();
            string[] dirs;
            try
            {
                if (string.IsNullOrEmpty(pluginsRoot) || !Directory.Exists(pluginsRoot))
                {
                    scan.RootIssues.Add(new PluginIssue(PluginIssueCode.FolderMissing, "", "plugins folder does not exist"));
                    return scan;
                }
                dirs = Directory.GetDirectories(pluginsRoot);
            }
            catch (Exception ex)
            {
                scan.RootIssues.Add(new PluginIssue(PluginIssueCode.InternalError, "", ex.GetType().Name + ": " + ex.Message));
                return scan;
            }

            Array.Sort(dirs, StringComparer.Ordinal);
            var ids = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string dir in dirs)
            {
                PluginValidationResult r = PluginFolderValidator.Validate(dir, hostApi, hostRequires);
                if (r.Ok)
                {
                    if (ids.TryGetValue(r.Manifest.Id, out string first))
                    {
                        r.Add(PluginIssueCode.DuplicateId, "id", "id '" + r.Manifest.Id + "' is already provided by '" + first + "'");
                        r.EntryAssemblyPath = null;
                        r.ConfigFilePath = null;
                    }
                    else ids[r.Manifest.Id] = Path.GetFileName(dir);
                }
                (r.Ok ? scan.Accepted : scan.Rejected).Add(r);
            }
            return scan;
        }
    }
}
