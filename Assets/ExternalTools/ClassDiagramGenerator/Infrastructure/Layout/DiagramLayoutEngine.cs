using System;
using System.Collections.Generic;
using System.Linq;
using ClassDiagramGenerator.Domain.Models;
using UnityEngine;

namespace ClassDiagramGenerator.Infrastructure.Layout
{
    public sealed class LayoutNode
    {
        public DiagramTypeModel Type;
        public string Group;
        public Vector2 Size;
        public Rect Rect;
    }

    public sealed class LayoutEdge
    {
        public DiagramRelationModel Relation;
        public LayoutNode From;
        public LayoutNode To;

        /// <summary>Polyline from the source box to the target box; the arrowhead goes on the last point.</summary>
        public List<Vector2> Points = new();

        public Vector2 LabelPosition;

        /// <summary>Inheritance drawn as a tree ("bus"): several children share the segments into their parent.</summary>
        public bool IsTreeEdge;
    }

    public sealed class LayoutGroup
    {
        /// <summary>Namespace name, empty for the global namespace.</summary>
        public string Name;
        public Rect Rect;

        /// <summary>False when the diagram has a single, global namespace: no frame to draw.</summary>
        public bool ShowFrame;
    }

    public sealed class DiagramLayout
    {
        public List<LayoutNode> Nodes = new();
        public List<LayoutEdge> Edges = new();
        public List<LayoutGroup> Groups = new();
        public Rect Bounds;

        public LayoutNode NodeOf(DiagramTypeModel type) => Nodes.FirstOrDefault(node => node.Type == type);
    }

    public sealed class LayoutSettings
    {
        public float NodeGap = 32f;
        public float LayerGap = 56f;
        public float ComponentGap = 56f; // Room for the links and their labels between packed boxes.
        public float GroupPadding = 20f;
        public float GroupTitleHeight = 22f;
        public float GroupGap = 48f;
        public float Margin = 24f;
    }

    /// <summary>
    /// Places the boxes of a class diagram. One frame per namespace; inside, each inheritance family is laid out
    /// as a tree (parents above children), and families and lone types are packed close, linked ones side by side. Other links are straight
    /// lines between boxes. Deterministic: the same diagram always gets the same picture.
    /// </summary>
    public static class DiagramLayoutEngine
    {
        public static DiagramLayout Run(DiagramModel model, Func<DiagramTypeModel, Vector2> measure, LayoutSettings settings = null)
        {
            settings ??= new LayoutSettings();
            var layout = new DiagramLayout();
            if (model == null || model.Types.Count == 0)
                return layout;

            var nodeOf = new Dictionary<DiagramTypeModel, LayoutNode>();
            foreach (var type in model.Types)
            {
                var size = measure(type);
                var node = new LayoutNode { Type = type, Group = type.Namespace ?? string.Empty, Size = size, Rect = new Rect(Vector2.zero, size) };
                nodeOf[type] = node;
                layout.Nodes.Add(node);
            }

            // child -> parents, inside the diagram only.
            var parentsOf = layout.Nodes.ToDictionary(node => node, _ => new List<LayoutNode>());
            foreach (var relation in model.Relations)
            {
                if (relation.Kind != DiagramRelationKind.Inheritance && relation.Kind != DiagramRelationKind.Realization)
                    continue;
                if (relation.Target == null || relation.Target == relation.Source)
                    continue;
                if (!nodeOf.TryGetValue(relation.Source, out var child) || !nodeOf.TryGetValue(relation.Target, out var parent))
                    continue;
                if (!parentsOf[child].Contains(parent))
                    parentsOf[child].Add(parent);
            }

            // Every link, both ways: packing keeps linked boxes close.
            var linksOf = layout.Nodes.ToDictionary(node => node, _ => new HashSet<LayoutNode>());
            foreach (var relation in model.Relations)
            {
                if (relation.Target == null || relation.Target == relation.Source)
                    continue;
                if (!nodeOf.TryGetValue(relation.Source, out var from) || !nodeOf.TryGetValue(relation.Target, out var to))
                    continue;
                linksOf[from].Add(to);
                linksOf[to].Add(from);
            }

            var groups = layout.Nodes
                .GroupBy(node => node.Group)
                .OrderBy(group => group.Key.Length == 0 ? 1 : 0) // The global namespace goes last.
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .ToList();

            bool showFrames = groups.Count > 1 || groups[0].Key.Length > 0;
            var layerOf = new Dictionary<LayoutNode, int>();
            var rowHeightOf = new Dictionary<LayoutNode, float>();
            var groupBlocks = new List<Block>();

            foreach (var group in groups)
            {
                var block = LayoutGroupContent(group.ToList(), parentsOf, linksOf, settings, layerOf, rowHeightOf);
                float top = showFrames ? settings.GroupPadding + settings.GroupTitleHeight : 0f;
                float side = showFrames ? settings.GroupPadding : 0f;
                block.Offset(new Vector2(side, top));
                block.Size += new Vector2(side * 2f, top + side);

                var frame = new LayoutGroup { Name = group.Key, ShowFrame = showFrames };
                block.Group = frame;
                layout.Groups.Add(frame);
                groupBlocks.Add(block);
            }

            Pack(groupBlocks, settings.GroupGap, 1.3f);

            foreach (var block in groupBlocks)
            {
                block.Group.Rect = new Rect(block.Position, block.Size);
                block.Commit(block.Position);
            }

            BuildEdges(layout, model, nodeOf, parentsOf, layerOf, rowHeightOf, settings);
            layout.Bounds = ComputeBounds(layout, settings.Margin);
            return layout;
        }

