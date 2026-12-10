using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Layout;
using UnityEngine;

namespace ClassDiagramGenerator.Infrastructure.Export
{
    /// <summary>
    /// A standalone SVG picture of the diagram, laid out like the preview, in the JulesTools colours
    /// (ink and paper). Opens in any browser, drops into docs and slides, scales without blur.
    /// </summary>
    public sealed class SvgExporter
    {
        // Ink and paper from the JulesTools charte graphique v1.0.
        private const string Ink = "#121212";
        private const string Paper = "#F2EFE6";
        private const string Card = "#FBFAF6";
        private const string Secondary = "#4D4D4D";

        private const string SansFamily = "Archivo, 'Helvetica Neue', Arial, sans-serif";
        private const string MonoFamily = "'JetBrains Mono', Consolas, Menlo, monospace";

        // Box metrics. Members use a monospace font, so their width is known without measuring text.
        private const float MemberSize = 11f;
        private const float MemberAdvance = 0.6f * MemberSize;
        private const float MemberLine = 15f;
        private const float TitleSize = 13f;
        private const float TitleAdvance = 0.62f * TitleSize;
        private const float SmallSize = 10f;
        private const float SmallAdvance = 0.6f * SmallSize;
        private const float PadX = 10f;
        private const float PadY = 6f;
        private const float HeaderPad = 7f;
        private const float TitleLine = 17f;
        private const float SmallLine = 13f;
        private const float EmptySection = 8f;
        private const float MinWidth = 120f;

        // Same threshold as the preview, which shows every label up to this many links.
        private const int MaxLabelledLinks = 40;

        public string Export(DiagramModel model, bool showMembers = true)
        {
            var contents = model.Types.ToDictionary(type => type, type => DiagramNodeContent.Build(type, model, showMembers));
            var layout = DiagramLayoutEngine.Run(model, type => Measure(contents[type]));
            return Write(layout, contents);
        }

        public static Vector2 Measure(DiagramNodeContent content)
        {
            float width = content.Title.Length * TitleAdvance;
            if (content.Stereotype != null)
                width = Mathf.Max(width, content.Stereotype.Length * SmallAdvance);
            if (content.Parents != null)
                width = Mathf.Max(width, content.Parents.Length * SmallAdvance);
            foreach (var line in content.AllLines)
                width = Mathf.Max(width, line.Text.Length * MemberAdvance);

            float height = HeaderHeight(content);
            foreach (var section in content.Sections)
                height += section.Count == 0 ? EmptySection : section.Count * MemberLine + PadY * 2f;

            return new Vector2(Mathf.Ceil(Mathf.Max(MinWidth, width + PadX * 2f)), Mathf.Ceil(height));
        }

        private static float HeaderHeight(DiagramNodeContent content)
        {
            return HeaderPad * 2f + TitleLine
                + (content.Stereotype != null ? SmallLine : 0f)
                + (content.Parents != null ? SmallLine : 0f);
        }

        private static string Write(DiagramLayout layout, Dictionary<DiagramTypeModel, DiagramNodeContent> contents)
        {
            var bounds = layout.Bounds;
            var sb = new StringBuilder();
            sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
            sb.AppendLine($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(bounds.width)}\" height=\"{F(bounds.height)}\" viewBox=\"{F(bounds.x)} {F(bounds.y)} {F(bounds.width)} {F(bounds.height)}\">");
            sb.AppendLine("<style>");
            sb.AppendLine($".title{{font-family:{SansFamily};font-weight:700;font-size:{F(TitleSize)}px;fill:{Paper}}}");
            sb.AppendLine($".small{{font-family:{SansFamily};font-size:{F(SmallSize)}px;fill:{Paper};fill-opacity:0.72}}");
            sb.AppendLine($".member{{font-family:{MonoFamily};font-size:{F(MemberSize)}px;fill:{Ink}}}");
            sb.AppendLine($".more{{fill:{Secondary};font-style:italic}}");
            sb.AppendLine(".static{text-decoration:underline}");
            sb.AppendLine(".abstract{font-style:italic}");
            sb.AppendLine($".group{{font-family:{SansFamily};font-weight:700;font-size:11px;letter-spacing:0.08em;fill:{Ink};fill-opacity:0.6}}");
            sb.AppendLine($".label{{font-family:{MonoFamily};font-size:{F(SmallSize)}px;fill:{Secondary};paint-order:stroke;stroke:{Paper};stroke-width:3px;stroke-linejoin:round}}");
            sb.AppendLine("</style>");
            sb.AppendLine($"<rect x=\"{F(bounds.x)}\" y=\"{F(bounds.y)}\" width=\"{F(bounds.width)}\" height=\"{F(bounds.height)}\" fill=\"{Paper}\"/>");

