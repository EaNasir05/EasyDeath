using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClassDiagramGenerator.Infrastructure.Scanning;
using JulesTools.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace ClassDiagramGenerator.Tests
{
    /// <summary>The window builds with the JulesTools theme, previews the included scripts and keeps one primary action per tab.</summary>
    public sealed class WindowTests
    {
        private ClassDiagramGeneratorWindow _window;

        [SetUp]
        public void SetUp()
        {
            _window = ScriptableObject.CreateInstance<ClassDiagramGeneratorWindow>();
            _window.CreateGUI();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_window);
        }

        [Test]
        public void Window_UsesTheJulesToolsTheme()
        {
            var root = _window.rootVisualElement;

            Assert.That(root.ClassListContains(JtTheme.RootClass), Is.True);
            Assert.That(root.styleSheets.Contains(JtTheme.StyleSheet), Is.True);
            Assert.That(root.Q<JtHeader>().ToolName, Is.EqualTo("Class Diagram Generator"));
            Assert.That(root.Q<JtHeader>().Version, Is.EqualTo("3.0.0"));
        }

        [Test]
        public void Window_CarriesItsOwnMark_InTheHeaderAndTheTab()
        {
            Assert.That(_window.rootVisualElement.Q<JtHeader>().Mark, Is.SameAs(JtToolMark.ClassDiagramGenerator));
            Assert.That(_window.titleContent.text, Is.EqualTo("Class Diagram Generator"));
            Assert.That(_window.titleContent.image, Is.SameAs(JtToolMark.ClassDiagramGenerator.TabIcon));
        }

        [Test]
        public void Window_HasOnePrimaryButton_ThatFollowsTheTab()
        {
            var root = _window.rootVisualElement;
            var primaries = root.Query<JtPrimaryButton>().ToList();
            var tabs = root.Q<JtTabBar>();

            Assert.That(primaries.Count, Is.EqualTo(1));
            Assert.That(tabs.TabCount, Is.EqualTo(2));

            tabs.SelectedIndex = 0;
            Assert.That(primaries[0].Text, Is.EqualTo("Export diagram"));

            tabs.SelectedIndex = 1;
            Assert.That(primaries[0].Text, Is.EqualTo("Generate scripts"));
        }

        [Test]
        public void DiagramTab_HasThePreviewAndTheFourFormats()
        {
            var root = _window.rootVisualElement;

            Assert.That(root.Q<DiagramCanvas>(), Is.Not.Null);

            var format = root.Q<JtSegmented>(className: "cdg-format");
            Assert.That(format, Is.Not.Null);

            var segments = format.Query<Button>(className: JtSegmented.SegmentUssClassName).ToList();
            Assert.That(segments.Select(segment => segment.text), Is.EqualTo(new[] { "PlantUML", "Mermaid", "SVG", "Web link" }));
        }

        [Test]
        public void Preview_DrawsEveryTypeOfTheIncludedScripts()
        {
            string fixture = AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets("AnalyzerFixtures t:MonoScript").Single());

            _window.ShowScriptsNow(new[] { fixture });

            var canvas = _window.rootVisualElement.Q<DiagramCanvas>();
            Assert.That(canvas.Message, Is.Null, "The preview shows a message instead of the diagram.");
            Assert.That(canvas.NodeCount, Is.EqualTo(11));
        }

        [Test]
        public void Preview_ExplainsAnEmptySelection()
        {
            _window.ShowScriptsNow(new string[0]);

            var canvas = _window.rootVisualElement.Q<DiagramCanvas>();
            Assert.That(canvas.NodeCount, Is.EqualTo(0));
            Assert.That(canvas.Message, Is.Not.Null.And.Not.Empty);
        }

        [TestCase("Assets/Scripts/Player.cs", "Assets", false)]
        [TestCase("Assets/TextMesh Pro/Examples/Scripts/Benchmark01.cs", "Assets", true)]
        [TestCase("Assets/Game/Plugins/Steam/Client.cs", "Assets", true)]
        [TestCase("Assets/Samples/Input System/1.0/Demo.cs", "Assets", true)]
        [TestCase("Assets/Plugins/Steam/Client.cs", "Assets/Plugins", false)]
        [TestCase("Assets/Scripts/PluginsManager.cs", "Assets", false)]
        public void Scan_LeavesThirdPartyFoldersOut(string path, string scannedFolder, bool leftOut)
        {
            Assert.That(ScriptSelectionManager.IsThirdParty(path, scannedFolder), Is.EqualTo(leftOut));
        }

        [Test]
        public void AllNoneInvert_OnlyChangeTheRowsTheSearchShows()
        {
            var scripts = new ScriptSelectionManager();
            scripts.AddFiles(new[] { "Assets/Game/Player.cs", "Assets/Game/Enemy.cs", "Assets/UI/Menu.cs" });
            bool Included(string file) => scripts.Scripts.Single(script => script.FileName == file).IsSelected;

            Assert.That(scripts.Filter("game/").Select(script => script.FileName), Is.EquivalentTo(new[] { "Player.cs", "Enemy.cs" }));

            ScriptSelectionManager.SetIncluded(scripts.Filter("game/"), false);
            Assert.That(Included("Player.cs"), Is.False);
            Assert.That(Included("Enemy.cs"), Is.False);
            Assert.That(Included("Menu.cs"), Is.True, "None changed a row the search hides.");

            ScriptSelectionManager.InvertIncluded(scripts.Filter("enemy"));
            Assert.That(Included("Enemy.cs"), Is.True);
            Assert.That(Included("Player.cs"), Is.False, "Invert changed a row the search hides.");

            ScriptSelectionManager.SetIncluded(scripts.Filter(string.Empty), true);
            Assert.That(scripts.Scripts.All(script => script.IsSelected), Is.True, "An empty search shows every row.");
        }

        [Test]
        public void LayoutSheet_SetsNoColourOfItsOwn()
        {
            var sheets = _window.rootVisualElement.styleSheets;
            var toolSheet = Enumerable.Range(0, sheets.count)
                .Select(index => sheets[index])
                .FirstOrDefault(sheet => sheet.name == "ClassDiagramGeneratorStyles");

            Assert.That(toolSheet, Is.Not.Null);
            Assert.That(toolSheet.importedWithErrors, Is.False, "ClassDiagramGeneratorStyles.uss imported with errors: see the Console.");
            Assert.That(toolSheet.importedWithWarnings, Is.False, "ClassDiagramGeneratorStyles.uss imported with warnings: see the Console.");

            string text = File.ReadAllText(AssetDatabase.GetAssetPath(toolSheet));
            Assert.That(Regex.IsMatch(text, @"#[0-9A-Fa-f]{3,8}\b|rgba?\("), Is.False,
                "Colours belong to JulesTools.uss: the tool sheet only lays things out.");
        }
    }
}
