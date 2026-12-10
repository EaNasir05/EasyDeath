#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using ClassDiagramGenerator.Application;
using ClassDiagramGenerator.Application.Abstractions;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Utilities;

namespace ClassDiagramGenerator.Infrastructure.Generation
{
    public sealed class CSharpSkeletonGenerator : ICodeSkeletonGenerator
    {
        // Namespaces a skeleton imports when it uses one of their types. UnityEngine is tried first:
        // in Unity code, "Object" and "Random" mean UnityEngine's ("object" is System.Object).
        private static readonly string[] KnownNamespaces = { "UnityEngine", "System.Collections.Generic", "System.Collections", "System" };

        private static readonly HashSet<string> Keywords = new()
        {
            "bool", "byte", "sbyte", "char", "decimal", "double", "float", "int", "uint", "nint", "nuint",
            "long", "ulong", "short", "ushort", "object", "string", "void", "dynamic", "out", "ref", "in", "params"
        };

        private static readonly Regex Identifier = new(@"[A-Za-z_]\w*", RegexOptions.Compiled);

        // Reflection lookups, kept until the next domain reload: only a recompile changes the loaded types.
        private static readonly Dictionary<string, bool> LoadedTypes = new();

        public GenerateSkeletonResult Generate(GenerateSkeletonRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            var createdFiles = new List<string>();
            var skippedFiles = new List<string>();
            var warnings = new List<string>();

            if (request.Types == null || request.Types.Count == 0)
            {
                return new GenerateSkeletonResult
                {
                    Success = false,
                    StatusMessage = "No imported types to generate.",
                    CreatedFiles = Array.Empty<string>(),
                    SkippedFiles = Array.Empty<string>(),
                    Warnings = Array.Empty<string>()
                };
            }

            if (string.IsNullOrWhiteSpace(request.OutputRootPath))
            {
                return new GenerateSkeletonResult
                {
                    Success = false,
                    StatusMessage = "Output root path is empty.",
                    CreatedFiles = Array.Empty<string>(),
                    SkippedFiles = Array.Empty<string>(),
                    Warnings = Array.Empty<string>()
                };
            }

            foreach (var type in request.Types)
            {
                if (type == null || string.IsNullOrWhiteSpace(type.Name))
                {
                    warnings.Add("Skipped one invalid type entry.");
                    continue;
                }

                string assetPath = BuildAssetPath(request.OutputRootPath, type.Name);
                bool fileExists = File.Exists(assetPath);

                if (fileExists && request.SkipExistingFiles)
                {
                    skippedFiles.Add(assetPath);
                    continue;
                }

                // A new file declaring a type that already exists elsewhere would break compilation (duplicate type).
                if (!fileExists && TryFindExistingType(ReflectionName(type), out string assemblyName))
                {
                    string fullName = string.IsNullOrEmpty(type.Namespace) ? type.DisplayName : $"{type.Namespace}.{type.DisplayName}";
                    skippedFiles.Add(assetPath);
                    warnings.Add($"'{fullName}' already exists in assembly '{assemblyName}': not generated, to avoid a duplicate type.");
                    continue;
                }

                // Refresh once at the end instead of once per file.
                UnityAssetFileWriter.WriteTextAsset(assetPath, BuildFileContent(type, request.Types), refresh: false);
                createdFiles.Add(assetPath);
            }

            if (createdFiles.Count > 0)
                AssetDatabase.Refresh();

            return new GenerateSkeletonResult
            {
                Success = createdFiles.Count > 0 || skippedFiles.Count > 0,
                StatusMessage = $"Skeleton generation done. Created: {createdFiles.Count}, Skipped: {skippedFiles.Count}",
                CreatedCount = createdFiles.Count,
                SkippedCount = skippedFiles.Count,
                CreatedFiles = createdFiles,
                SkippedFiles = skippedFiles,
                Warnings = warnings
            };
        }

