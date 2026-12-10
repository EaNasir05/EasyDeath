using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ClassDiagramGenerator.Domain.Models;

namespace ClassDiagramGenerator.Infrastructure.Analysis
{
    public sealed class RelationOptions
    {
        /// <summary>Links from fields and properties.</summary>
        public bool IncludeAssociations = true;

        /// <summary>Links from parameters, return values, calls and GetComponent&lt;T&gt;().</summary>
        public bool IncludeDependencies = true;
    }

    /// <summary>
    /// Collects the links of a diagram. Two types get at most one arrow between them for "uses" links:
    /// an association when a field or property holds the other type, a dependency otherwise, with every member on the label.
    /// </summary>
    public sealed class RelationBuilder
    {
        private readonly List<DiagramRelationModel> _relations = new();
        private readonly Dictionary<(DiagramTypeModel, string, bool), DiagramRelationModel> _index = new();

        public List<DiagramRelationModel> Relations => _relations;

        // ---------- Recording ----------

        public void AddParent(DiagramTypeModel source, DiagramTypeModel target, string targetName, bool isInterface)
        {
            var kind = isInterface ? DiagramRelationKind.Realization : DiagramRelationKind.Inheritance;
            string key = target != null ? target.QualifiedName : targetName;
            if (_relations.Any(r => r.Source == source && r.Kind == kind && Key(r) == key))
                return;

            _relations.Add(new DiagramRelationModel
            {
                Source = source,
                Target = target,
                TargetName = target != null ? target.DisplayName : targetName,
                Kind = kind
            });
        }

        public void AddUse(DiagramTypeModel source, DiagramTypeModel target, string label, bool isAssociation, bool isMany)
        {
            if (source == null || target == null || source == target)
                return;

            var indexKey = (source, target.QualifiedName, false);
            if (!_index.TryGetValue(indexKey, out var relation))
            {
                relation = new DiagramRelationModel
                {
                    Source = source,
                    Target = target,
                    TargetName = target.DisplayName,
                    Kind = DiagramRelationKind.Dependency
                };
                _index[indexKey] = relation;
                _relations.Add(relation);
            }

            if (isAssociation)
            {
                relation.Kind = DiagramRelationKind.Association;
                relation.IsMany |= isMany;
            }

            if (!string.IsNullOrEmpty(label) && !relation.Labels.Contains(label))
                relation.Labels.Add(label);
        }

        /// <summary>Parents first, then the other links, each group in the order the types were added.</summary>
        public List<DiagramRelationModel> Build(IReadOnlyList<DiagramTypeModel> typeOrder)
        {
            var order = new Dictionary<DiagramTypeModel, int>();
            for (int i = 0; i < typeOrder.Count; i++)
                order[typeOrder[i]] = i;

            int Rank(DiagramRelationModel relation) => relation.Kind <= DiagramRelationKind.Realization ? 0 : 1;
            int Position(DiagramRelationModel relation) => order.TryGetValue(relation.Source, out int index) ? index : int.MaxValue;

            return _relations
                .Select((relation, index) => (relation, index))
                .OrderBy(item => Rank(item.relation))
                .ThenBy(item => Position(item.relation))
                .ThenBy(item => item.index)
                .Select(item => item.relation)
                .ToList();
        }

        private static string Key(DiagramRelationModel relation)
        {
            return relation.Target != null ? relation.Target.QualifiedName : relation.TargetName;
        }

        // ---------- From compiled types ----------

