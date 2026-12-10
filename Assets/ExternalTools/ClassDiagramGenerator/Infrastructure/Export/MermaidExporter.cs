using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ClassDiagramGenerator.Domain.Models;

namespace ClassDiagramGenerator.Infrastructure.Export
{
    /// <summary>
    /// Mermaid class diagram: GitHub, GitLab, GitBook, Notion and Obsidian render it as is.
    /// Written to a .md file it comes wrapped in a ```mermaid block; to a .mmd file, as raw Mermaid.
    /// </summary>
    public sealed class MermaidExporter
    {
        private const int MaxLabels = 5;
        private static readonly Regex NonIdentifier = new(@"[^A-Za-z0-9_]", RegexOptions.Compiled);

        public string Export(DiagramModel model, bool markdownBlock)
        {
            var ids = BuildIds(model.Types);
            var sb = new StringBuilder();

            if (markdownBlock)
                sb.AppendLine("```mermaid");

            sb.AppendLine("classDiagram");

            var namespaces = model.Types
                .Select(type => type.Namespace ?? string.Empty)
                .Distinct()
                .ToList();

            // Namespace blocks only help when there is more than one namespace to tell apart.
            bool useNamespaces = namespaces.Count(name => name.Length > 0) > 1;

            foreach (var group in model.Types.GroupBy(type => type.Namespace ?? string.Empty).OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                bool block = useNamespaces && group.Key.Length > 0;
                string indent = block ? "        " : "    ";

                if (block)
                    sb.AppendLine($"    namespace {NonIdentifier.Replace(group.Key, "_")} {{");

                foreach (var type in group)
                    AppendType(sb, type, ids[type], indent);

                if (block)
                    sb.AppendLine("    }");
            }

            foreach (var relation in model.Relations)
                sb.AppendLine("    " + RelationLine(relation, ids));

            if (markdownBlock)
                sb.AppendLine("```");

            return sb.ToString();
        }

        /// <summary>Mermaid ids are bare identifiers: the type name, or Namespace_Name when two types share a name.</summary>
        private static Dictionary<DiagramTypeModel, string> BuildIds(IReadOnlyList<DiagramTypeModel> types)
        {
            var duplicates = new HashSet<string>(types
                .GroupBy(type => type.Name)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key));

            var ids = new Dictionary<DiagramTypeModel, string>();
            foreach (var type in types)
            {
                string raw = duplicates.Contains(type.Name) ? $"{type.Namespace}_{type.OuterName}_{type.Name}" : type.Name;
                ids[type] = NonIdentifier.Replace(raw, "_").Replace("__", "_").Trim('_');
            }

            return ids;
        }

        private static void AppendType(StringBuilder sb, DiagramTypeModel type, string id, string indent)
        {
            string generics = type.GenericParameters.Count > 0 ? $"~{string.Join(", ", type.GenericParameters)}~" : string.Empty;
            sb.AppendLine($"{indent}class {id}{generics} {{");

            string memberIndent = indent + "    ";
            string annotation = Annotation(type);
            if (annotation != null)
                sb.AppendLine($"{memberIndent}<<{annotation}>>");

            foreach (string value in type.EnumValues)
                sb.AppendLine($"{memberIndent}{value}");

            foreach (var field in type.Fields)
                sb.AppendLine($"{memberIndent}{field.Visibility}{Generic(field.Type)} {field.Name}{(field.IsStatic ? "$" : string.Empty)}");

            foreach (var evt in type.Events)
                sb.AppendLine($"{memberIndent}{evt.Visibility}event {Generic(evt.Type)} {evt.Name}{(evt.IsStatic ? "$" : string.Empty)}");

            foreach (var property in type.Properties)
                sb.AppendLine($"{memberIndent}{property.Visibility}{Generic(property.Type)} {property.Name}{(property.IsStatic ? "$" : string.Empty)}");

            foreach (var method in type.Methods)
            {
                string parameters = string.Join(", ", method.Parameters.Select(p => $"{Generic(p.Type)} {p.Name}"));
                string returnType = method.ReturnType == "void" || string.IsNullOrEmpty(method.ReturnType) ? string.Empty : " " + Generic(method.ReturnType);
                string classifier = method.IsAbstract ? "*" : method.IsStatic ? "$" : string.Empty;
                sb.AppendLine($"{memberIndent}{method.Visibility}{Generic(method.Name)}({parameters}){classifier}{returnType}");
            }

            sb.AppendLine($"{indent}}}");
        }

        private static string Annotation(DiagramTypeModel type)
        {
            switch (type.EffectiveKind)
            {
                case DiagramTypeKind.Interface: return "interface";
                case DiagramTypeKind.Enum: return "enumeration";
                case DiagramTypeKind.Struct: return "struct";
                case DiagramTypeKind.Record: return "record";
            }

            if (type.IsStatic)
                return "static";

            return type.IsAbstract ? "abstract" : null;
        }

        private static string RelationLine(DiagramRelationModel relation, Dictionary<DiagramTypeModel, string> ids)
        {
            string source = ids[relation.Source];
            string target = relation.Target != null ? ids[relation.Target] : ExternalId(relation.TargetName);

            switch (relation.Kind)
            {
                case DiagramRelationKind.Inheritance:
                    return $"{target} <|-- {source}";
                case DiagramRelationKind.Realization:
                    return $"{target} <|.. {source}";
                case DiagramRelationKind.Association:
                    return $"{source} --> {(relation.IsMany ? "\"*\" " : string.Empty)}{target}{Label(relation)}";
                default:
                    return $"{source} ..> {target}{Label(relation)}";
            }
        }

        private static string ExternalId(string name)
        {
            string stripped = name ?? string.Empty;
            int generic = stripped.IndexOf('<');
            if (generic >= 0)
                stripped = stripped.Substring(0, generic);

            return NonIdentifier.Replace(stripped, "_");
        }

        private static string Label(DiagramRelationModel relation)
        {
            if (relation.Labels.Count == 0)
                return string.Empty;

            string members = string.Join(", ", relation.Labels.Take(MaxLabels).Select(Generic));
            if (relation.Labels.Count > MaxLabels)
                members += "...";

            return $" : {members}";
        }

        /// <summary>Mermaid writes generics with tildes: List&lt;Enemy&gt; becomes List~Enemy~.</summary>
        private static string Generic(string text)
        {
            return (text ?? string.Empty).Replace('<', '~').Replace('>', '~');
        }
    }
}