        /// <summary>The scripts of these types that are already in the folder: Generate replaces them when Skip is off.</summary>
        internal static List<string> ExistingFiles(IEnumerable<DiagramTypeModel> types, string outputRootPath)
        {
            if (types == null || string.IsNullOrWhiteSpace(outputRootPath))
                return new List<string>();

            return types
                .Where(type => type != null && !string.IsNullOrWhiteSpace(type.Name))
                .Select(type => BuildAssetPath(outputRootPath, type.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(File.Exists)
                .ToList();
        }

        internal static bool TryFindExistingType(string fullName, out string assemblyName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetType(fullName, false) == null)
                    continue;

                assemblyName = assembly.GetName().Name;
                return true;
            }

            assemblyName = null;
            return false;
        }

        /// <summary>The name reflection knows a type by: "Game.Pool`1" for Pool&lt;T&gt;.</summary>
        internal static string ReflectionName(DiagramTypeModel type)
        {
            return ReflectionName(type.Namespace, type.Name, type.GenericParameters.Count);
        }

        private static string ReflectionName(string typeNamespace, string name, int arity)
        {
            string typeName = arity > 0 ? $"{name}`{arity}" : name;
            return string.IsNullOrEmpty(typeNamespace) ? typeName : $"{typeNamespace}.{typeName}";
        }

        private static bool IsLoadedType(string reflectionName)
        {
            if (!LoadedTypes.TryGetValue(reflectionName, out bool found))
            {
                found = TryFindExistingType(reflectionName, out _);
                LoadedTypes[reflectionName] = found;
            }

            return found;
        }

        private static string BuildAssetPath(string root, string typeName)
        {
            string cleanRoot = root.Replace('\\', '/').TrimEnd('/');
            return $"{cleanRoot}/{typeName}.cs";
        }

        internal static string BuildFileContent(DiagramTypeModel type)
        {
            return BuildFileContent(type, new[] { type });
        }

        /// <param name="diagram">Every type of the diagram: the base classes to override, and the namespaces to import.</param>
        internal static string BuildFileContent(DiagramTypeModel type, IReadOnlyList<DiagramTypeModel> diagram)
        {
            diagram ??= new[] { type };

            // The declaration first: the using lines come from the types it writes.
            var usedTypes = new List<string>();
            var declaration = new StringBuilder();

            if (!string.IsNullOrWhiteSpace(type.Namespace))
            {
                declaration.AppendLine($"namespace {type.Namespace}");
                declaration.AppendLine("{");
                AppendTypeDeclaration(declaration, type, 1, diagram, usedTypes);
                declaration.AppendLine("}");
            }
            else
            {
                AppendTypeDeclaration(declaration, type, 0, diagram, usedTypes);
            }

            var sb = new StringBuilder();
            var usings = BuildUsings(type, diagram, usedTypes);
            foreach (string line in usings)
                sb.AppendLine(line);

            if (usings.Count > 0)
                sb.AppendLine();

            sb.Append(declaration);
            return sb.ToString();
        }

