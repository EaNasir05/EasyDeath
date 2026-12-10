using System.Collections.Generic;

namespace ClassDiagramGenerator.Domain.Models
{
    public sealed class DiagramTypeModel
    {
        public string Name;
        public string Namespace;
        public string Summary;
        public string BaseType;
        public bool IsAbstract;
        public bool IsInterface;
        public List<string> Interfaces = new();
        public List<DiagramFieldModel> Fields = new();
        public List<DiagramPropertyModel> Properties = new();
        public List<DiagramMethodModel> Methods = new();

        /// <summary>Unused since 3.0.0: method calls are read from the compiled code. Kept for source compatibility.</summary>
        public List<string> LocalCalls = new();

        // ----- Since 3.0.0 -----

        /// <summary>Class, struct, enum or record. Interfaces keep using <see cref="IsInterface"/>.</summary>
        public DiagramTypeKind Kind;

        /// <summary>A static class.</summary>
        public bool IsStatic;

        /// <summary>Type parameters of a generic type ("T", "TKey"...). <see cref="Name"/> never includes them.</summary>
        public List<string> GenericParameters = new();

        /// <summary>Values of an enum, in declaration order.</summary>
        public List<string> EnumValues = new();

        public List<DiagramEventModel> Events = new();

        /// <summary>Enclosing type of a nested type ("Shop" for Shop.Receipt), empty otherwise.</summary>
        public string OuterName;

        /// <summary>The script that declares the type, so the preview can open it. Empty for imported diagrams.</summary>
        public string AssetPath;

        /// <summary>1-based line of the declaration in <see cref="AssetPath"/>, 0 when unknown.</summary>
        public int SourceLine;

        public DiagramTypeKind EffectiveKind => IsInterface ? DiagramTypeKind.Interface : Kind;

        /// <summary>"Game.Core.Player", or "Player" outside any namespace. Unique key of the type in a diagram.</summary>
        public string QualifiedName
        {
            get
            {
                string name = string.IsNullOrEmpty(OuterName) ? Name : $"{OuterName}.{Name}";
                return string.IsNullOrEmpty(Namespace) ? name : $"{Namespace}.{name}";
            }
        }

        /// <summary>Name with its type parameters, as written in C#: "Repository&lt;T&gt;".</summary>
        public string DisplayName =>
            GenericParameters.Count == 0 ? Name : $"{Name}<{string.Join(", ", GenericParameters)}>";
    }
}
