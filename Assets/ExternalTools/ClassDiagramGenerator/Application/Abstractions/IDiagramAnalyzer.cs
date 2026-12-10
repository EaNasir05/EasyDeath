using System.Collections.Generic;
using ClassDiagramGenerator.Domain.Models;

namespace ClassDiagramGenerator.Application.Abstractions
{
    public interface IDiagramAnalyzer
    {
        DiagramAnalysis Analyze(IReadOnlyList<string> scriptPaths, DiagramAnalysisOptions options);
    }

    public sealed class DiagramAnalysisOptions
    {
        /// <summary>Links from fields and properties.</summary>
        public bool IncludeAssociations = true;

        /// <summary>Links from parameters, return values, calls and GetComponent&lt;T&gt;().</summary>
        public bool IncludeDependencies = true;
    }

    public sealed class DiagramAnalysis
    {
        public DiagramModel Model = new();
        public List<string> Warnings = new();

        /// <summary>Files read from their text because they are not compiled yet (or do not compile).</summary>
        public List<string> TextFallbackFiles = new();
    }
}