        private static void AppendTypeDeclaration(StringBuilder sb, DiagramTypeModel type, int indentLevel,
            IReadOnlyList<DiagramTypeModel> diagram, List<string> usedTypes)
        {
            string indent = Indent(indentLevel);
            string member = Indent(indentLevel + 1);
            var kind = type.EffectiveKind;

            if (!string.IsNullOrWhiteSpace(type.Summary))
            {
                sb.AppendLine($"{indent}/// <summary>");
                sb.AppendLine($"{indent}/// {type.Summary}");
                sb.AppendLine($"{indent}/// </summary>");
            }

            if (kind == DiagramTypeKind.Enum)
            {
                sb.AppendLine($"{indent}public enum {type.Name}");
                sb.AppendLine($"{indent}{{");
                for (int i = 0; i < type.EnumValues.Count; i++)
                    sb.AppendLine($"{member}{type.EnumValues[i]}{(i < type.EnumValues.Count - 1 ? "," : string.Empty)}");
                sb.AppendLine($"{indent}}}");
                return;
            }

            bool isInterface = kind == DiagramTypeKind.Interface;
            bool isStruct = kind == DiagramTypeKind.Struct;

            // A static class only holds static members; abstract members need an abstract class.
            bool isStatic = type.IsStatic && !isInterface && !isStruct;
            bool isAbstract = type.IsAbstract && !isInterface && !isStruct && !isStatic;

            // Records stay classes: Unity's C# support for records is partial, and a skeleton must compile.
            string keyword = isInterface ? "interface" : isStruct ? "struct" : "class";
            string modifier = isStatic ? "static " : isAbstract ? "abstract " : string.Empty;
            string generics = type.GenericParameters.Count > 0 ? $"<{string.Join(", ", type.GenericParameters)}>" : string.Empty;

            usedTypes.Add(type.BaseType);
            if (type.Interfaces != null)
                usedTypes.AddRange(type.Interfaces);

            sb.AppendLine($"{indent}public {modifier}{keyword} {type.Name}{generics}{BuildInheritance(type)}");
            sb.AppendLine($"{indent}{{");

            string Access(string visibility) => isInterface ? string.Empty : MapVisibility(visibility) + " ";
            string Static(bool memberIsStatic) => isStatic || (memberIsStatic && !isInterface) ? "static " : string.Empty;

            // Only classes inherit methods to override. A concrete class also gets the abstract methods it inherits
            // but does not declare, so it compiles; an abstract class may leave them to its own subclasses.
            var abstractSignatures = new HashSet<string>(StringComparer.Ordinal);
            var missing = IsInheritableClass(type)
                ? UnimplementedAbstractMethods(type, diagram, out abstractSignatures)
                : new List<InheritedMethod>();
            if (isAbstract)
                missing.Clear();

            int methodCount = type.Methods.Count + missing.Count;

            // Interfaces cannot declare fields; their members take no access modifier.
            var fields = isInterface ? new List<DiagramFieldModel>() : type.Fields;
            foreach (var field in fields)
            {
                usedTypes.Add(field.Type);
                sb.AppendLine($"{member}{Access(field.Visibility)}{Static(field.IsStatic)}{field.Type} {field.Name};");
            }

            foreach (var evt in type.Events)
            {
                string eventType = string.IsNullOrWhiteSpace(evt.Type) ? "Action" : evt.Type;
                usedTypes.Add(eventType);
                sb.AppendLine($"{member}{Access(evt.Visibility)}{Static(evt.IsStatic)}event {eventType} {evt.Name};");
            }

            if (fields.Count + type.Events.Count > 0 && (type.Properties.Count > 0 || methodCount > 0))
                sb.AppendLine();

            foreach (var property in type.Properties)
            {
                usedTypes.Add(property.Type);
                sb.AppendLine($"{member}{Access(property.Visibility)}{Static(property.IsStatic)}{property.Type} {property.Name} {{ get; set; }}");
            }

            if (type.Properties.Count > 0 && methodCount > 0)
                sb.AppendLine();

            foreach (var method in type.Methods)
            {
                string parameters = string.Join(", ", method.Parameters.Select(p => $"{p.Type} {p.Name}"));
                string returnType = string.IsNullOrWhiteSpace(method.ReturnType) ? "void" : method.ReturnType;
                usedTypes.Add(returnType);
                usedTypes.AddRange(method.Parameters.Select(p => p.Type));

                if (isInterface)
                {
                    sb.AppendLine($"{member}{returnType} {method.Name}({parameters});");
                    continue;
                }

                // Same name and parameter types as an abstract method of a base class: C# wants "override".
                bool staysAbstract = method.IsAbstract && isAbstract;
                bool isStaticMethod = !staysAbstract && (isStatic || method.IsStatic);
                string overrides = !isStaticMethod && abstractSignatures.Contains(Signature(method, null)) ? "override " : string.Empty;

                if (staysAbstract)
                {
                    sb.AppendLine($"{member}{Access(method.Visibility)}abstract {overrides}{returnType} {method.Name}({parameters});");
                    sb.AppendLine();
                    continue;
                }

                sb.AppendLine($"{member}{Access(method.Visibility)}{Static(method.IsStatic)}{overrides}{returnType} {method.Name}({parameters})");
                sb.AppendLine($"{member}{{");

                // Void stubs stay empty so Unity messages (Start, Update...) don't throw every frame,
                // unless an out parameter must be assigned before returning.
                bool isVoid = returnType == "void";
                bool hasOut = method.Parameters.Any(p => p.Type != null && p.Type.StartsWith("out ", StringComparison.Ordinal));
                sb.AppendLine(isVoid && !hasOut
                    ? $"{Indent(indentLevel + 2)}// TODO: implement"
                    : $"{Indent(indentLevel + 2)}throw new System.NotImplementedException();");

                sb.AppendLine($"{member}}}");
                sb.AppendLine();
            }

            // Not in the diagram for this class: written with the base class's types, and a body that throws.
            foreach (var inherited in missing)
            {
                var method = inherited.Method;
                string returnType = Substitute(string.IsNullOrWhiteSpace(method.ReturnType) ? "void" : method.ReturnType, inherited.TypeArguments);
                var parameterTypes = method.Parameters.Select(p => Substitute(p.Type, inherited.TypeArguments)).ToList();
                string parameters = string.Join(", ", method.Parameters.Select((p, i) => $"{parameterTypes[i]} {p.Name}"));
                usedTypes.Add(returnType);
                usedTypes.AddRange(parameterTypes);

                sb.AppendLine($"{member}{Access(method.Visibility)}override {returnType} {method.Name}({parameters})");
                sb.AppendLine($"{member}{{");
                sb.AppendLine($"{Indent(indentLevel + 2)}throw new System.NotImplementedException();");
                sb.AppendLine($"{member}}}");
                sb.AppendLine();
            }

            sb.AppendLine($"{indent}}}");
        }

