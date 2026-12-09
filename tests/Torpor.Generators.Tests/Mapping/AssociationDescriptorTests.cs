using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The generated association descriptors of ADR-0017, Decision 5: <c>&lt;Stem&gt;Associations</c>
/// with one member per one-to-many collection, named as the <c>&lt;Stem&gt;Columns</c> members are.
/// </summary>
public sealed class AssociationDescriptorTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.LazyLoading;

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
            private LazyRef<Shelf, Guid> _shelf;
        }

        public sealed class Note
        {
            private Guid _id;
            private LazyRef<Shelf, Guid> _shelf;
        }
        """;

    private const string Mappings = """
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
                OneToMany<Book>("_books").Inverse("_shelf");
                OneToMany<Note>("_notes").Inverse("_shelf");
            }
        }

        public sealed class BookMapping : ClassMapping<Book>
        {
            public BookMapping()
            {
                Table("books");
                Id<Guid>("_id");
                ManyToOne<Shelf, Guid>("_shelf");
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
        """;

    [Test]
    public async Task EmitsOneDescriptorPerCollectionOverTheCachedShapeAndItsEdgeIndex()
    {
        var (run, output) = Run(Domain, Mappings);
        var text = Associations(run, "ShelfMapping");

        await Assert.That(text).Contains("public static class ShelfAssociations");

        await Assert
            .That(Lines(text))
            .Contains(
                "global::Torpor.Sessions.Associations.OneToManyAssociation<global::Shop.Shelf, global::Shop.Book>.Generated(ShelfPersistence.CriteriaShape, 0, \"Books\");"
            );

        await Assert
            .That(Lines(text))
            .Contains(
                "global::Torpor.Sessions.Associations.OneToManyAssociation<global::Shop.Shelf, global::Shop.Note>.Generated(ShelfPersistence.CriteriaShape, 1, \"Notes\");"
            );

        await Assert.That(text).Contains("namespace Shop.Persistence;");
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task EmitsNoClassForAnEntityWithoutCollections()
    {
        var (run, _) = Run(Domain, Mappings);

        await Assert
            .That(
                run.GeneratedTrees.Any(tree => tree.FilePath.Contains("BookMapping.Associations"))
            )
            .IsFalse();

        await Assert
            .That(
                run.GeneratedTrees.Any(tree => tree.FilePath.Contains("NoteMapping.Associations"))
            )
            .IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnInternalMappingMakesBothDescriptorClassesInternal(bool nested)
    {
        var mappings = Mappings.Replace(
            "public sealed class ShelfMapping",
            "internal sealed class ShelfMapping",
            StringComparison.Ordinal
        );

        var source = nested
            ? mappings.Replace(
                "internal sealed class ShelfMapping",
                "public static class Catalog { internal sealed class ShelfMapping",
                StringComparison.Ordinal
            ) + "\n}"
            : mappings;

        var (run, output) = Run(Domain, source);

        var text = string.Join("\n", run.GeneratedTrees.Select(tree => tree.ToString()));

        await Assert.That(text).Contains("internal static class ShelfColumns");
        await Assert.That(text).Contains("internal static class ShelfAssociations");
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task APublicMappingInAnInternalContainerMakesBothDescriptorsInternal()
    {
        var mappings =
            Mappings.Replace(
                "public sealed class ShelfMapping",
                "internal static class Catalog { public sealed class ShelfMapping",
                StringComparison.Ordinal
            ) + "\n}";

        var (run, output) = Run(Domain, mappings);
        var text = string.Join("\n", run.GeneratedTrees.Select(tree => tree.ToString()));

        await Assert.That(text).Contains("internal static class ShelfColumns");
        await Assert.That(text).Contains("internal static class ShelfAssociations");
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task AnInternalChildMakesTheClassInternal()
    {
        var domain = Domain
            .Replace(
                "public sealed class Note",
                "internal sealed class Note",
                StringComparison.Ordinal
            )
            .Replace(
                "namespace Shop;",
                "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Shop.Persistence\")]\n\nnamespace Shop;",
                StringComparison.Ordinal
            );

        var mappings = Mappings.Replace(
            "public sealed class NoteMapping",
            "internal sealed class NoteMapping",
            StringComparison.Ordinal
        );

        var (run, output) = Run(domain, mappings);

        await Assert
            .That(Associations(run, "ShelfMapping"))
            .Contains("internal static class ShelfAssociations");

        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task ATypeNamedLikeTheDescriptorsIsReportedAsAConflict()
    {
        var conflicting = "namespace Shop.Persistence; internal sealed class ShelfAssociations { }";
        var (run, _) = Run(Domain, Mappings, conflicting);

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0012"]);
    }

    [Test]
    public async Task ATypeNamedLikeTheDescriptorsOfAnEntityWithoutCollectionsIsNoConflict()
    {
        var conflicting = "namespace Shop.Persistence; internal sealed class BookAssociations { }";
        var (run, _) = Run(Domain, Mappings, conflicting);

        await Assert.That(run.Diagnostics).IsEmpty();
    }

    [Test]
    public async Task ACollectionNamedLikeItsAssociationContainerIsReportedBeforeCompilation()
    {
        var domain = Domain.Replace("_books", "_shelfAssociations", StringComparison.Ordinal);
        var mappings = Mappings.Replace("_books", "_shelfAssociations", StringComparison.Ordinal);
        var (run, _) = Run(domain, mappings);

        await Assert.That(run.Diagnostics.Select(diagnostic => diagnostic.Id)).Contains("TORP0014");

        await Assert
            .That(
                run.Diagnostics.Select(diagnostic =>
                    diagnostic.GetMessage(CultureInfo.InvariantCulture)
                )
            )
            .Contains(message => message.Contains("ShelfAssociations", StringComparison.Ordinal));
    }

    [Test]
    public async Task AConsumerInAnotherAssemblyCompilesWithWarningsAsErrors()
    {
        var (_, output) = Run(Domain, Mappings);
        var infrastructure = MetadataReference.CreateFromImage(GeneratorHarness.Emit(output));
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var consumer = GeneratorHarness
            .CompilationAgainst(
                domain,
                """
                using Torpor.Sessions.Associations;
                using Shop.Persistence;

                public static class Consumer
                {
                    public static Association<Shop.Shelf> Books => ShelfAssociations.Books;

                    public static string Name => ShelfAssociations.Notes.Name;
                }
                """
            )
            .AddReferences(infrastructure)
            .WithOptions(
                GeneratorHarness
                    .CompilationAgainst(domain)
                    .Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error)
            );

        await Assert.That(Problems(consumer)).IsEmpty();
    }

    [Test]
    public async Task AnOrdinaryColumnNamedLikeAnAbsentAssociationContainerRemainsValid()
    {
        var domain = Domain.Replace(
            "private LazyRef<Shelf, Guid> _shelf;",
            "private LazyRef<Shelf, Guid> _shelf; private Guid _bookAssociations;",
            StringComparison.Ordinal
        );

        var mappings = Mappings.Replace(
            "Table(\"books\");",
            "Table(\"books\"); Field<Guid>(\"_bookAssociations\");",
            StringComparison.Ordinal
        );

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(
        string domainSource,
        params string[] sources
    )
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(domainSource);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domain, sources),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string Associations(GeneratorDriverRunResult run, string mapping) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith(mapping + ".Associations.g.cs", StringComparison.Ordinal)
            )
            .ToString();

    private static string[] Lines(string text) => [.. text.Split('\n').Select(line => line.Trim())];

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
