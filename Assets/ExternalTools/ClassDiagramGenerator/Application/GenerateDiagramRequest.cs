using System.Collections.Generic;

namespace ClassDiagramGenerator.Application
{
    public sealed class GenerateDiagramRequest
    {
        public IReadOnlyList<string> SelectedScriptPaths { get; set; }

        /// <summary>Links from fields and properties.</summary>
        public bool IncludeAssociations { get; set; } = true;

        /// <summary>Since 3.0.0: links from parameters, return values, calls and GetComponent&lt;T&gt;().</summary>
        public bool IncludeDependencies { get; set; } = true;
    }
}
