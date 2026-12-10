using System.Collections.Generic;

namespace ClassDiagramGenerator.Domain.Models
{
    public sealed class DiagramMethodModel
    {
        /// <summary>Includes the type parameters of a generic method: "Get&lt;T&gt;".</summary>
        public string Name;
        public string ReturnType;
        public string Visibility;
        public List<DiagramParameterModel> Parameters = new();
        public bool IsStatic;
        public bool IsAbstract;
    }
}
