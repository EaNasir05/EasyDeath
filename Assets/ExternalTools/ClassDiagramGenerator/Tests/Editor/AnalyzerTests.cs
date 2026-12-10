using System.IO;
using System.Linq;
using System.Xml;
using ClassDiagramGenerator.Application.Abstractions;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Analysis;
using ClassDiagramGenerator.Infrastructure.Export;
using ClassDiagramGenerator.Infrastructure.Generation;
using ClassDiagramGenerator.Infrastructure.Import;
using ClassDiagramGenerator.Infrastructure.Layout;
using NUnit.Framework;
using UnityEditor;

namespace ClassDiagramGenerator.Tests
{
    /// <summary>The 3.0 engine on real compiled types (Fixtures/AnalyzerFixtures.cs), then every export of its model.</summary>
    public sealed class AnalyzerTests
    {
        private static DiagramModel _model;
        private static string _fixturePath;

        [OneTimeSetUp]
        public void AnalyzeFixtures()
        {
            string guid = AssetDatabase.FindAssets("AnalyzerFixtures t:MonoScript").Single();
            _fixturePath = AssetDatabase.GUIDToAssetPath(guid);

            var analysis = new ReflectionDiagramAnalyzer().Analyze(new[] { _fixturePath }, new DiagramAnalysisOptions());
            Assert.That(analysis.TextFallbackFiles, Is.Empty, "The fixtures are compiled: nothing should be read from text.");
            _model = analysis.Model;
        }

        private static DiagramTypeModel Type(string name) => _model.Types.Single(t => t.Name == name);

        private static DiagramRelationModel Link(string source, string target) =>
            _model.Relations.SingleOrDefault(r => r.Source.Name == source && r.Target != null && r.Target.Name == target
                && (r.Kind == DiagramRelationKind.Association || r.Kind == DiagramRelationKind.Dependency));

        // ---------- Types and members ----------

        [Test]
        public void FindsEveryDeclaredType()
        {
            Assert.That(_model.Types.Select(t => t.Name), Is.EquivalentTo(new[]
            {
                "IDamageable", "Faction", "Unit", "Soldier", "Weapon", "Squad", "Radar", "DamageInfo", "Repository", "Bystander", "Armory"
            }));
            Assert.That(_model.Types.All(t => t.Namespace == "ClassDiagramGenerator.Tests.Fixtures"), Is.True);
        }

        [Test]
        public void ReadsKinds()
        {
            Assert.That(Type("IDamageable").EffectiveKind, Is.EqualTo(DiagramTypeKind.Interface));
            Assert.That(Type("Faction").EffectiveKind, Is.EqualTo(DiagramTypeKind.Enum));
            Assert.That(Type("Faction").EnumValues, Is.EqualTo(new[] { "Player", "Enemy", "Neutral" }));
            Assert.That(Type("DamageInfo").EffectiveKind, Is.EqualTo(DiagramTypeKind.Struct));
            Assert.That(Type("Squad").IsStatic, Is.True);
            Assert.That(Type("Unit").IsAbstract, Is.True);
            Assert.That(Type("Soldier").IsAbstract, Is.False);
            Assert.That(Type("Repository").GenericParameters, Is.EqualTo(new[] { "T" }));
            Assert.That(Type("Repository").DisplayName, Is.EqualTo("Repository<T>"));
        }

        [Test]
        public void ReadsTheMembersTheRegexParserMissed()
        {
            var unit = Type("Unit");

            var speed = unit.Fields.Single(f => f.Name == "speed");
            Assert.That(speed.Visibility, Is.EqualTo("-"));
            Assert.That(speed.Type, Is.EqualTo("float"));
            Assert.That(speed.IsSerialized, Is.True, "[SerializeField] private float speed;");

            Assert.That(unit.Fields.Single(f => f.Name == "health").Visibility, Is.EqualTo("#"));
            Assert.That(unit.Fields.Single(f => f.Name == "Count").IsStatic, Is.True);
            Assert.That(unit.Fields.Any(f => f.Name == "Died"), Is.False, "An event is not a field.");

            Assert.That(unit.Events.Single().Name, Is.EqualTo("Died"));
            Assert.That(unit.Events.Single().Type, Is.EqualTo("Action<Unit>"));
            Assert.That(unit.Properties.Single().Name, Is.EqualTo("Faction"));
            Assert.That(unit.Properties.Single().Visibility, Is.EqualTo("+"));

            Assert.That(unit.Methods.Select(m => m.Name), Is.EquivalentTo(new[] { "Attack", "TakeDamage", "Update" }));
            Assert.That(unit.Methods.Single(m => m.Name == "Attack").IsAbstract, Is.True);
            Assert.That(unit.Methods.Single(m => m.Name == "Update").Visibility, Is.EqualTo("-"), "void Update() has no modifier.");

            var soldier = Type("Soldier");
            Assert.That(soldier.Fields.Single(f => f.Name == "weapons").Type, Is.EqualTo("List<Weapon>"));
            Assert.That(soldier.Fields.Single(f => f.Name == "_hits").Type, Is.EqualTo("Dictionary<string, DamageInfo>"));
            Assert.That(soldier.Methods.Select(m => m.Name), Is.EquivalentTo(new[] { "Attack", "Patrol" }), "No lambda or iterator plumbing.");
        }

