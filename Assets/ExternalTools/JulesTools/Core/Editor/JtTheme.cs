using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>
    /// Applies the JulesTools editor theme (charte graphique v1.0) to a window:
    /// the shared stylesheet, the root class, and the class of the current Editor skin.
    /// </summary>
    public static class JtTheme
    {
        public const string CoreVersion = "1.1.0";

        public const string RootClass = "jt-root";
        public const string DarkClass = "jt-dark";
        public const string LightClass = "jt-light";

        // Fixed in the .meta files, so the assets resolve wherever the Core folder is moved.
        internal const string StyleSheetGuid = "a4a73e6747a0ad3bd423e828ad2c14fb";
        internal const string AntonFontGuid = "c9b1717e2a138a02411054130011e178";

        private static StyleSheet s_StyleSheet;
        private static Font s_AntonFont;
        private static Texture2D s_TabIcon;
        private static bool s_TabIconDark;

        public static StyleSheet StyleSheet =>
            s_StyleSheet != null ? s_StyleSheet : s_StyleSheet = LoadAsset<StyleSheet>(StyleSheetGuid, "JulesTools t:StyleSheet");

        /// <summary>Anton, for the tool name only (uppercase, never under 20 px).</summary>
        public static Font AntonFont =>
            s_AntonFont != null ? s_AntonFont : s_AntonFont = LoadAsset<Font>(AntonFontGuid, "Anton-Regular t:Font");

        public static bool IsDark => EditorGUIUtility.isProSkin;

        /// <summary>Call first thing in CreateGUI, on rootVisualElement.</summary>
        public static void Apply(VisualElement root)
        {
            if (root == null)
                throw new ArgumentNullException(nameof(root));

            var sheet = StyleSheet;
            if (sheet == null)
                Debug.LogWarning("[JulesTools] JulesTools.uss was not found. Reimport the JulesTools/Core folder.");
            else if (!root.styleSheets.Contains(sheet))
                root.styleSheets.Add(sheet);

            root.AddToClassList(RootClass);
            SyncSkin(root);

            // The Editor theme can change while the window stays open (Preferences > General > Editor Theme).
            root.schedule.Execute(() => SyncSkin(root)).Every(1000);
        }

        /// <summary>The symbol, drawn for a window tab in the Editor's text colour.</summary>
        public static Texture2D TabIcon
        {
            get
            {
                if (s_TabIcon != null && s_TabIconDark == IsDark)
                    return s_TabIcon;

                if (s_TabIcon != null)
                    UnityEngine.Object.DestroyImmediate(s_TabIcon);

                s_TabIconDark = IsDark;
                s_TabIcon = JtVector.RasterizeSymbol(32, IsDark ? new Color32(0xD2, 0xD2, 0xD2, 0xFF) : new Color32(0x09, 0x09, 0x09, 0xFF));
                return s_TabIcon;
            }
        }

        private static void SyncSkin(VisualElement root)
        {
            bool dark = IsDark;
            if (root.ClassListContains(dark ? DarkClass : LightClass) && !root.ClassListContains(dark ? LightClass : DarkClass))
                return;

            root.EnableInClassList(DarkClass, dark);
            root.EnableInClassList(LightClass, !dark);
            root.Query<JtIcon>().ForEach(icon => icon.MarkDirtyRepaint());
            root.Query<JtSymbol>().ForEach(symbol => symbol.MarkDirtyRepaint());
            root.Query<JtMark>().ForEach(mark => mark.MarkDirtyRepaint());
        }

        private static T LoadAsset<T>(string guid, string fallbackSearch) where T : UnityEngine.Object
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var asset = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null)
                return asset;

            foreach (string candidate in AssetDatabase.FindAssets(fallbackSearch))
            {
                asset = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(candidate));
                if (asset != null)
                    return asset;
            }

            return null;
        }
    }
}
