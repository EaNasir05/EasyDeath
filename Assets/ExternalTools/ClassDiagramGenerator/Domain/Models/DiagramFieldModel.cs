namespace ClassDiagramGenerator.Domain.Models
{
    public sealed class DiagramFieldModel
    {
        public string Name;
        public string Type;
        public string Visibility;

        /// <summary>Static field or constant.</summary>
        public bool IsStatic;

        /// <summary>Saved by Unity: public, or marked [SerializeField] / [SerializeReference].</summary>
        public bool IsSerialized;
    }
}
