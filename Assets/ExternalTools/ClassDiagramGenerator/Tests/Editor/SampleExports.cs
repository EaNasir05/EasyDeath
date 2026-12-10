using System;
using System.IO;
using System.Linq;
using ClassDiagramGenerator.Application;
using ClassDiagramGenerator.Infrastructure.Analysis;
using ClassDiagramGenerator.Infrastructure.Export;
using UnityEditor;
using UnityEngine;

namespace ClassDiagramGenerator.Tests
{
    /// <summary>
    /// Development only: writes the exports of two sample selections, to look at them outside Unity.
    /// Unity.exe -batchmode -quit -projectPath ... -executeMethod ClassDiagramGenerator.Tests.SampleExports.Run -cdgOut C:\some\folder
    /// </summary>
    public static class SampleExports
    {
        public static void Run()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(arguments, "-cdgOut");
            if (index < 0 || index + 1 >= arguments.Length)
                throw new ArgumentException("Pass -cdgOut <folder>.");

            string folder = arguments[index + 1];
            Directory.CreateDirectory(folder);

            string fixture = AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets("AnalyzerFixtures t:MonoScript").Single());
            Export(new[] { fixture }, Path.Combine(folder, "fixtures"));

            string[] tool = AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets/ClassDiagramGenerator" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !path.Contains("/Tests/"))
                .ToArray();
            Export(tool, Path.Combine(folder, "cdg"));
        }

        private static void Export(string[] scripts, string basePath)
        {
            var result = new DiagramGenerationService(new ReflectionDiagramAnalyzer()).Generate(new GenerateDiagramRequest
            {
                SelectedScriptPaths = scripts.ToList(),
                IncludeAssociations = true,
                IncludeDependencies = true
            });

            if (!result.Success)
                throw new InvalidOperationException(result.StatusMessage);

            File.WriteAllText(basePath + ".svg", new SvgExporter().Export(result.Model));
            File.WriteAllText(basePath + "-compact.svg", new SvgExporter().Export(result.Model, showMembers: false));
            File.WriteAllText(basePath + ".puml", new PlantUmlExporter().Export(result.Model));
            File.WriteAllText(basePath + ".md", new MermaidExporter().Export(result.Model, markdownBlock: true));

            Debug.Log($"[SampleExports] {basePath}: {result.TypeCount} types, {result.LinkCount} links, {result.TextFallbackCount} read from text.");
        }
    }
}
