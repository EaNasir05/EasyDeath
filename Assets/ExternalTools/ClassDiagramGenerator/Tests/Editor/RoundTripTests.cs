using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassDiagramGenerator.Domain.Models;
using ClassDiagramGenerator.Infrastructure.Export;
using ClassDiagramGenerator.Infrastructure.Generation;
using ClassDiagramGenerator.Infrastructure.Import;
using ClassDiagramGenerator.Infrastructure.Parsing;
using NUnit.Framework;

namespace ClassDiagramGenerator.Tests
{
    /// <summary>C# → PlantUML → C# skeleton round trip.</summary>
    public sealed class RoundTripTests
    {
        private const string PlayerSource = @"
using UnityEngine;

namespace Game.Core
{
    public class Player : MonoBehaviour, IDamageable
    {
        public Enemy target;
        public int health;

        public void TakeDamage(int amount) { health -= amount; }
        public int Compute(Enemy other) { return 0; }
    }

    public class Enemy
    {
        public int damage;
    }

    public interface IDamageable
    {
    }
}";

        private static List<DiagramTypeModel> ParsePlayerSource()
        {
            return new RegexClassDiagramParser().ParseFile(PlayerSource).ToList();
        }

        private static string Export(IReadOnlyList<DiagramTypeModel> types)
        {
            return new PlantUmlExporter().Export(types, includeAssociations: true);
        }

        // ---------- Parsing ----------

        [Test]
        public void Parser_DetectsMethodsThatHaveABody()
        {
            var player = ParsePlayerSource().Single(t => t.Name == "Player");

            Assert.That(player.Methods.Select(m => m.Name), Is.EqualTo(new[] { "TakeDamage", "Compute" }));
            Assert.That(player.Methods[1].Parameters.Single().Type, Is.EqualTo("Enemy"));
        }

        [Test]
        public void Parser_DetectsAutoPropertiesButNotNestedTypeMembers()
        {
            const string source = @"
public class Shop
{
    public int Gold { get; private set; }
    public string Name { get; set; }

    public void Restock()
    {
        int local = 3;
    }

    public class Receipt
    {
        public int Total { get; set; }
        public float tax;
    }
}";

            var shop = new RegexClassDiagramParser().ParseFile(source).Single(t => t.Name == "Shop");

            Assert.That(shop.Properties.Select(p => p.Name), Is.EqualTo(new[] { "Gold", "Name" }));
            Assert.That(shop.Fields, Is.Empty);
            Assert.That(shop.Methods.Select(m => m.Name), Is.EqualTo(new[] { "Restock" }));
        }

        [Test]
        public void Parser_OverriddenMethodIsNotReportedAsACallToTheBaseClass()
        {
            const string source = @"
public abstract class Character
{
    public abstract void Attack();
}

public class Enemy : Character
{
    public override void Attack() { }
}";

            var types = new RegexClassDiagramParser().ParseFile(source).ToList();
            string uml = Export(types);

            StringAssert.DoesNotContain("Enemy --> Character", uml);
        }

        // ---------- Export ----------

        [Test]
        public void Export_WrapsTypesInTheirNamespaceBlock()
        {
            string uml = Export(ParsePlayerSource());

            StringAssert.Contains("namespace Game.Core {", uml);
            StringAssert.Contains("    class Player {", uml);
        }

        [Test]
        public void Export_ReferencesDiagramTypesByQualifiedName()
        {
            string uml = Export(ParsePlayerSource());

            StringAssert.Contains("MonoBehaviour <|-- Game.Core.Player", uml);
            StringAssert.Contains("Game.Core.IDamageable <|.. Game.Core.Player", uml);
            StringAssert.Contains("Game.Core.Player --> Game.Core.Enemy : target, Compute(other)", uml);
        }

        [Test]
        public void Export_KeepsGlobalTypesOutsideNamespaceBlocks()
        {
            var global = new DiagramTypeModel { Name = "Bootstrap", Namespace = string.Empty };

            string uml = Export(new[] { global });

            StringAssert.DoesNotContain("namespace", uml);
            StringAssert.Contains("class Bootstrap {", uml);
        }

        // ---------- Import ----------

