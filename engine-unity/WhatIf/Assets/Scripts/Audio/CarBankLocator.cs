using System;
using System.IO;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-035 / WI-061: finds the FMOD sound bank for the car voice. Only `--audio-bank &lt;file&gt;` selects one (e.g. the original
    /// assets/original/sound/nrv6/nrv6.bank); the bank is read in place at run time, nothing is copied, extracted or cached.
    /// No bank = null = the procedural voice. The former car-folder lookup was NightRacer only and was removed (D-045).
    /// </summary>
    public static class CarBankLocator
    {
        static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        /// <summary>The car id derived from the bank file name, or "" when no bank is selected.</summary>
        public static string CarId { get; private set; } = "";

        /// <summary>Path of the bank to read, or null. <paramref name="why"/> says how it was chosen or why there is none.</summary>
        public static string Find(out string why)
        {
            CarId = "";
            try
            {
                string explicitBank = Arg("--audio-bank");
                if (explicitBank == null) { why = "no --audio-bank (the placeholder car has no recordings)"; return null; }
                if (!File.Exists(explicitBank)) { why = "--audio-bank '" + explicitBank + "' does not exist"; return null; }
                why = "--audio-bank";
                CarId = Path.GetFileNameWithoutExtension(explicitBank);
                return Path.GetFullPath(explicitBank);
            }
            catch (Exception e)
            {
                why = "bank lookup failed (" + e.GetType().Name + ")";
                return null;
            }
        }
    }
}
