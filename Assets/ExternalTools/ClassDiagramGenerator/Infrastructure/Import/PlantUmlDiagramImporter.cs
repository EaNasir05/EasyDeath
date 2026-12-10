using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ClassDiagramGenerator.Application.Abstractions;
using ClassDiagramGenerator.Domain.Models;

namespace ClassDiagramGenerator.Infrastructure.Import
{
    public sealed class PlantUmlDiagramImporter : IClassDiagramImporter
    {
        // "class Player {", "abstract class Unit {", "enum Faction {", "class Repository<T> {", "class Squad <<static>> {"
        private static readonly Regex TypeStartRegex = new(
            @"^(?<abstract>abstract\s+)?(?<kind>class|interface|enum|struct)\s+(?<name>[A-Za-z_]\w*)(?<generics>\s*<[^>]*>)?(?:\s+<<(?<stereotype>\w+)>>)?\s*\{$",
            RegexOptions.Compiled);

        // Optional UML modifiers after the visibility: "+ {static} Count : int", "+ {abstract} Attack() : void".
        private const string Modifiers = @"(?<modifiers>(?:\{(?:static|abstract)\}\s*)*)";

        private static readonly Regex PropertyRegex = new(
            @"^(?<visibility>[+\-#~])\s+" + Modifiers + @"(?<name>[A-Za-z_]\w*)\s*:\s*(?<type>.+?)\s*\{\s*get;\s*set;\s*\}$",
            RegexOptions.Compiled);

        private static readonly Regex EventRegex = new(
            @"^(?<visibility>[+\-#~])\s+" + Modifiers + @"<<event>>\s+(?<name>[A-Za-z_]\w*)\s*:\s*(?<type>.+)$",
            RegexOptions.Compiled);

        private static readonly Regex MethodRegex = new(
            @"^(?<visibility>[+\-#~])\s+" + Modifiers + @"(?<name>[A-Za-z_]\w*(?:<[^>()]*>)?)\((?<params>.*)\)\s*:\s*(?<returnType>.+)$",
            RegexOptions.Compiled);

        private static readonly Regex FieldRegex = new(
            @"^(?<visibility>[+\-#~])\s+" + Modifiers + @"(?<name>[A-Za-z_]\w*)\s*:\s*(?<type>.+)$",
            RegexOptions.Compiled);

        // "Red", "Red = 2", "Red,"
        private static readonly Regex EnumValueRegex = new(
            @"^(?<name>[A-Za-z_]\w*)\s*(?:=\s*[^,]+)?,?$",
            RegexOptions.Compiled);

        // "namespace Game.Core {" or "package Game.Core {"
        private static readonly Regex NamespaceStartRegex = new(
            @"^(?:namespace|package)\s+(?<name>[A-Za-z_][\w\.]*)\s*\{$",
            RegexOptions.Compiled);

        // Relation ends may be qualified (Game.Core.Player) since types inside namespaces are referenced that way.
        private static readonly Regex InheritanceRegex = new(
            @"^(?<base>[A-Za-z_][\w\.<>]*)\s+<\|--\s+(?<child>[A-Za-z_][\w\.]*)$",
            RegexOptions.Compiled);

        private static readonly Regex InterfaceRegex = new(
            @"^(?<iface>[A-Za-z_][\w\.<>]*)\s+<\|\.\.\s+(?<child>[A-Za-z_][\w\.]*)$",
            RegexOptions.Compiled);

        private static readonly Regex SummaryRegex = new(
            @"^'\s*(?<name>[A-Za-z_]\w*)\s*:\s*(?<summary>.+)$",
            RegexOptions.Compiled);

