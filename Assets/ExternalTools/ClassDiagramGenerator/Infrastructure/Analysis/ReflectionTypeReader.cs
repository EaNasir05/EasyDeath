using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using ClassDiagramGenerator.Domain.Models;
using UnityEngine;

namespace ClassDiagramGenerator.Infrastructure.Analysis
{
    /// <summary>Turns a compiled type into a diagram type: kind, generics, members with their exact types.</summary>
    public static class ReflectionTypeReader
    {
        internal const BindingFlags DeclaredMembers =
            BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static DiagramTypeModel Read(Type type)
        {
            var model = new DiagramTypeModel
            {
                Name = TypeNameFormatter.SimpleName(type),
                Namespace = type.Namespace ?? string.Empty,
                OuterName = OuterName(type),
                IsInterface = type.IsInterface,
                Kind = KindOf(type),
                IsStatic = type.IsClass && type.IsAbstract && type.IsSealed,
                IsAbstract = type.IsClass && type.IsAbstract && !type.IsSealed
            };

            if (type.IsGenericTypeDefinition)
                model.GenericParameters.AddRange(TypeNameFormatter.OwnGenericArguments(type).Select(argument => argument.Name));

            var baseType = BaseTypeOf(type);
            if (baseType != null)
                model.BaseType = TypeNameFormatter.Format(baseType);

            model.Interfaces.AddRange(DeclaredInterfaces(type).Select(TypeNameFormatter.Format));

            if (type.IsEnum)
            {
                model.EnumValues.AddRange(Enum.GetNames(type));
                return model;
            }

            ReadFields(type, model);
            ReadProperties(type, model);
            ReadEvents(type, model);
            ReadMethods(type, model);
            return model;
        }

        public static DiagramTypeKind KindOf(Type type)
        {
            if (type.IsInterface)
                return DiagramTypeKind.Interface;
            if (type.IsEnum)
                return DiagramTypeKind.Enum;
            if (type.IsValueType)
                return DiagramTypeKind.Struct;

            // Records get a compiler-generated clone method.
            return type.GetMethod("<Clone>$", DeclaredMembers) != null ? DiagramTypeKind.Record : DiagramTypeKind.Class;
        }

        /// <summary>The base class worth showing: none for object, ValueType and Enum.</summary>
        public static Type BaseTypeOf(Type type)
        {
            if (type.IsInterface || type.IsValueType)
                return null;

            var baseType = type.BaseType;
            return baseType == null || baseType == typeof(object) ? null : baseType;
        }

        /// <summary>Interfaces the type names itself, not the ones it gets from its base class or other interfaces.</summary>
        public static List<Type> DeclaredInterfaces(Type type)
        {
            var all = type.GetInterfaces();
            var inherited = new HashSet<Type>();

            var baseType = type.BaseType;
            if (baseType != null)
            {
                foreach (var iface in baseType.GetInterfaces())
                    inherited.Add(iface);
            }

            foreach (var iface in all)
            {
                foreach (var parent in iface.GetInterfaces())
                    inherited.Add(parent);
            }

            return all.Where(iface => !inherited.Contains(iface)).ToList();
        }

        public static bool IsCompilerGenerated(MemberInfo member)
        {
            return member.Name.StartsWith("<", StringComparison.Ordinal)
                || member.IsDefined(typeof(CompilerGeneratedAttribute), false);
        }

        private static string OuterName(Type type)
        {
            var names = new List<string>();
            var outer = type.DeclaringType;
            while (outer != null)
            {
                names.Insert(0, TypeNameFormatter.SimpleName(outer));
                outer = outer.DeclaringType;
            }

            return string.Join(".", names);
        }

        private static void ReadFields(Type type, DiagramTypeModel model)
        {
            var eventNames = new HashSet<string>(type.GetEvents(DeclaredMembers).Select(e => e.Name));

            foreach (var field in type.GetFields(DeclaredMembers))
            {
                if (IsCompilerGenerated(field) || eventNames.Contains(field.Name))
                    continue;

                model.Fields.Add(new DiagramFieldModel
                {
                    Name = field.Name,
                    Type = TypeNameFormatter.Format(field.FieldType),
                    Visibility = Visibility(field.IsPublic, field.IsPrivate, field.IsFamily || field.IsFamilyOrAssembly || field.IsFamilyAndAssembly),
                    IsStatic = field.IsStatic,
                    IsSerialized = IsSerialized(field)
                });
            }
        }

