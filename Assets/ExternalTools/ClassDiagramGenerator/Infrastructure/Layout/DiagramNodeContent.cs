using System.Collections.Generic;
using System.Linq;
using ClassDiagramGenerator.Domain.Models;

namespace ClassDiagramGenerator.Infrastructure.Layout
{
    public sealed class NodeLine
    {
        public string Text;

        /// <summary>UML underlines static members.</summary>
        public bool IsStatic;

        /// <summary>UML writes abstract members in italics.</summary>
        public bool IsAbstract;

        /// <summary>"… 12 more": not a member.</summary>
        public bool IsMore;
    }

    /// <summary>
    /// What a type's box shows, line by line. The preview and the SVG export both draw from this,
    /// so the two always agree on what is in a box.
    /// </summary>
    public sealed class DiagramNodeContent
    {
        public const int MaxLinesPerSection = 24;

        /// <summary>"«interface»", "«enum»"... null for a plain class.</summary>
        public string Stereotype;

        /// <summary>"Repository&lt;T&gt;", "Shop.Receipt".</summary>
        public string Title;

        public bool TitleItalic;

        /// <summary>Parents outside the diagram, which get no arrow: ": MonoBehaviour, ISerializationCallbackReceiver".</summary>
        public string Parents;

        public List<List<NodeLine>> Sections = new();

        public static DiagramNodeContent Build(DiagramTypeModel type, DiagramModel model, bool showMembers)
        {
            var content = new DiagramNodeContent
            {
                Stereotype = StereotypeOf(type),
                Title = (string.IsNullOrEmpty(type.OuterName) ? string.Empty : type.OuterName + ".") + type.DisplayName,
                TitleItalic = type.IsAbstract && type.EffectiveKind == DiagramTypeKind.Class
            };

            var externalParents = model.Relations
                .Where(r => r.Source == type && r.Target == null
                    && (r.Kind == DiagramRelationKind.Inheritance || r.Kind == DiagramRelationKind.Realization))
                .Select(r => r.TargetName)
                .ToList();

            if (externalParents.Count > 0)
                content.Parents = ": " + string.Join(", ", externalParents);

            if (!showMembers)
                return content;

            if (type.EffectiveKind == DiagramTypeKind.Enum)
            {
                content.AddSection(type.EnumValues.Select(value => new NodeLine { Text = value }));
                return content;
            }

            var attributes = new List<NodeLine>();
            attributes.AddRange(type.Fields.Select(f => new NodeLine { Text = $"{f.Visibility} {f.Name} : {f.Type}", IsStatic = f.IsStatic }));
            attributes.AddRange(type.Events.Select(e => new NodeLine { Text = $"{e.Visibility} event {e.Name} : {e.Type}", IsStatic = e.IsStatic }));
            attributes.AddRange(type.Properties.Select(p => new NodeLine { Text = $"{p.Visibility} {p.Name} : {p.Type}", IsStatic = p.IsStatic }));
            content.AddSection(attributes);

            content.AddSection(type.Methods.Select(m => new NodeLine
            {
                Text = MethodText(m),
                IsStatic = m.IsStatic,
                IsAbstract = m.IsAbstract
            }));

            return content;
        }

        public IEnumerable<NodeLine> AllLines => Sections.SelectMany(section => section);

        private void AddSection(IEnumerable<NodeLine> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0)
            {
                Sections.Add(list);
                return;
            }

            if (list.Count > MaxLinesPerSection)
            {
                int hidden = list.Count - (MaxLinesPerSection - 1);
                list = list.Take(MaxLinesPerSection - 1).ToList();
                list.Add(new NodeLine { Text = $"… {hidden} more", IsMore = true });
            }

            Sections.Add(list);
        }

        private static string MethodText(DiagramMethodModel method)
        {
            string parameters = string.Join(", ", method.Parameters.Select(p => $"{p.Name} : {p.Type}"));
            string result = string.IsNullOrEmpty(method.ReturnType) || method.ReturnType == "void" ? string.Empty : $" : {method.ReturnType}";
            return $"{method.Visibility} {method.Name}({parameters}){result}";
        }

        private static string StereotypeOf(DiagramTypeModel type)
        {
            switch (type.EffectiveKind)
            {
                case DiagramTypeKind.Interface: return "«interface»";
                case DiagramTypeKind.Enum: return "«enum»";
                case DiagramTypeKind.Struct: return "«struct»";
                case DiagramTypeKind.Record: return "«record»";
            }

            if (type.IsStatic)
                return "«static»";

            return type.IsAbstract ? "«abstract»" : null;
        }
    }
}