        public IReadOnlyList<DiagramTypeModel> Import(string diagramText)
        {
            var result = new List<DiagramTypeModel>();
            if (string.IsNullOrWhiteSpace(diagramText))
                return result;

            var byQualifiedName = new Dictionary<string, DiagramTypeModel>(StringComparer.OrdinalIgnoreCase);
            var bySimpleName = new Dictionary<string, DiagramTypeModel>(StringComparer.OrdinalIgnoreCase);
            var namespaceStack = new List<string>();
            DiagramTypeModel currentType = null;

            DiagramTypeModel FindType(string name)
            {
                if (byQualifiedName.TryGetValue(name, out var type))
                    return type;

                return bySimpleName.TryGetValue(SimpleName(name), out type) ? type : null;
            }

            string[] lines = diagramText
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            foreach (string rawLine in lines)
            {
                string line = rawLine.Trim();

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                if (line == "@startuml" || line == "@enduml")
                    continue;

                if (currentType == null)
                {
                    var namespaceMatch = NamespaceStartRegex.Match(line);
                    if (namespaceMatch.Success)
                    {
                        namespaceStack.Add(namespaceMatch.Groups["name"].Value);
                        continue;
                    }
                }

                var typeStartMatch = TypeStartRegex.Match(line);
                if (typeStartMatch.Success)
                {
                    currentType = ReadTypeHeader(typeStartMatch, string.Join(".", namespaceStack));

                    result.Add(currentType);
                    byQualifiedName[Qualify(currentType)] = currentType;
                    bySimpleName[currentType.Name] = currentType;
                    continue;
                }

                if (line == "}")
                {
                    // Closes the current type first, then the enclosing namespace block.
                    if (currentType != null)
                        currentType = null;
                    else if (namespaceStack.Count > 0)
                        namespaceStack.RemoveAt(namespaceStack.Count - 1);

                    continue;
                }

                var summaryMatch = SummaryRegex.Match(line);
                if (summaryMatch.Success)
                {
                    var type = FindType(summaryMatch.Groups["name"].Value);
                    if (type != null)
                        type.Summary = summaryMatch.Groups["summary"].Value.Trim();

                    continue;
                }

                var inheritanceMatch = InheritanceRegex.Match(line);
                if (inheritanceMatch.Success)
                {
                    var type = FindType(inheritanceMatch.Groups["child"].Value);
                    if (type != null)
                        type.BaseType = RelativeTo(inheritanceMatch.Groups["base"].Value.Trim(), type.Namespace);

                    continue;
                }

                var interfaceMatch = InterfaceRegex.Match(line);
                if (interfaceMatch.Success)
                {
                    var type = FindType(interfaceMatch.Groups["child"].Value);
                    if (type != null)
                        type.Interfaces.Add(RelativeTo(interfaceMatch.Groups["iface"].Value.Trim(), type.Namespace));

                    continue;
                }

                if (currentType == null)
                    continue;

                if (currentType.Kind == DiagramTypeKind.Enum)
                {
                    var valueMatch = EnumValueRegex.Match(line);
                    if (valueMatch.Success)
                        currentType.EnumValues.Add(valueMatch.Groups["name"].Value);

                    continue;
                }

                var propertyMatch = PropertyRegex.Match(line);
                if (propertyMatch.Success)
                {
                    currentType.Properties.Add(new DiagramPropertyModel
                    {
                        Visibility = propertyMatch.Groups["visibility"].Value,
                        Name = propertyMatch.Groups["name"].Value,
                        Type = propertyMatch.Groups["type"].Value.Trim(),
                        IsStatic = HasModifier(propertyMatch, "static")
                    });
                    continue;
                }

                var eventMatch = EventRegex.Match(line);
                if (eventMatch.Success)
                {
                    currentType.Events.Add(new DiagramEventModel
                    {
                        Visibility = eventMatch.Groups["visibility"].Value,
                        Name = eventMatch.Groups["name"].Value,
                        Type = eventMatch.Groups["type"].Value.Trim(),
                        IsStatic = HasModifier(eventMatch, "static")
                    });
                    continue;
                }

                var methodMatch = MethodRegex.Match(line);
                if (methodMatch.Success)
                {
                    currentType.Methods.Add(new DiagramMethodModel
                    {
                        Visibility = methodMatch.Groups["visibility"].Value,
                        Name = methodMatch.Groups["name"].Value,
                        ReturnType = methodMatch.Groups["returnType"].Value.Trim(),
                        Parameters = ParseParameters(methodMatch.Groups["params"].Value),
                        IsStatic = HasModifier(methodMatch, "static"),
                        IsAbstract = HasModifier(methodMatch, "abstract")
                    });
                    continue;
                }

                var fieldMatch = FieldRegex.Match(line);
                if (fieldMatch.Success)
                {
                    currentType.Fields.Add(new DiagramFieldModel
                    {
                        Visibility = fieldMatch.Groups["visibility"].Value,
                        Name = fieldMatch.Groups["name"].Value,
                        Type = fieldMatch.Groups["type"].Value.Trim(),
                        IsStatic = HasModifier(fieldMatch, "static")
                    });
                }
            }

            return result;
        }

