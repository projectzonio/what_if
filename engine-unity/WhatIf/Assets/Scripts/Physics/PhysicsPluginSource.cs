using System;
using NightRacer.Physics;
using NightRacer.Physics.Plugins.ArcadeU2;
using NightRacer.Physics.Plugins.Dummy;
using NightRacer.Physics.Plugins.TestRig;

namespace NightRacer.Game
{
    // THE one seam through which the adapter gets its plugin instance (RG-023). Temporary: it knows the first-party plugins (two test fixtures and arcade-u2) that are
    // compiled into the player from Assets/Plugins (tools/game-unity/sync-plugins.ps1). RG-022 replaces it with the manifest-driven loader
    // and must also remove those compile-time DLL copies, so that two identities of the same assembly never coexist.
    // Selected by the command-line argument `--plugin <dummy|testrig|arcade-u2>`; the default stays the TestRig fixture (RG-025: arcade-u2 becoming the drive-mode default is the user's call, made at integration).
    public static class PhysicsPluginSource
    {
        public const string DefaultName = "testrig";
        public const string Argument = "--plugin";

        public static string NameFromCommandLine()
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == Argument) return a[i + 1];
            return DefaultName;
        }

        /// <summary>Returns null for an unknown name.</summary>
        public static IPhysicsPlugin Create(string name)
        {
            switch (name)
            {
                case "dummy": return new DummyPlugin();
                case "testrig": return new TestRigPlugin();
                case "arcade-u2": return new ArcadeU2Plugin();
                default: return null;
            }
        }
    }
}