            foreach (var group in layout.Groups.Where(g => g.ShowFrame))
            {
                var r = group.Rect;
                sb.AppendLine($"<rect x=\"{F(r.x)}\" y=\"{F(r.y)}\" width=\"{F(r.width)}\" height=\"{F(r.height)}\" fill=\"none\" stroke=\"{Ink}\" stroke-opacity=\"0.22\" stroke-dasharray=\"4 3\"/>");
                string name = group.Name.Length > 0 ? group.Name.ToUpperInvariant() : "GLOBAL NAMESPACE";
                sb.AppendLine($"<text class=\"group\" x=\"{F(r.x + 10f)}\" y=\"{F(r.y + 16f)}\">{Escape(name)}</text>");
            }

            foreach (var edge in layout.Edges)
                WriteEdge(sb, edge);

            foreach (var node in layout.Nodes)
                WriteNode(sb, node, contents[node.Type]);

            // Past a few dozen, call labels only clutter a still picture: keep the field names, which stay few.
            int labelled = layout.Edges.Count(edge => edge.Relation.Labels.Count > 0
                && edge.Relation.Kind != DiagramRelationKind.Inheritance
                && edge.Relation.Kind != DiagramRelationKind.Realization);
            bool dependencyLabels = labelled <= MaxLabelledLinks;

            foreach (var edge in layout.Edges)
                WriteEdgeLabels(sb, edge, dependencyLabels);

            sb.AppendLine("</svg>");
            return sb.ToString();
        }

        private static void WriteNode(StringBuilder sb, LayoutNode node, DiagramNodeContent content)
        {
            var r = node.Rect;
            float headerHeight = HeaderHeight(content);
            float centreX = r.center.x;

            sb.AppendLine("<g>");
            sb.AppendLine($"<rect x=\"{F(r.x)}\" y=\"{F(r.y)}\" width=\"{F(r.width)}\" height=\"{F(r.height)}\" fill=\"{Card}\" stroke=\"{Ink}\" stroke-width=\"1.2\"/>");
            sb.AppendLine($"<rect x=\"{F(r.x)}\" y=\"{F(r.y)}\" width=\"{F(r.width)}\" height=\"{F(headerHeight)}\" fill=\"{Ink}\"/>");

            float y = r.y + HeaderPad;
            if (content.Stereotype != null)
            {
                sb.AppendLine($"<text class=\"small\" x=\"{F(centreX)}\" y=\"{F(y + 10f)}\" text-anchor=\"middle\">{Escape(content.Stereotype)}</text>");
                y += SmallLine;
            }

            string italic = content.TitleItalic ? " abstract" : string.Empty;
            sb.AppendLine($"<text class=\"title{italic}\" x=\"{F(centreX)}\" y=\"{F(y + 13f)}\" text-anchor=\"middle\">{Escape(content.Title)}</text>");
            y += TitleLine;

            if (content.Parents != null)
            {
                sb.AppendLine($"<text class=\"small\" x=\"{F(centreX)}\" y=\"{F(y + 10f)}\" text-anchor=\"middle\">{Escape(content.Parents)}</text>");
                y += SmallLine;
            }

            y = r.y + headerHeight;
            for (int s = 0; s < content.Sections.Count; s++)
            {
                var section = content.Sections[s];
                if (s > 0)
                    sb.AppendLine($"<line x1=\"{F(r.x)}\" y1=\"{F(y)}\" x2=\"{F(r.xMax)}\" y2=\"{F(y)}\" stroke=\"{Ink}\" stroke-opacity=\"0.3\"/>");

                if (section.Count == 0)
                {
                    y += EmptySection;
                    continue;
                }

                y += PadY;
                foreach (var line in section)
                {
                    string classes = "member"
                        + (line.IsStatic ? " static" : string.Empty)
                        + (line.IsAbstract ? " abstract" : string.Empty)
                        + (line.IsMore ? " more" : string.Empty);
                    sb.AppendLine($"<text class=\"{classes}\" x=\"{F(r.x + PadX)}\" y=\"{F(y + 11f)}\">{Escape(line.Text)}</text>");
                    y += MemberLine;
                }

                y += PadY;
            }

            sb.AppendLine("</g>");
        }