        private static DiagramTypeModel ReadTypeHeader(Match match, string typeNamespace)
        {
            string kind = match.Groups["kind"].Value;
            string stereotype = match.Groups["stereotype"].Success ? match.Groups["stereotype"].Value : string.Empty;

            var type = new DiagramTypeModel
            {
                Name = match.Groups["name"].Value,
                Namespace = typeNamespace,
                IsInterface = kind == "interface",
                IsAbstract = match.Groups["abstract"].Success || stereotype == "abstract",
                IsStatic = stereotype == "static",
                Kind = kind == "enum" ? DiagramTypeKind.Enum
                    : kind == "struct" ? DiagramTypeKind.Struct
                    : kind == "interface" ? DiagramTypeKind.Interface
                    : stereotype == "record" ? DiagramTypeKind.Record
                    : DiagramTypeKind.Class
            };

            if (match.Groups["generics"].Success)
            {
                string generics = match.Groups["generics"].Value.Trim().TrimStart('<').TrimEnd('>');
                type.GenericParameters.AddRange(generics
                    .Split(',')
                    .Select(parameter => parameter.Trim())
                    .Where(parameter => parameter.Length > 0));
            }

            return type;
        }

        private static bool HasModifier(Match match, string modifier)
        {
            return match.Groups["modifiers"].Value.Contains("{" + modifier + "}");
        }

        private static string Qualify(DiagramTypeModel type)
        {
            return string.IsNullOrEmpty(type.Namespace) ? type.Name : $"{type.Namespace}.{type.Name}";
        }

        private static string SimpleName(string name)
        {
            int dot = name.LastIndexOf('.');
            return dot >= 0 ? name.Substring(dot + 1) : name;
        }

        /// <summary>"Game.Core.Enemy" seen from namespace "Game.Core" becomes "Enemy"; other names are kept as written.</summary>
        private static string RelativeTo(string typeName, string fromNamespace)
        {
            if (string.IsNullOrEmpty(fromNamespace))
                return typeName;

            string prefix = fromNamespace + ".";
            if (!typeName.StartsWith(prefix, StringComparison.Ordinal))
                return typeName;

            string rest = typeName.Substring(prefix.Length);
            return rest.Contains(".") ? typeName : rest;
        }

        private static List<DiagramParameterModel> ParseParameters(string raw)
        {
            var result = new List<DiagramParameterModel>();
            if (string.IsNullOrWhiteSpace(raw))
                return result;

            foreach (string chunk in SplitParameters(raw))
            {
                string part = chunk.Trim();
                if (string.IsNullOrWhiteSpace(part))
                    continue;

                int separatorIndex = part.IndexOf(':');
                if (separatorIndex <= 0 || separatorIndex >= part.Length - 1)
                    continue;

                string name = part.Substring(0, separatorIndex).Trim();
                string type = part.Substring(separatorIndex + 1).Trim();

                result.Add(new DiagramParameterModel
                {
                    Name = name,
                    Type = type
                });
            }

            return result;
        }

        private static List<string> SplitParameters(string raw)
        {
            var result = new List<string>();
            var sb = new System.Text.StringBuilder();
            int genericDepth = 0;
            int parenthesisDepth = 0;
            int bracketDepth = 0;

            foreach (char c in raw)
            {
                switch (c)
                {
                    case '<': genericDepth++; sb.Append(c); break;
                    case '>': genericDepth = Math.Max(0, genericDepth - 1); sb.Append(c); break;
                    case '(': parenthesisDepth++; sb.Append(c); break;
                    case ')': parenthesisDepth = Math.Max(0, parenthesisDepth - 1); sb.Append(c); break;
                    case '[': bracketDepth++; sb.Append(c); break;
                    case ']': bracketDepth = Math.Max(0, bracketDepth - 1); sb.Append(c); break;
                    case ',':
                        if (genericDepth == 0 && parenthesisDepth == 0 && bracketDepth == 0)
                        {
                            result.Add(sb.ToString());
                            sb.Clear();
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }

            if (sb.Length > 0)
                result.Add(sb.ToString());

            return result;
        }
    }
}