        /// <summary>Exact links of compiled types: member types, then every call and field access read from the IL.</summary>
        public void AddFromReflection(IReadOnlyDictionary<Type, DiagramTypeModel> diagramTypes, RelationOptions options)
        {
            foreach (var pair in diagramTypes)
            {
                var type = pair.Key;
                var source = pair.Value;

                var baseType = ReflectionTypeReader.BaseTypeOf(type);
                if (baseType != null)
                    AddParent(source, Find(diagramTypes, baseType), TypeNameFormatter.Format(baseType), false);

                foreach (var iface in ReflectionTypeReader.DeclaredInterfaces(type))
                    AddParent(source, Find(diagramTypes, iface), TypeNameFormatter.Format(iface), true);

                if (type.IsEnum)
                    continue;

                if (options.IncludeAssociations)
                    AddMemberLinks(type, source, diagramTypes);

                if (options.IncludeDependencies)
                {
                    // Using what you inherit (base.Attack(), a protected field) is already shown by the inheritance arrow.
                    var ancestors = new HashSet<DiagramTypeModel>(type.GetInterfaces()
                        .Concat(BaseChain(type))
                        .Select(ancestor => Find(diagramTypes, ancestor))
                        .Where(model => model != null));

                    AddSignatureLinks(type, source, diagramTypes, ancestors);
                    AddCodeLinks(type, source, diagramTypes, ancestors);
                }
            }
        }

        private static IEnumerable<Type> BaseChain(Type type)
        {
            for (var current = type.BaseType; current != null; current = current.BaseType)
                yield return current;
        }

        private void AddDependency(DiagramTypeModel source, DiagramTypeModel target, string label, HashSet<DiagramTypeModel> ancestors)
        {
            if (target != null && !ancestors.Contains(target))
                AddUse(source, target, label, false, false);
        }

        private void AddMemberLinks(Type type, DiagramTypeModel source, IReadOnlyDictionary<Type, DiagramTypeModel> diagramTypes)
        {
            var events = new HashSet<string>(type.GetEvents(ReflectionTypeReader.DeclaredMembers).Select(e => e.Name));

            foreach (var field in type.GetFields(ReflectionTypeReader.DeclaredMembers))
            {
                if (ReflectionTypeReader.IsCompilerGenerated(field) || events.Contains(field.Name))
                    continue;

                foreach (var (target, isMany) in ReferencedTypes(field.FieldType, diagramTypes))
                    AddUse(source, target, field.Name, true, isMany);
            }

            foreach (var property in type.GetProperties(ReflectionTypeReader.DeclaredMembers))
            {
                if (property.GetIndexParameters().Length > 0 || property.Name.Contains("."))
                    continue;

                foreach (var (target, isMany) in ReferencedTypes(property.PropertyType, diagramTypes))
                    AddUse(source, target, property.Name, true, isMany);
            }

            foreach (var evt in type.GetEvents(ReflectionTypeReader.DeclaredMembers))
            {
                foreach (var (target, _) in ReferencedTypes(evt.EventHandlerType, diagramTypes))
                    AddUse(source, target, evt.Name, true, false);
            }
        }

        private void AddSignatureLinks(Type type, DiagramTypeModel source, IReadOnlyDictionary<Type, DiagramTypeModel> diagramTypes, HashSet<DiagramTypeModel> ancestors)
        {
            foreach (var method in type.GetMethods(ReflectionTypeReader.DeclaredMembers))
            {
                if (method.IsSpecialName || ReflectionTypeReader.IsCompilerGenerated(method))
                    continue;

                foreach (var parameter in method.GetParameters())
                {
                    foreach (var (target, _) in ReferencedTypes(parameter.ParameterType, diagramTypes))
                        AddDependency(source, target, $"{method.Name}({parameter.Name})", ancestors);
                }

                foreach (var (target, _) in ReferencedTypes(method.ReturnType, diagramTypes))
                    AddDependency(source, target, $"{method.Name}()", ancestors);
            }
        }

