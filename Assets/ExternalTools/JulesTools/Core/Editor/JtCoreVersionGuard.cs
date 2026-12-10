using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace JulesTools.Core
{
    /// <summary>
    /// Every JulesTools package ships the same Core folder, with the same GUIDs, so importing an older JulesTools
    /// package over a newer one puts an older Core back. This guard remembers the newest Core version the project has
    /// run, in UserSettings (per user, outside version control), and warns once per Editor session when an older Core
    /// replaces it.
    /// </summary>
    [InitializeOnLoad]
    internal static class JtCoreVersionGuard
    {
        internal const string FilePath = "UserSettings/JulesToolsCoreVersion.txt";
        const string WarnedKey = "JulesTools.Core.OlderCoreWarned";

        static JtCoreVersionGuard()
        {
            string warning = Check(FilePath, JtTheme.CoreVersion);
            if (warning == null || SessionState.GetBool(WarnedKey, false)) return;

            SessionState.SetBool(WarnedKey, true);
            Debug.LogWarning(warning);
        }

        /// <summary>
        /// Records <paramref name="current"/> in <paramref name="path"/> when it is the newest Core seen, and returns
        /// the warning to show when an older Core replaced a newer one (null otherwise). An unreadable or unparsable
        /// file counts as no record.
        /// </summary>
        internal static string Check(string path, string current)
        {
            if (!Version.TryParse(current, out Version now)) return null;

            Version newest = null;
            try
            {
                if (File.Exists(path) && Version.TryParse(File.ReadAllText(path).Trim(), out Version recorded))
                    newest = recorded;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            if (newest != null && now < newest)
                return $"JulesTools Core {current} replaced Core {newest}: an older JulesTools package was imported over a newer one. " +
                       "Import the latest version of any of your JulesTools tools again (Window > Package Manager > My Assets): each one includes the newest Core.";

            if (newest == null || now > newest)
            {
                try
                {
                    string folder = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                    File.WriteAllText(path, current);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            return null;
        }
    }
}
