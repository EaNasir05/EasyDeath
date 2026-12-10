namespace ClassDiagramGenerator.Domain.Models
{
    public sealed class DiagramParameterModel
    {
        public string Name;

        /// <summary>Type as written in C#, with its modifier if any: "out int", "params string[]".</summary>
        public string Type;
    }
}
