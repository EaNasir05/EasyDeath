using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>
    /// The mark of one JulesTools tool: a pictogram on the 16 px icon grid, drawn by the charte's rules
    /// (flat shapes and 2 px lines, sharp angles, no curves). It identifies the tool in its window tab, its
    /// header and its Asset Store icon; the JulesTools cross stays the signature of the publisher.
    /// The marks live together here so the family stays coherent: add one per new tool, never redraw one.
    /// </summary>
    public sealed class JtToolMark
    {
        public const float ViewBox = 16f;

        /// <summary>Linked classes: a hierarchy.</summary>
        public static readonly JtToolMark ClassDiagramGenerator = new("Class Diagram Generator",
            Fill("M5 0H11V5H9V8H14V12H16V16H10V12H12V10H4V12H6V16H0V12H2V8H7V5H5Z"));

        /// <summary>A folder, its contents sorted from longest to shortest.</summary>
        public static readonly JtToolMark ProjectOrganizer = new("Project Organizer",
            Fill("M0 1H7V3H0Z"),
            Stroke("M1 4H15V14H1Z"),
            Fill("M4 6H12V8H4ZM4 9H9V11H4Z"));

        /// <summary>Code being harvested: chevrons around a falling arrow.</summary>
        public static readonly JtToolMark CodeHarvest = new("Code Harvest",
            Stroke("M5 3L2 8L5 13"),
            Stroke("M11 3L14 8L11 13"),
            Fill("M5.5 6H10.5L8 10.5Z"));

        /// <summary>A path through its keys, and where it heads.</summary>
        public static readonly JtToolMark AnimationPathVisualizer = new("Animation Path Visualizer",
            Stroke("M2 14L6 6L10 11L13 5"),
            Fill("M0 12H4V16H0ZM4 4H8V8H4ZM8 9H12V13H8Z"),
            Fill("M15.2 0.6V6.2L10.7 3.95Z"));

        /// <summary>One speech bubble: one text, translated.</summary>
        public static readonly JtToolMark SmartLocalizationLite = new("Smart Localization Lite",
            Stroke("M1 1H15V11H1Z"),
            Fill("M2 12H7L2 16Z"),
            Fill("M4 4H12V6H4ZM4 7H9V9H4Z"));

        /// <summary>Two speech bubbles: every language of the game.</summary>
        public static readonly JtToolMark SmartLocalizationSuite = new("Smart Localization Suite",
            Fill("M6 0H16V8H13V3H6Z"),
            Stroke("M1 5H11V13H1Z"),
            Fill("M1 14H6L1 16Z"),
            Fill("M3 8H9V10H3Z"));

        public static IReadOnlyList<JtToolMark> All { get; } = new[]
        {
            ClassDiagramGenerator,
            ProjectOrganizer,
            CodeHarvest,
            AnimationPathVisualizer,
            SmartLocalizationLite,
            SmartLocalizationSuite
        };

        private Texture2D _tabIcon;
        private bool _tabIconDark;

        private JtToolMark(string toolName, params JtShape[] shapes)
        {
            ToolName = toolName;
            Shapes = shapes;
        }

        public string ToolName { get; }

        internal JtShape[] Shapes { get; }

        /// <summary>The mark for a window tab, in the Editor's text colour: <c>new GUIContent(name, mark.TabIcon)</c>.</summary>
        public Texture2D TabIcon
        {
            get
            {
                bool dark = JtTheme.IsDark;
                if (_tabIcon != null && _tabIconDark == dark)
                    return _tabIcon;

                if (_tabIcon != null)
                    UnityEngine.Object.DestroyImmediate(_tabIcon);

                _tabIconDark = dark;
                _tabIcon = Rasterize(32, dark ? new Color32(0xD2, 0xD2, 0xD2, 0xFF) : new Color32(0x09, 0x09, 0x09, 0xFF));
                return _tabIcon;
            }
        }

        /// <summary>A new texture of the mark, square, in one colour. The caller owns it.</summary>
        public Texture2D Rasterize(int size, Color color)
        {
            if (size <= 0)
                throw new ArgumentOutOfRangeException(nameof(size), size, "The size must be positive.");

            return JtVector.Rasterize(Shapes, ViewBox, size, color, $"{ToolName} mark");
        }

        public override string ToString() => ToolName;

        private static JtShape Fill(string pathData) => new(pathData, true);

        private static JtShape Stroke(string pathData) => new(pathData, false);
    }

    /// <summary>Draws a tool's mark as vectors, in the element's text colour (USS <c>color</c>).</summary>
    public class JtMark : VisualElement
    {
        public const string UssClassName = "jt-mark";

        private JtToolMark _toolMark;

        public JtMark() : this(null)
        {
        }

        public JtMark(JtToolMark toolMark)
        {
            _toolMark = toolMark;
            AddToClassList(UssClassName);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnGenerateVisualContent;
        }

        public JtToolMark ToolMark
        {
            get => _toolMark;
            set
            {
                if (_toolMark == value)
                    return;

                _toolMark = value;
                MarkDirtyRepaint();
            }
        }

        private void OnGenerateVisualContent(MeshGenerationContext context)
        {
            if (_toolMark != null)
                JtVector.Draw(context.painter2D, _toolMark.Shapes, contentRect, JtToolMark.ViewBox, resolvedStyle.color);
        }
    }
}
