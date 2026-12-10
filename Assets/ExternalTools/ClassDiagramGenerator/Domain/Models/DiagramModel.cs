using System.Collections.Generic;

namespace ClassDiagramGenerator.Domain.Models
{
    /// <summary>A whole diagram: its types and the links between them. Every export and the preview read this.</summary>
    public sealed class DiagramModel
    {
        public List<DiagramTypeModel> Types = new();
        public List<DiagramRelationModel> Relations = new();
    }
}
