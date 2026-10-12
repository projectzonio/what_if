using System;
using NightRacer.Physics;
using NightRacer.Physics.Plugins.ArcadeU2;
using NightRacer.Physics.Plugins.Dummy;
using NightRacer.Physics.Plugins.SimLite;
using NightRacer.Physics.Plugins.TestRig;

namespace NightRacer.Game
{
    // THE one seam through which the adapter gets its plugin instance (RG-023). Temporary: it knows the first-party plugins (two test fixtures, arcade-u2 and sim-lite)
    // that are compiled into the player from Assets/Plugins (tools/game-unity/sync-plugins.ps1). RG-022 replaces it with the manifest-driven loader
    // and must also remove those compile-time DLL copies, so that two identities of the same assembly never coexist.
    // Selected by the command-line argument `--plugin <dummy|testrig|arcade-u2|sim-lite>`. Without it the test/smoke runners use the TestRig fixture (DefaultName),
    // so every regression keeps its meaning; the interactive drive mode uses arcade-u2 (DriveDefaultName, the user's call at the RG-025 integration).
    // RG-026: sim-lite needed exactly one `case` line here and nothing else in the adapter or the scenes; switching between plugins is the command-line argument only.
    public static class PhysicsPluginSource
    {
        public const string DefaultName = "testrig";
        public const string DriveDefaultName = "arcade-u2";
        public const string Argument = "--plugin";

        public static string NameFromCommandLine() { return NameFromCommandLine(DefaultName); }

        public static string NameFromCommandLine(string fallback)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == Argument) return a[i + 1];
            return fallback;
        }

        /// <summary>Returns null for an unknown name.</summary>
        public static IPhysicsPlugin Create(string name)
        {
            switch (name)
            {
                case "dummy": return new DummyPlugin();
                case "testrig": return new TestRigPlugin();
                case "arcade-u2": return new ArcadeU2Plugin();
                case "sim-lite": return new SimLitePlugin();
                default: return null;
            }
        }
    }
}