        // ----- Overrides -----

        /// <summary>A method of a base class, with the type arguments the derived class gives that base class.</summary>
        private sealed class InheritedMethod
        {
            public DiagramMethodModel Method;
            public Dictionary<string, string> TypeArguments;
            public string Signature;
        }

        /// <summary>
        /// Walks the base classes the diagram declares. <paramref name="abstractSignatures"/> gets the signature of every
        /// abstract method they declare; the result keeps those that no class down to <paramref name="type"/> implements.
        /// The diagram does not record "virtual": abstract methods are the only ones a skeleton can override.
        /// </summary>
        private static List<InheritedMethod> UnimplementedAbstractMethods(DiagramTypeModel type,
            IReadOnlyList<DiagramTypeModel> diagram, out HashSet<string> abstractSignatures)
        {
            abstractSignatures = new HashSet<string>(StringComparer.Ordinal);
            var pending = new List<InheritedMethod>();
            var baseClasses = BaseClassesInDiagram(type, diagram);

            // From the farthest base class down: an abstract method opens a slot, a method with its signature fills it.
            for (int i = baseClasses.Count - 1; i >= 0; i--)
            {
                var (baseClass, typeArguments) = baseClasses[i];
                foreach (var method in baseClass.Methods)
                {
                    string signature = Signature(method, typeArguments);
                    int slot = pending.FindIndex(open => open.Signature == signature);

                    // A method is only written abstract in an abstract class.
                    if (!method.IsAbstract || !baseClass.IsAbstract)
                    {
                        if (slot >= 0)
                            pending.RemoveAt(slot);

                        continue;
                    }

                    abstractSignatures.Add(signature);
                    var inherited = new InheritedMethod { Method = method, TypeArguments = typeArguments, Signature = signature };
                    if (slot >= 0)
                        pending[slot] = inherited; // Declared abstract again: same place, nearest declaration.
                    else
                        pending.Add(inherited);
                }

                // A concrete base class gets its own stubs: its subclasses inherit them.
                if (!baseClass.IsAbstract)
                    pending.Clear();
            }

            foreach (var method in type.Methods)
            {
                string signature = Signature(method, null);
                pending.RemoveAll(open => open.Signature == signature);
            }

            return pending;
        }

