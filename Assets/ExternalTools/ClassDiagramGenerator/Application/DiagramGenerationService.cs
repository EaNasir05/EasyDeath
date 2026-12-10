using System;
using System.Linq;
using ClassDiagramGenerator.Application.Abstractions;

namespace ClassDiagramGenerator.Application
{
    /// <summary>Scripts in, diagram model out. Turning the model into a file is the exporters' job.</summary>
    public sealed class DiagramGenerationService
    {
        private readonly IDiagramAnalyzer _analyzer;

        public DiagramGenerationService(IDiagramAnalyzer analyzer)
        {
            _analyzer = analyzer ?? throw new ArgumentNullException(nameof(analyzer));
        }

        public GenerateDiagramResult Generate(GenerateDiagramRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            if (request.SelectedScriptPaths == null || request.SelectedScriptPaths.Count == 0)
            {
                return new GenerateDiagramResult
                {
                    Success = false,
                    StatusMessage = "No scripts selected.",
                    Warnings = Array.Empty<string>()
                };
            }

            var analysis = _analyzer.Analyze(request.SelectedScriptPaths, new DiagramAnalysisOptions
            {
                IncludeAssociations = request.IncludeAssociations,
                IncludeDependencies = request.IncludeDependencies
            });

            int typeCount = analysis.Model.Types.Count;
            if (typeCount == 0)
            {
                return new GenerateDiagramResult
                {
                    Success = false,
                    StatusMessage = "The included scripts declare no class, struct, interface or enum.",
                    Model = analysis.Model,
                    Warnings = analysis.Warnings
                };
            }

            return new GenerateDiagramResult
            {
                Success = true,
                StatusMessage = $"Diagram ready. Types: {typeCount}",
                Model = analysis.Model,
                TypeCount = typeCount,
                LinkCount = analysis.Model.Relations.Count(r => r.Target != null),
                TextFallbackCount = analysis.TextFallbackFiles.Count,
                Warnings = analysis.Warnings
            };
        }
    }
}
