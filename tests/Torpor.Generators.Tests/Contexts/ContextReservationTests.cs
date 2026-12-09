using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

public sealed class ContextReservationTests
{
    [Test]
    [Arguments("public partial record OrderRepository;", "it is a record")]
    [Arguments("public static partial class OrderRepository;", "it is static")]
    [Arguments("public abstract partial class OrderRepository;", "it is abstract")]
    [Arguments(
        "public partial class OrderRepository(int dependency);",
        "it declares a primary constructor"
    )]
    [Arguments("public class OrderRepository;", "it is not partial")]
    public async Task AnUnsupportedRepositoryShapeIsRefusedWithoutBrokenGeneratedCode(
        string declaration,
        string reason
    )
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public sealed partial class TradingSession
            {
                {{declaration}}
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var diagnostics = ContextHarness.Reported(ContextSources.TradingSession, part);

        await Assert
            .That(string.Join(",", diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0099");

        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0099");
        await Assert.That(diagnostic.GetMessage(CultureInfo.InvariantCulture)).Contains(reason);

        await Assert
            .That(ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part))
            .IsEqualTo("OrderRepository");

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "TradingSession"))
            .DoesNotContain("class OrderRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("Query")]
    [Arguments("Get")]
    [Arguments("GetAsync")]
    [Arguments("Add")]
    [Arguments("Delete")]
    [Arguments("_session")]
    [Arguments("_orders")]
    public async Task ARepositoryNameWrittenByTheGeneratorIsRefused(string name)
    {
        var source = ContextSources.TradingSession.Replace(
            "[Aggregate(typeof(Order))]",
            $"[Aggregate(typeof(Order), Repository = \"{name}\")]",
            StringComparison.Ordinal
        );

        var (run, output) = ContextHarness.Run(source);
        var diagnostics = ContextHarness.Reported(source);

        await Assert
            .That(string.Join(",", diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0096");

        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0096");
        await Assert.That(diagnostic.GetMessage(CultureInfo.InvariantCulture)).Contains(name);

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "TradingSession"))
            .DoesNotContain($"class {name}");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AnAggregateFieldThatIsAKeywordIsEscapedEverywhere()
    {
        var source = ContextSources.TradingSession.Replace(
            "[Aggregate(typeof(Order))]",
            "[Aggregate(typeof(Order), Property = \"_arglist\")]",
            StringComparison.Ordinal
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "TradingSession"))
            .Contains("@__arglist");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ANestedTypeAndInheritedMembersReserveTheSessionFieldAndForwarders()
    {
        var part = ContextSources.PersistenceFile(
            """
            public class RepositoryOrigin
            {
                protected class _session2;
                public ISession Session => throw new NotSupportedException();
                public Order? Get(Guid id) => null;
                public int Query() => 1;
            }

            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin
                {
                    private class _session;
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert.That(ContextHarness.Reported(ContextSources.TradingSession, part)).IsEmpty();
        await Assert.That(generated).Contains("ISession _session3;");
        await Assert.That(generated).DoesNotContain("ISession Session => this._session3;");

        await Assert
            .That(generated)
            .DoesNotContain("public global::Shop.Order? Get(global::System.Guid id) =>");

        await Assert.That(generated).DoesNotContain("ICriteria<global::Shop.Order> Query()");

        await Assert
            .That(ContextHarness.ImplementationOf(generated, "CountAll"))
            .Contains("this._session3.Query<");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments(
        "public ISession Session => throw new NotSupportedException();",
        "ISession Session => this._session;"
    )]
    [Arguments("public int Query() => 1;", "ICriteria<global::Shop.Order> Query()")]
    [Arguments("public Order? Get(Guid id) => null;", "Get(global::System.Guid id) =>")]
    [Arguments("public class Query;", "ICriteria<global::Shop.Order> Query()")]
    [Arguments("public int Get => 1;", "public global::Shop.Order? Get(")]
    [Arguments(
        "public Order? Get(Guid id, Torpor.Sessions.Associations.Association<Order> fetch) => null;",
        "Get(global::System.Guid id, global::Torpor.Sessions.Associations.Association<global::Shop.Order> fetch) =>"
    )]
    public async Task AHandWrittenMemberStandsInPlaceOfItsForwarder(string member, string absent)
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            member + "\npublic partial ValueTask<long> CountAll();"
        );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountAll"))
            .Contains("this._session.Query<");

        await Assert.That(source).Contains("this._session.GetAsync<");

        var repository = Microsoft
            .CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source)
            .GetRoot()
            .DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>()
            .Single(type => type.Identifier.Text == "OrderRepository");

        await Assert.That(repository.ToFullString()).DoesNotContain(absent);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ALessAccessibleReplacementIsRefusedOnItsMember(bool inherited)
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public class RepositoryOrigin
            {
                {{(inherited ? "protected Order? Get(Guid id) => null;" : "")}}
            }

            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin
                {
                    {{(inherited ? "" : "private Order? Get(Guid id) => null;")}}
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var diagnostic = ContextHarness
            .Reported(ContextSources.TradingSession, part)
            .SingleOrDefault(item => item.Id == "TORP0100");

        await Assert.That(diagnostic is not null).IsTrue();

        await Assert
            .That(diagnostic!.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                $"'TradingSession.OrderRepository.Get' is {(inherited ? "protected" : "private")} and cannot replace the public instance forwarder 'Get(TId)'; declare a public instance member or rename it"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic!, ContextSources.TradingSession, part))
            .IsEqualTo(inherited ? "OrderRepository" : "Get");

        var (_, output) = ContextHarness.Run(ContextSources.TradingSession, part);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AStaticReplacementIsRefusedOnItsMember(bool inherited)
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public class RepositoryOrigin
            {
                {{(inherited ? "public static Order? Get(Guid id) => null;" : "")}}
            }

            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin
                {
                    {{(inherited ? "" : "public static Order? Get(Guid id) => null;")}}
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var diagnostic = ContextHarness
            .Reported(ContextSources.TradingSession, part)
            .SingleOrDefault(item => item.Id == "TORP0100");

        await Assert.That(diagnostic is not null).IsTrue();

        await Assert
            .That(diagnostic!.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                "'TradingSession.OrderRepository.Get' is public static and cannot replace the public instance forwarder 'Get(TId)'; declare a public instance member or rename it"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part))
            .IsEqualTo(inherited ? "OrderRepository" : "Get");

        var (_, output) = ContextHarness.Run(ContextSources.TradingSession, part);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ALessAccessibleSessionReplacementIsRefused(bool inherited)
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public class RepositoryOrigin
            {
                {{(
                inherited ? "protected ISession Session => throw new NotSupportedException();" : ""
            )}}
            }

            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin
                {
                    {{(
                inherited ? "" : "private ISession Session => throw new NotSupportedException();"
            )}}
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var diagnostic = ContextHarness
            .Reported(ContextSources.TradingSession, part)
            .SingleOrDefault(item => item.Id == "TORP0100");

        await Assert.That(diagnostic is not null).IsTrue();

        await Assert
            .That(diagnostic!.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                $"'TradingSession.OrderRepository.Session' is {(inherited ? "protected" : "private")} and cannot replace the public instance property 'Session'; declare a public instance member or rename it"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part))
            .IsEqualTo(inherited ? "OrderRepository" : "Session");

        var (_, output) = ContextHarness.Run(ContextSources.TradingSession, part);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("record", "it is a record")]
    [Arguments("class", "it declares a primary constructor")]
    public async Task ARefusedPartStillImplementsItsQueries(string kind, string reason)
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public sealed partial class TradingSession
            {
                public partial {{kind}} OrderRepository(int dependency)
                {
                    public int Dependency => dependency;
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        var source = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountAll"))
            .Contains(
                $"throw new global::System.NotSupportedException(\"TradingSession.OrderRepository.CountAll was not generated: TORP0099: {reason}.\")"
            );

        await Assert.That(source).DoesNotContain("sealed partial class OrderRepository");

        await Assert
            .That(ContextHarness.Reported(ContextSources.TradingSession, part).Single().Id)
            .IsEqualTo("TORP0099");
    }

    [Test]
    public async Task AConstructedGenericBaseReplacesTheExactForwarder()
    {
        var part = ContextSources.PersistenceFile(
            """
            public class RepositoryOrigin<T>
            {
                public Order? Get(T id) => null;
            }

            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin<Guid>
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert
            .That(generated)
            .DoesNotContain("public global::Shop.Order? Get(global::System.Guid id) =>");

        await Assert.That(generated).Contains("this._session.GetAsync<");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ALessAccessibleMetadataReplacementIsRefusedOnTheRepository()
    {
        var domain = Torpor.Generators.Tests.Mapping.GeneratorHarness.CompileReferenceAssembly(
            ContextSources.Domain
                + """

                public class RepositoryOrigin
                {
                    protected Order? Get(Guid id) => null;
                }
                """
        );

        var part = ContextSources.PersistenceFile(
            """
            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var compilation = Torpor.Generators.Tests.Mapping.GeneratorHarness.CompilationAgainst(
            domain,
            ContextSources.Mappings,
            ContextSources.TradingSession,
            part
        );

        var driver = Torpor
            .Generators.Tests.Mapping.GeneratorHarness.Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var diagnostic = driver.GetRunResult().Diagnostics.Single(item => item.Id == "TORP0100");

        await Assert
            .That(ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part))
            .IsEqualTo("OrderRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task APublicMetadataBaseMemberReplacesTheSessionWritingAddForwarder()
    {
        var part = ContextSources.PersistenceFile(
            """
            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : List<Order>
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert.That(generated).DoesNotContain("public void Add(global::Shop.Order");
        await Assert.That(generated).DoesNotContain("this._session.Add(");
        await Assert.That(generated).Contains("this._session.Query<global::Shop.Order>()");

        await Assert
            .That(ContextHarness.Reported(ContextSources.TradingSession, part).Length)
            .IsEqualTo(0);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        var repository = output.GetTypeByMetadataName(
            "Shop.Persistence.TradingSession+OrderRepository"
        )!;

        var add = repository
            .BaseType!.GetMembers("Add")
            .OfType<Microsoft.CodeAnalysis.IMethodSymbol>()
            .Single();

        await Assert.That(add.DeclaringSyntaxReferences.Length).IsEqualTo(0);

        await Assert
            .That(add.DeclaredAccessibility)
            .IsEqualTo(Microsoft.CodeAnalysis.Accessibility.Public);

        await Assert.That(add.IsStatic).IsFalse();
        await Assert.That(add.Parameters.Single().Type.ToDisplayString()).IsEqualTo("Shop.Order");
    }

    [Test]
    public async Task AnErrorInsideAnAggregateTypeIsLeftToTheCompiler()
    {
        var source = ContextSources.TradingSession.Replace(
            "[Aggregate(typeof(Order))]",
            "[Aggregate(typeof(System.Collections.Generic.List<Missing>))]",
            StringComparison.Ordinal
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).Contains("CS0246");

        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Where(diagnostic =>
                        diagnostic.Severity == DiagnosticSeverity.Error
                        && diagnostic.Location.SourceTree is { } tree
                        && run.GeneratedTrees.Contains(tree)
                    )
            )
            .IsEmpty();
    }
}
