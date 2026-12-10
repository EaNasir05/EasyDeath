using System;
using System.Collections.Generic;
using System.Linq;

namespace ClassDiagramGenerator.Infrastructure.Analysis
{
    /// <summary>Writes a reflected type the way it reads in C#: "int", "List&lt;Enemy&gt;", "float[]", "(int, string)", "int?".</summary>
    public static class TypeNameFormatter
    {
        private static readonly Dictionary<Type, string> Keywords = new()
        {
            { typeof(void), "void" },
            { typeof(bool), "bool" },
            { typeof(byte), "byte" },
            { typeof(sbyte), "sbyte" },
            { typeof(char), "char" },
            { typeof(decimal), "decimal" },
            { typeof(double), "double" },
            { typeof(float), "float" },
            { typeof(int), "int" },
            { typeof(uint), "uint" },
            { typeof(long), "long" },
            { typeof(ulong), "ulong" },
            { typeof(short), "short" },
            { typeof(ushort), "ushort" },
            { typeof(object), "object" },
            { typeof(string), "string" }
        };

        public static string Format(Type type)
        {
            if (type == null)
                return string.Empty;

            if (type.IsByRef || type.IsPointer)
                return Format(type.GetElementType()) + (type.IsPointer ? "*" : string.Empty);

            if (type.IsArray)
                return Format(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";

            if (type.IsGenericParameter)
                return type.Name;

            if (Keywords.TryGetValue(type, out string keyword))
                return keyword;

            if (type.IsGenericType && !type.IsGenericTypeDefinition && type.GetGenericTypeDefinition() == typeof(Nullable<>))
                return Format(type.GetGenericArguments()[0]) + "?";

            string name = SimpleName(type);
            string outer = type.IsNested && !type.IsGenericParameter ? Format(type.DeclaringType) + "." : string.Empty;

            if (!type.IsGenericType)
                return outer + name;

            var arguments = OwnGenericArguments(type);

            if (type.Namespace == "System" && type.Name.StartsWith("ValueTuple`", StringComparison.Ordinal) && arguments.Length < 8)
                return "(" + string.Join(", ", arguments.Select(Format)) + ")";

            return arguments.Length == 0
                ? outer + name
                : outer + name + "<" + string.Join(", ", arguments.Select(Format)) + ">";
        }

        /// <summary>"Repository`1" becomes "Repository".</summary>
        public static string SimpleName(Type type)
        {
            string name = type.Name;
            int tick = name.IndexOf('`');
            return tick >= 0 ? name.Substring(0, tick) : name;
        }

        /// <summary>A nested type also carries its outer type's arguments: keep only its own.</summary>
        public static Type[] OwnGenericArguments(Type type)
        {
            var arguments = type.GetGenericArguments();
            if (!type.IsNested || type.DeclaringType == null || !type.DeclaringType.IsGenericType)
                return arguments;

            int outerCount = type.DeclaringType.GetGenericArguments().Length;
            return arguments.Skip(outerCount).ToArray();
        }
    }
}