        private void AddCodeLinks(Type type, DiagramTypeModel source, IReadOnlyDictionary<Type, DiagramTypeModel> diagramTypes, HashSet<DiagramTypeModel> ancestors)
        {
            foreach (var method in MethodsWithBodies(type))
            {
                foreach (var member in IlScanner.ReferencedMembers(method))
                {
                    if (member is MethodBase called)
                    {
                        AddDependency(source, Find(diagramTypes, called.DeclaringType), CallLabel(called), ancestors);

                        // GetComponent<Weapon>(), FindAnyObjectByType<GameManager>()...
                        if (called is MethodInfo info && info.IsGenericMethod)
                        {
                            foreach (var argument in info.GetGenericArguments())
                            {
                                var target = Find(diagramTypes, argument);
                                if (target != null)
                                    AddDependency(source, target, $"{info.Name}<{target.DisplayName}>()", ancestors);
                            }
                        }
                    }
                    else if (member is FieldInfo field)
                    {
                        var owner = Find(diagramTypes, field.DeclaringType);
                        if (owner != null && owner.EffectiveKind != DiagramTypeKind.Enum)
                            AddDependency(source, owner, field.Name, ancestors);
                    }
                }
            }
        }

        /// <summary>The type's own code: methods, accessors, constructors, plus lambdas, iterators and async methods the compiler moved into hidden nested types.</summary>
        private static IEnumerable<MethodBase> MethodsWithBodies(Type type)
        {
            foreach (var method in type.GetMethods(ReflectionTypeReader.DeclaredMembers))
                yield return method;

            foreach (var constructor in type.GetConstructors(ReflectionTypeReader.DeclaredMembers))
                yield return constructor;

            foreach (var nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (!ReflectionTypeReader.IsCompilerGenerated(nested))
                    continue;

                foreach (var method in MethodsWithBodies(nested))
                    yield return method;
            }
        }

        private static string CallLabel(MethodBase called)
        {
            if (called is ConstructorInfo)
                return "new()";

            string name = called.Name;
            if (called.IsSpecialName)
            {
                // get_Instance, set_Health, add_Died, remove_Died: show the property or event name.
                int underscore = name.IndexOf('_');
                if (underscore > 0)
                    return name.Substring(underscore + 1);
            }

            return name + "()";
        }

        /// <summary>Diagram types a member type points to: "Enemy", "List&lt;Enemy&gt;" (many), "Dictionary&lt;string, Enemy&gt;" (many)...</summary>
        private static IEnumerable<(DiagramTypeModel, bool)> ReferencedTypes(Type type, IReadOnlyDictionary<Type, DiagramTypeModel> diagramTypes, bool isMany = false)
        {
            if (type == null)
                yield break;

            if (type.IsByRef || type.IsPointer)
            {
                foreach (var item in ReferencedTypes(type.GetElementType(), diagramTypes, isMany))
                    yield return item;
                yield break;
            }

            if (type.IsArray)
            {
                foreach (var item in ReferencedTypes(type.GetElementType(), diagramTypes, true))
                    yield return item;
                yield break;
            }

            var self = Find(diagramTypes, type);
            if (self != null)
                yield return (self, isMany);

            if (!type.IsGenericType || type.IsGenericTypeDefinition)
                yield break;

            bool collection = isMany || IsCollection(type);
            foreach (var argument in type.GetGenericArguments())
            {
                foreach (var item in ReferencedTypes(argument, diagramTypes, collection))
                    yield return item;
            }
        }

        private static bool IsCollection(Type type)
        {
            return type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);
        }

        /// <summary>The diagram type behind a reflected type: generic definitions and compiler-made nested types count as their source type.</summary>
        internal static DiagramTypeModel Find(IReadOnlyDictionary<Type, DiagramTypeModel> diagramTypes, Type type)
        {
            if (type == null || type.IsGenericParameter)
                return null;

            if (type.IsGenericType && !type.IsGenericTypeDefinition)
                type = type.GetGenericTypeDefinition();

            while (type.IsNested && ReflectionTypeReader.IsCompilerGenerated(type))
                type = type.DeclaringType;

            return diagramTypes.TryGetValue(type, out var model) ? model : null;
        }

        // ---------- From type names (diagrams read from text) ----------