        private static bool IsSerialized(FieldInfo field)
        {
            if (field.IsStatic || field.IsInitOnly || field.IsLiteral)
                return false;

            if (field.IsDefined(typeof(SerializeReference), false) || field.IsDefined(typeof(SerializeField), false))
                return true;

            return field.IsPublic && !field.IsNotSerialized;
        }

        private static void ReadProperties(Type type, DiagramTypeModel model)
        {
            foreach (var property in type.GetProperties(DeclaredMembers))
            {
                // Indexers and explicit interface implementations ("IFoo.Bar") stay out, like in a class diagram tool.
                if (property.GetIndexParameters().Length > 0 || property.Name.Contains("."))
                    continue;

                var accessors = new[] { property.GetGetMethod(true), property.GetSetMethod(true) }.Where(m => m != null).ToArray();
                if (accessors.Length == 0 || accessors.All(IsCompilerGenerated) && property.Name == "EqualityContract")
                    continue;

                model.Properties.Add(new DiagramPropertyModel
                {
                    Name = property.Name,
                    Type = TypeNameFormatter.Format(property.PropertyType),
                    Visibility = MostVisible(accessors),
                    IsStatic = accessors[0].IsStatic
                });
            }
        }

        private static void ReadEvents(Type type, DiagramTypeModel model)
        {
            foreach (var evt in type.GetEvents(DeclaredMembers))
            {
                var add = evt.GetAddMethod(true);
                if (add == null || evt.Name.Contains("."))
                    continue;

                model.Events.Add(new DiagramEventModel
                {
                    Name = evt.Name,
                    Type = TypeNameFormatter.Format(evt.EventHandlerType),
                    Visibility = MostVisible(new MethodBase[] { add }),
                    IsStatic = add.IsStatic
                });
            }
        }

        private static void ReadMethods(Type type, DiagramTypeModel model)
        {
            foreach (var method in type.GetMethods(DeclaredMembers))
            {
                // Accessors, operators, lambdas, local functions, record plumbing and explicit implementations.
                if (method.IsSpecialName || IsCompilerGenerated(method) || method.Name.Contains(".") || method.Name == "Finalize")
                    continue;

                string name = method.Name;
                if (method.IsGenericMethodDefinition)
                    name += "<" + string.Join(", ", method.GetGenericArguments().Select(argument => argument.Name)) + ">";

                model.Methods.Add(new DiagramMethodModel
                {
                    Name = name,
                    ReturnType = TypeNameFormatter.Format(method.ReturnType),
                    Visibility = MostVisible(new MethodBase[] { method }),
                    IsStatic = method.IsStatic,
                    IsAbstract = method.IsAbstract && !type.IsInterface,
                    Parameters = method.GetParameters().Select(ReadParameter).ToList()
                });
            }
        }

        private static DiagramParameterModel ReadParameter(ParameterInfo parameter)
        {
            string type = TypeNameFormatter.Format(parameter.ParameterType);

            if (parameter.ParameterType.IsByRef)
                type = (parameter.IsOut ? "out " : parameter.IsIn ? "in " : "ref ") + type;
            else if (parameter.IsDefined(typeof(ParamArrayAttribute), false))
                type = "params " + type;

            return new DiagramParameterModel { Name = parameter.Name, Type = type };
        }

        private static string MostVisible(IEnumerable<MethodBase> methods)
        {
            var list = methods.ToList();
            return Visibility(
                list.Any(m => m.IsPublic),
                list.All(m => m.IsPrivate),
                list.Any(m => m.IsFamily || m.IsFamilyOrAssembly || m.IsFamilyAndAssembly));
        }

        private static string Visibility(bool isPublic, bool isPrivate, bool isProtected)
        {
            if (isPublic) return "+";
            if (isProtected) return "#";
            if (isPrivate) return "-";
            return "~";
        }
    }
}