        [Test]
        public void KeepsTheSourceLocationAndSummary()
        {
            var unit = Type("Unit");
            Assert.That(unit.AssetPath, Is.EqualTo(_fixturePath));

            string declaration = File.ReadAllLines(_fixturePath)[unit.SourceLine - 1];
            StringAssert.Contains("class Unit", declaration);

            Assert.That(Type("IDamageable").Summary, Is.EqualTo("Something that can be hurt."));
        }

        // ---------- Links ----------

        [Test]
        public void Parents_InsideAndOutsideTheDiagram()
        {
            var unitParents = _model.Relations.Where(r => r.Source.Name == "Unit" && r.Kind <= DiagramRelationKind.Realization).ToList();

            Assert.That(unitParents.Single(r => r.Kind == DiagramRelationKind.Inheritance).Target, Is.Null);
            Assert.That(unitParents.Single(r => r.Kind == DiagramRelationKind.Inheritance).TargetName, Is.EqualTo("MonoBehaviour"));
            Assert.That(unitParents.Single(r => r.Kind == DiagramRelationKind.Realization).Target, Is.SameAs(Type("IDamageable")));

            var soldierParent = _model.Relations.Single(r => r.Source.Name == "Soldier" && r.Kind == DiagramRelationKind.Inheritance);
            Assert.That(soldierParent.Target, Is.SameAs(Type("Unit")));
        }

        [Test]
        public void Collections_AreAssociationsWithMany()
        {
            var weapons = Link("Soldier", "Weapon");
            Assert.That(weapons.Kind, Is.EqualTo(DiagramRelationKind.Association));
            Assert.That(weapons.IsMany, Is.True);
            Assert.That(weapons.Labels, Does.Contain("weapons"));

            var hits = Link("Soldier", "DamageInfo");
            Assert.That(hits.IsMany, Is.True, "Dictionary<string, DamageInfo>");

            var source = Link("DamageInfo", "Unit");
            Assert.That(source.Kind, Is.EqualTo(DiagramRelationKind.Association));
            Assert.That(source.IsMany, Is.False);
        }

        [Test]
        public void Calls_AreReadFromTheCompiledCode()
        {
            Assert.That(Link("Soldier", "Weapon").Labels, Does.Contain("GetComponent<Weapon>()").And.Contain("Fire()"));
            Assert.That(Link("Soldier", "Squad").Kind, Is.EqualTo(DiagramRelationKind.Dependency));
            Assert.That(Link("Soldier", "Squad").Labels, Is.EqualTo(new[] { "Register()" }));
            Assert.That(Link("Soldier", "Radar").Labels, Is.EqualTo(new[] { "Ping()" }), "Calls inside an iterator count for the type.");
            Assert.That(Link("Squad", "Unit").Labels, Is.EqualTo(new[] { "Register(unit)" }));
            Assert.That(Link("Armory", "Weapon").Labels, Is.EqualTo(new[] { "_spare", "Init()" }));
        }

        [Test]
        public void Calls_NeverLinkByNameAlone()
        {
            Assert.That(_model.Relations.Any(r => r.Target != null && r.Target.Name == "Bystander"), Is.False,
                "Armory calls Weapon.Init(), not Bystander.Init().");
            Assert.That(Link("Soldier", "Unit"), Is.Null, "Using inherited members adds no arrow next to the inheritance one.");
        }

        // ---------- Exports ----------

        [Test]
        public void PlantUml_WritesTheNewConstructs()
        {
            string uml = new PlantUmlExporter().Export(_model);

            StringAssert.Contains("abstract class Unit {", uml);
            StringAssert.Contains("enum Faction {", uml);
            StringAssert.Contains("struct DamageInfo {", uml);
            StringAssert.Contains("class Squad <<static>> {", uml);
            StringAssert.Contains("class Repository<T> {", uml);
            StringAssert.Contains("+ {static} Count : int", uml);
            StringAssert.Contains("+ <<event>> Died : Action<Unit>", uml);
            StringAssert.Contains("+ {abstract} Attack() : void", uml);
            StringAssert.Contains("MonoBehaviour <|-- ClassDiagramGenerator.Tests.Fixtures.Unit", uml);
            StringAssert.Contains("ClassDiagramGenerator.Tests.Fixtures.Soldier --> \"*\" ClassDiagramGenerator.Tests.Fixtures.Weapon : weapons", uml);
            StringAssert.Contains("ClassDiagramGenerator.Tests.Fixtures.Soldier ..> ClassDiagramGenerator.Tests.Fixtures.Radar : Ping()", uml);
        }

