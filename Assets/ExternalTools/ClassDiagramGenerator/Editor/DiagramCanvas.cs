using System;
using System.Collections.Generic;
using System.Linq;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Layout;
using JulesTools.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace ClassDiagramGenerator
{
    /// <summary>
    /// The in-editor preview. Boxes are laid out by the same engine as the SVG export; drag to pan, wheel to zoom,
    /// click a box to light up its links, double-click it to open its script. Works offline: nothing leaves the editor.
    /// </summary>
    public sealed class DiagramCanvas : VisualElement
    {
        public const string UssClassName = "cdg-canvas";
        private const float MinZoom = 0.1f;
        private const float MaxZoom = 2.5f;
        private const float GridStep = 24f;
        private const int AlwaysShowLabelsUpTo = 40;

        private static readonly CustomStyleProperty<Color> CanvasColorProperty = new("--cdg-canvas");
        private static readonly CustomStyleProperty<Color> GridColorProperty = new("--cdg-grid");
        private static readonly CustomStyleProperty<Color> LineColorProperty = new("--cdg-line");
        private static readonly CustomStyleProperty<Color> StrongLineColorProperty = new("--cdg-line-strong");
        private static readonly CustomStyleProperty<Color> AccentColorProperty = new("--cdg-accent");

        private readonly VisualElement _content;
        private readonly VisualElement _edgeLayer;
        private readonly VisualElement _nodeLayer;
        private readonly VisualElement _labelLayer;
        private readonly VisualElement _message;
        private readonly Label _messageText;
        private readonly Button _messageButton;
        private Action _messageAction;
        private readonly Dictionary<DiagramTypeModel, VisualElement> _nodes = new();
        private readonly List<(Label Label, LayoutEdge Edge)> _edgeLabels = new();

        private DiagramModel _model;
        private DiagramLayout _layout;
        private Vector2 _origin;
        private bool _layoutPending;
        private bool _fitPending;
        private DiagramTypeModel _selected;

        private float _zoom = 1f;
        private Vector2 _pan;

        private int _pointerId = -1;
        private bool _moved;
        private Vector2 _pressPosition;
        private Vector2 _panAtPress;
        private DiagramTypeModel _pressedType;

        private Color _canvasColor = new(0.13f, 0.13f, 0.13f);
        private Color _gridColor = new(1f, 1f, 1f, 0.035f);
        private Color _lineColor = new(0.55f, 0.55f, 0.55f);
        private Color _strongLineColor = new(0.79f, 0.79f, 0.79f);
        private Color _accentColor = JtColors.RedBright;

        /// <summary>Double-click on a box.</summary>
        public event Action<DiagramTypeModel> TypeOpened;

        public event Action<float> ZoomChanged;

        public DiagramCanvas()
        {
            AddToClassList(UssClassName);
            focusable = true;

            _content = new VisualElement { name = "content", pickingMode = PickingMode.Ignore };
            _content.AddToClassList("cdg-canvas__content");
            _content.style.transformOrigin = new TransformOrigin(0, 0);
            Add(_content);

            _edgeLayer = Layer("edges");
            _edgeLayer.generateVisualContent += DrawEdges;
            _nodeLayer = Layer("nodes");
            _labelLayer = Layer("labels");

            _message = new VisualElement { pickingMode = PickingMode.Ignore };
            _message.AddToClassList("cdg-canvas__message");
            _messageText = new Label { pickingMode = PickingMode.Ignore };
            _messageText.AddToClassList("cdg-canvas__message-text");
            _message.Add(_messageText);
            _messageButton = new Button(() => _messageAction?.Invoke());
            _messageButton.AddToClassList("cdg-canvas__message-button");
            _message.Add(_messageButton);
            Add(_message);

            generateVisualContent += DrawGrid;

            RegisterCallback<CustomStyleResolvedEvent>(OnStylesResolved);
            RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (_fitPending)
                    FitToView();
            });
            RegisterCallback<WheelEvent>(OnWheel);
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => _pointerId = -1);
            RegisterCallback<KeyDownEvent>(OnKeyDown);

            ShowMessage("Include scripts to see the diagram.");
        }

        public float Zoom => _zoom;
        public int NodeCount => _nodes.Count;
        public DiagramLayout Layout => _layout;
        public DiagramTypeModel Selected => _selected;
        public string Message => _message.style.display == DisplayStyle.None ? null : _messageText.text;

        // ---------- Content ----------

        /// <summary>Shows a diagram. The view is kept when the same types come back (an option changed), refitted otherwise.</summary>
        public void SetModel(DiagramModel model, bool showMembers)
        {
            var previousNames = new HashSet<string>(_nodes.Keys.Select(type => type.QualifiedName));
            string selectedName = _selected?.QualifiedName;

            Clear(keepMessage: false);
            _model = model;

            if (model == null || model.Types.Count == 0)
            {
                ShowMessage("The included scripts declare no class, struct, interface or enum.");
                return;
            }

            _message.style.display = DisplayStyle.None;

            foreach (var type in model.Types)
            {
                var node = BuildNode(DiagramNodeContent.Build(type, model, showMembers), type);
                _nodes[type] = node;
                _nodeLayer.Add(node);
            }

            bool sameTypes = previousNames.SetEquals(model.Types.Select(type => type.QualifiedName));
            _fitPending = !sameTypes;
            _selected = selectedName == null ? null : model.Types.FirstOrDefault(type => type.QualifiedName == selectedName);

            _layoutPending = true;
            _content.style.visibility = Visibility.Hidden;
            schedule.Execute(TryLayout).Every(16).Until(() => !_layoutPending);
        }

        /// <summary>Replaces the diagram by a centred message, with a button under it when an action is given.</summary>
        public void ShowMessage(string text, string actionText = null, Action action = null)
        {
            Clear(keepMessage: true);
            _model = null;
            _messageText.text = text;
            _messageAction = action;
            _messageButton.text = actionText ?? string.Empty;
            _messageButton.style.display = action != null && !string.IsNullOrEmpty(actionText) ? DisplayStyle.Flex : DisplayStyle.None;
            _message.style.display = DisplayStyle.Flex;
            MarkDirtyRepaint();
        }

        private void Clear(bool keepMessage)
        {
            _nodes.Clear();
            _edgeLabels.Clear();
            _nodeLayer.Clear();
            _labelLayer.Clear();
            _layout = null;
            _layoutPending = false;
            if (keepMessage)
                _selected = null;
            _edgeLayer.MarkDirtyRepaint();
        }

        private VisualElement Layer(string layerName)
        {
            var layer = new VisualElement { name = layerName, pickingMode = PickingMode.Ignore };
            layer.AddToClassList("cdg-canvas__layer");
            _content.Add(layer);
            return layer;
        }

        private static VisualElement BuildNode(DiagramNodeContent content, DiagramTypeModel type)
        {
            var node = new VisualElement { userData = type };
            node.AddToClassList("cdg-node");
            node.tooltip = string.IsNullOrEmpty(type.AssetPath)
                ? type.QualifiedName
                : $"{type.QualifiedName}\n{type.AssetPath}\nDouble-click to open the script.";

            var header = new VisualElement { pickingMode = PickingMode.Ignore };
            header.AddToClassList("cdg-node__header");
            node.Add(header);

            if (content.Stereotype != null)
                header.Add(NodeLabel(content.Stereotype, "cdg-node__stereotype"));

            var title = NodeLabel(content.Title, "cdg-node__title");
            if (content.TitleItalic)
                title.AddToClassList("cdg-node__title--abstract");
            header.Add(title);

            if (content.Parents != null)
                header.Add(NodeLabel(content.Parents, "cdg-node__parents"));

            for (int s = 0; s < content.Sections.Count; s++)
            {
                var section = new VisualElement { pickingMode = PickingMode.Ignore };
                section.AddToClassList("cdg-node__section");
                if (content.Sections[s].Count == 0)
                    section.AddToClassList("cdg-node__section--empty");
                node.Add(section);

                foreach (var line in content.Sections[s])
                {
                    var label = NodeLabel(line.Text, "cdg-node__member");
                    if (line.IsStatic)
                    {
                        // UML underlines static members; <noparse> keeps "List<T>" from being read as a tag.
                        label.enableRichText = true;
                        label.text = $"<u><noparse>{line.Text}</noparse></u>";
                    }
                    if (line.IsAbstract)
                        label.AddToClassList("cdg-node__member--abstract");
                    if (line.IsMore)
                        label.AddToClassList("cdg-node__member--more");
                    section.Add(label);
                }
            }

            return node;
        }

        private static Label NodeLabel(string text, string className)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore, enableRichText = false };
            label.AddToClassList(className);
            return label;
        }

        // ---------- Layout ----------

        private void TryLayout()
        {
            if (!_layoutPending || _model == null)
                return;

            foreach (var node in _nodes.Values)
            {
                if (float.IsNaN(node.resolvedStyle.width) || node.resolvedStyle.width <= 0f)
                    return; // UI Toolkit has not measured the boxes yet.
            }

            _layoutPending = false;
            var sizes = _nodes.ToDictionary(pair => pair.Key, pair => new Vector2(Mathf.Ceil(pair.Value.resolvedStyle.width), Mathf.Ceil(pair.Value.resolvedStyle.height)));
            _layout = DiagramLayoutEngine.Run(_model, type => sizes[type]);
            _origin = _layout.Bounds.position;

            foreach (var layoutNode in _layout.Nodes)
            {
                var element = _nodes[layoutNode.Type];
                element.style.left = layoutNode.Rect.x - _origin.x;
                element.style.top = layoutNode.Rect.y - _origin.y;
            }

            _content.style.width = _layout.Bounds.width;
            _content.style.height = _layout.Bounds.height;

            BuildOverlayLabels();
            ApplySelection();
            _content.style.visibility = Visibility.Visible;

            if (_fitPending)
                FitToView();
            else
                ApplyTransform();
        }

        private void BuildOverlayLabels()
        {
            _labelLayer.Clear();
            _edgeLabels.Clear();

            foreach (var group in _layout.Groups.Where(g => g.ShowFrame))
            {
                var title = new Label(group.Name.Length > 0 ? group.Name.ToUpperInvariant() : "GLOBAL NAMESPACE") { pickingMode = PickingMode.Ignore };
                title.AddToClassList("cdg-group-title");
                title.style.left = group.Rect.x - _origin.x + 10f;
                title.style.top = group.Rect.y - _origin.y + 5f;
                _labelLayer.Add(title);
            }

            foreach (var edge in _layout.Edges)
            {
                var relation = edge.Relation;
                if (relation.Kind == DiagramRelationKind.Inheritance || relation.Kind == DiagramRelationKind.Realization)
                    continue;

                if (relation.Labels.Count > 0)
                {
                    var label = new Label(DiagramLayoutEngine.LabelText(relation)) { pickingMode = PickingMode.Ignore, enableRichText = false };
                    label.AddToClassList("cdg-edge-label");
                    label.style.left = edge.LabelPosition.x - _origin.x;
                    label.style.top = edge.LabelPosition.y - _origin.y;
                    _labelLayer.Add(label);
                    _edgeLabels.Add((label, edge));
                }

                if (relation.IsMany && edge.Points.Count >= 2)
                {
                    var tip = edge.Points[edge.Points.Count - 1];
                    var direction = (tip - edge.Points[edge.Points.Count - 2]).normalized;
                    var position = tip - direction * 16f + new Vector2(-direction.y, direction.x) * 9f - _origin;

                    var many = new Label("*") { pickingMode = PickingMode.Ignore };
                    many.AddToClassList("cdg-edge-label");
                    many.AddToClassList("cdg-edge-label--many");
                    many.style.left = position.x;
                    many.style.top = position.y + 6f;
                    _labelLayer.Add(many);
                    _edgeLabels.Add((many, edge));
                }
            }
        }

        // ---------- View ----------

        public void FitToView()
        {
            if (_layout == null)
                return;

            var view = contentRect;
            if (view.width < 1f || view.height < 1f)
            {
                _fitPending = true;
                return;
            }

            _fitPending = false;
            var size = _layout.Bounds.size;
            float zoom = Mathf.Clamp(Mathf.Min(view.width / size.x, view.height / size.y), MinZoom, 1f);
            SetView(zoom, (view.size - size * zoom) / 2f);
        }

        public void SetZoom(float zoom)
        {
            // Around the centre of the view.
            var centre = contentRect.size / 2f;
            ZoomAround(centre, zoom);
        }

        private void ZoomAround(Vector2 point, float zoom)
        {
            zoom = Mathf.Clamp(zoom, MinZoom, MaxZoom);
            var contentPoint = (point - _pan) / _zoom;
            SetView(zoom, point - contentPoint * zoom);
        }

        private void SetView(float zoom, Vector2 pan)
        {
            bool zoomChanged = !Mathf.Approximately(zoom, _zoom);
            _zoom = zoom;
            _pan = pan;
            ApplyTransform();

            if (zoomChanged)
                ZoomChanged?.Invoke(_zoom);
        }

        private void ApplyTransform()
        {
            _content.style.translate = new Translate(_pan.x, _pan.y);
            _content.style.scale = new Scale(new Vector3(_zoom, _zoom, 1f));
            MarkDirtyRepaint();
        }

        // ---------- Selection ----------

        public void Select(DiagramTypeModel type)
        {
            _selected = type;
            ApplySelection();
        }

        private void ApplySelection()
        {
            var related = new HashSet<DiagramTypeModel>();
            if (_selected != null && _layout != null)
            {
                foreach (var edge in _layout.Edges)
                {
                    if (edge.From.Type == _selected)
                        related.Add(edge.To.Type);
                    else if (edge.To.Type == _selected)
                        related.Add(edge.From.Type);
                }
            }

            foreach (var pair in _nodes)
            {
                bool isSelected = pair.Key == _selected;
                pair.Value.EnableInClassList("cdg-node--selected", isSelected);
                pair.Value.EnableInClassList("cdg-node--dimmed", _selected != null && !isSelected && !related.Contains(pair.Key));
            }

            // Few links: every label. Many: field names only, and the calls of the selected box.
            bool showAll = _edgeLabels.Count <= AlwaysShowLabelsUpTo;
            foreach (var (label, edge) in _edgeLabels)
            {
                bool touches = _selected != null && (edge.From.Type == _selected || edge.To.Type == _selected);
                bool shown = touches || (_selected == null && (showAll || edge.Relation.Kind == DiagramRelationKind.Association));
                label.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
                label.EnableInClassList("cdg-edge-label--accent", touches);
            }

            _edgeLayer.MarkDirtyRepaint();
        }

        // ---------- Input ----------

        private void OnWheel(WheelEvent evt)
        {
            if (_layout == null)
                return;

            float factor = evt.delta.y > 0f ? 1f / 1.1f : 1.1f;
            ZoomAround(this.WorldToLocal(evt.mousePosition), _zoom * factor);
            evt.StopPropagation();
        }

        private void OnPointerDown(PointerDownEvent evt)
        {
            // Nothing to pan while a message is shown, and its button must keep its own click.
            if (_model == null || (evt.button != 0 && evt.button != 2))
                return;

            Focus();
            _pressedType = TypeUnder(evt.target as VisualElement);

            if (evt.button == 0 && evt.clickCount == 2 && _pressedType != null)
            {
                TypeOpened?.Invoke(_pressedType);
                evt.StopPropagation();
                return;
            }

            _pointerId = evt.pointerId;
            _moved = false;
            _pressPosition = evt.position;
            _panAtPress = _pan;
            this.CapturePointer(evt.pointerId);
            evt.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent evt)
        {
            if (evt.pointerId != _pointerId || !this.HasPointerCapture(evt.pointerId))
                return;

            Vector2 delta = (Vector2)evt.position - _pressPosition;
            if (!_moved && delta.sqrMagnitude < 9f)
                return;

            _moved = true;
            SetView(_zoom, _panAtPress + delta);
        }

        private void OnPointerUp(PointerUpEvent evt)
        {
            if (evt.pointerId != _pointerId)
                return;

            if (this.HasPointerCapture(evt.pointerId))
                this.ReleasePointer(evt.pointerId);

            _pointerId = -1;
            if (!_moved)
                Select(_pressedType);
        }

        private void OnKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.F)
            {
                FitToView();
                evt.StopPropagation();
            }
            else if (evt.keyCode == KeyCode.Escape && _selected != null)
            {
                Select(null);
                evt.StopPropagation();
            }
        }

        private DiagramTypeModel TypeUnder(VisualElement element)
        {
            for (var current = element; current != null && current != this; current = current.parent)
            {
                if (current.userData is DiagramTypeModel type && _nodes.ContainsKey(type))
                    return type;
            }

            return null;
        }

        // ---------- Drawing ----------

        private void OnStylesResolved(CustomStyleResolvedEvent evt)
        {
            if (evt.customStyle.TryGetValue(CanvasColorProperty, out var canvas)) _canvasColor = canvas;
            if (evt.customStyle.TryGetValue(GridColorProperty, out var grid)) _gridColor = grid;
            if (evt.customStyle.TryGetValue(LineColorProperty, out var line)) _lineColor = line;
            if (evt.customStyle.TryGetValue(StrongLineColorProperty, out var strong)) _strongLineColor = strong;
            if (evt.customStyle.TryGetValue(AccentColorProperty, out var accent)) _accentColor = accent;

            MarkDirtyRepaint();
            _edgeLayer.MarkDirtyRepaint();
        }

        private void DrawGrid(MeshGenerationContext context)
        {
            float step = GridStep * _zoom;
            if (step < 8f)
                return;

            var painter = context.painter2D;
            var rect = contentRect;
            painter.strokeColor = _gridColor;
            painter.lineWidth = 1f;
            painter.BeginPath();

            for (float x = Mathf.Repeat(_pan.x, step); x < rect.width; x += step)
            {
                painter.MoveTo(new Vector2(x, 0f));
                painter.LineTo(new Vector2(x, rect.height));
            }

            for (float y = Mathf.Repeat(_pan.y, step); y < rect.height; y += step)
            {
                painter.MoveTo(new Vector2(0f, y));
                painter.LineTo(new Vector2(rect.width, y));
            }

            painter.Stroke();
        }

        private void DrawEdges(MeshGenerationContext context)
        {
            if (_layout == null)
                return;

            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Miter;
            painter.lineCap = LineCap.Butt;

            foreach (var group in _layout.Groups.Where(g => g.ShowFrame))
            {
                var r = new Rect(group.Rect.position - _origin, group.Rect.size);
                painter.strokeColor = WithAlpha(_lineColor, 0.45f);
                painter.lineWidth = 1f;
                painter.BeginPath();
                Dashed(painter, new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), 4f, 3f);
                Dashed(painter, new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), 4f, 3f);
                Dashed(painter, new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), 4f, 3f);
                Dashed(painter, new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMin), 4f, 3f);
                painter.Stroke();
            }

            // Links of the selected box last, so they sit on top.
            foreach (var edge in _layout.Edges.OrderBy(e => Touches(e) ? 1 : 0))
                DrawEdge(painter, edge);
        }

        private bool Touches(LayoutEdge edge)
        {
            return _selected != null && (edge.From.Type == _selected || edge.To.Type == _selected);
        }

        private void DrawEdge(Painter2D painter, LayoutEdge edge)
        {
            if (edge.Points.Count < 2)
                return;

            var kind = edge.Relation.Kind;
            bool isParent = kind == DiagramRelationKind.Inheritance || kind == DiagramRelationKind.Realization;
            bool dashed = kind == DiagramRelationKind.Realization || kind == DiagramRelationKind.Dependency;
            bool touches = Touches(edge);

            Color color = touches ? _accentColor : isParent ? _strongLineColor : _lineColor;
            if (_selected != null && !touches)
                color = WithAlpha(color, 0.18f);
            else if (kind == DiagramRelationKind.Dependency && !touches)
                color = WithAlpha(color, 0.7f);

            var points = edge.Points.Select(p => p - _origin).ToList();
            painter.strokeColor = color;
            painter.lineWidth = touches ? 2f : 1.25f;

            painter.BeginPath();
            for (int i = 1; i < points.Count; i++)
            {
                if (dashed)
                {
                    Dashed(painter, points[i - 1], points[i], 5f, 4f);
                }
                else
                {
                    if (i == 1)
                        painter.MoveTo(points[0]);
                    painter.LineTo(points[i]);
                }
            }
            painter.Stroke();

            var tip = points[points.Count - 1];
            var direction = (tip - points[points.Count - 2]).normalized;
            var normal = new Vector2(-direction.y, direction.x);

            if (isParent)
            {
                painter.fillColor = _canvasColor;
                painter.BeginPath();
                painter.MoveTo(tip);
                painter.LineTo(tip - direction * 12f + normal * 6f);
                painter.LineTo(tip - direction * 12f - normal * 6f);
                painter.ClosePath();
                painter.Fill();
                painter.Stroke();
            }
            else
            {
                painter.BeginPath();
                painter.MoveTo(tip - direction * 9f + normal * 5f);
                painter.LineTo(tip);
                painter.LineTo(tip - direction * 9f - normal * 5f);
                painter.Stroke();
            }
        }

        private static void Dashed(Painter2D painter, Vector2 from, Vector2 to, float dash, float gap)
        {
            var delta = to - from;
            float length = delta.magnitude;
            if (length < 0.01f)
                return;

            var direction = delta / length;
            for (float t = 0f; t < length; t += dash + gap)
            {
                painter.MoveTo(from + direction * t);
                painter.LineTo(from + direction * Mathf.Min(t + dash, length));
            }
        }

        private static Color WithAlpha(Color color, float alpha)
        {
            color.a *= alpha;
            return color;
        }
    }
}