        [Test]
        public void Import_RestoresNamespacesFromExport()
        {
            var imported = new PlantUmlDiagramImporter().Import(Export(ParsePlayerSource()));

            Assert.That(imported.Select(t => t.Name), Is.EquivalentTo(new[] { "Player", "Enemy", "IDamageable" }));
            Assert.That(imported.All(t => t.Namespace == "Game.Core"), Is.True);
        }

        [Test]
        public void Import_RestoresInheritanceRelativeToTheNamespace()
        {
            var imported = new PlantUmlDiagramImporter().Import(Export(ParsePlayerSource()));
            var player = imported.Single(t => t.Name == "Player");

            Assert.That(player.BaseType, Is.EqualTo("MonoBehaviour"));
            Assert.That(player.Interfaces, Is.EqualTo(new[] { "IDamageable" }));
        }

        [Test]
        public void Import_HandlesNestedNamespaceBlocks()
        {
            const string uml = @"@startuml
namespace Game {
    namespace AI {
        class Brain {
        }
    }
    class World {
    }
}
@enduml";

            var imported = new PlantUmlDiagramImporter().Import(uml);

            Assert.That(imported.Single(t => t.Name == "Brain").Namespace, Is.EqualTo("Game.AI"));
            Assert.That(imported.Single(t => t.Name == "World").Namespace, Is.EqualTo("Game"));
        }

        // ---------- Skeleton generation ----------

        [Test]
        public void Skeleton_RoundTripKeepsNamespaceAndInheritance()
        {
            var imported = new PlantUmlDiagramImporter().Import(Export(ParsePlayerSource()));
            string code = CSharpSkeletonGenerator.BuildFileContent(imported.Single(t => t.Name == "Player"));

            StringAssert.Contains("namespace Game.Core", code);
            StringAssert.Contains("public class Player : MonoBehaviour, IDamageable", code);
            StringAssert.Contains("public Enemy target;", code);
        }

        [Test]
        public void Skeleton_ImportsTheNamespacesOfTheTypesItUses()
        {
            var item = new DiagramTypeModel { Name = "Item", Namespace = "Game.Items" };
            var bag = new DiagramTypeModel { Name = "Bag", Namespace = "Game.Core" };
            var inventory = new DiagramTypeModel
            {
                Name = "Inventory",
                Namespace = "Game.Core",
                BaseType = "MonoBehaviour",
                Fields =
                {
                    new DiagramFieldModel { Visibility = "-", Name = "items", Type = "List<Item>" },
                    new DiagramFieldModel { Visibility = "-", Name = "bag", Type = "Bag" },
                    new DiagramFieldModel { Visibility = "+", Name = "changed", Type = "Action<int>" }
                },
                Methods = { new DiagramMethodModel { Visibility = "-", Name = "Refill", ReturnType = "IEnumerator" } }
            };

            string code = CSharpSkeletonGenerator.BuildFileContent(inventory, new[] { inventory, item, bag });

            // Sorted, System first. Bag is in the file's own namespace: no using for it.
            Assert.That(UsingLines(code), Is.EqualTo(new[]
            {
                "using System;",
                "using System.Collections;",
                "using System.Collections.Generic;",
                "using Game.Items;",
                "using UnityEngine;"
            }));
        }

        [Test]
        public void Skeleton_WritesNoUsingForBuiltInTypesOrStubBodies()
        {
            var type = new DiagramTypeModel
            {
                Name = "Score",
                Namespace = "Game",
                Fields = { new DiagramFieldModel { Visibility = "+", Name = "points", Type = "int" } },
                Methods = { new DiagramMethodModel { Visibility = "+", Name = "Total", ReturnType = "int" } }
            };

            string code = CSharpSkeletonGenerator.BuildFileContent(type);

            // The stub throws System.NotImplementedException, written in full: it needs no "using System;".
            Assert.That(UsingLines(code), Is.Empty);
            StringAssert.StartsWith("namespace Game", code);
        }

