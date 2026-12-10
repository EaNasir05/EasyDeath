using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using ClassDiagramGenerator.Application.Abstractions;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Parsing;
using CompilationPipeline = UnityEditor.Compilation.CompilationPipeline;

namespace ClassDiagramGenerator.Infrastructure.Analysis
{
    /// <summary>
    /// Builds a diagram from the compiled scripts: the source file only says which types it declares,
    /// reflection gives their members and the IL gives the calls. A file that is not compiled yet is read
    /// from its text instead, with a warning, so the diagram is never empty for that reason alone.
    /// </summary>
    public sealed class ReflectionDiagramAnalyzer : IDiagramAnalyzer
    {
        public DiagramAnalysis Analyze(IReadOnlyList<string> scriptPaths, DiagramAnalysisOptions options)
        {
            options ??= new DiagramAnalysisOptions();
            var analysis = new DiagramAnalysis();
            var reflected = new Dictionary<Type, DiagramTypeModel>();
            var reflectedOrder = new List<DiagramTypeModel>();
            var fromText = new List<DiagramTypeModel>();
            var assemblies = LoadedAssembliesByName();

            foreach (string path in scriptPaths ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(path))
                    continue;

                if (!File.Exists(path))
                {
                    analysis.Warnings.Add($"Missing file: {path}");
                    continue;
                }

                string source = File.ReadAllText(path, Encoding.UTF8);
                var declared = SourceTypeLocator.Locate(source);
                if (declared.Count == 0)
                    continue; // Only delegates, attributes or nothing at all: no box to draw.

                var assembly = FindAssembly(path, assemblies);
                var missing = new List<DeclaredType>();

                foreach (var declaration in declared)
                {
                    var type = assembly != null
                        ? assembly.GetType(declaration.MetadataName, false)
                        : FindAnywhere(declaration.MetadataName, assemblies);
                    if (type == null)
                    {
                        missing.Add(declaration);
                        continue;
                    }

                    if (reflected.ContainsKey(type))
                        continue; // A partial type seen in an earlier file.

                    var model = ReflectionTypeReader.Read(type);
                    model.Summary = declaration.Summary;
                    model.AssetPath = path;
                    model.SourceLine = declaration.Line;
                    reflected[type] = model;
                    reflectedOrder.Add(model);
                }

                if (missing.Count > 0)
                {
                    fromText.AddRange(ReadFromText(source, path, missing));
                    analysis.TextFallbackFiles.Add(path);
                    analysis.Warnings.Add($"Not compiled yet, read from its text (less precise): {path}");
                }
            }

            var types = reflectedOrder.Concat(fromText).ToList();
            var builder = new RelationBuilder();
            var relationOptions = new RelationOptions
            {
                IncludeAssociations = options.IncludeAssociations,
                IncludeDependencies = options.IncludeDependencies
            };

            builder.AddFromReflection(reflected, relationOptions);
            if (fromText.Count > 0)
                builder.AddFromNames(fromText, types, relationOptions);

            analysis.Model.Types = types;
            analysis.Model.Relations = builder.Build(types);
            return analysis;
        }

        private static IEnumerable<DiagramTypeModel> ReadFromText(string source, string path, List<DeclaredType> missing)
        {
            var wanted = new HashSet<string>(missing.Select(declaration => declaration.Name));
            var lines = missing.ToDictionary(declaration => declaration.Name, declaration => declaration.Line);

            foreach (var type in new RegexClassDiagramParser().ParseFile(source))
            {
                if (!wanted.Remove(type.Name))
                    continue;

                type.AssetPath = path;
                type.SourceLine = lines[type.Name];
                yield return type;
            }
        }

        private static Dictionary<string, Assembly> LoadedAssembliesByName()
        {
            var result = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic)
                    continue;

                string name = assembly.GetName().Name;
                if (!result.ContainsKey(name))
                    result[name] = assembly;
            }

            return result;
        }

        private static Assembly FindAssembly(string scriptPath, Dictionary<string, Assembly> assemblies)
        {
            string assemblyName;
            try
            {
                assemblyName = CompilationPipeline.GetAssemblyNameFromScriptPath(scriptPath);
            }
            catch (Exception)
            {
                return null;
            }

            if (string.IsNullOrEmpty(assemblyName))
                return null;

            if (assemblyName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                assemblyName = assemblyName.Substring(0, assemblyName.Length - 4);

            return assemblies.TryGetValue(assemblyName, out var assembly) ? assembly : null;
        }

        /// <summary>Only for scripts Unity cannot place in an assembly: looks the type up in every loaded assembly.</summary>
        private static Type FindAnywhere(string metadataName, Dictionary<string, Assembly> assemblies)
        {
            foreach (var assembly in assemblies.Values)
            {
                Type type;
                try
                {
                    type = assembly.GetType(metadataName, false);
                }
                catch (Exception)
                {
                    continue;
                }

                if (type != null)
                    return type;
            }

            return null;
        }
    }
}