        /// <summary>The base classes the diagram declares, nearest first, each with what its type parameters stand for.</summary>
        private static List<(DiagramTypeModel Type, Dictionary<string, string> TypeArguments)> BaseClassesInDiagram(
            DiagramTypeModel type, IReadOnlyList<DiagramTypeModel> diagram)
        {
            var result = new List<(DiagramTypeModel Type, Dictionary<string, string> TypeArguments)>();
            var visited = new HashSet<DiagramTypeModel> { type };
            var current = type;
            var currentArguments = new Dictionary<string, string>(StringComparer.Ordinal);

            while (!string.IsNullOrWhiteSpace(current.BaseType))
            {
                // In "class Pool<T> : Store<T>", seen from "Bullets : Pool<Bullet>", the next base class is Store<Bullet>.
                string written = Substitute(current.BaseType, currentArguments);
                var baseClass = FindDiagramType(diagram, written, current.Namespace);
                if (baseClass == null || !IsInheritableClass(baseClass) || !visited.Add(baseClass))
                    break;

                var arguments = GenericArguments(written);
                var typeArguments = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < baseClass.GenericParameters.Count && i < arguments.Count; i++)
                    typeArguments[baseClass.GenericParameters[i]] = arguments[i];

                result.Add((baseClass, typeArguments));
                current = baseClass;
                currentArguments = typeArguments;
            }

            return result;
        }

        /// <summary>
        /// The diagram type a base class name refers to, seen from a namespace: "Unit", "Game.Core.Unit" or "Pool&lt;Bullet&gt;".
        /// Null when the diagram declares none, or several that are equally close.
        /// </summary>
        private static DiagramTypeModel FindDiagramType(IReadOnlyList<DiagramTypeModel> diagram, string written, string fromNamespace)
        {
            if (string.IsNullOrWhiteSpace(written))
                return null;

            string name = StripGenerics(written);
            int arity = GenericArguments(written).Count;
            var candidates = diagram
                .Where(t => t != null && !string.IsNullOrEmpty(t.Name) && t.GenericParameters.Count == arity)
                .ToList();

            if (name.Contains("."))
                return candidates.FirstOrDefault(t => t.QualifiedName == name);

            candidates = candidates.Where(t => t.Name == name).ToList();

            // Like the compiler: the type of the closest enclosing namespace wins.
            var visible = candidates
                .Where(t => IsVisibleFrom(t.Namespace, fromNamespace))
                .OrderByDescending(t => (t.Namespace ?? string.Empty).Length)
                .FirstOrDefault();

            return visible ?? (candidates.Count == 1 ? candidates[0] : null);
        }

        /// <summary>A class or a record, not static: the only kinds a skeleton writes with a base class to override.</summary>
        private static bool IsInheritableClass(DiagramTypeModel type)
        {
            var kind = type.EffectiveKind;
            return (kind == DiagramTypeKind.Class || kind == DiagramTypeKind.Record) && !type.IsStatic;
        }

        /// <summary>What C# matches an override on: the name and the parameter types, as in "Damage(int)".</summary>
        private static string Signature(DiagramMethodModel method, IReadOnlyDictionary<string, string> typeArguments)
        {
            var parameterTypes = method.Parameters.Select(p => Compact(Substitute(p.Type, typeArguments)));
            return Compact(method.Name) + "(" + string.Join(",", parameterTypes) + ")";
        }