        [Test]
        public void Skeleton_AliasesANameThatSystemAndUnityEngineShare()
        {
            var type = new DiagramTypeModel
            {
                Name = "Spawner",
                Fields =
                {
                    new DiagramFieldModel { Visibility = "+", Name = "spawned", Type = "Action" },
                    new DiagramFieldModel { Visibility = "+", Name = "prefab", Type = "Object" }
                }
            };

            string code = CSharpSkeletonGenerator.BuildFileContent(type);

            Assert.That(UsingLines(code), Is.EqualTo(new[]
            {
                "using System;",
                "using UnityEngine;",
                "using Object = UnityEngine.Object;"
            }));
        }

        [Test]
        public void Skeleton_OverridesTheAbstractMethodsOfItsBaseClass()
        {
            var unit = new DiagramTypeModel
            {
                Name = "Unit",
                Namespace = "Game",
                IsAbstract = true,
                Methods =
                {
                    new DiagramMethodModel { Visibility = "+", Name = "Attack", ReturnType = "void", IsAbstract = true },
                    new DiagramMethodModel
                    {
                        Visibility = "#",
                        Name = "Damage",
                        ReturnType = "int",
                        IsAbstract = true,
                        Parameters = { new DiagramParameterModel { Name = "armor", Type = "int" } }
                    },
                    new DiagramMethodModel { Visibility = "+", Name = "Move", ReturnType = "void" }
                }
            };
            var soldier = new DiagramTypeModel
            {
                Name = "Soldier",
                Namespace = "Game",
                BaseType = "Unit",
                Methods =
                {
                    new DiagramMethodModel { Visibility = "+", Name = "Attack", ReturnType = "void" },
                    new DiagramMethodModel { Visibility = "+", Name = "Move", ReturnType = "void" }
                }
            };

            string code = Lf(CSharpSkeletonGenerator.BuildFileContent(soldier, new[] { unit, soldier }));

            StringAssert.Contains("public override void Attack()", code);

            // Abstract in Unit but missing from Soldier: added, so Soldier compiles.
            StringAssert.Contains(
                "        protected override int Damage(int armor)\n" +
                "        {\n" +
                "            throw new System.NotImplementedException();\n" +
                "        }\n", code);

            // Not abstract, and the diagram does not record "virtual": no override.
            StringAssert.Contains("public void Move()", code);
        }

        [Test]
        public void Skeleton_FollowsAbstractMethodsDownTheBaseClasses()
        {
            var fire = new DiagramMethodModel { Visibility = "+", Name = "Fire", ReturnType = "void", IsAbstract = true };
            var weapon = new DiagramTypeModel { Name = "Weapon", IsAbstract = true, Methods = { fire } };
            var gun = new DiagramTypeModel { Name = "Gun", BaseType = "Weapon", IsAbstract = true, Methods = { fire } };
            var pistol = new DiagramTypeModel { Name = "Pistol", BaseType = "Gun" };
            var sniper = new DiagramTypeModel { Name = "Sniper", BaseType = "Pistol" };
            var diagram = new[] { weapon, gun, pistol, sniper };

            StringAssert.Contains("public abstract override void Fire();", CSharpSkeletonGenerator.BuildFileContent(gun, diagram));
            StringAssert.Contains("public override void Fire()", CSharpSkeletonGenerator.BuildFileContent(pistol, diagram));

            // Pistol already implements it.
            StringAssert.DoesNotContain("Fire", CSharpSkeletonGenerator.BuildFileContent(sniper, diagram));
        }

        [Test]
        public void Skeleton_OverridesAGenericBaseClassWithItsTypeArguments()
        {
            var pool = new DiagramTypeModel
            {
                Name = "Pool",
                IsAbstract = true,
                GenericParameters = { "T" },
                Methods =
                {
                    new DiagramMethodModel { Visibility = "#", Name = "Create", ReturnType = "T", IsAbstract = true },
                    new DiagramMethodModel
                    {
                        Visibility = "+",
                        Name = "Release",
                        ReturnType = "void",
                        IsAbstract = true,
                        Parameters = { new DiagramParameterModel { Name = "item", Type = "T" } }
                    }
                }
            };
            var bullets = new DiagramTypeModel
            {
                Name = "BulletPool",
                BaseType = "Pool<Bullet>",
                Methods =
                {
                    new DiagramMethodModel
                    {
                        Visibility = "+",
                        Name = "Release",
                        ReturnType = "void",
                        Parameters = { new DiagramParameterModel { Name = "item", Type = "Bullet" } }
                    }
                }
            };

            string code = CSharpSkeletonGenerator.BuildFileContent(bullets, new[] { pool, bullets });

            StringAssert.Contains("public class BulletPool : Pool<Bullet>", code);
            StringAssert.Contains("public override void Release(Bullet item)", code);
            StringAssert.Contains("protected override Bullet Create()", code);
        }

