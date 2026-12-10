using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ClassDiagramGenerator.Application.Abstractions;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Analysis;

namespace ClassDiagramGenerator.Infrastructure.Export
{
    /// <summary>
    /// PlantUML text, the pivot format: any PlantUML viewer renders it, and the Skeleton tab imports it back.
    /// One namespace block per C# namespace; outside the blocks, diagram types are referenced by qualified name.
    /// </summary>
    public sealed class PlantUmlExporter : IPlantUmlExporter
    {
        private const int MaxLabels = 5;

        /// <summary>Types known by their written names only: links are matched by name.</summary>
        public string Export(IReadOnlyList<DiagramTypeModel> types, bool includeAssociations)
        {
            var builder = new RelationBuilder();
            builder.AddFromNames(types, types, new RelationOptions
            {
                IncludeAssociations = includeAssociations,
                IncludeDependencies = includeAssociations
            });

            return Export(new DiagramModel { Types = types.ToList(), Relations = builder.Build(types) });
        }

        public string Export(DiagramModel model)
        {
            var sb = new StringBuilder();
            sb.AppendLine("@startuml");

            var groups = model.Types
                .GroupBy(type => type.Namespace ?? string.Empty)
                .OrderBy(group => group.Key, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                bool hasNamespace = group.Key.Length > 0;
                string indent = hasNamespace ? "    " : string.Empty;

                if (hasNamespace)
                    sb.AppendLine($"namespace {group.Key} {{");

                foreach (var type in group)
                    AppendType(sb, type, indent);

                if (hasNamespace)
                    sb.AppendLine("}");
            }

            foreach (var relation in model.Relations)
                sb.AppendLine(RelationLine(relation));

            sb.AppendLine("@enduml");
            return sb.ToString();
        }

        internal static string Id(DiagramTypeModel type)
        {
            return string.IsNullOrEmpty(type.Namespace) ? type.Name : $"{type.Namespace}.{type.Name}";
        }

        private static string RelationLine(DiagramRelationModel relation)
        {
            string source = Id(relation.Source);
            string target = relation.Target != null ? Id(relation.Target) : StripGenerics(relation.TargetName);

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

        private static string Label(DiagramRelationModel relation)
        {
            if (relation.Labels.Count == 0)
                return string.Empty;

            string members = string.Join(", ", relation.Labels.Take(MaxLabels)); // Capped to keep arrows readable.
            if (relation.Labels.Count > MaxLabels)
                members += "...";

            return $" : {members}";
        }

        private static void AppendType(StringBuilder sb, DiagramTypeModel type, string indent)
        {
            string memberIndent = indent + "    ";
            sb.AppendLine($"{indent}{Header(type)} {{");

            if (type.EffectiveKind == DiagramTypeKind.Enum)
            {
                foreach (string value in type.EnumValues)
                    sb.AppendLine($"{memberIndent}{value}");
            }

            foreach (var field in type.Fields)
                sb.AppendLine($"{memberIndent}{field.Visibility} {Static(field.IsStatic)}{field.Name} : {field.Type}");

            foreach (var evt in type.Events)
                sb.AppendLine($"{memberIndent}{evt.Visibility} {Static(evt.IsStatic)}<<event>> {evt.Name} : {evt.Type}");

            foreach (var property in type.Properties)
                sb.AppendLine($"{memberIndent}{property.Visibility} {Static(property.IsStatic)}{property.Name} : {property.Type} {{ get; set; }}");

            foreach (var method in type.Methods)
            {
                string parameterList = string.Join(", ", method.Parameters.Select(p => $"{p.Name} : {p.Type}"));
                string modifiers = Static(method.IsStatic) + (method.IsAbstract ? "{abstract} " : string.Empty);
                sb.AppendLine($"{memberIndent}{method.Visibility} {modifiers}{method.Name}({parameterList}) : {method.ReturnType}");
            }

            sb.AppendLine($"{indent}}}");

            if (!string.IsNullOrWhiteSpace(type.Summary))
                sb.AppendLine($"{indent}' {type.Name}: {type.Summary}");
        }

        private static string Header(DiagramTypeModel type)
        {
            string name = type.Name + (type.GenericParameters.Count > 0 ? $"<{string.Join(", ", type.GenericParameters)}>" : string.Empty);

            switch (type.EffectiveKind)
            {
                case DiagramTypeKind.Interface:
                    return $"interface {name}";
                case DiagramTypeKind.Enum:
                    return $"enum {name}";
                case DiagramTypeKind.Struct:
                    return $"struct {name}";
                case DiagramTypeKind.Record:
                    return $"class {name} <<record>>";
            }

            if (type.IsStatic)
                return $"class {name} <<static>>";

            return type.IsAbstract ? $"abstract class {name}" : $"class {name}";
        }

        private static string Static(bool isStatic)
        {
            return isStatic ? "{static} " : string.Empty;
        }

        private static string StripGenerics(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
                return typeName;

            int index = typeName.IndexOf('<');
            return index >= 0 ? typeName.Substring(0, index) : typeName;
        }
    }
}
