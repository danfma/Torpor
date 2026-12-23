using System;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// A many-to-many field declared on an abstract CLR base of a flat entity (ADR-0035, limits of
/// Slice 1): like any collection, it is not found on the mapped type, and startup verification says
/// so instead of leaving it out.
/// </summary>
public sealed class ManyToManyInheritedFieldTests
{
    private const string Domain = """
        using System.Collections.Generic;

        namespace Shop;

        public abstract class Labelled
        {
            private IList<Tag> _tags = [];
        }

        public sealed class Article : Labelled
        {
            private long _id;
        }

        public sealed class Tag
        {
            private long _id;
        }
        """;

    private const string Mappings = """
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class ArticleMapping : ClassMapping<Article>
        {
            public ArticleMapping()
            {
                Table("articles");
                Id<long>("_id").Column("id");
                ManyToMany<Tag>("_tags").Table("links").Key("article_id").ManyToMany("tag_id");
            }
        }

        public sealed class TagMapping : ClassMapping<Tag>
        {
            public TagMapping()
            {
                Table("tags");
                Id<long>("_id").Column("id");
            }
        }
        """;

    [Test]
    public async Task StartupVerificationNamesTheFieldTheMappedTypeDoesNotDeclare()
    {
        var reference = GeneratorHarness.CompileReferenceAssembly(Domain);

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(reference, Mappings),
                out var generated,
                out var diagnostics
            );

        await Assert.That(diagnostics).IsEmpty();

        var problems = PersistenceVerification.Problems(
            GeneratorHarness.CompileDomainAssembly(Domain),
            GeneratorHarness.Emit(generated)
        );

        await Assert.That(problems).IsEqualTo("field _tags (IList<Shop.Tag>) not found");
    }
}