        [Test]
        public void Skeleton_StubsThrowForValuesAndStayEmptyForVoid()
        {
            var type = new DiagramTypeModel
            {
                Name = "Calculator",
                Methods =
                {
                    new DiagramMethodModel { Visibility = "+", Name = "Compute", ReturnType = "int" },
                    new DiagramMethodModel { Visibility = "-", Name = "Update", ReturnType = "void" }
                }
            };

            string code = CSharpSkeletonGenerator.BuildFileContent(type);

            StringAssert.Contains("throw new System.NotImplementedException();", code);
            StringAssert.Contains("// TODO: implement", code);
            StringAssert.DoesNotContain("return default;", code);
        }

        [Test]
        public void Skeleton_InterfaceHasNoFieldsAndNoAccessModifiers()
        {
            var type = new DiagramTypeModel
            {
                Name = "IShop",
                IsInterface = true,
                Fields = { new DiagramFieldModel { Visibility = "+", Name = "gold", Type = "int" } },
                Properties = { new DiagramPropertyModel { Visibility = "+", Name = "Stock", Type = "int" } }
            };

            string code = CSharpSkeletonGenerator.BuildFileContent(type);

            StringAssert.DoesNotContain("gold", code);
            StringAssert.Contains("    int Stock { get; set; }", code);
            StringAssert.DoesNotContain("public int Stock", code);
        }

        [Test]
        public void ExistingTypeCheck_FindsLoadedTypesOnly()
        {
            Assert.That(CSharpSkeletonGenerator.TryFindExistingType(
                "ClassDiagramGenerator.ClassDiagramGeneratorWindow", out string assembly), Is.True);
            Assert.That(assembly, Is.EqualTo("JulesTools.ClassDiagramGenerator.Editor"));

            Assert.That(CSharpSkeletonGenerator.TryFindExistingType("Game.Core.DoesNotExist", out _), Is.False);
        }

        [Test]
        public void ExistingTypeCheck_FindsGenericTypesByTheirArity()
        {
            var repository = new DiagramTypeModel
            {
                Name = "Repository",
                Namespace = "ClassDiagramGenerator.Tests.Fixtures",
                GenericParameters = { "T" }
            };

            string name = CSharpSkeletonGenerator.ReflectionName(repository);

            Assert.That(name, Is.EqualTo("ClassDiagramGenerator.Tests.Fixtures.Repository`1"));
            Assert.That(CSharpSkeletonGenerator.TryFindExistingType(name, out string assembly), Is.True);
            Assert.That(assembly, Is.EqualTo("JulesTools.ClassDiagramGenerator.Editor.Tests"));
            Assert.That(CSharpSkeletonGenerator.ReflectionName(new DiagramTypeModel { Name = "Player" }), Is.EqualTo("Player"));
        }

        [Test]
        public void ExistingFiles_ListsTheScriptsGenerateWouldReplace()
        {
            string folder = Path.Combine(Path.GetTempPath(), "CdgSkeleton_" + Guid.NewGuid().ToString("N")).Replace('\\', '/');
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllText(folder + "/Player.cs", "// Written by hand.");
                var types = new[] { new DiagramTypeModel { Name = "Player" }, new DiagramTypeModel { Name = "Enemy" } };

                Assert.That(CSharpSkeletonGenerator.ExistingFiles(types, folder), Is.EqualTo(new[] { folder + "/Player.cs" }));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static string[] UsingLines(string code)
        {
            return Lf(code).Split('\n').Where(line => line.StartsWith("using ")).ToArray();
        }

        private static string Lf(string code)
        {
            return code.Replace("\r\n", "\n");
        }
    }
}
