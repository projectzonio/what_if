using System;
using System.Collections.Generic;

namespace NightRacer.Physics.PluginHost
{
    /// <summary>Which plugin a drive uses and why.</summary>
    public sealed class PluginSelectionResult
    {
        /// <summary>The id to use, or null when no plugin is offered at all (the drive must refuse to start).</summary>
        public string Id;
        /// <summary>The id that was asked for (after defaulting) and where that came from, e.g. "user settings".</summary>
        public string Requested = "", RequestSource = "";
        /// <summary>True when <see cref="Id"/> is not the requested id.</summary>
        public bool FellBack;
        /// <summary>Human-readable notice for a fallback or a refusal; empty when the requested plugin is used.</summary>
        public string Notice = "";
    }

    public static class PluginSelection
    {
        /// <summary>
        /// Fallback rule (RG-022): the requested id if it is offered; otherwise the default id; otherwise the first offered id (ordinal order);
        /// otherwise none. An empty request means the default. Pure function.
        /// </summary>
        public static PluginSelectionResult Resolve(string requested, string requestSource, string defaultId, IReadOnlyList<string> offered)
        {
            var r = new PluginSelectionResult();
            if (string.IsNullOrEmpty(requested)) { requested = defaultId ?? ""; requestSource = "default"; }
            r.Requested = requested;
            r.RequestSource = requestSource ?? "";
            var ids = new List<string>(offered ?? Array.Empty<string>());
            ids.Sort(StringComparer.Ordinal);

            if (ids.Contains(requested)) { r.Id = requested; return r; }
            r.FellBack = true;
            string head = "physics plugin '" + requested + "' (" + r.RequestSource + ") is not available";
            if (!string.IsNullOrEmpty(defaultId) && ids.Contains(defaultId))
            {
                r.Id = defaultId;
                r.Notice = head + "; using the default '" + defaultId + "'";
            }
            else if (ids.Count > 0)
            {
                r.Id = ids[0];
                r.Notice = head + (string.Equals(requested, defaultId, StringComparison.Ordinal) ? "" : ", nor is the default '" + defaultId + "'") + "; using '" + ids[0] + "'";
            }
            else
            {
                r.Id = null;
                r.Notice = "no valid physics plugin is installed: " + head + " and nothing else is offered";
            }
            return r;
        }
    }

    /// <summary>
    /// Interim handling carrier without an SDK change (RG-022 decision 5): the plugins read the path of their handling JSON from
    /// <see cref="EnvVar"/> inside Initialize. The host sets it immediately before Initialize of one plugin and restores the previous value
    /// afterwards, so nothing leaks into other plugins or later runs. An SDK field for this is an RG-028 proposal.
    /// </summary>
    public sealed class HandlingCarrier : IDisposable
    {
        public const string EnvVar = "NIGHTRACER_HANDLING_JSON";

        readonly string _previous;
        bool _disposed;

        HandlingCarrier(string path)
        {
            _previous = Environment.GetEnvironmentVariable(EnvVar);
            Environment.SetEnvironmentVariable(EnvVar, string.IsNullOrEmpty(path) ? null : path);
        }

        /// <summary>Sets the variable to <paramref name="path"/> (null or empty: unset, the plugin uses its compiled defaults) until Dispose.</summary>
        public static HandlingCarrier Begin(string path) => new HandlingCarrier(path);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Environment.SetEnvironmentVariable(EnvVar, _previous);
        }

        /// <summary>
        /// Precedence: command-line override, then the user's settings override, then the manifest "config" file, then none (compiled defaults).
        /// <paramref name="source"/> names the layer that won.
        /// </summary>
        public static string Choose(string commandLine, string userSetting, string manifestConfig, out string source)
        {
            if (!string.IsNullOrEmpty(commandLine)) { source = "command line"; return commandLine; }
            if (!string.IsNullOrEmpty(userSetting)) { source = "user settings"; return userSetting; }
            if (!string.IsNullOrEmpty(manifestConfig)) { source = "plugin manifest config"; return manifestConfig; }
            source = "compiled defaults";
            return null;
        }
    }
}
