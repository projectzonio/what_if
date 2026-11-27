using System;
using System.Reflection;
using NightRacer.Physics;

namespace NightRacer.Game
{
    /// <summary>
    /// The test fixture plugins (dummy, testrig) for the player test runners, loaded through <see cref="PhysicsPluginSource"/> like any plugin (RG-022):
    /// the game has no compile-time reference to them. Their published constants (the tests' oracles) are read by reflection from the LOADED
    /// plugin type, so the numbers always belong to the DLL that is being tested. A missing fixture is an error, never a silent substitute.
    /// </summary>
    public static class FixturePlugins
    {
        public const string Dummy = "dummy";
        public const string TestRig = "testrig";

        static float? _dummyDriveForce, _bumpStart, _bumpFactor;

        /// <summary>New instance of an installed plugin; throws (the runner reports it) when it is not offered.</summary>
        public static IPhysicsPlugin Create(string id)
        {
            IPhysicsPlugin p = PhysicsPluginSource.Create(id);
            if (p == null) throw new InvalidOperationException("test plugin '" + id + "' is not available: " + PhysicsPluginSource.WhyNotOffered(id));
            return p;
        }

        /// <summary>The `--plugin` id or the testrig fixture.</summary>
        public static IPhysicsPlugin FromCommandLine() { return Create(PhysicsPluginSource.NameFromCommandLine()); }

        static float Const(string id, string member)
        {
            var lp = PhysicsPluginSource.Catalog.Find(id);
            if (lp == null) throw new InvalidOperationException("test plugin '" + id + "' is not available: " + PhysicsPluginSource.WhyNotOffered(id));
            FieldInfo f = lp.EntryType.GetField(member, BindingFlags.Public | BindingFlags.Static);
            if (f == null) throw new InvalidOperationException(lp.EntryType.FullName + " has no public constant " + member);
            return Convert.ToSingle(f.GetValue(null));
        }

        /// <summary>DummyPlugin.DriveForceN of the loaded dummy.</summary>
        public static float DummyDriveForceN => (_dummyDriveForce ?? (_dummyDriveForce = Const(Dummy, "DriveForceN"))).Value;
        public static float TestRigBumpStopStartM => (_bumpStart ?? (_bumpStart = Const(TestRig, "BumpStopStartM"))).Value;
        public static float TestRigBumpStopStiffnessFactor => (_bumpFactor ?? (_bumpFactor = Const(TestRig, "BumpStopStiffnessFactor"))).Value;

        /// <summary>TestRigPlugin.StaticCompressionM(g) of the loaded testrig (invoked once per gravity value, then cached: no allocation in a step).</summary>
        public static float TestRigStaticCompressionM(float gravityMps2)
        {
            if (_staticG == gravityMps2 && _staticCompression.HasValue) return _staticCompression.Value;
            var lp = PhysicsPluginSource.Catalog.Find(TestRig);
            if (lp == null) throw new InvalidOperationException("test plugin '" + TestRig + "' is not available: " + PhysicsPluginSource.WhyNotOffered(TestRig));
            MethodInfo m = lp.EntryType.GetMethod("StaticCompressionM", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(float) }, null);
            if (m == null) throw new InvalidOperationException(lp.EntryType.FullName + " has no public static StaticCompressionM(float)");
            _staticCompression = (float)m.Invoke(null, new object[] { gravityMps2 });
            _staticG = gravityMps2;
            return _staticCompression.Value;
        }

        static float _staticG = float.NaN;
        static float? _staticCompression;

        /// <summary>A public float instance property of a loaded plugin (e.g. TestRigPlugin.SpringStiffnessNPerM after Initialize). Reflection: call outside the step.</summary>
        public static float InstanceFloat(IPhysicsPlugin plugin, string property)
        {
            PropertyInfo pi = plugin.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            if (pi == null) throw new InvalidOperationException(plugin.GetType().FullName + " has no public property " + property);
            return Convert.ToSingle(pi.GetValue(plugin));
        }

        /// <summary>"name version, ..." of the loaded fixture assemblies, for reports.</summary>
        public static string Describe(params string[] ids)
        {
            var parts = new System.Collections.Generic.List<string>();
            foreach (string id in ids)
            {
                var lp = PhysicsPluginSource.Catalog.Find(id);
                parts.Add(lp == null ? id + " (not installed)" : lp.Assembly.GetName().Name + " " + lp.Assembly.GetName().Version + " from " + lp.Folder);
            }
            return string.Join(", ", parts);
        }
    }
}
