using System.Linq;
using ClassDiagramGenerator.Infrastructure.Analysis;
using NUnit.Framework;

namespace ClassDiagramGenerator.Tests
{
    public sealed class SourceTypeLocatorTests
    {
        [Test]
        public void NamesTypesTheWayReflectionDoes()
        {
            const string source = @"using System;

namespace Game.Core
{
    /// <summary>The <b>outer</b> one.</summary>
    [Serializable]
    public class Outer<TKey, TValue> where TKey : class, new()
    {
        public class Inner { }
        private struct Hidden { }

        void Method()
        {
            var text = ""class Fake {"";
            /* class Comment { */
            var interpolated = $""{(true ? ""}"" : ""{"")} class InString {{"";
            char brace = '{';
        }
    }

    public enum Mode { A, B }
    interface IThing { }
}";

            var types = SourceTypeLocator.Locate(source);

            Assert.That(types.Select(t => t.MetadataName), Is.EqualTo(new[]
            {
                "Game.Core.Outer`2", "Game.Core.Outer`2+Inner", "Game.Core.Outer`2+Hidden", "Game.Core.Mode", "Game.Core.IThing"
            }));

            var outer = types[0];
            Assert.That(outer.Name, Is.EqualTo("Outer"));
            Assert.That(outer.Line, Is.EqualTo(7));
            Assert.That(outer.Summary, Is.EqualTo("The outer one."));
        }

        [Test]
        public void ReadsFileScopedNamespacesAndPositionalRecords()
        {
            const string source = @"namespace Game.Score;

public record Score(int Value);

public sealed class Board
{
    public Score Best { get; set; }
}";

            var types = SourceTypeLocator.Locate(source);

            Assert.That(types.Select(t => t.MetadataName), Is.EqualTo(new[] { "Game.Score.Score", "Game.Score.Board" }));
        }

        [Test]
        public void IgnoresConstraintsAndMembersNamedLikeKeywords()
        {
            const string source = @"
public class Pool<T> where T : class
{
    public int record;
    void Use<U>() where U : struct { }
}";

            var types = SourceTypeLocator.Locate(source);

            Assert.That(types.Select(t => t.MetadataName), Is.EqualTo(new[] { "Pool`1" }));
        }
    }
}