        // ---------- Blocks: something to place, with nodes positioned relative to it ----------

        private sealed class Block
        {
            public Vector2 Size;
            public Vector2 Position;
            public LayoutGroup Group;
            public readonly List<(LayoutNode Node, Vector2 Local)> Nodes = new();
            public readonly List<Block> Children = new();
            public string SortKey = string.Empty;
            public int Weight;

            public void Offset(Vector2 delta)
            {
                for (int i = 0; i < Nodes.Count; i++)
                    Nodes[i] = (Nodes[i].Node, Nodes[i].Local + delta);
                foreach (var child in Children)
                    child.Position += delta;
            }

            public void Commit(Vector2 origin)
            {
                foreach (var (node, local) in Nodes)
                    node.Rect = new Rect(origin + local, node.Size);
                foreach (var child in Children)
                    child.Commit(origin + child.Position);
            }
        }

        private static Block LayoutGroupContent(
            List<LayoutNode> nodes,
            Dictionary<LayoutNode, List<LayoutNode>> parentsOf,
            Dictionary<LayoutNode, HashSet<LayoutNode>> linksOf,
            LayoutSettings settings,
            Dictionary<LayoutNode, int> layerOf,
            Dictionary<LayoutNode, float> rowHeightOf)
        {
            var inGroup = new HashSet<LayoutNode>(nodes);
            var components = Components(nodes, parentsOf, inGroup);

            var blocks = components
                .Select(component => LayoutFamily(component, parentsOf, inGroup, settings, layerOf, rowHeightOf))
                .OrderByDescending(block => block.Weight > 1 ? 1 : 0)
                .ThenByDescending(block => block.Weight)
                .ThenBy(block => block.SortKey, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Blocks linked to nothing else go below the others, out of the way of the links.
            var linked = new List<Block>();
            var isolated = new List<Block>();
            foreach (var block in blocks)
            {
                var own = new HashSet<LayoutNode>(block.Nodes.Select(entry => entry.Node));
                bool hasLinks = own.Any(node => linksOf[node].Any(other => inGroup.Contains(other) && !own.Contains(other)));
                (hasLinks ? linked : isolated).Add(block);
            }

            if (linked.Count == 0)
            {
                Pack(isolated, settings.ComponentGap, 1.6f);
            }
            else
            {
                linked = ByAffinity(linked, linksOf);
                Pack(linked, settings.ComponentGap, 1.6f);

                float bottom = linked.Max(block => block.Position.y + block.Size.y) + settings.ComponentGap;
                float width = linked.Max(block => block.Position.x + block.Size.x);
                Pack(isolated, settings.ComponentGap, 1.6f, bottom, width);
            }

            blocks = linked.Concat(isolated).ToList();

            var container = new Block();
            foreach (var block in blocks)
            {
                container.Children.Add(block);
                container.Size = Vector2.Max(container.Size, block.Position + block.Size);
            }

            return container;
        }

        private static List<List<LayoutNode>> Components(List<LayoutNode> nodes, Dictionary<LayoutNode, List<LayoutNode>> parentsOf, HashSet<LayoutNode> inGroup)
        {
            var root = nodes.ToDictionary(node => node, node => node);

            LayoutNode Find(LayoutNode node)
            {
                while (root[node] != node)
                    node = root[node] = root[root[node]];
                return node;
            }

            foreach (var node in nodes)
            {
                foreach (var parent in parentsOf[node])
                {
                    if (inGroup.Contains(parent))
                        root[Find(node)] = Find(parent);
                }
            }

            return nodes
                .GroupBy(Find)
                .Select(group => group.ToList())
                .ToList();
        }

        /// <summary>An inheritance family as layers: roots on top, each child one layer below its lowest parent.</summary>
        private static Block LayoutFamily(
            List<LayoutNode> family,
            Dictionary<LayoutNode, List<LayoutNode>> parentsOf,
            HashSet<LayoutNode> inGroup,
            LayoutSettings settings,
            Dictionary<LayoutNode, int> layerOf,
            Dictionary<LayoutNode, float> rowHeightOf)
        {
            var members = new HashSet<LayoutNode>(family);
            var familyParents = family.ToDictionary(node => node, node => parentsOf[node].Where(members.Contains).ToList());
            var childrenOf = family.ToDictionary(node => node, _ => new List<LayoutNode>());
            foreach (var node in family)
                foreach (var parent in familyParents[node])
                    childrenOf[parent].Add(node);

            var layers = new Dictionary<LayoutNode, int>();
            var visiting = new HashSet<LayoutNode>();

            int Layer(LayoutNode node)
            {
                if (layers.TryGetValue(node, out int known))
                    return known;
                if (!visiting.Add(node))
                    return 0; // A cycle cannot happen in C# inheritance; stay safe anyway.

                int layer = familyParents[node].Count == 0 ? 0 : familyParents[node].Max(Layer) + 1;
                visiting.Remove(node);
                layers[node] = layer;
                return layer;
            }

            foreach (var node in family)
                Layer(node);

            int layerCount = layers.Values.Max() + 1;
            var rows = Enumerable.Range(0, layerCount).Select(_ => new List<LayoutNode>()).ToList();
            foreach (var node in family)
                rows[layers[node]].Add(node);

            int Descendants(LayoutNode node) => childrenOf[node].Count + childrenOf[node].Sum(Descendants);
            rows[0] = rows[0]
                .OrderByDescending(Descendants)
                .ThenBy(node => node.Type.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // x of each box's centre, then refined so children sit under their parents and parents over their children.
            var centre = new Dictionary<LayoutNode, float>();
            PlaceRow(rows[0], centre, settings.NodeGap, null);

            for (int r = 1; r < layerCount; r++)
            {
                rows[r] = rows[r]
                    .OrderBy(node => familyParents[node].Average(parent => centre[parent]))
                    .ThenBy(node => node.Type.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                PlaceRow(rows[r], centre, settings.NodeGap, node => familyParents[node].Average(parent => centre[parent]));
            }

            for (int r = layerCount - 2; r >= 0; r--)
            {
                PlaceRow(rows[r], centre, settings.NodeGap, node =>
                    childrenOf[node].Count == 0 ? centre[node] : childrenOf[node].Average(child => centre[child]));
            }

            float minX = family.Min(node => centre[node] - node.Size.x / 2f);
            var block = new Block
            {
                Weight = family.Count,
                SortKey = rows[0][0].Type.Name
            };

            float y = 0f;
            for (int r = 0; r < layerCount; r++)
            {
                float rowHeight = rows[r].Max(node => node.Size.y);
                foreach (var node in rows[r])
                {
                    block.Nodes.Add((node, new Vector2(centre[node] - node.Size.x / 2f - minX, y)));
                    layerOf[node] = r;
                }

                foreach (var node in rows[r])
                    rowHeightOf[node] = rowHeight; // Boxes of a row share their top: the row ends at top + this height.

                y += rowHeight + settings.LayerGap;
            }

            float width = family.Max(node => centre[node] + node.Size.x / 2f) - minX;
            block.Size = new Vector2(width, y - settings.LayerGap);
            return block;
        }

        /// <summary>
        /// Puts a row's boxes left to right in their current order, each as close to its wished centre as it can
        /// without touching its left neighbour. Without wishes, the boxes are simply packed.
        /// </summary>
        private static void PlaceRow(List<LayoutNode> row, Dictionary<LayoutNode, float> centre, float gap, Func<LayoutNode, float> wish)
        {
            float right = float.NegativeInfinity;
            var placed = new List<float>();

            foreach (var node in row)
            {
                float half = node.Size.x / 2f;
                float wanted = wish != null ? wish(node) : (float.IsNegativeInfinity(right) ? half : right + gap + half);
                float x = float.IsNegativeInfinity(right) ? wanted : Mathf.Max(wanted, right + gap + half);
                placed.Add(x);
                right = x + half;
            }

            // Packing pushes boxes right; shift the row back so it stays centred on what it wished for.
            if (wish != null && row.Count > 0)
            {
                float wishedMid = row.Average(wish);
                float placedMid = (placed[0] - row[0].Size.x / 2f + placed[placed.Count - 1] + row[row.Count - 1].Size.x / 2f) / 2f;
                float shift = wishedMid - placedMid;
                for (int i = 0; i < placed.Count; i++)
                    placed[i] += shift;
            }

            for (int i = 0; i < row.Count; i++)
                centre[row[i]] = placed[i];
        }

        /// <summary>
        /// The order blocks are packed in: the first one, then always the block with the most links to the blocks
        /// already placed, so a lone type lands next to the family it talks to. Ties keep the incoming order.
        /// </summary>
        private static List<Block> ByAffinity(List<Block> blocks, Dictionary<LayoutNode, HashSet<LayoutNode>> linksOf)
        {
            var remaining = new List<Block>(blocks);
            var ordered = new List<Block>(blocks.Count);
            var placed = new HashSet<LayoutNode>();

            while (remaining.Count > 0)
            {
                int best = 0;
                int bestScore = -1;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int score = 0;
                    foreach (var (node, _) in remaining[i].Nodes)
                        score += linksOf[node].Count(placed.Contains);

                    if (score > bestScore)
                    {
                        best = i;
                        bestScore = score;
                    }
                }

                var next = remaining[best];
                remaining.RemoveAt(best);
                ordered.Add(next);
                foreach (var (node, _) in next.Nodes)
                    placed.Add(node);
            }

            return ordered;
        }

        /// <summary>
        /// Skyline packing in a strip about <paramref name="aspect"/> times the square root of the blocks' area wide:
        /// each block goes where it can sit highest (then leftmost), so small blocks fill the space beside tall ones.
        /// </summary>
        private static void Pack(List<Block> blocks, float gap, float aspect, float top = 0f, float? stripWidth = null)
        {
            if (blocks.Count == 0)
                return;

            float area = blocks.Sum(block => (block.Size.x + gap) * (block.Size.y + gap));
            float maxWidth = Mathf.Max(blocks.Max(block => block.Size.x), stripWidth ?? Mathf.Sqrt(area) * aspect) + gap;

            // The free height over [X, X + Width), left to right, covering the whole strip.
            var skyline = new List<(float X, float Width, float Y)> { (0f, maxWidth, top) };

            foreach (var block in blocks)
            {
                float width = block.Size.x + gap;
                float bestX = 0f;
                float bestY = float.PositiveInfinity;

                foreach (var segment in skyline)
                {
                    float x = segment.X;
                    if (x + width > maxWidth + 0.01f)
                        break;

                    float y = 0f;
                    foreach (var other in skyline)
                    {
                        if (other.X < x + width - 0.01f && other.X + other.Width > x + 0.01f)
                            y = Mathf.Max(y, other.Y);
                    }

                    if (y < bestY - 0.01f)
                    {
                        bestX = x;
                        bestY = y;
                    }
                }

                block.Position = new Vector2(bestX, bestY);
                Raise(skyline, bestX, width, bestY + block.Size.y + gap);
            }
        }

        private static void Raise(List<(float X, float Width, float Y)> skyline, float x, float width, float y)
        {
            float end = x + width;
            var next = new List<(float X, float Width, float Y)>(skyline.Count + 2);

            foreach (var segment in skyline)
            {
                float segmentEnd = segment.X + segment.Width;
                if (segmentEnd <= x || segment.X >= end)
                {
                    next.Add(segment);
                    continue;
                }

                if (segment.X < x)
                    next.Add((segment.X, x - segment.X, segment.Y));
                if (segmentEnd > end)
                    next.Add((end, segmentEnd - end, segment.Y));
            }

            next.Add((x, width, y));
            next.Sort((a, b) => a.X.CompareTo(b.X));

            skyline.Clear();
            foreach (var segment in next)
            {
                if (skyline.Count > 0 && Mathf.Approximately(skyline[skyline.Count - 1].Y, segment.Y))
                {
                    var last = skyline[skyline.Count - 1];
                    skyline[skyline.Count - 1] = (last.X, last.Width + segment.Width, last.Y);
                }
                else
                {
                    skyline.Add(segment);
                }
            }
        }

        // ---------- Edges ----------

        private static void BuildEdges(
            DiagramLayout layout,
            DiagramModel model,
            Dictionary<DiagramTypeModel, LayoutNode> nodeOf,
            Dictionary<LayoutNode, List<LayoutNode>> parentsOf,
            Dictionary<LayoutNode, int> layerOf,
            Dictionary<LayoutNode, float> rowHeightOf,
            LayoutSettings settings)
        {
            var pairs = new HashSet<(LayoutNode, LayoutNode)>();
            foreach (var relation in model.Relations)
            {
                if (relation.Target != null && nodeOf.TryGetValue(relation.Source, out var a) && nodeOf.TryGetValue(relation.Target, out var b))
                    pairs.Add((a, b));
            }

            foreach (var relation in model.Relations)
            {
                if (relation.Target == null || relation.Target == relation.Source)
                    continue;
                if (!nodeOf.TryGetValue(relation.Source, out var from) || !nodeOf.TryGetValue(relation.Target, out var to))
                    continue;

                var edge = new LayoutEdge { Relation = relation, From = from, To = to };
                bool isParent = relation.Kind == DiagramRelationKind.Inheritance || relation.Kind == DiagramRelationKind.Realization;

                if (isParent && SameFamily(from, to, parentsOf) && layerOf[to] < layerOf[from] && to.Rect.yMax < from.Rect.yMin)
                {
                    // Tree edge: up from the child, across under the parent's row, up into the parent.
                    // Halfway between the parent's row and the next one, below every box of the parent's row.
                    float busY = to.Rect.yMin + rowHeightOf[to] + settings.LayerGap / 2f;

                    edge.IsTreeEdge = true;
                    edge.Points.Add(new Vector2(from.Rect.center.x, from.Rect.yMin));
                    edge.Points.Add(new Vector2(from.Rect.center.x, busY));
                    edge.Points.Add(new Vector2(to.Rect.center.x, busY));
                    edge.Points.Add(new Vector2(to.Rect.center.x, to.Rect.yMax));
                    edge.LabelPosition = new Vector2(from.Rect.center.x, busY);
                }
                else
                {
                    var start = from.Rect.center;
                    var end = to.Rect.center;

                    // Two types linked both ways: move both lines apart so they don't sit on each other.
                    if (pairs.Contains((to, from)))
                    {
                        var normal = Perpendicular(end - start) * 6f;
                        start += normal;
                        end += normal;
                    }

                    var p0 = Clip(from.Rect, start, end);
                    var p1 = Clip(to.Rect, end, start);
                    edge.Points.Add(p0);
                    edge.Points.Add(p1);
                    edge.LabelPosition = (p0 + p1) / 2f;
                }

                layout.Edges.Add(edge);
            }

            PlaceLabels(layout);
        }

        /// <summary>The text written on a link: up to three labels, then an ellipsis.</summary>
        public static string LabelText(DiagramRelationModel relation)
        {
            if (relation.Labels.Count == 0)
                return string.Empty;

            return string.Join(", ", relation.Labels.Take(3)) + (relation.Labels.Count > 3 ? ", …" : string.Empty);
        }

        // Label metrics, a little generous so both the preview (9 px) and the SVG (10 px monospace) fit.
        private const float LabelCharWidth = 6f;
        private const float LabelHeight = 14f;
        private static readonly float[] LabelSpots = { 0.5f, 0.4f, 0.6f, 0.3f, 0.7f, 0.22f, 0.78f };

        /// <summary>
        /// Slides each label along its line to the first spot that covers neither a box nor another label;
        /// the middle when every spot is taken. A label sits just above its position, centred on it.
        /// </summary>
        private static void PlaceLabels(DiagramLayout layout)
        {
            var taken = new List<Rect>();

            foreach (var edge in layout.Edges)
            {
                if (edge.IsTreeEdge || edge.Points.Count != 2 || edge.Relation.Labels.Count == 0)
                    continue;

                float width = LabelText(edge.Relation).Length * LabelCharWidth + 6f;
                var p0 = edge.Points[0];
                var p1 = edge.Points[1];

                Rect RectAt(Vector2 point) => new(point.x - width / 2f, point.y - LabelHeight, width, LabelHeight);

                // The first free spot; else the least covered, where hiding another label costs more than a box edge.
                var chosen = Vector2.Lerp(p0, p1, 0.5f);
                float leastCover = float.PositiveInfinity;
                foreach (float spot in LabelSpots)
                {
                    var point = Vector2.Lerp(p0, p1, spot);
                    var rect = RectAt(point);
                    float cover = layout.Nodes.Sum(node => OverlapArea(node.Rect, rect)) + 4f * taken.Sum(other => OverlapArea(other, rect));

                    if (cover < leastCover - 0.01f)
                    {
                        chosen = point;
                        leastCover = cover;
                    }

                    if (cover <= 0f)
                        break;
                }

                edge.LabelPosition = chosen;
                taken.Add(RectAt(chosen));
            }
        }

        private static float OverlapArea(Rect a, Rect b)
        {
            float width = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            float height = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return width > 0f && height > 0f ? width * height : 0f;
        }

        private static bool SameFamily(LayoutNode a, LayoutNode b, Dictionary<LayoutNode, List<LayoutNode>> parentsOf)
        {
            return a.Group == b.Group && parentsOf[a].Contains(b);
        }

        private static Vector2 Perpendicular(Vector2 direction)
        {
            if (direction.sqrMagnitude < 0.0001f)
                return Vector2.zero;
            var unit = direction.normalized;
            return new Vector2(-unit.y, unit.x);
        }

        /// <summary>Where the segment from <paramref name="inside"/> towards <paramref name="toward"/> leaves the rectangle.</summary>
        internal static Vector2 Clip(Rect rect, Vector2 inside, Vector2 toward)
        {
            var direction = toward - inside;
            if (direction.sqrMagnitude < 0.0001f)
                return inside;

            float halfWidth = rect.width / 2f;
            float halfHeight = rect.height / 2f;
            var centre = rect.center;
            var offset = inside - centre;

            float tx = Mathf.Abs(direction.x) < 0.0001f ? float.PositiveInfinity : ((direction.x > 0 ? halfWidth : -halfWidth) - offset.x) / direction.x;
            float ty = Mathf.Abs(direction.y) < 0.0001f ? float.PositiveInfinity : ((direction.y > 0 ? halfHeight : -halfHeight) - offset.y) / direction.y;
            float t = Mathf.Clamp01(Mathf.Min(tx, ty));
            return inside + direction * t;
        }

        private static Rect ComputeBounds(DiagramLayout layout, float margin)
        {
            float xMin = float.PositiveInfinity, yMin = float.PositiveInfinity, xMax = float.NegativeInfinity, yMax = float.NegativeInfinity;

            void Include(Rect rect)
            {
                xMin = Mathf.Min(xMin, rect.xMin);
                yMin = Mathf.Min(yMin, rect.yMin);
                xMax = Mathf.Max(xMax, rect.xMax);
                yMax = Mathf.Max(yMax, rect.yMax);
            }

            foreach (var node in layout.Nodes)
                Include(node.Rect);
            foreach (var group in layout.Groups.Where(g => g.ShowFrame))
                Include(group.Rect);

            if (float.IsInfinity(xMin))
                return Rect.zero;

            return Rect.MinMaxRect(xMin - margin, yMin - margin, xMax + margin, yMax + margin);
        }
    }
}