        private static string Compact(string text)
        {
            return string.IsNullOrEmpty(text) ? string.Empty : Regex.Replace(text, @"\s+", string.Empty);
        }

        /// <summary>Replaces type parameters with their arguments: "List&lt;T&gt;" with T = Bullet gives "List&lt;Bullet&gt;".</summary>
        private static string Substitute(string type, IReadOnlyDictionary<string, string> typeArguments)
        {
            if (string.IsNullOrEmpty(type) || typeArguments == null || typeArguments.Count == 0)
                return type;

            return Identifier.Replace(type, match => typeArguments.TryGetValue(match.Value, out string argument) ? argument : match.Value);
        }

        // ----- Usings -----

        /// <summary>
        /// The using lines for the types a file writes: System namespaces first, then the others, sorted.
        /// When a name is in two imported namespaces (Object and Random are in System and UnityEngine), an alias picks one.
        /// </summary>
        private static List<string> BuildUsings(DiagramTypeModel type, IReadOnlyList<DiagramTypeModel> diagram, IEnumerable<string> usedTypes)
        {
            string fileNamespace = type.Namespace ?? string.Empty;
            var namespaces = new HashSet<string>(StringComparer.Ordinal);
            var importedNames = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (string used in usedTypes)
            {
                foreach (var (name, arity, isQualifier) in NamesIn(used))
                {
                    if (Keywords.Contains(name) || type.GenericParameters.Contains(name))
                        continue;

                    string typeNamespace = NamespaceToImport(name, isQualifier ? -1 : arity, fileNamespace, diagram);
                    if (typeNamespace == null || IsVisibleFrom(typeNamespace, fileNamespace))
                        continue;

                    namespaces.Add(typeNamespace);
                    if (arity == 0)
                        importedNames[name] = typeNamespace;
                }
            }

            var lines = namespaces
                .OrderBy(ns => ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(ns => ns, StringComparer.Ordinal)
                .Select(ns => $"using {ns};")
                .ToList();

            foreach (var pair in importedNames.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                bool ambiguous = namespaces.Any(other => other != pair.Value && DeclaresType(other, pair.Key, diagram));
                if (ambiguous && DeclaresType(pair.Value, pair.Key, diagram))
                    lines.Add($"using {pair.Key} = {pair.Value}.{pair.Key};");
            }

            return lines;
        }

        /// <summary>
        /// The namespace of a type name a file uses: a diagram type first, then UnityEngine and System. Null when the
        /// name is unknown, or declared in several namespaces of the diagram. <paramref name="arity"/> -1 means any.
        /// </summary>
        private static string NamespaceToImport(string name, int arity, string fileNamespace, IReadOnlyList<DiagramTypeModel> diagram)
        {
            var declaring = diagram
                .Where(t => t != null && t.Name == name && (arity < 0 || t.GenericParameters.Count == arity))
                .Select(t => t.Namespace ?? string.Empty)
                .Distinct()
                .ToList();

            if (declaring.Count > 0)
            {
                // A type of the file's namespace, or of an enclosing one, needs no using and wins over the using lines.
                if (declaring.Any(ns => IsVisibleFrom(ns, fileNamespace)))
                    return null;

                return declaring.Count == 1 ? declaring[0] : null;
            }

            foreach (string known in KnownNamespaces)
            {
                if (IsLoadedType(ReflectionName(known, name, Math.Max(arity, 0))))
                    return known;
            }

            return null;
        }

        private static bool DeclaresType(string typeNamespace, string name, IReadOnlyList<DiagramTypeModel> diagram)
        {
            return diagram.Any(t => t != null && t.Name == name && (t.Namespace ?? string.Empty) == typeNamespace && t.GenericParameters.Count == 0)
                || IsLoadedType(ReflectionName(typeNamespace, name, 0));
        }

        /// <summary>True when code in <paramref name="fileNamespace"/> sees the types of <paramref name="typeNamespace"/> without a using.</summary>
        private static bool IsVisibleFrom(string typeNamespace, string fileNamespace)
        {
            typeNamespace ??= string.Empty;
            fileNamespace ??= string.Empty;
            return typeNamespace.Length == 0
                || typeNamespace == fileNamespace
                || fileNamespace.StartsWith(typeNamespace + ".", StringComparison.Ordinal);
        }

        /// <summary>
        /// The type names a C# type is written with, and their generic arity: "Dictionary&lt;string, List&lt;Enemy&gt;&gt;"
        /// gives Dictionary (2), string, List (1) and Enemy. In "Shop.Receipt" or "Game.Core.Unit", only the first name
        /// can need a using: it comes back as a qualifier.
        /// </summary>
        private static IEnumerable<(string Name, int Arity, bool IsQualifier)> NamesIn(string type)
        {
            if (string.IsNullOrWhiteSpace(type))
                yield break;

            int index = 0;
            while (index < type.Length)
            {
                if (!IsIdentifierStart(type[index]))
                {
                    index++;
                    continue;
                }

                int start = index;
                index = SkipIdentifier(type, index);
                string name = type.Substring(start, index - start);

                bool isQualifier = false;
                while (index + 1 < type.Length && type[index] == '.' && IsIdentifierStart(type[index + 1]))
                {
                    isQualifier = true;
                    index = SkipIdentifier(type, index + 1);
                }

                int next = index;
                while (next < type.Length && char.IsWhiteSpace(type[next]))
                    next++;

                bool isGeneric = !isQualifier && next < type.Length && type[next] == '<';
                yield return (name, isGeneric ? GenericArguments(type.Substring(next)).Count : 0, isQualifier);
            }
        }

        private static bool IsIdentifierStart(char c)
        {
            return char.IsLetter(c) || c == '_';
        }

        private static int SkipIdentifier(string text, int index)
        {
            while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
                index++;

            return index;
        }

        /// <summary>"Pool&lt;Bullet&gt;" gives Bullet; "Map&lt;int, List&lt;Enemy&gt;&gt;" gives int and List&lt;Enemy&gt;; "Unit" gives nothing.</summary>
        private static List<string> GenericArguments(string written)
        {
            var arguments = new List<string>();
            int open = written?.IndexOf('<') ?? -1;
            if (open < 0)
                return arguments;

            int depth = 0;
            int start = open + 1;
            for (int index = open; index < written.Length; index++)
            {
                char c = written[index];
                if (c == '<' || c == '(' || c == '[')
                {
                    depth++;
                }
                else if (c == '>' || c == ')' || c == ']')
                {
                    depth--;
                    if (depth == 0)
                    {
                        arguments.Add(written.Substring(start, index - start).Trim());
                        break;
                    }
                }
                else if (c == ',' && depth == 1)
                {
                    arguments.Add(written.Substring(start, index - start).Trim());
                    start = index + 1;
                }
            }

            return arguments;
        }

        private static string StripGenerics(string written)
        {
            int open = written.IndexOf('<');
            return (open >= 0 ? written.Substring(0, open) : written).Trim();
        }

        // ----- Helpers -----

        private static string BuildInheritance(DiagramTypeModel type)
        {
            var items = new List<string>();

            if (!string.IsNullOrWhiteSpace(type.BaseType))
                items.Add(type.BaseType);

            if (type.Interfaces != null && type.Interfaces.Count > 0)
                items.AddRange(type.Interfaces.Where(i => !string.IsNullOrWhiteSpace(i)));

            return items.Count > 0 ? " : " + string.Join(", ", items) : string.Empty;
        }

        private static string MapVisibility(string symbol)
        {
            return symbol switch
            {
                "+" => "public",
                "-" => "private",
                "#" => "protected",
                "~" => "internal",
                _ => "private"
            };
        }

        private static string Indent(int level)
        {
            return new string(' ', level * 4);
        }
    }
}
#endif