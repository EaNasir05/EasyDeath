#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace ClassDiagramGenerator.Infrastructure.Scanning
{
    [Serializable]
    public sealed class ScriptSelectionManager
    {
        [UnityEngine.SerializeField] private List<ScriptEntry> _scripts = new();

        public List<ScriptEntry> Scripts => _scripts;

        public void Clear()
        {
            Scripts.Clear();
        }

        public void Scan(string assetFolderPath)
        {
            Scripts.Clear();

            if (string.IsNullOrWhiteSpace(assetFolderPath))
                return;

            if (!AssetDatabase.IsValidFolder(assetFolderPath))
                return;

            string[] guids = AssetDatabase.FindAssets("t:MonoScript", new[] { assetFolderPath });

            _scripts = guids
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => new ScriptEntry
                {
                    Path = Normalize(path),
                    IsSelected = !IsThirdParty(path, assetFolderPath)
                })
                .OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public void AddFiles(IEnumerable<string> paths)
        {
            if (paths == null)
                return;

            var existing = new HashSet<string>(
                Scripts.Select(s => Normalize(s.Path)),
                StringComparer.OrdinalIgnoreCase);

            foreach (string raw in paths)
            {
                string normalized = Normalize(raw);

                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                if (!normalized.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (existing.Contains(normalized))
                    continue;

                Scripts.Add(new ScriptEntry
                {
                    Path = normalized,
                    IsSelected = true
                });

                existing.Add(normalized);
            }

            _scripts = _scripts
                .OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public List<ScriptEntry> GetSelected()
        {
            return Scripts.Where(s => s.IsSelected).ToList();
        }

        /// <summary>The scripts whose path contains <paramref name="search"/>, ignoring case: the rows the list shows. All of them when it is empty.</summary>
        public List<ScriptEntry> Filter(string search)
        {
            return string.IsNullOrWhiteSpace(search)
                ? Scripts.ToList()
                : Scripts.Where(script => script.Path.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        /// <summary>Includes or leaves out these scripts only. All and None pass the rows the search shows, so hidden rows keep their tick.</summary>
        public static void SetIncluded(IEnumerable<ScriptEntry> scripts, bool included)
        {
            foreach (var script in scripts)
                script.IsSelected = included;
        }

        /// <summary>Flips the tick of these scripts only. Invert passes the rows the search shows.</summary>
        public static void InvertIncluded(IEnumerable<ScriptEntry> scripts)
        {
            foreach (var script in scripts)
                script.IsSelected = !script.IsSelected;
        }

        // Folders whose code is someone else's: a scan lists them but leaves them out, so the diagram
        // shows the project and not TextMesh Pro. A file added by hand or by drop is always included.
        private static readonly string[] ThirdPartyFolders =
        {
            "TextMesh Pro",
            "Plugins",
            "ThirdParty",
            "Third Party",
            "Third-Party",
            "ClassDiagramGenerator",
            "JulesTools"
        };

        /// <summary>
        /// True for a script under a third-party folder (any depth) or under Assets/Samples. Only the part below
        /// <paramref name="scannedFolder"/> counts: scanning Assets/Plugins on purpose includes everything in it.
        /// </summary>
        public static bool IsThirdParty(string path, string scannedFolder = "Assets")
        {
            string normalized = Normalize(path);
            string root = Normalize(scannedFolder).TrimEnd('/') + "/";
            string relative = normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? normalized.Substring(root.Length)
                : normalized;

            if (root.Equals("Assets/", StringComparison.OrdinalIgnoreCase) && relative.StartsWith("Samples/", StringComparison.OrdinalIgnoreCase))
                return true;

            string[] segments = relative.Split('/');
            for (int i = 0; i < segments.Length - 1; i++)
            {
                foreach (string folder in ThirdPartyFolders)
                {
                    if (string.Equals(segments[i], folder, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }

            return false;
        }

        private static string Normalize(string path)
        {
            return string.IsNullOrWhiteSpace(path)
                ? string.Empty
                : path.Replace('\\', '/');
        }
    }
}
#endif