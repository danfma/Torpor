using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping;
using TUnit.Assertions.Enums;
using RuntimeCascade = global::Torpor.Mapping.Cascade;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>OneToMany</c> (ADR-0009): the diagnostics TORP0033 to TORP0037 and the code generated for an
/// inverse collection.
/// </summary>
public sealed class OneToManyMappingTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public sealed class Shelf
        {
            private Guid _id;
            private readonly IList<Book> _books = new List<Book>();
            private IList<Note> _notes = new List<Note>();
        }

        public sealed class Book
        {
            private Guid _id;
            private string _title = "";
            private Reference<Shelf, Guid> _shelf;
            private Reference<Shelf, Guid> _spare;
            private Reference<Author, Guid> _author;
        }

        public sealed class Note
        {
            private Guid _id;
            private Reference<Shelf, Guid> _shelf;
        }

        public sealed class Author
        {
            private Guid _id;
        }
        """;

    private const string ShelfMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class ShelfMapping : ClassMapping<Shelf>
        {
            public ShelfMapping()
            {
                Table("shelves");
                Id<Guid>("_id");
                OneToMany<Book>("_books").Inverse("_shelf").Cascade(Cascade.All | Cascade.DeleteOrphans);
                OneToMany<Note>("_notes").Inverse("_shelf");
            }
        }
        """;

    private const string OtherMappings = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class BookMapping : ClassMapping<Book>
        {
            public BookMapping()
            {
                Table("books");
                Id<Guid>("_id");
                Field<string>("_title");
                ManyToOne<Shelf, Guid>("_shelf");
                ManyToOne<Shelf?, Guid>("_spare").Column("spare_shelf_id");
                ManyToOne<Author, Guid>("_author");
            }
        }

        public sealed class NoteMapping : ClassMapping<Note>
        {
            public NoteMapping()
            {
                Table("notes");
                Id<Guid>("_id");
                ManyToOne<Shelf, Guid>("_shelf").Column("shelf_ref");
            }
        }

        public sealed class AuthorMapping : ClassMapping<Author>
        {
            public AuthorMapping()
            {
                Table("authors");
                Id<Guid>("_id");
            }
        }
        """;

    [Test]
    public async Task GeneratesCodeThatCompilesWithoutDiagnostics()
    {
        var (run, output) = Run(ShelfMapping, OtherMappings);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task AssociationsListOneEdgeForEachCollectionWithItsKeyColumnAndCascade()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        await Assert
            .That(source)
            .Contains(
                "new global::Torpor.Sessions.Associations.OneToManyEdge[] { "
                    + "new global::Torpor.Sessions.Associations.OneToManyEdge(typeof(global::Shop.Book), \"shelf_id\", (global::Torpor.Mapping.Cascade)7, \"_books\", global::Torpor.Sessions.Associations.BatchSize.One, global::Torpor.Sessions.Associations.CollectionFieldReader.For<global::Shop.Shelf, global::Shop.Book>(static entity => Accessors.Books(entity)), OwnerReference: global::Torpor.Sessions.Associations.OwnerReference.For<global::Shop.Shelf, global::Shop.Book>(Accessors.BooksWriteOwner)), "
                    + "new global::Torpor.Sessions.Associations.OneToManyEdge(typeof(global::Shop.Note), \"shelf_ref\", (global::Torpor.Mapping.Cascade)0, \"_notes\", global::Torpor.Sessions.Associations.BatchSize.One, global::Torpor.Sessions.Associations.CollectionFieldReader.For<global::Shop.Shelf, global::Shop.Note>(static entity => Accessors.Notes(entity)), OwnerReference: global::Torpor.Sessions.Associations.OwnerReference.For<global::Shop.Shelf, global::Shop.Note>(Accessors.NotesWriteOwner)) });"
            );
    }

    [Test]
    public async Task AChildWhoseReferenceHoldsOnlyTheOwnersKeyGetsTheOwnerWrittenAsLoaded()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        await Assert
            .That(source)
            .Contains(
                "public static void BooksWriteOwner(global::Shop.Book child, global::Shop.Shelf owner)"
            );

        await Assert
            .That(source)
            .Contains(
                "reference.TryGetValue(out global::Shop.Kernel.Unloaded<global::System.Guid> unloaded) && global::System.Collections.Generic.EqualityComparer<global::System.Guid>.Default.Equals(unloaded.Key, Accessors.Id(owner))"
            );

        await Assert
            .That(source)
            .Contains(
                "reference = new global::Shop.Kernel.Reference<global::Shop.Shelf, global::System.Guid>(new global::Shop.Kernel.Loaded<global::Shop.Shelf>(owner));"
            );
    }

    [Test]
    public async Task AttachesABagOfEachCollectionByDeclarationIndexAndOrigin()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        await Assert
            .That(source)
            .Contains(
                "AttachLoaders(global::Shop.Shelf entity, global::Torpor.Sessions.Loading.AssociationLoaders loaders, global::Torpor.Sessions.EntityOrigin origin)"
            );

        await Assert
            .That(source)
            .Contains(
                "global::Torpor.Sessions.Collections.CollectionAttachment.Attach(ref Accessors.Books(entity), entity, collection0, origin);"
            );

        await Assert
            .That(source)
            .Contains(
                "global::Torpor.Sessions.Collections.CollectionAttachment.Attach(ref Accessors.Notes(entity), entity, collection1, origin);"
            );
    }

    [Test]
    public async Task ChecksEveryCollectionBeforeAttachingAnyOfThem()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        var lastCheck = source.IndexOf(
            "EnsureAdoptable(Accessors.Notes(entity), entity, collection1, origin);",
            StringComparison.Ordinal
        );

        var firstAttach = source.IndexOf(
            "CollectionAttachment.Attach(ref Accessors.Books(entity)",
            StringComparison.Ordinal
        );

        await Assert
            .That(source)
            .Contains("var collection0 = loaders.Collection<global::Shop.Book>(0);");
        await Assert
            .That(source)
            .Contains("EnsureAdoptable(Accessors.Books(entity), entity, collection0, origin);");
        await Assert.That(lastCheck).IsGreaterThan(0);
        await Assert.That(firstAttach).IsGreaterThan(lastCheck);
    }

    [Test]
    public async Task HandsEachCollectionFieldToTheCascadeWithTheOwnersKeyAndTheBackReferenceReader()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        await Assert
            .That(source)
            .Contains(
                "cascade.Visit(0, ref Accessors.Books(entity), Accessors.Id(entity), static child => Accessors.BooksBackReference(child));"
            );

        await Assert.That(source).Contains("CascadeCollections(global::Shop.Shelf entity,");
    }

    [Test]
    public async Task SwapsTheFieldThroughAnAccessorOfTheListTypeAndReadsTheChildsKeyField()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        await Assert
            .That(source)
            .Contains(
                "public static extern ref global::System.Collections.Generic.IList<global::Shop.Book> Books(global::Shop.Shelf entity);"
            );

        await Assert
            .That(source)
            .Contains(
                """[global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "_books")]"""
            );

        await Assert
            .That(source)
            .Contains(
                "public static extern ref global::Shop.Kernel.Reference<global::Shop.Shelf, global::System.Guid> BooksInverse(global::Shop.Book child);"
            );
    }

    [Test]
    public async Task VerifyProbesTheCollectionFieldAndTheChildsBackReference()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        await Assert.That(source).Contains("\"field _books (IList<Shop.Book>)\"");

        await Assert
            .That(source)
            .Contains("field _shelf of Shop.Book, the back-reference of the collection _books");
    }

    [Test]
    public async Task EntityWithoutCollectionsGetsAnEmptyCascadeAndNoCollectionEdges()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "AuthorPersistence");

        await Assert.That(source).Contains("CascadeCollections(global::Shop.Author entity,");
        await Assert.That(source).DoesNotContain("OneToManyEdge");
        await Assert.That(source).DoesNotContain("CollectionAttachment");
    }

    [Test]
    public async Task ACollectionAloneStillDeclaresTheEntitysAssociations()
    {
        var source = Persistence(ShelfMapping, OtherMappings, "ShelfPersistence");

        await Assert.That(source).Contains(".Associations => CachedAssociations;");

        await Assert
            .That(source)
            .Contains("new global::Torpor.Sessions.Associations.ManyToOneEdge[] {  },");
    }

    [Test]
    public async Task ChildNotMappedInTheCompilationIsTorp0033()
    {
        var (run, _) = Run(
            ShelfMapping,
            OtherMappings
                .Replace("ClassMapping<Note>", "ClassMapping<Author>")
                .Replace("NoteMapping", "NoteLessMapping")
        );

        await Assert.That(Ids(run)).Contains("TORP0033");
    }

    [Test]
    public async Task ChildRejectedForItsOwnDiagnosticIsNotReportedAsUnmapped()
    {
        var withoutTable = OtherMappings.Replace("""Table("notes");""", "");

        var (run, _) = Run(ShelfMapping, withoutTable);

        await Assert.That(Ids(run)).DoesNotContain("TORP0033");
        await Assert.That(Ids(run)).Contains("TORP0004");
    }

    [Test]
    public async Task CollectionWithoutInverseIsTorp0034()
    {
        var withoutInverse = ShelfMapping.Replace(
            """.Inverse("_shelf").Cascade(Cascade.All | Cascade.DeleteOrphans)""",
            ""
        );

        var (run, _) = Run(withoutInverse, OtherMappings);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0034"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task InverseThatNamesAScalarFieldIsTorp0035()
    {
        var scalar = ShelfMapping.Replace(
            """OneToMany<Book>("_books").Inverse("_shelf")""",
            """OneToMany<Book>("_books").Inverse("_title")"""
        );

        var (run, _) = Run(scalar, OtherMappings);

        await Assert.That(Ids(run)).Contains("TORP0035");
    }

    [Test]
    public async Task InverseThatNamesAReferenceToAnotherEntityIsTorp0035()
    {
        var other = ShelfMapping.Replace(
            """OneToMany<Book>("_books").Inverse("_shelf")""",
            """OneToMany<Book>("_books").Inverse("_author")"""
        );

        var (run, _) = Run(other, OtherMappings);

        await Assert.That(Ids(run)).Contains("TORP0035");
    }

    [Test]
    public async Task InverseThatNamesAMissingFieldIsTorp0035()
    {
        var missing = ShelfMapping.Replace(
            """OneToMany<Book>("_books").Inverse("_shelf")""",
            """OneToMany<Book>("_books").Inverse("_nowhere")"""
        );

        var (run, _) = Run(missing, OtherMappings);

        await Assert.That(Ids(run)).Contains("TORP0035");
    }

    [Test]
    [Arguments("(Cascade)8")]
    [Arguments("Styles")]
    public async Task CascadeThatIsNotAConstantOfDefinedFlagsIsTorp0036(string styles)
    {
        var bad = ShelfMapping
            .Replace("Cascade.All | Cascade.DeleteOrphans", styles)
            .Replace(
                "public ShelfMapping()",
                "private static readonly Cascade Styles = Cascade.All;\n    public ShelfMapping()"
            );

        var (run, _) = Run(bad, OtherMappings);

        await Assert.That(Ids(run)).Contains("TORP0036");
    }

    [Test]
    public async Task ABatchSizeAboveOneIsEmittedOnItsEdge()
    {
        var mapping = ShelfMapping.Replace(
            "OneToMany<Note>(\"_notes\").Inverse(\"_shelf\");",
            "OneToMany<Note>(\"_notes\").Inverse(\"_shelf\").BatchSize(25);"
        );

        var source = Persistence(mapping, OtherMappings, "ShelfPersistence");

        await Assert
            .That(source)
            .Contains("\"_notes\", global::Torpor.Sessions.Associations.BatchSize.From(25), ");
        await Assert
            .That(source)
            .Contains("\"_books\", global::Torpor.Sessions.Associations.BatchSize.One, ");
    }

    [Test]
    [Arguments("0")]
    [Arguments("-3")]
    [Arguments("Size")]
    public async Task ABatchSizeThatIsNotAConstantOfAtLeastOneIsTorp0056(string size)
    {
        var bad = ShelfMapping
            .Replace(
                "OneToMany<Note>(\"_notes\").Inverse(\"_shelf\");",
                $"OneToMany<Note>(\"_notes\").Inverse(\"_shelf\").BatchSize({size});"
            )
            .Replace(
                "public ShelfMapping()",
                "private static readonly int Size = 5;\n    public ShelfMapping()"
            );

        var (run, _) = Run(bad, OtherMappings);

        await Assert.That(Ids(run)).Contains("TORP0059");
    }

    [Test]
    public async Task EveryFlagTheCascadeEnumDefinesIsAcceptedAndTheNextBitIsTorp0036()
    {
        // The generator cannot reference Torpor, so it holds the defined bits itself: a style added
        // to the runtime enum must be added there, or its use would be reported as TORP0036.
        var defined = Enum.GetValues<RuntimeCascade>()
            .Aggregate(0, (bits, style) => bits | (int)style);

        var undefined = (defined << 1) | 1;

        await Assert.That(Ids(RunWithCascade(defined))).DoesNotContain("TORP0036");
        await Assert.That(Ids(RunWithCascade(undefined))).Contains("TORP0036");
    }

    private static GeneratorDriverRunResult RunWithCascade(int styles)
    {
        var mapping = ShelfMapping.Replace(
            "Cascade.All | Cascade.DeleteOrphans",
            $"(Cascade){styles}"
        );

        var (run, _) = Run(mapping, OtherMappings);

        return run;
    }

    [Test]
    public async Task TwoCollectionsThatNameTheSameBackReferenceAreTorp0037()
    {
        var twice = ShelfMapping.Replace(
            """OneToMany<Note>("_notes").Inverse("_shelf");""",
            """OneToMany<Book>("_notes").Inverse("_shelf");"""
        );

        var (run, _) = Run(twice, OtherMappings);

        await Assert.That(Ids(run)).Contains("TORP0037");
    }

    [Test]
    public async Task ASeparateCollectionOfTheSameChildThroughAnotherReferenceIsAccepted()
    {
        var spare = ShelfMapping.Replace(
            """OneToMany<Note>("_notes").Inverse("_shelf");""",
            """OneToMany<Book>("_notes").Inverse("_spare");"""
        );

        var (run, _) = Run(spare, OtherMappings);

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task CollectionNamesCannotCollideWithAnotherMember()
    {
        var colliding = ShelfMapping.Replace(
            """Id<Guid>("_id");""",
            """Id<Guid>("_id"); Field<int>("_booksInverse");"""
        );

        var (run, _) = Run(colliding, OtherMappings);

        await Assert.That(Ids(run)).Contains("TORP0008");
    }

    [Test]
    public async Task UnrelatedEditReusesTheResolvedMappings()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);
        var compilation = GeneratorHarness.CompilationAgainst(domain, ShelfMapping, OtherMappings);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }")
        );

        var driver = GeneratorHarness.Driver().RunGenerators(compilation);
        var result = driver.RunGenerators(edited).GetRunResult();

        var reasons = result
            .Results.Single()
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToList();

        await Assert.That(reasons).IsNotEmpty();

        await Assert
            .That(
                reasons.All(reason =>
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(params string[] sources)
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domain, sources),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string Persistence(string shelf, string others, string type)
    {
        var (run, _) = Run(shelf, others);

        return run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.Contains(type.Replace("Persistence", "Mapping") + ".g.cs")
            )
            .ToString();
    }

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
