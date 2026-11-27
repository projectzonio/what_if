using System;
using System.IO;
using NightRacer.Nitro;
using NightRacer.Physics;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>Optional <c>StreamingAssets/Settings/nitro.default.json</c> (RG-034): the meter parameters. A missing or invalid file means the compiled defaults.</summary>
    [Serializable]
    public sealed class NitroSettingsDto
    {
        public float capacity = 100f, drainPerS = 25f, regenPerS = 8f, regenDelayS = 1.5f, minLevelToStart = 15f;
    }

    /// <summary>
    /// RG-034: the game side of the nitro. Wraps the engine-neutral <see cref="NitroMeter"/> and decides whether the active physics plugin supports it
    /// (<see cref="PhysicsCapabilities.Boost"/>, SDK 1.1). Called once per fixed step by <see cref="InputController"/> after the pipeline composed the
    /// DriverInput: with support, the meter ticks on the held key and <c>input.Boost</c> becomes the meter's request (so Boost &gt; 0 only while the meter allows it);
    /// without support Boost stays 0, the meter is untouched and <see cref="Notice"/> says so ("nitro unsupported by &lt;plugin&gt;", shown once by the gauge).
    /// No allocation per step.
    /// </summary>
    public sealed class NitroDrive
    {
        public readonly NitroMeter Meter;
        public readonly bool Supported;
        public readonly string PluginName;
        /// <summary>Empty when supported; otherwise the text of the one-time notice.</summary>
        public readonly string Notice;
        /// <summary>Where the parameters came from: a file path, "defaults", or a rejection text.</summary>
        public readonly string ParamsSource;

        /// <summary>Scripted runs: -1 = use the real key, 0 = never held, 1 = always held.</summary>
        public int ForceHeld = -1;
        public long Steps, BoostSteps;
        public float LastBoost;
        /// <summary>realtimeSinceStartup until which the gauge shows the notice (set by the gauge on its first frame); 0 = not shown yet.</summary>
        public float NoticeUntil;
        public bool NoticeShown;

        public NitroDrive(PhysicsPluginInfo info, NitroParams parameters, string paramsSource)
        {
            Meter = new NitroMeter(parameters);
            PluginName = info.Name ?? "";
            Supported = (info.Provides & PhysicsCapabilities.Boost) == PhysicsCapabilities.Boost && info.RequiredApi.Satisfies(new ApiVersion(1, 1));
            Notice = Supported ? "" : "nitro unsupported by " + PluginName;
            ParamsSource = paramsSource;
        }

        /// <summary>For the plugin the adapter runs (null when there is none).</summary>
        public static NitroDrive For(IPhysicsPlugin plugin)
        {
            if (plugin == null) return null;
            NitroParams p = LoadParams(out string source);
            return new NitroDrive(plugin.Info, p, source);
        }

        public static NitroParams LoadParams(out string source)
        {
            var defaults = new NitroParams();
            source = "defaults";
            try
            {
                string path = Path.Combine(Application.streamingAssetsPath, "Settings", "nitro.default.json");
                if (!File.Exists(path)) return defaults;
                var dto = JsonUtility.FromJson<NitroSettingsDto>(File.ReadAllText(path));
                var p = new NitroParams { Capacity = dto.capacity, DrainPerS = dto.drainPerS, RegenPerS = dto.regenPerS, RegenDelayS = dto.regenDelayS, MinLevelToStart = dto.minLevelToStart };
                if (!p.Validate(out string why)) { source = "defaults (" + path + " rejected: " + why + ")"; return defaults; }
                source = path;
                return p;
            }
            catch (Exception e)
            {
                source = "defaults (nitro.default.json unreadable: " + e.Message + ")";
                return defaults;
            }
        }

        public void Step(bool keyHeld, float dt, ref DriverInput input)
        {
            Steps++;
            bool held = ForceHeld < 0 ? keyHeld : ForceHeld > 0;
            if (!Supported) { input.Boost = 0f; LastBoost = 0f; return; }
            Meter.Tick(held, dt);
            input.Boost = Meter.Request;
            LastBoost = input.Boost;
            if (input.Boost > 0f) BoostSteps++;
        }
    }
}
