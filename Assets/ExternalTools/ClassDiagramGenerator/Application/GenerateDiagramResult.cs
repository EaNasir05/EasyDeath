using System.Collections.Generic;
using ClassDiagramGenerator.Domain.Models;

namespace ClassDiagramGenerator.Application
{
    public sealed class GenerateDiagramResult
    {
        public bool Success { get; set; }
        public string StatusMessage { get; set; }

        /// <summary>Unused since 3.0.0: exporters turn <see cref="Model"/> into text.</summary>
        public string PlantUmlText { get; set; }

        public int TypeCount { get; set; }
        public IReadOnlyList<string> Warnings { get; set; }

        // ----- Since 3.0.0 -----

        public DiagramModel Model { get; set; }

        /// <summary>Links between two types of the diagram (links to MonoBehaviour and the like are not counted).</summary>
        public int LinkCount { get; set; }

        /// <summary>Scripts read from their text because they are not compiled yet.</summary>
        public int TextFallbackCount { get; set; }
    }
}