        private static readonly HashSet<string> CollectionNames = new()
        {
            "List", "IList", "IReadOnlyList", "ICollection", "IReadOnlyCollection", "IEnumerable", "HashSet", "ISet",
            "Queue", "Stack", "LinkedList", "Dictionary", "IDictionary", "IReadOnlyDictionary", "SortedList",
            "SortedDictionary", "SortedSet", "ObservableCollection", "NativeArray", "NativeList"
        };

        /// <summary>
        /// Links of types known by their written names only (the text fallback, imported diagrams).
        /// Targets are matched by name among <paramref name="allTypes"/>, preferring the source's namespace.
        /// </summary>
        public void AddFromNames(IEnumerable<DiagramTypeModel> sources, IReadOnlyList<DiagramTypeModel> allTypes, RelationOptions options)
        {
            var byName = allTypes
                .GroupBy(type => type.Name)
                .ToDictionary(group => group.Key, group => group.ToList());

            DiagramTypeModel Resolve(string name, string preferredNamespace)
            {
                if (!byName.TryGetValue(SimpleName(name), out var candidates))
                    return null;
                return candidates.FirstOrDefault(c => c.Namespace == preferredNamespace) ?? candidates[0];
            }

            foreach (var source in sources)
            {
                if (!string.IsNullOrWhiteSpace(source.BaseType))
                    AddParent(source, Resolve(source.BaseType, source.Namespace), StripGenerics(source.BaseType), false);

                foreach (string iface in source.Interfaces)
                    AddParent(source, Resolve(iface, source.Namespace), StripGenerics(iface), true);

                if (options.IncludeAssociations)
                {
                    foreach (var field in source.Fields)
                        AddNamedUse(source, field.Type, field.Name, true);

                    foreach (var property in source.Properties)
                        AddNamedUse(source, property.Type, property.Name, true);
                }

                if (options.IncludeDependencies)
                {
                    foreach (var method in source.Methods)
                    {
                        foreach (var parameter in method.Parameters)
                            AddNamedUse(source, parameter.Type, $"{BareName(method.Name)}({parameter.Name})", false);
                    }
                }
            }

            void AddNamedUse(DiagramTypeModel source, string typeText, string label, bool isAssociation)
            {
                foreach (var (name, isMany) in NamesIn(typeText))
                {
                    var target = Resolve(name, source.Namespace);
                    if (target != null)
                        AddUse(source, target, label, isAssociation, isMany);
                }
            }
        }

        /// <summary>"Dictionary&lt;string, List&lt;Enemy&gt;&gt;" gives (Dictionary, false), (string, true), (List, true), (Enemy, true).</summary>
        private static IEnumerable<(string, bool)> NamesIn(string typeText)
        {
            if (string.IsNullOrWhiteSpace(typeText))
                yield break;

            string text = typeText.Trim();
            foreach (string modifier in new[] { "ref ", "out ", "in ", "params " })
            {
                if (text.StartsWith(modifier, StringComparison.Ordinal))
                    text = text.Substring(modifier.Length);
            }

            var stack = new Stack<bool>();
            bool isMany = false;
            int i = 0;

            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '.'))
                        i++;

                    string name = text.Substring(start, i - start);
                    bool array = i < text.Length && text[i] == '[';
                    yield return (name, isMany || array);

                    if (i < text.Length && text[i] == '<')
                    {
                        stack.Push(isMany);
                        isMany = isMany || CollectionNames.Contains(SimpleName(name));
                        i++;
                    }

                    continue;
                }

                if (c == '>' && stack.Count > 0)
                    isMany = stack.Pop();

                i++;
            }
        }

        private static string StripGenerics(string name)
        {
            int index = name.IndexOf('<');
            return index >= 0 ? name.Substring(0, index) : name;
        }

        private static string SimpleName(string name)
        {
            string stripped = StripGenerics(name ?? string.Empty);
            int dot = stripped.LastIndexOf('.');
            return dot >= 0 ? stripped.Substring(dot + 1) : stripped;
        }

        private static string BareName(string methodName)
        {
            return StripGenerics(methodName ?? string.Empty);
        }
    }
}