        [Test]
        public void PlantUml_RoundTripsToCompilableSkeletons()
        {
            var imported = new PlantUmlDiagramImporter().Import(new PlantUmlExporter().Export(_model));

            var faction = imported.Single(t => t.Name == "Faction");
            Assert.That(faction.EnumValues, Is.EqualTo(new[] { "Player", "Enemy", "Neutral" }));
            StringAssert.Contains("public enum Faction", CSharpSkeletonGenerator.BuildFileContent(faction));

            string squad = CSharpSkeletonGenerator.BuildFileContent(imported.Single(t => t.Name == "Squad"));
            StringAssert.Contains("public static class Squad", squad);
            StringAssert.Contains("public static void Register(Unit unit)", squad);

            string unit = CSharpSkeletonGenerator.BuildFileContent(imported.Single(t => t.Name == "Unit"), imported);
            StringAssert.Contains("using System;", unit);
            StringAssert.Contains("using UnityEngine;", unit);
            StringAssert.Contains("public abstract class Unit : MonoBehaviour, IDamageable", unit);
            StringAssert.Contains("public abstract void Attack();", unit);
            StringAssert.Contains("public event Action<Unit> Died;", unit);
            StringAssert.Contains("public static int Count;", unit);

            // Soldier derives from the abstract Unit: its Attack must say override.
            string soldier = CSharpSkeletonGenerator.BuildFileContent(imported.Single(t => t.Name == "Soldier"), imported);
            StringAssert.Contains("public class Soldier : Unit", soldier);
            StringAssert.Contains("public override void Attack()", soldier);
            StringAssert.Contains("using System.Collections;", soldier);
            StringAssert.Contains("using System.Collections.Generic;", soldier);

            string repository = CSharpSkeletonGenerator.BuildFileContent(imported.Single(t => t.Name == "Repository"));
            StringAssert.Contains("public class Repository<T>", repository);

            StringAssert.Contains("public struct DamageInfo", CSharpSkeletonGenerator.BuildFileContent(imported.Single(t => t.Name == "DamageInfo")));
        }

        [Test]
        public void Mermaid_UsesItsOwnSyntax()
        {
            string mermaid = new MermaidExporter().Export(_model, markdownBlock: true);

            StringAssert.StartsWith("```mermaid", mermaid);
            StringAssert.Contains("classDiagram", mermaid);
            StringAssert.Contains("class Unit {", mermaid);
            StringAssert.Contains("<<abstract>>", mermaid);
            StringAssert.Contains("<<enumeration>>", mermaid);
            StringAssert.Contains("class Repository~T~ {", mermaid);
            StringAssert.Contains("+List~Weapon~ weapons", mermaid);
            StringAssert.Contains("Unit <|-- Soldier", mermaid);
            StringAssert.Contains("Soldier --> \"*\" Weapon : weapons", mermaid);
            StringAssert.Contains("Soldier ..> Radar : Ping()", mermaid);
        }

        [Test]
        public void Svg_IsValidXmlWithEveryType()
        {
            string svg = new SvgExporter().Export(_model);

            var document = new XmlDocument();
            document.LoadXml(svg);
            Assert.That(document.DocumentElement.Name, Is.EqualTo("svg"));

            foreach (var type in _model.Types)
                StringAssert.Contains(">" + System.Security.SecurityElement.Escape(type.DisplayName) + "<", svg);
        }

        [Test]
        public void Layout_PutsParentsAboveChildrenWithoutOverlap()
        {
            var layout = DiagramLayoutEngine.Run(_model, type => SvgExporter.Measure(DiagramNodeContent.Build(type, _model, true)));

            var unit = layout.NodeOf(Type("Unit"));
            var soldier = layout.NodeOf(Type("Soldier"));
            Assert.That(unit.Rect.yMax, Is.LessThan(soldier.Rect.yMin));

            var nodes = layout.Nodes;
            for (int i = 0; i < nodes.Count; i++)
            {
                for (int j = i + 1; j < nodes.Count; j++)
                    Assert.That(nodes[i].Rect.Overlaps(nodes[j].Rect), Is.False, $"{nodes[i].Type.Name} overlaps {nodes[j].Type.Name}");
            }

            var treeEdge = layout.Edges.Single(e => e.From == soldier && e.To == unit);
            Assert.That(treeEdge.IsTreeEdge, Is.True);
        }

        [Test]
        public void Layout_PutsTypesWithoutLinksBelowTheOthers()
        {
            var layout = DiagramLayoutEngine.Run(_model, type => SvgExporter.Measure(DiagramNodeContent.Build(type, _model, true)));

            var alone = new[] { "Bystander", "Repository" };
            float linkedBottom = layout.Nodes.Where(node => !alone.Contains(node.Type.Name)).Max(node => node.Rect.yMax);

            foreach (string name in alone)
                Assert.That(layout.NodeOf(Type(name)).Rect.yMin, Is.GreaterThan(linkedBottom), $"{name} sits among the linked types.");
        }

        [Test]
        public void Layout_IsTheSameEveryTime()
        {
            DiagramLayout Run() => DiagramLayoutEngine.Run(_model, type => SvgExporter.Measure(DiagramNodeContent.Build(type, _model, true)));

            var first = Run();
            var second = Run();
            Assert.That(second.Nodes.Select(node => node.Rect), Is.EqualTo(first.Nodes.Select(node => node.Rect)));
            Assert.That(second.Edges.Select(edge => edge.LabelPosition), Is.EqualTo(first.Edges.Select(edge => edge.LabelPosition)));
        }
    }
}
