using System;
using System.Collections.Generic;
using System.IO;
using NightRacer.Physics;
using NightRacer.Physics.PluginHost;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>The drive selection: which plugin was asked for, which one is used and why.</summary>
    public sealed class DrivePluginChoice
    {
        public PluginSelectionResult Selection;
        public PhysicsSettingsResult Settings;
        /// <summary>Plugins that were tried and failed in Initialize/Reset before <see cref="PluginSelectionResult.Id"/> (fallback chain), with the reason.</summary>
        public readonly List<string> Failed = new List<string>();
        public string Id => Selection != null ? Selection.Id : null;
    }

    /// <summary>
    /// THE seam between the game and its physics plugins (RG-022, replaces the RG-023 compile-time switch). The game references no plugin assembly:
    /// plugins are discovered ONCE per process from &lt;player folder&gt;/Plugins/Physics/&lt;id&gt;/ (plugin.json + DLL, RG-021 manifest) by
    /// <see cref="PluginCatalog"/> (Mono Assembly.LoadFrom, never unloaded; a plugin copied in while the game runs appears after a restart).
    ///
    /// Selection: test / smoke runners take `--plugin &lt;id&gt;` or their <see cref="DefaultName"/> fixture. The drive mode takes `--plugin`, else
    /// the physics settings (Settings/physics.default.json + UserData/physics.json), and falls back to the shipped default, then to the first offered
    /// plugin, with a notice; with nothing offered the drive refuses to start (no hidden built-in physics).
    ///
    /// Trust: first-party trusted DLLs only. Managed try/catch (here and in the adapter) is error reporting, not isolation: native crashes, infinite
    /// loops and malicious code in a plugin are not contained.
    /// </summary>
    public static class PhysicsPluginSource
    {
        /// <summary>Fixture plugin of the test / smoke runners when no `--plugin` is given (keeps every regression's meaning).</summary>
        public const string DefaultName = "testrig";
        public const string Argument = "--plugin";
        /// <summary>Test hook: scan another folder instead of &lt;player folder&gt;/Plugins/Physics.</summary>
        public const string RootArgument = "--plugin-root";
        /// <summary>Handling file for the plugin the drive selected (highest precedence of the handling carrier).</summary>
        public const string HandlingArgument = "--handling";

        static PluginCatalog _catalog;
        static readonly HashSet<string> LoggedMissing = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<string> LoggedHandling = new HashSet<string>(StringComparer.Ordinal);
        static PhysicsSettingsResult _settings;

        /// <summary>&lt;player folder&gt;/Plugins/Physics, or the `--plugin-root` argument.</summary>
        public static string Root
        {
            get
            {
                string r = Arg(RootArgument, null);
                return Path.GetFullPath(r ?? Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Plugins", "Physics"));
            }
        }

        /// <summary>The startup scan (done on first use, logged once). Never null, never throws.</summary>
        public static PluginCatalog Catalog
        {
            get
            {
                if (_catalog != null) return _catalog;
                string root = Root;
                try { Directory.CreateDirectory(root); }   // an empty folder tells a user where plugins go
                catch (Exception e) { Debug.LogWarning("[NightRacer] cannot create " + root + ": " + e.Message); }
                _catalog = PluginCatalog.Discover(root);
                foreach (string line in _catalog.DescribeLines())
                {
                    if (line.StartsWith("not offered", StringComparison.Ordinal) || line.StartsWith("root:", StringComparison.Ordinal)) Debug.LogWarning("[NightRacer] " + line);
                    else Debug.Log("[NightRacer] " + line);
                }
                return _catalog;
            }
        }

        static string Arg(string name, string def)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return def;
        }

        public static string NameFromCommandLine() { return NameFromCommandLine(DefaultName); }

        public static string NameFromCommandLine(string fallback) { return Arg(Argument, fallback); }

        public static bool HasPluginArgument() { return Arg(Argument, null) != null; }

        /// <summary>Why <paramref name="id"/> is not offered (its failures, or "not installed").</summary>
        public static string WhyNotOffered(string id)
        {
            var why = new List<string>();
            foreach (PluginFailure f in Catalog.Failures) if (f.Id == id) why.Add(f.Stage + "/" + f.Code + ": " + f.Message);
            return why.Count > 0 ? string.Join("; ", why) : "no folder " + id + " under " + Catalog.Root;
        }

        /// <summary>New instance of an offered plugin, or null (logged once per id). Does not Initialize it: the adapter does, inside the handling carrier.</summary>
        public static IPhysicsPlugin Create(string id)
        {
            if (Catalog.TryCreate(id, out IPhysicsPlugin p, out string error)) return p;
            if (LoggedMissing.Add(id)) Debug.LogWarning("[NightRacer] physics plugin '" + id + "' is not available: " + (Catalog.Find(id) == null ? WhyNotOffered(id) : error));
            return null;
        }

        /// <summary>RG-037: the in-game plugin switch (F4 + reset). Beats `--plugin` and the settings for the rest of the process; null = not used.</summary>
        public static string SessionPlugin;

        /// <summary>RG-037: forget the cached settings so the next drive start re-reads UserData/physics.json (the plugin catalog stays, it is per process).</summary>
        public static void ReloadSettings() { _settings = null; }

        /// <summary>RG-096: print the 'physics plugin ... handling:' line again at the next Initialize (a hot swap back to an earlier plugin must leave a log line too).</summary>
        public static void ResetHandlingLog() { LoggedHandling.Clear(); }

        static PhysicsSettingsResult Settings
        {
            get { return _settings ?? (_settings = PhysicsSettingsLoader.LoadDefaultLocations()); }
        }

        /// <summary>
        /// Handling carrier scope for Initialize (decision 5): sets NIGHTRACER_HANDLING_JSON for the plugin with this Info.Name and restores it on Dispose.
        /// Precedence: `--handling` (only for the plugin the command line / settings selected), UserData/physics.json "handling", the manifest "config", none.
        /// </summary>
        public static IDisposable BeginInitialize(IPhysicsPlugin plugin)
        {
            string id;
            try { id = plugin.Info.Name; }
            catch (Exception) { id = null; }
            LoadedPlugin lp = id != null ? Catalog.Find(id) : null;
            string selected = SessionPlugin ?? (HasPluginArgument() ? NameFromCommandLine() : (_settings != null ? _settings.Settings.plugin : null));
            string cli = id != null && id == selected && SessionPlugin == null ? Arg(HandlingArgument, null) : null;
            string user = id != null && _settings != null ? _settings.Settings.HandlingFileFor(id, PhysicsSettingsLoader.UserDir) : null;
            string path = HandlingCarrier.Choose(cli != null ? Path.GetFullPath(cli) : null, user, lp != null ? lp.ConfigFilePath : null, out string source);
            // RG-071 begin: the derived car profile's handling for this plugin beats the user setting and the manifest config, but not an explicit --handling
            string carFile = cli == null ? CarProfileHandlingFile(id) : null;
            if (carFile != null) { path = carFile; source = "car profile"; }
            // RG-071 end
            // RG-027: a car profile without a handling file for this plugin is not an error; the lower layers apply and the report says so
            if (CarProfileDir != null && carFile == null && cli == null && id != null)
                LastHandlingNote = "car profile has no handling." + id + ".json; using " + source + (path != null ? " (" + path + ")" : "");
            else LastHandlingNote = "";
            if (lp != null && LoggedHandling.Add(id + "|" + path)) Debug.Log("[NightRacer] physics plugin '" + id + "' handling: " + source + (LastHandlingNote.Length > 0 ? " [" + LastHandlingNote + "]" : "") + (path != null ? " (" + path + ")" : ""));
            return HandlingCarrier.Begin(path);
        }

        /// <summary>RG-027: why the last Initialize used a lower handling layer than the car profile (empty when the profile applied or there is none).</summary>
        public static string LastHandlingNote = "";

        /// <summary>RG-071: directory of the derived car profile (handling.&lt;plugin&gt;.json files), set by the KN5 drive; null = none.</summary>
        public static string CarProfileDir;

        static string CarProfileHandlingFile(string pluginId)
        {
            if (CarProfileDir == null || pluginId == null) return null;
            string file = Path.Combine(CarProfileDir, "handling." + pluginId + ".json");
            return File.Exists(file) ? file : null;
        }

        /// <summary>The drive mode's plugin request: `--plugin`, else the settings; resolved against the offered plugins with the fallback rule.</summary>
        public static DrivePluginChoice SelectForDrive()
        {
            var choice = new DrivePluginChoice { Settings = Settings };
            string requested = SessionPlugin ?? (HasPluginArgument() ? NameFromCommandLine() : choice.Settings.Settings.plugin);
            string source = SessionPlugin != null ? "in-game switch" : HasPluginArgument() ? "command line" : choice.Settings.UserFileUsed ? "user settings " + PhysicsSettingsLoader.UserPath : "settings " + choice.Settings.Source;
            choice.Selection = PluginSelection.Resolve(requested, source, choice.Settings.DefaultPlugin, Catalog.OfferedIds());
            return choice;
        }

        /// <summary>
        /// Drive mode: create the selected plugin, wrap it (HUD tap etc.) and Configure the adapter (Initialize + Reset). A plugin whose constructor,
        /// Initialize or Reset throws is withdrawn (logged once) and the selection falls back to the next candidate. Returns null when nothing
        /// works; <paramref name="choice"/> then carries the refusal notice. Never throws for a plugin failure.
        /// </summary>
        public static IPhysicsPlugin ConfigureDrive(VehiclePhysicsAdapter adapter, VehicleSpec spec, Func<IPhysicsPlugin, IPhysicsPlugin> wrap, out DrivePluginChoice choice)
        {
            choice = SelectForDrive();
            var notices = new List<string>();
            if (choice.Selection.Notice.Length > 0) notices.Add(choice.Selection.Notice);
            for (int guard = Catalog.Offered.Count + 1; choice.Selection.Id != null && guard > 0; guard--)   // every failed attempt withdraws one plugin
            {
                string id = choice.Selection.Id;
                IPhysicsPlugin p = Create(id);
                if (p != null)
                {
                    IPhysicsPlugin used = wrap != null ? wrap(p) : p;
                    try
                    {
                        adapter.Configure(spec, used);
                        choice.Selection.Notice = string.Join(" | ", notices);
                        Debug.Log("[NightRacer] physics plugin: " + id + " (requested '" + choice.Selection.Requested + "' from " + choice.Selection.RequestSource
                                  + "; offered: " + string.Join(", ", Catalog.OfferedIds()) + ")");
                        return used;
                    }
                    catch (Exception e)
                    {
                        string why = "Initialize/Reset of '" + id + "' threw " + e.GetType().Name + ": " + e.Message;
                        Debug.LogError("[NightRacer] " + why + " -> plugin withdrawn, falling back");
                        Catalog.Withdraw(id, PluginLoadCode.InitializeThrew, why);
                        choice.Failed.Add(why);
                        notices.Add("physics plugin '" + id + "' failed to start (" + e.GetType().Name + ")");
                    }
                }
                PluginSelectionResult next = PluginSelection.Resolve(choice.Selection.Requested, choice.Selection.RequestSource, choice.Settings.DefaultPlugin, Catalog.OfferedIds());
                next.FellBack = true;
                if (next.Notice.Length > 0 && !notices.Contains(next.Notice)) notices.Add(next.Notice);
                choice.Selection = next;
            }
            choice.Selection.Id = null;
            choice.Selection.Notice = string.Join(" | ", notices);
            Debug.LogError("[NightRacer] the drive cannot start: " + choice.Selection.Notice + " (plugins folder " + Catalog.Root + ")");
            return null;
        }
    }
}
