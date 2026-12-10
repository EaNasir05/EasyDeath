using System.Collections.Generic;

namespace ClassDiagramGenerator.Domain.Models
{
    public enum DiagramRelationKind
    {
        /// <summary>Extends a base class.</summary>
        Inheritance,

        /// <summary>Implements an interface.</summary>
        Realization,

        /// <summary>Holds a reference in a field or property.</summary>
        Association,

        /// <summary>Uses the other type: a parameter, a return value, a call, GetComponent&lt;T&gt;().</summary>
        Dependency
    }

    public sealed class DiagramRelationModel
    {
        public DiagramTypeModel Source;

        /// <summary>The target when it is part of the diagram; null for a type outside it (MonoBehaviour...).</summary>
        public DiagramTypeModel Target;

        /// <summary>The target's name as written in code, used when <see cref="Target"/> is null.</summary>
        public string TargetName;

        public DiagramRelationKind Kind;

        /// <summary>The source holds a collection of targets: "*" multiplicity on the target end.</summary>
        public bool IsMany;

        /// <summary>Members that create the link: "target", "Fire()", "GetComponent&lt;Weapon&gt;()".</summary>
        public List<string> Labels = new();

        public bool IsInternal => Target != null;
    }
}