        private static void WriteEdge(StringBuilder sb, LayoutEdge edge)
        {
            if (edge.Points.Count < 2)
                return;

            var kind = edge.Relation.Kind;
            bool dashed = kind == DiagramRelationKind.Realization || kind == DiagramRelationKind.Dependency;
            string dash = dashed ? " stroke-dasharray=\"5 4\"" : string.Empty;
            string opacity = kind == DiagramRelationKind.Dependency ? " stroke-opacity=\"0.6\"" : string.Empty;

            string points = string.Join(" ", edge.Points.Select(p => $"{F(p.x)},{F(p.y)}"));
            sb.AppendLine($"<polyline points=\"{points}\" fill=\"none\" stroke=\"{Ink}\" stroke-width=\"1.2\"{dash}{opacity}/>");

            var tip = edge.Points[edge.Points.Count - 1];
            var before = edge.Points[edge.Points.Count - 2];
            var direction = (tip - before).normalized;
            var normal = new Vector2(-direction.y, direction.x);

            if (kind == DiagramRelationKind.Inheritance || kind == DiagramRelationKind.Realization)
            {
                var a = tip - direction * 12f + normal * 6f;
                var b = tip - direction * 12f - normal * 6f;
                sb.AppendLine($"<polygon points=\"{F(tip.x)},{F(tip.y)} {F(a.x)},{F(a.y)} {F(b.x)},{F(b.y)}\" fill=\"{Paper}\" stroke=\"{Ink}\" stroke-width=\"1.2\"/>");
            }
            else
            {
                var a = tip - direction * 9f + normal * 5f;
                var b = tip - direction * 9f - normal * 5f;
                sb.AppendLine($"<polyline points=\"{F(a.x)},{F(a.y)} {F(tip.x)},{F(tip.y)} {F(b.x)},{F(b.y)}\" fill=\"none\" stroke=\"{Ink}\" stroke-width=\"1.2\"{opacity}/>");
            }
        }

        private static void WriteEdgeLabels(StringBuilder sb, LayoutEdge edge, bool dependencyLabels)
        {
            var relation = edge.Relation;
            if (edge.Points.Count < 2 || relation.Kind == DiagramRelationKind.Inheritance || relation.Kind == DiagramRelationKind.Realization)
                return;

            if (relation.Labels.Count > 0 && (dependencyLabels || relation.Kind == DiagramRelationKind.Association))
            {
                string text = DiagramLayoutEngine.LabelText(relation);
                var p = edge.LabelPosition;
                sb.AppendLine($"<text class=\"label\" x=\"{F(p.x)}\" y=\"{F(p.y - 4f)}\" text-anchor=\"middle\">{Escape(text)}</text>");
            }

            if (relation.IsMany)
            {
                var tip = edge.Points[edge.Points.Count - 1];
                var before = edge.Points[edge.Points.Count - 2];
                var direction = (tip - before).normalized;
                var normal = new Vector2(-direction.y, direction.x);
                var p = tip - direction * 16f + normal * 9f;
                sb.AppendLine($"<text class=\"label\" x=\"{F(p.x)}\" y=\"{F(p.y + 4f)}\" text-anchor=\"middle\">*</text>");
            }
        }

        private static string F(float value)
        {
            return Math.Round(value, 1).ToString(CultureInfo.InvariantCulture);
        }

        private static string Escape(string text)
        {
            return (text ?? string.Empty)
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;");
        }
    }
}
