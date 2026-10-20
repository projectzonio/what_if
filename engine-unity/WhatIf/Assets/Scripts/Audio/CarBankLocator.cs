using System;
using System.IO;
using UnityEngine;

namespace NightRacer.Game
{
    /// <summary>
    /// RG-035: finds the FMOD sound bank of the selected KN5 car (<c>&lt;car folder&gt;/sfx/&lt;car id&gt;.bank</c>). Same selection as the car profile lookup
    /// (`--car-kn5 &lt;folder|file&gt;`, else UserData/kn5car.json), `--audio-bank &lt;file&gt;` overrides it. The bank is read in place at run time (local test
    /// material, ADR-023): nothing from it is copied, extracted or cached anywhere. No selection or no bank = null = the procedural voice.
    /// </summary>
    public static class CarBankLocator
    {
        static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }

        /// <summary>The car folder name (the car id), or "" when no KN5 car is selected.</summary>
        public static string CarId { get; private set; } = "";

        /// <summary>Path of the bank to read, or null. <paramref name="why"/> says how it was chosen or why there is none.</summary>
        public static string Find(out string why)
        {
            CarId = "";
            try
            {
                string explicitBank = Arg("--audio-bank");
                string selection = Arg("--car-kn5");
                if (selection == null)
                {
                    string settings = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "UserData", "kn5car.json");
                    if (File.Exists(settings) && new FileInfo(settings).Length <= 8192) selection = JsonUtility.FromJson<Kn5CarSettings>(File.ReadAllText(settings))?.folder;
                }
                string folder = null;
                if (!string.IsNullOrWhiteSpace(selection))
                {
                    folder = File.Exists(selection) ? Path.GetDirectoryName(Path.GetFullPath(selection)) : Path.GetFullPath(selection);
                    CarId = Path.GetFileName((folder ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                }
                if (explicitBank != null)
                {
                    if (File.Exists(explicitBank)) { why = "--audio-bank"; if (CarId.Length == 0) CarId = Path.GetFileNameWithoutExtension(explicitBank); return Path.GetFullPath(explicitBank); }
                    why = "--audio-bank '" + explicitBank + "' does not exist";
                    return null;
                }
                if (folder == null) { why = "no KN5 car selected (the placeholder car has no recordings)"; return null; }
                string sfx = Path.Combine(folder, "sfx");
                if (!Directory.Exists(sfx)) { why = "car folder has no sfx directory"; return null; }
                string named = Path.Combine(sfx, CarId + ".bank");
                if (File.Exists(named)) { why = "car folder sfx/" + CarId + ".bank"; return named; }
                string[] any = Directory.GetFiles(sfx, "*.bank");
                if (any.Length > 0) { why = "car folder sfx/" + Path.GetFileName(any[0]); return any[0]; }
                why = "sfx directory has no .bank";
                return null;
            }
            catch (Exception e)
            {
                why = "bank lookup failed (" + e.GetType().Name + ")";
                return null;
            }
        }
    }
}
