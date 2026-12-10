using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassDiagramGenerator.Application;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Analysis;
using ClassDiagramGenerator.Infrastructure.Export;
using ClassDiagramGenerator.Infrastructure.Generation;
using ClassDiagramGenerator.Infrastructure.Import;
using ClassDiagramGenerator.Infrastructure.Scanning;
using ClassDiagramGenerator.Infrastructure.Utilities;
using JulesTools.Core;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace ClassDiagramGenerator
{
    public sealed class ClassDiagramGeneratorWindow : EditorWindow
    {
        private const string ToolName = "Class Diagram Generator";
        private const string Version = "3.0.0";
        private const string DocumentationUrl = "https://julestools.gitbook.io/julestools-docs/documentation/tools/class-diagram-generator";

        private const int DiagramTab = 0;
        private const int SkeletonTab = 1;

        // Above this many included scripts the preview waits for a click, so a huge selection never freezes the editor.
        private const int AutoPreviewLimit = 250;

        // Serialized so the window survives script recompiles (domain reloads) without losing its state.
        [SerializeField] private ScriptSelectionManager _scriptSelectionManager = new();
        [SerializeField] private int _tabIndex;

        [SerializeField] private DiagramExportFormat _exportFormat = DiagramExportFormat.PlantUmlFile;
        [SerializeField] private string _lastDiagramUrl = string.Empty;
        [SerializeField] private string _outputPath = "Assets/ClassDiagramGeneratorOutput/ClassDiagram.puml";
        [SerializeField] private string _scriptSearch = string.Empty;
        [SerializeField] private bool _includeAssociations = true;
        [SerializeField] private bool _includeDependencies = true;
        [SerializeField] private bool _showMembers = true;

        [SerializeField] private DefaultAsset _importDiagramAsset;
        [SerializeField] private string _skeletonOutputPath = "Assets/ClassDiagramGeneratorOutput/GeneratedScripts";
        [SerializeField] private bool _skipExistingFiles = true;

        // A folder (DefaultAsset) or a C# script (MonoScript).
        [SerializeField] private UnityEngine.Object _scanTarget;

        // The footer's status line, kept across recompiles like the rest of the state.
        [SerializeField] private string _statusText = "Ready.";
        [SerializeField] private JtMessageKind _statusKind;

        private readonly List<ScriptEntry> _filteredScripts = new();
        private readonly List<VisualElement> _pages = new();
        private ListView _scriptList;
        private Label _scriptsLabel;
        private Label _previewLabel;
        private Label _zoomLabel;
        private DiagramCanvas _canvas;
        private VisualElement _fileRow;
        private TextField _fileField;
        private VisualElement _linkRow;
        private TextField _linkField;
        private JtCallout _formatCallout;
        private JtCallout _skeletonCallout;
        private JtFooter _footer;
        private JtPrimaryButton _primaryButton;

        private IVisualElementScheduledItem _previewJob;
        private bool _previewForced;

        [MenuItem("Tools/JulesTools/Class Diagram Generator")]
        private static void ShowWindow()
        {
            var window = GetWindow<ClassDiagramGeneratorWindow>();
            window.minSize = new Vector2(960f, 600f);
        }

        private void OnEnable()
        {
            // Here rather than in ShowWindow: the tab icon is a runtime texture, lost on every domain reload.
            titleContent = new GUIContent(ToolName, JtToolMark.ClassDiagramGenerator.TabIcon);

            // Only scan on first open: after a recompile the serialized list (and its selection) is restored.
            if (_scriptSelectionManager.Scripts.Count == 0)
                TryAutoScan();
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            JtTheme.Apply(root);
            root.AddToClassList("cdg-root");

            var sheet = LoadStyleSheet();
            if (sheet != null)
                root.styleSheets.Add(sheet);

            root.Add(new JtHeader(ToolName, Version, JtToolMark.ClassDiagramGenerator));

            var tabs = new JtTabBar("Diagram", "Skeleton");
            tabs.Trailing.Add(JtUI.LinkButton("Documentation", OpenDocumentation));
            root.Add(tabs);

            var body = new VisualElement();
            body.AddToClassList("cdg-body");
            root.Add(body);

            _pages.Clear();
            _pages.Add(BuildDiagramPage());
            _pages.Add(BuildSkeletonPage());
            foreach (var page in _pages)
                body.Add(page);

            _footer = new JtFooter();
            _primaryButton = _footer.AddPrimaryButton(string.Empty, OnPrimaryAction);
            root.Add(_footer);

            _tabIndex = Mathf.Clamp(_tabIndex, DiagramTab, SkeletonTab);
            tabs.SetSelectedIndexWithoutNotify(_tabIndex);
            tabs.SelectionChanged += index =>
            {
                ShowTab(index);
                SetStatus("Ready."); // A message about the other tab would only confuse.
            };
            ShowTab(_tabIndex);

            UpdateFormat();
            RefreshScriptList();

            _footer.SetStatus(_statusText, _statusKind);

            // After a recompile this also redraws the diagram from the new code: the preview stays live.
            SchedulePreview();
        }

        private static StyleSheet LoadStyleSheet()
        {
            var guids = AssetDatabase.FindAssets("ClassDiagramGeneratorStyles t:StyleSheet");
            return guids.Length == 0
                ? null
                : AssetDatabase.LoadAssetAtPath<StyleSheet>(AssetDatabase.GUIDToAssetPath(guids[0]));
        }

        private void ShowTab(int index)
        {
            _tabIndex = index;
            for (int page = 0; page < _pages.Count; page++)
                _pages[page].style.display = page == index ? DisplayStyle.Flex : DisplayStyle.None;

            if (_primaryButton != null)
                _primaryButton.Text = index == SkeletonTab ? "Generate scripts" : "Export diagram";
        }

        private void OnPrimaryAction()
        {
            if (_tabIndex == SkeletonTab)
                ImportDiagramAndGenerateSkeleton();
            else
                ExportDiagram();
        }

        // ============= DIAGRAM PAGE =============

        private VisualElement BuildDiagramPage()
        {
            var split = new VisualElement();
            split.AddToClassList("jt-split");
            split.Add(BuildSelectionPanel());
            split.Add(BuildPreviewPanel());
            return split;
        }

        private VisualElement BuildSelectionPanel()
        {
            var left = JtUI.Panel();
            left.AddToClassList("jt-divider-right");
            left.AddToClassList("cdg-side");

            left.Add(JtUI.SectionLabel("Source"));

            var targetField = new ObjectField
            {
                // UnityEngine.Object so both folders (DefaultAsset) and .cs files (MonoScript) can be assigned.
                objectType = typeof(UnityEngine.Object),
                allowSceneObjects = false,
                value = _scanTarget,
                tooltip = "A folder to scan, or a single .cs file to add."
            };
            targetField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue == null || IsFolderOrScript(evt.newValue))
                {
                    _scanTarget = evt.newValue;
                    return;
                }

                targetField.SetValueWithoutNotify(evt.previousValue);
                SetStatus("Only a folder or a .cs file can be scanned.", JtMessageKind.Error);
            });
            left.Add(JtUI.Row("Folder or .cs", targetField, JtUI.Button("Scan", ScanSelectionTarget)));

            var dropZone = new JtDropZone("Drop a folder to scan it, or .cs files to add them.");
            dropZone.AddToClassList("cdg-dropzone");
            dropZone.PathsDropped += HandleDroppedPaths;
            left.Add(dropZone);

            var scanAll = JtUI.Button("Scan the whole Assets folder", () =>
            {
                ScanFolder("Assets");
                RefreshScriptList();
                SchedulePreview();
            });
            scanAll.AddToClassList("cdg-scan-all");
            left.Add(scanAll);

            left.Add(JtUI.Gap());

            _scriptsLabel = JtUI.SectionLabel("Scripts");
            left.Add(_scriptsLabel);

            var search = new ToolbarSearchField { value = _scriptSearch, tooltip = "Filter by file or folder name" };
            search.AddToClassList("cdg-search");
            search.RegisterValueChangedCallback(evt =>
            {
                _scriptSearch = evt.newValue;
                RefreshScriptList();
            });
            left.Add(search);

            var toolbar = new VisualElement();
            toolbar.AddToClassList("cdg-list-toolbar");
            var all = JtUI.Button("All", () => SetAllIncluded(true));
            all.tooltip = "Include the scripts the search shows.";
            toolbar.Add(all);
            var none = JtUI.Button("None", () => SetAllIncluded(false));
            none.tooltip = "Leave out the scripts the search shows.";
            toolbar.Add(none);
            var invert = JtUI.Button("Invert", InvertIncluded);
            invert.tooltip = "Invert the scripts the search shows.";
            toolbar.Add(invert);
            left.Add(toolbar);

            _scriptList = new ListView(_filteredScripts, 22f, MakeScriptRow, BindScriptRow)
            {
                selectionType = SelectionType.Multiple,
                makeNoneElement = () => JtUI.Empty(_scriptSelectionManager.Scripts.Count == 0
                    ? "Nothing scanned yet. Pick a folder or a .cs file and press Scan, or drop them above."
                    : "No script matches the filter.")
            };
            _scriptList.AddToClassList("jt-list");
            _scriptList.RegisterCallback<KeyDownEvent>(OnScriptListKeyDown, TrickleDown.TrickleDown);
            left.Add(_scriptList);

            var hint = new Label("Space includes or leaves out the selected rows. Third-party folders (Plugins, TextMesh Pro...) start left out.");
            hint.AddToClassList("cdg-hint");
            hint.AddToClassList("jt-text-secondary");
            left.Add(hint);

            return left;
        }

        private VisualElement BuildPreviewPanel()
        {
            var right = new VisualElement();
            right.AddToClassList("cdg-main");

            var bar = new VisualElement();
            bar.AddToClassList("cdg-preview-bar");

            _previewLabel = JtUI.SectionLabel("Preview");
            _previewLabel.AddToClassList("cdg-preview-bar__title");
            bar.Add(_previewLabel);

            bar.Add(OptionToggle("Associations", "Arrows for fields and properties that hold another type of the diagram.", _includeAssociations, value =>
            {
                _includeAssociations = value;
                SchedulePreview();
            }));
            bar.Add(OptionToggle("Dependencies", "Dashed arrows for calls, parameters and GetComponent<T>(), read from the compiled code.", _includeDependencies, value =>
            {
                _includeDependencies = value;
                SchedulePreview();
            }));
            bar.Add(OptionToggle("Members", "Show fields, properties and methods in the boxes (preview and SVG).", _showMembers, value =>
            {
                _showMembers = value;
                SchedulePreview();
            }));

            _zoomLabel = new Label("100%") { tooltip = "Zoom: mouse wheel. Pan: drag." };
            _zoomLabel.AddToClassList("cdg-zoom");
            _zoomLabel.AddToClassList("jt-text-secondary");
            bar.Add(_zoomLabel);

            var fit = JtUI.Button("Fit", () => _canvas.FitToView());
            fit.tooltip = "Fit the whole diagram in the view (F).";
            bar.Add(fit);
            right.Add(bar);

            _canvas = new DiagramCanvas();
            _canvas.TypeOpened += OpenScript;
            _canvas.ZoomChanged += zoom => _zoomLabel.text = $"{Mathf.RoundToInt(zoom * 100f)}%";
            right.Add(_canvas);

            right.Add(BuildOutputPanel());
            return right;
        }

        private VisualElement BuildOutputPanel()
        {
            var output = new VisualElement();
            output.AddToClassList("cdg-output");

            var format = new JtSegmented("PlantUML", "Mermaid", "SVG", "Web link");
            format.AddToClassList("cdg-format");
            format.SetIndexWithoutNotify(FormatIndex(_exportFormat));
            format.IndexChanged += index =>
            {
                _exportFormat = FormatAt(index);
                string extension = DefaultExtension(_exportFormat);
                if (extension != null && !HasExtension(_outputPath, _exportFormat))
                {
                    _outputPath = Path.ChangeExtension(_outputPath, extension)?.Replace('\\', '/');
                    _fileField.SetValueWithoutNotify(_outputPath);
                }
                UpdateFormat();
            };
            output.Add(JtUI.Row("Format", format));

            _fileField = new TextField { value = _outputPath, tooltip = "A file inside the Assets folder." };
            _fileField.RegisterValueChangedCallback(evt => _outputPath = evt.newValue);
            var browseOutput = JtUI.IconButton(JtIconKind.Folder, "Choose the file", () =>
            {
                string extension = (DefaultExtension(_exportFormat) ?? ".puml").TrimStart('.');
                string path = EditorUtility.SaveFilePanelInProject(
                    "Save diagram",
                    Path.GetFileNameWithoutExtension(_outputPath),
                    extension,
                    "Choose where to save the diagram.");

                if (string.IsNullOrEmpty(path))
                    return;

                _outputPath = path;
                _fileField.SetValueWithoutNotify(path);
            });
            _fileRow = JtUI.Row("File", _fileField, browseOutput);
            output.Add(_fileRow);

            _linkField = new TextField { isReadOnly = true, value = _lastDiagramUrl };
            var copyLink = JtUI.Button("Copy", () =>
            {
                EditorGUIUtility.systemCopyBuffer = _lastDiagramUrl;
                SetStatus("Link copied to the clipboard.", JtMessageKind.Success);
            });
            _linkRow = JtUI.Row("Link", _linkField, copyLink);
            output.Add(_linkRow);

            _formatCallout = new JtCallout(JtMessageKind.Info, string.Empty);
            _formatCallout.AddToClassList("cdg-format-note");
            output.Add(_formatCallout);

            return output;
        }

        private static Toggle OptionToggle(string text, string tooltip, bool value, Action<bool> changed)
        {
            var toggle = new Toggle { text = text, value = value, tooltip = tooltip };
            toggle.AddToClassList("cdg-option");
            toggle.RegisterValueChangedCallback(evt => changed(evt.newValue));
            return toggle;
        }

        private VisualElement MakeScriptRow()
        {
            var row = new VisualElement();
            row.AddToClassList("jt-list__row");
            row.AddToClassList("cdg-script-row");

            var include = new Toggle { name = "include", tooltip = "Include in the diagram" };
            include.AddToClassList("cdg-script-row__include");
            include.RegisterValueChangedCallback(evt =>
            {
                if (include.userData is not ScriptEntry entry)
                    return;

                entry.IsSelected = evt.newValue;
                UpdateCounts();
                SchedulePreview();
            });
            row.Add(include);

            var name = new Label { name = "name" };
            name.AddToClassList("cdg-script-row__name");
            row.Add(name);

            var folder = new Label { name = "folder" };
            folder.AddToClassList("cdg-script-row__folder");
            folder.AddToClassList("jt-text-secondary");
            row.Add(folder);

            row.RegisterCallback<ClickEvent>(evt =>
            {
                if (evt.clickCount == 2 && row.userData is ScriptEntry entry)
                    PingAsset(entry.Path);
            });

            return row;
        }

        private void BindScriptRow(VisualElement row, int index)
        {
            var entry = _filteredScripts[index];
            row.userData = entry;
            row.tooltip = entry.Path + "\nDouble-click shows it in the Project window.";

            var include = row.Q<Toggle>("include");
            include.userData = entry;
            include.SetValueWithoutNotify(entry.IsSelected);

            row.Q<Label>("name").text = entry.FileName;
            row.Q<Label>("folder").text = ShortFolder(entry.Directory);
        }

        /// <summary>"Assets/Scripts/Player" reads "Scripts/Player": every path starts with Assets.</summary>
        private static string ShortFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder))
                return string.Empty;

            return folder.StartsWith("Assets/", StringComparison.Ordinal) ? folder.Substring(7) : folder == "Assets" ? string.Empty : folder;
        }

        private void OnScriptListKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode != KeyCode.Space)
                return;

            var chosen = _scriptList.selectedIndices
                .Where(index => index >= 0 && index < _filteredScripts.Count)
                .Select(index => _filteredScripts[index])
                .ToList();

            if (chosen.Count == 0)
                return;

            bool include = !chosen[0].IsSelected;
            foreach (var entry in chosen)
                entry.IsSelected = include;

            _scriptList.RefreshItems();
            UpdateCounts();
            SchedulePreview();
            evt.StopPropagation();
        }

        // ============= SKELETON PAGE =============

        private VisualElement BuildSkeletonPage()
        {
            var page = JtUI.Panel();
            page.AddToClassList("cdg-skeleton");

            page.Add(JtUI.SectionLabel("From a diagram"));

            var diagramField = new ObjectField
            {
                objectType = typeof(DefaultAsset),
                allowSceneObjects = false,
                value = _importDiagramAsset,
                tooltip = "A PlantUML (.puml) file inside the Assets folder."
            };
            diagramField.RegisterValueChangedCallback(evt => _importDiagramAsset = evt.newValue as DefaultAsset);
            var browseDiagram = JtUI.IconButton(JtIconKind.Folder, "Choose the diagram", () =>
            {
                string path = EditorUtility.OpenFilePanel("Select PlantUML file", UnityEngine.Application.dataPath, "puml");
                string relativePath = ToProjectPath(path);
                if (relativePath == null)
                    return;

                _importDiagramAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(relativePath);
                diagramField.SetValueWithoutNotify(_importDiagramAsset);
            });
            page.Add(JtUI.Row("Diagram", diagramField, browseDiagram));

            var scriptsField = new TextField { value = _skeletonOutputPath, tooltip = "A folder inside the Assets folder." };
            scriptsField.RegisterValueChangedCallback(evt => _skeletonOutputPath = evt.newValue);
            var browseScripts = JtUI.IconButton(JtIconKind.Folder, "Choose the folder", () =>
            {
                string folder = EditorUtility.OpenFolderPanel("Select output folder", UnityEngine.Application.dataPath, string.Empty);
                string relativePath = ToProjectPath(folder);
                if (relativePath == null)
                    return;

                _skeletonOutputPath = relativePath;
                scriptsField.SetValueWithoutNotify(relativePath);
            });
            page.Add(JtUI.Row("Scripts to", scriptsField, browseScripts));

            var skipToggle = new Toggle("Skip files that already exist (recommended)") { value = _skipExistingFiles };
            skipToggle.RegisterValueChangedCallback(evt =>
            {
                _skipExistingFiles = evt.newValue;
                UpdateSkeletonCallout();
            });
            page.Add(skipToggle);

            page.Add(JtUI.Gap());
            _skeletonCallout = new JtCallout(JtMessageKind.Info, string.Empty);
            page.Add(_skeletonCallout);
            UpdateSkeletonCallout();

            return page;
        }

        /// <summary>The note under the toggle says what happens to the files already in the folder.</summary>
        private void UpdateSkeletonCallout()
        {
            if (_skeletonCallout == null)
                return;

            const string generated = "Each class, struct, interface and enum of the diagram becomes a C# file with its fields, properties, events and method stubs. ";
            _skeletonCallout.Kind = _skipExistingFiles ? JtMessageKind.Info : JtMessageKind.Warning;
            _skeletonCallout.Text = generated + (_skipExistingFiles
                ? "Files already in the folder are skipped, and so are types that already exist in the project, so nothing you wrote is replaced."
                : "Files already in the folder are replaced, after you confirm. Types that already exist elsewhere in the project are still skipped.");
        }

        // ============= LIST =============

        private void RefreshScriptList()
        {
            if (_scriptList == null)
                return;

            _filteredScripts.Clear();
            _filteredScripts.AddRange(_scriptSelectionManager.Filter(_scriptSearch));

            _scriptList.ClearSelection();
            _scriptList.Rebuild();
            UpdateCounts();
        }

        // All, None and Invert only change the rows the search shows: the rows it hides keep their tick.
        private void SetAllIncluded(bool included)
        {
            ScriptSelectionManager.SetIncluded(_scriptSelectionManager.Filter(_scriptSearch), included);

            _scriptList?.RefreshItems();
            UpdateCounts();
            SchedulePreview();
        }

        private void InvertIncluded()
        {
            ScriptSelectionManager.InvertIncluded(_scriptSelectionManager.Filter(_scriptSearch));

            _scriptList?.RefreshItems();
            UpdateCounts();
            SchedulePreview();
        }

        private void UpdateCounts()
        {
            if (_scriptsLabel == null)
                return;

            int total = _scriptSelectionManager.Scripts.Count;
            int included = _scriptSelectionManager.Scripts.Count(script => script.IsSelected);
            _scriptsLabel.text = total == 0
                ? "SCRIPTS"
                : $"SCRIPTS — {included} OF {total} INCLUDED";
        }

        // ============= PREVIEW =============

        /// <summary>Redraws the preview a moment after the last change, so ticking ten boxes in a row analyses once.</summary>
        private void SchedulePreview()
        {
            if (_canvas == null)
                return;

            _previewJob?.Pause();
            _previewJob = rootVisualElement.schedule.Execute(() => RefreshPreview(false)).StartingIn(250);
        }

        internal void RefreshPreview(bool force)
        {
            if (_canvas == null)
                return;

            _previewJob?.Pause();
            var included = _scriptSelectionManager.GetSelected();

            if (included.Count == 0)
            {
                UpdatePreviewLabel(null);
                _canvas.ShowMessage(_scriptSelectionManager.Scripts.Count == 0
                    ? "Scan a folder or drop scripts on the left to see their diagram."
                    : "Tick scripts in the list to see their diagram.");
                return;
            }

            if (included.Count > AutoPreviewLimit && !force && !_previewForced)
            {
                UpdatePreviewLabel(null);
                _canvas.ShowMessage($"{included.Count} scripts are included. Large diagrams are drawn on demand.", "Show the preview", () =>
                {
                    _previewForced = true;
                    RefreshPreview(true);
                });
                return;
            }

            try
            {
                var result = Analyze(included);
                if (!result.Success)
                {
                    UpdatePreviewLabel(null);
                    _canvas.ShowMessage(result.StatusMessage);
                    return;
                }

                _canvas.SetModel(result.Model, _showMembers);
                UpdatePreviewLabel(result);

                if (result.TextFallbackCount > 0)
                {
                    string scripts = result.TextFallbackCount == 1 ? "1 script is" : $"{result.TextFallbackCount} scripts are";
                    SetStatus($"{scripts} not compiled yet: drawn from their text, some links may be missing (list in the Console).", JtMessageKind.Warning);
                    Debug.LogWarning("[ClassDiagramGenerator]\n" + string.Join("\n", result.Warnings));
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                UpdatePreviewLabel(null);
                _canvas.ShowMessage("The preview failed: see the Console.");
            }
        }

        private void UpdatePreviewLabel(GenerateDiagramResult result)
        {
            if (_previewLabel == null)
                return;

            if (result == null)
            {
                _previewLabel.text = "PREVIEW";
                return;
            }

            string types = result.TypeCount == 1 ? "1 TYPE" : $"{result.TypeCount} TYPES";
            string links = result.LinkCount == 1 ? "1 LINK" : $"{result.LinkCount} LINKS";
            _previewLabel.text = $"PREVIEW — {types}, {links}";
        }

        private GenerateDiagramResult Analyze(List<ScriptEntry> included)
        {
            var service = new DiagramGenerationService(new ReflectionDiagramAnalyzer());
            return service.Generate(new GenerateDiagramRequest
            {
                SelectedScriptPaths = included.Select(script => script.Path).ToList(),
                IncludeAssociations = _includeAssociations,
                IncludeDependencies = _includeDependencies
            });
        }

        /// <summary>For tests: shows exactly these scripts, all included, and draws them now.</summary>
        internal void ShowScriptsNow(IEnumerable<string> paths)
        {
            _scriptSelectionManager.Clear();
            _scriptSelectionManager.AddFiles(paths);
            RefreshScriptList();
            RefreshPreview(true);
        }

        private static void OpenScript(DiagramTypeModel type)
        {
            if (string.IsNullOrEmpty(type.AssetPath))
                return;

            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(type.AssetPath);
            if (script != null)
                AssetDatabase.OpenAsset(script, Mathf.Max(1, type.SourceLine));
        }

        // ============= FORMAT =============

        private static int FormatIndex(DiagramExportFormat format)
        {
            switch (format)
            {
                case DiagramExportFormat.Mermaid: return 1;
                case DiagramExportFormat.Svg: return 2;
                case DiagramExportFormat.PlantUmlUrl: return 3;
                default: return 0;
            }
        }

        private static DiagramExportFormat FormatAt(int index)
        {
            switch (index)
            {
                case 1: return DiagramExportFormat.Mermaid;
                case 2: return DiagramExportFormat.Svg;
                case 3: return DiagramExportFormat.PlantUmlUrl;
                default: return DiagramExportFormat.PlantUmlFile;
            }
        }

        /// <summary>The extension a new path gets for a format; null for the web link, which writes no file.</summary>
        private static string DefaultExtension(DiagramExportFormat format)
        {
            switch (format)
            {
                case DiagramExportFormat.PlantUmlFile: return ".puml";
                case DiagramExportFormat.Mermaid: return ".md";
                case DiagramExportFormat.Svg: return ".svg";
                default: return null;
            }
        }

        private static bool HasExtension(string path, DiagramExportFormat format)
        {
            string extension = Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
            switch (format)
            {
                case DiagramExportFormat.PlantUmlFile: return extension == ".puml";
                case DiagramExportFormat.Mermaid: return extension == ".md" || extension == ".mmd";
                case DiagramExportFormat.Svg: return extension == ".svg";
                default: return true;
            }
        }

        private void UpdateFormat()
        {
            if (_fileRow == null)
                return;

            bool isLink = _exportFormat == DiagramExportFormat.PlantUmlUrl;
            _fileRow.style.display = isLink ? DisplayStyle.None : DisplayStyle.Flex;
            _linkRow.style.display = isLink && !string.IsNullOrEmpty(_lastDiagramUrl) ? DisplayStyle.Flex : DisplayStyle.None;
            _linkField.SetValueWithoutNotify(_lastDiagramUrl);

            switch (_exportFormat)
            {
                case DiagramExportFormat.Mermaid:
                    _formatCallout.Kind = JtMessageKind.Info;
                    _formatCallout.Text = "Mermaid in a .md file: GitHub, GitLab, GitBook, Notion and Obsidian draw it as is. Name it .mmd for raw Mermaid.";
                    break;
                case DiagramExportFormat.Svg:
                    _formatCallout.Kind = JtMessageKind.Info;
                    _formatCallout.Text = "A picture of the preview, ink on paper. Opens in any browser and scales without blur.";
                    break;
                case DiagramExportFormat.PlantUmlUrl:
                    _formatCallout.Kind = JtMessageKind.Warning;
                    _formatCallout.Text = "The link encodes the diagram for plantuml.com: opening it sends your class names and members to that server.";
                    break;
                default:
                    _formatCallout.Kind = JtMessageKind.Info;
                    _formatCallout.Text = "A .puml file for any PlantUML viewer. The Skeleton tab reads it back into C# scripts.";
                    break;
            }
        }

        // ============= SCANNING =============

        private void TryAutoScan()
        {
            string[] preferredFolders =
            {
                "Assets/Scripts",
                "Assets/_Project",
                "Assets"
            };

            foreach (string folder in preferredFolders)
            {
                if (!AssetDatabase.IsValidFolder(folder))
                    continue;

                _scriptSelectionManager.Scan(folder);

                if (_scriptSelectionManager.Scripts.Count <= 0)
                    continue;

                SetStatus($"Scanned {_scriptSelectionManager.Scripts.Count} scripts under {folder}.");
                return;
            }

            SetStatus("Pick a folder or drop .cs files to begin.");
        }

        private void ScanSelectionTarget()
        {
            if (_scanTarget == null)
            {
                SetStatus("Pick a folder or a .cs file first, or drop one on the zone below.", JtMessageKind.Warning);
                return;
            }

            string path = AssetDatabase.GetAssetPath(_scanTarget);
            if (AssetDatabase.IsValidFolder(path))
                ScanFolder(path);
            else if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                AddFiles(new[] { path });
            else
                SetStatus("Only a folder or a .cs file can be scanned.", JtMessageKind.Error);

            RefreshScriptList();
            SchedulePreview();
        }

        private void ScanFolder(string folder)
        {
            _scriptSelectionManager.Scan(folder);
            int count = _scriptSelectionManager.Scripts.Count;
            int leftOut = _scriptSelectionManager.Scripts.Count(script => !script.IsSelected);

            if (count == 0)
                SetStatus($"No C# script under {folder}.", JtMessageKind.Warning);
            else if (leftOut > 0)
                SetStatus($"Scanned {count} scripts under {folder}; {leftOut} in third-party folders start left out.");
            else
                SetStatus($"Scanned {count} scripts under {folder}.");
        }

        private void AddFiles(IEnumerable<string> paths)
        {
            int before = _scriptSelectionManager.Scripts.Count;
            _scriptSelectionManager.AddFiles(paths);
            int added = _scriptSelectionManager.Scripts.Count - before;

            if (added > 0)
                SetStatus(added == 1 ? "Added 1 script to the list." : $"Added {added} scripts to the list.");
            else
                SetStatus("These scripts are already in the list.", JtMessageKind.Warning);
        }

        private void HandleDroppedPaths(string[] paths)
        {
            if (paths == null || paths.Length == 0)
                return;

            if (paths.Length == 1 && AssetDatabase.IsValidFolder(paths[0]))
            {
                ScanFolder(paths[0]);
            }
            else
            {
                var toAdd = new List<string>();

                foreach (string path in paths)
                {
                    if (AssetDatabase.IsValidFolder(path))
                    {
                        foreach (string guid in AssetDatabase.FindAssets("t:MonoScript", new[] { path }))
                        {
                            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                            if (assetPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                                toAdd.Add(assetPath);
                        }
                    }
                    else if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    {
                        toAdd.Add(path.Replace('\\', '/'));
                    }
                }

                if (toAdd.Count == 0)
                    SetStatus("Only folders and .cs files can be dropped here.", JtMessageKind.Warning);
                else
                    AddFiles(toAdd);
            }

            RefreshScriptList();
            SchedulePreview();
        }

        // ============= ACTIONS =============

        private void ExportDiagram()
        {
            if (_scriptSelectionManager.Scripts.Count == 0)
            {
                SetStatus("Nothing scanned yet: pick a folder and press Scan, or drop scripts on the left.", JtMessageKind.Error);
                return;
            }

            var selectedScripts = _scriptSelectionManager.GetSelected();
            if (selectedScripts.Count == 0)
            {
                SetStatus("No script is included: tick at least one in the list.", JtMessageKind.Error);
                return;
            }

            bool toFile = _exportFormat != DiagramExportFormat.PlantUmlUrl;
            if (toFile && (!IsProjectFile(_outputPath) || !HasExtension(_outputPath, _exportFormat)))
            {
                string expected = _exportFormat == DiagramExportFormat.Mermaid ? ".md or .mmd" : DefaultExtension(_exportFormat);
                SetStatus($"The output must be a {expected} file inside the Assets folder.", JtMessageKind.Error);
                return;
            }

            try
            {
                var result = Analyze(selectedScripts);
                if (!result.Success)
                {
                    SetStatus(result.StatusMessage, JtMessageKind.Error);
                    return;
                }

                int warningCount = result.Warnings?.Count ?? 0;
                if (warningCount > 0)
                    Debug.LogWarning("[ClassDiagramGenerator]\n" + string.Join("\n", result.Warnings));

                string summary = (result.TypeCount == 1 ? "1 type" : $"{result.TypeCount} types")
                    + ", " + (result.LinkCount == 1 ? "1 link" : $"{result.LinkCount} links")
                    + (warningCount == 0 ? string.Empty : $", {warningCount} warning(s) in the Console");
                var kind = warningCount == 0 ? JtMessageKind.Success : JtMessageKind.Warning;

                if (!toFile)
                {
                    _lastDiagramUrl = PlantUmlUrlEncoder.ConvertTextToUrl(new PlantUmlExporter().Export(result.Model));
                    EditorGUIUtility.systemCopyBuffer = _lastDiagramUrl;
                    UpdateFormat();
                    SetStatus($"Web link ready and copied to the clipboard ({summary}).", kind);
                    return;
                }

                UnityAssetFileWriter.WriteTextAsset(_outputPath, Render(result.Model));
                PingAsset(_outputPath);
                SetStatus($"Diagram written to {_outputPath} ({summary}).", kind);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                SetStatus($"Export failed: {exception.Message}", JtMessageKind.Error);
            }
        }

        private string Render(DiagramModel model)
        {
            switch (_exportFormat)
            {
                case DiagramExportFormat.Mermaid:
                    bool raw = Path.GetExtension(_outputPath).Equals(".mmd", StringComparison.OrdinalIgnoreCase);
                    return new MermaidExporter().Export(model, markdownBlock: !raw);
                case DiagramExportFormat.Svg:
                    return new SvgExporter().Export(model, _showMembers);
                default:
                    return new PlantUmlExporter().Export(model);
            }
        }

        private void ImportDiagramAndGenerateSkeleton()
        {
            if (_importDiagramAsset == null)
            {
                SetStatus("Pick a .puml diagram first.", JtMessageKind.Error);
                return;
            }

            string diagramAssetPath = AssetDatabase.GetAssetPath(_importDiagramAsset);
            if (!IsProjectFile(diagramAssetPath) || !diagramAssetPath.EndsWith(".puml", StringComparison.OrdinalIgnoreCase) || !File.Exists(diagramAssetPath))
            {
                SetStatus("The diagram must be a .puml file inside the Assets folder.", JtMessageKind.Error);
                return;
            }

            string outputFolder = (_skeletonOutputPath ?? string.Empty).Trim().TrimEnd('/');
            if (outputFolder != "Assets" && !outputFolder.StartsWith("Assets/", StringComparison.Ordinal))
            {
                SetStatus("The scripts folder must be inside the Assets folder.", JtMessageKind.Error);
                return;
            }

            try
            {
                string diagramText = File.ReadAllText(diagramAssetPath);

                if (!_skipExistingFiles && !ConfirmReplacingScripts(diagramText, outputFolder))
                {
                    SetStatus("Nothing generated: the existing scripts were kept.");
                    return;
                }

                var service = new DiagramImportAndSkeletonService(
                    new PlantUmlDiagramImporter(),
                    new CSharpSkeletonGenerator());

                var result = service.ImportAndGenerate(diagramText, outputFolder, _skipExistingFiles);

                if (!result.Success)
                {
                    SetStatus(result.StatusMessage, JtMessageKind.Error);
                    return;
                }

                if (result.Warnings != null && result.Warnings.Count > 0)
                    Debug.LogWarning("[ClassDiagramGenerator]\n" + string.Join("\n", result.Warnings));

                if (result.SkippedFiles != null && result.SkippedFiles.Count > 0)
                    Debug.Log("[ClassDiagramGenerator] Skipped, already in the project:\n" + string.Join("\n", result.SkippedFiles));

                PingAsset(outputFolder);
                string created = result.CreatedCount == 1 ? "1 script" : $"{result.CreatedCount} scripts";
                string skipped = result.SkippedCount == 0 ? string.Empty : $", {result.SkippedCount} skipped (listed in the Console)";
                // With Skip off, some of these scripts replaced existing files: "Wrote" stays true either way.
                string verb = _skipExistingFiles ? "Created" : "Wrote";
                SetStatus($"{verb} {created} in {outputFolder}{skipped}.", result.CreatedCount > 0 ? JtMessageKind.Success : JtMessageKind.Warning);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                SetStatus($"Generation failed: {exception.Message}", JtMessageKind.Error);
            }
        }

        /// <summary>With Skip off, asks before replacing the scripts already in the folder. Batch mode never asks.</summary>
        private static bool ConfirmReplacingScripts(string diagramText, string outputFolder)
        {
            var existing = CSharpSkeletonGenerator.ExistingFiles(new PlantUmlDiagramImporter().Import(diagramText), outputFolder);
            if (existing.Count == 0 || UnityEngine.Application.isBatchMode)
                return true;

            string message = existing.Count == 1
                ? $"1 script already exists in {outputFolder}. Generating replaces it, and what you wrote in it is lost."
                : $"{existing.Count} scripts already exist in {outputFolder}. Generating replaces them, and what you wrote in them is lost.";

            return EditorUtility.DisplayDialog("Replace existing scripts?", message, "Replace", "Cancel");
        }

        private static void OpenDocumentation()
        {
            UnityEngine.Application.OpenURL(DocumentationUrl);
        }

        // ============= HELPERS =============

        private void SetStatus(string message, JtMessageKind kind = JtMessageKind.None)
        {
            _statusText = message;
            _statusKind = kind;
            _footer?.SetStatus(message, kind);
        }

        private static void PingAsset(string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset != null)
                EditorGUIUtility.PingObject(asset);
        }

        private static bool IsFolderOrScript(UnityEngine.Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return !string.IsNullOrEmpty(path)
                && (AssetDatabase.IsValidFolder(path) || path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsProjectFile(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && path.StartsWith("Assets/", StringComparison.Ordinal);
        }

        /// <summary>An absolute path from a file dialog, as a project path; null when outside Assets.</summary>
        private static string ToProjectPath(string absolutePath)
        {
            if (string.IsNullOrWhiteSpace(absolutePath))
                return null;

            string dataPath = UnityEngine.Application.dataPath.Replace('\\', '/');
            string path = absolutePath.Replace('\\', '/');
            if (!path.StartsWith(dataPath, StringComparison.OrdinalIgnoreCase))
                return null;

            return "Assets" + path.Substring(dataPath.Length);
        }
    }
}
