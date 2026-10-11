using System;
using System.IO;

namespace NightRacer.Physics.Plugins.ArcadeU2
{
    /// <summary>
    /// THE one place that decides where handling data comes from. Interim carrier (RG-024 convention, not part of SDK v1): the environment variable
    /// <see cref="EnvVar"/> holds the path of a handling JSON. RG-021/022 replace the carrier by editing only this class. Called from Initialize, never from Step.
    /// An unreadable or invalid file is rejected as a whole: the defaults are used and <c>error</c> says why.
    /// </summary>
    public static class HandlingLoader
    {
        public const string EnvVar = "NIGHTRACER_HANDLING_JSON";

        public const string DefaultsSource = "compiled defaults";

        /// <summary>Loads from the carrier. <paramref name="source"/> is the path used or <see cref="DefaultsSource"/>; <paramref name="error"/> is empty on success.</summary>
        public static HandlingProfile Load(out string source, out string error)
        {
            string path = Environment.GetEnvironmentVariable(EnvVar);
            if (string.IsNullOrEmpty(path))
            {
                source = DefaultsSource;
                error = "";
                return HandlingProfile.Default();
            }

            return LoadFile(path, out source, out error);
        }

        /// <summary>Loads a specific file (same fallback rule).</summary>
        public static HandlingProfile LoadFile(string path, out string source, out string error)
        {
            try
            {
                string text = File.ReadAllText(path);
                if (HandlingProfile.TryParse(text, out HandlingProfile profile, out error))
                {
                    source = path;
                    return profile;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                error = "cannot read handling file: " + ex.Message;
            }

            error = "handling file '" + path + "' rejected, using the compiled defaults: " + error;
            source = DefaultsSource;
            return HandlingProfile.Default();
        }
    }
}
