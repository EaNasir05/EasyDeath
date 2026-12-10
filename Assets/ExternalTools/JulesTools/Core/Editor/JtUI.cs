using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>Small builders for the recurring pieces of a JulesTools window.</summary>
    public static class JtUI
    {
        /// <summary>A group title: small bold capitals in the Editor's secondary grey.</summary>
        public static Label SectionLabel(string text)
        {
            var label = new Label((text ?? string.Empty).ToUpperInvariant());
            label.AddToClassList("jt-section-label");
            return label;
        }

        /// <summary>A regular action: it keeps the Editor's grey, with square corners.</summary>
        public static Button Button(string text, Action clicked)
        {
            var button = new UnityEngine.UIElements.Button(clicked) { text = text };
            button.AddToClassList("jt-button");
            return button;
        }

        /// <summary>A square button holding a pictogram only; the tooltip says what it does.</summary>
        public static Button IconButton(JtIconKind icon, string tooltip, Action clicked)
        {
            var button = new UnityEngine.UIElements.Button(clicked) { text = string.Empty, tooltip = tooltip };
            button.AddToClassList("jt-button");
            button.AddToClassList("jt-icon-button");
            button.Add(new JtIcon(icon));
            return button;
        }

        /// <summary>A quiet text link followed by the external mark, for the documentation.</summary>
        public static Button LinkButton(string text, Action clicked)
        {
            var button = new UnityEngine.UIElements.Button(clicked) { text = string.Empty, tooltip = text };
            button.AddToClassList("jt-link");

            var label = new Label(text);
            label.AddToClassList("jt-link__label");
            label.pickingMode = PickingMode.Ignore;
            button.Add(label);

            button.Add(new JtIcon(JtIconKind.External));
            return button;
        }

        /// <summary>A labelled line: a fixed 86 px label, the field, then optional buttons.</summary>
        public static VisualElement Row(string label, VisualElement field, params VisualElement[] trailing)
        {
            var row = new VisualElement();
            row.AddToClassList("jt-row");

            if (!string.IsNullOrEmpty(label))
            {
                var labelElement = new Label(label);
                labelElement.AddToClassList("jt-row__label");
                row.Add(labelElement);
            }

            if (field != null)
            {
                field.AddToClassList("jt-row__field");
                row.Add(field);
            }

            if (trailing != null)
            {
                foreach (var element in trailing)
                {
                    if (element != null)
                        row.Add(element);
                }
            }

            return row;
        }

        public static VisualElement Panel()
        {
            var panel = new VisualElement();
            panel.AddToClassList("jt-panel");
            return panel;
        }

        /// <summary>The 10 px space between two groups.</summary>
        public static VisualElement Gap()
        {
            var gap = new VisualElement();
            gap.AddToClassList("jt-gap");
            return gap;
        }

        /// <summary>Grows to push what follows to the bottom (or the right, in a row).</summary>
        public static VisualElement Fill()
        {
            var fill = new VisualElement();
            fill.AddToClassList("jt-fill");
            return fill;
        }

        public static Label Empty(string text)
        {
            var label = new Label(text);
            label.AddToClassList("jt-empty");
            return label;
        }
    }

    /// <summary>The red action of a window, followed by a ▸ mark. One per window.</summary>
    public class JtPrimaryButton : Button
    {
        public const string UssClassName = "jt-button--primary";

        private readonly Label _label;

        public JtPrimaryButton(string text, Action clicked) : base(clicked)
        {
            AddToClassList("jt-button");
            AddToClassList(UssClassName);
            base.text = string.Empty;

            _label = new Label(text);
            _label.AddToClassList("jt-button__label");
            _label.pickingMode = PickingMode.Ignore;
            Add(_label);

            var mark = new JtIcon(JtIconKind.Play);
            mark.AddToClassList("jt-button__icon");
            Add(mark);
        }

        public string Text
        {
            get => _label.text;
            set => _label.text = value ?? string.Empty;
        }
    }

    /// <summary>A choice between a few exclusive options; the chosen one carries the accent line.</summary>
    public class JtSegmented : VisualElement
    {
        public const string UssClassName = "jt-segmented";
        public const string SegmentUssClassName = "jt-segment";
        public const string CheckedUssClassName = "jt-segment--checked";

        private readonly List<Button> _segments = new();
        private int _index = -1;

        public event Action<int> IndexChanged;

        public JtSegmented(params string[] labels)
        {
            AddToClassList(UssClassName);

            if (labels == null)
                return;

            for (int position = 0; position < labels.Length; position++)
            {
                int captured = position;
                var segment = new Button(() => Index = captured) { text = labels[position] };
                segment.AddToClassList(SegmentUssClassName);
                Add(segment);
                _segments.Add(segment);
            }

            if (_segments.Count > 0)
                SetIndexWithoutNotify(0);
        }

        public int Index
        {
            get => _index;
            set
            {
                if (value == _index)
                    return;

                SetIndexWithoutNotify(value);
                IndexChanged?.Invoke(_index);
            }
        }

        public void SetIndexWithoutNotify(int index)
        {
            if (index < 0 || index >= _segments.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"There are {_segments.Count} option(s).");

            _index = index;
            for (int position = 0; position < _segments.Count; position++)
                _segments[position].EnableInClassList(CheckedUssClassName, position == index);
        }
    }

    /// <summary>A target for files and folders dragged from the Project window.</summary>
    public class JtDropZone : VisualElement
    {
        public const string UssClassName = "jt-dropzone";
        public const string HoverUssClassName = "jt-dropzone--hover";

        private readonly Label _label;

        /// <summary>Raised with the project paths of what was dropped.</summary>
        public event Action<string[]> PathsDropped;

        public JtDropZone(string text)
        {
            AddToClassList(UssClassName);

            _label = new Label(text);
            _label.AddToClassList("jt-dropzone__label");
            Add(_label);

            RegisterCallback<DragEnterEvent>(_ => EnableInClassList(HoverUssClassName, HasPaths()));
            RegisterCallback<DragLeaveEvent>(_ => RemoveFromClassList(HoverUssClassName));
            RegisterCallback<DragExitedEvent>(_ => RemoveFromClassList(HoverUssClassName));
            RegisterCallback<DragUpdatedEvent>(_ =>
                DragAndDrop.visualMode = HasPaths() ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected);
            RegisterCallback<DragPerformEvent>(_ =>
            {
                RemoveFromClassList(HoverUssClassName);
                if (!HasPaths())
                    return;

                DragAndDrop.AcceptDrag();
                PathsDropped?.Invoke(DragAndDrop.paths);
            });
        }

        public string Text
        {
            get => _label.text;
            set => _label.text = value ?? string.Empty;
        }

        private static bool HasPaths()
        {
            return DragAndDrop.paths != null && DragAndDrop.paths.Length > 0;
        }
    }
}
