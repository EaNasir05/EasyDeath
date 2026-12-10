using System.Collections.Generic;
using ClassDiagramGenerator.Domain.Models;

namespace ClassDiagramGenerator.Application.Abstractions
{
    public interface IPlantUmlExporter
    {
        string Export(IReadOnlyList<DiagramTypeModel> types, bool includeAssociations);

        /// <summary>Since 3.0.0: exports a diagram whose links are already known.</summary>
        string Export(DiagramModel model);
    }
}
