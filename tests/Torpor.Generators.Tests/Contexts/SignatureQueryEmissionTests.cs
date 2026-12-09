using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// A partial method without an attribute becomes a criteria query: one equality filter per value
/// parameter, matched by name, and the result its return type asks for (ADR-0023, Decisions 4 and 5).
/// </summary>
public sealed class SignatureQueryEmissionTests
{
    private const string Columns = "global::Shop.Persistence.OrderColumns";

    private const string Task = "global::System.Threading.Tasks.ValueTask";

    private const string Order = "global::Shop.Order";

    private const string Token = "global::System.Threading.CancellationToken";

    [Test]
    public async Task OneParameterIsOneEqualityFilterAndAListIsListed()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<IList<Order>> FindByStatus(OrderStatus status, CancellationToken cancellationToken = default);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "FindByStatus"))
            .IsEqualTo(
                $"public partial {Task}<global::System.Collections.Generic.IList<{Order}>> FindByStatus(global::Shop.OrderStatus status, {Token} cancellationToken) =>\n"
                    + $"this._session.Query<{Order}>().Where({Columns}.Status.Eq(@status)).ListAsync(@cancellationToken);"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task TwoParametersAreMatchedByNameWhateverTheirOrderAndJoinedByAnd()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<IList<Order>> Find(string totalCurrency, string notes);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .IsEqualTo(
                $"public partial {Task}<global::System.Collections.Generic.IList<{Order}>> Find(string totalCurrency, string notes) =>\n"
                    + $"this._session.Query<{Order}>().Where({Columns}.TotalCurrency.Eq(@totalCurrency)).Where({Columns}.Notes.Eq(@notes)).ListAsync();"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task NoParameterMeansEveryRow()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<long> CountAll();"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountAll"))
            .IsEqualTo(
                $"public partial {Task}<long> CountAll() =>\nthis._session.Query<{Order}>().CountAsync();"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AReferenceIsFilteredByItsKey()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<long> CountOf(Guid customerId);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountOf"))
            .IsEqualTo(
                $"public partial {Task}<long> CountOf(global::System.Guid customerId) =>\n"
                    + $"this._session.Query<{Order}>().Where({Columns}.CustomerId.Eq(@customerId)).CountAsync();"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AComponentMemberIsNamedAsTheColumnsFlattenIt()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<long> CountWorth(decimal totalAmount);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountWorth"))
            .IsEqualTo(
                $"public partial {Task}<long> CountWorth(decimal totalAmount) =>\n"
                    + $"this._session.Query<{Order}>().Where({Columns}.TotalAmount.Eq(@totalAmount)).CountAsync();"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AValueObjectIsComparedAsItself()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<Order?> FindByNumber(OrderNumber number, CancellationToken cancellationToken = default);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "FindByNumber"))
            .IsEqualTo(
                $"public partial {Task}<{Order}?> FindByNumber(global::Shop.OrderNumber number, {Token} cancellationToken) =>\n"
                    + $"this._session.Query<{Order}>().Where({Columns}.Number.Eq(@number)).UniqueResultAsync(@cancellationToken);"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ANonNullableEntityIsExactlyOneRowAndNoRowThrowsNamingTheMethod()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<Order> GetByNumber(OrderNumber number);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "GetByNumber"))
            .IsEqualTo(
                $"public async partial {Task}<{Order}> GetByNumber(global::Shop.OrderNumber number) =>\n"
                    + $"await this._session.Query<{Order}>().Where({Columns}.Number.Eq(@number)).UniqueResultAsync().ConfigureAwait(false)\n"
                    + "?? throw new global::System.InvalidOperationException(\"TradingSession.OrderRepository.GetByNumber found no row, and its return type promises exactly one.\");"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ABooleanAsksWhetherARowExists()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "public partial ValueTask<bool> AnyWith(OrderStatus status, CancellationToken cancellationToken = default);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "AnyWith"))
            .IsEqualTo(
                $"public async partial {Task}<bool> AnyWith(global::Shop.OrderStatus status, {Token} cancellationToken) =>\n"
                    + $"await this._session.Query<{Order}>().Where({Columns}.Status.Eq(@status)).CountAsync(@cancellationToken).ConfigureAwait(false) > 0;"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task TheMethodNameIsNeverReadAndTheParameterNameIgnoresCase()
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            "internal partial ValueTask<long> FindByNumberOrderByWeight(CancellationToken stop, OrderStatus STATUS);"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "FindByNumberOrderByWeight"))
            .IsEqualTo(
                $"internal partial {Task}<long> FindByNumberOrderByWeight({Token} stop, global::Shop.OrderStatus STATUS) =>\n"
                    + $"this._session.Query<{Order}>().Where({Columns}.Status.Eq(@STATUS)).CountAsync(@stop);"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AParameterNamedByAKeywordKeepsItsEscape()
    {
        var context = ContextSources.PersistenceFile(
            """
            internal sealed class Lesson
            {
                private int _id;
                private string _class = "";
            }

            internal sealed class LessonMapping : Torpor.Mapping.ClassMapping<Lesson>
            {
                public LessonMapping()
                {
                    Table("lessons");
                    Id<int>("_id");
                    Field<string>("_class");
                }
            }

            [Aggregate(typeof(Lesson))]
            internal sealed partial class SchoolSession
            {
                internal sealed partial class LessonRepository
                {
                    internal partial ValueTask<long> CountIn(string @class);
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(context);
        var source = ContextHarness.ContextSourceOf(run, "SchoolSession");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountIn"))
            .IsEqualTo(
                $"internal partial {Task}<long> CountIn(string @class) =>\n"
                    + "this._session.Query<global::Shop.Persistence.Lesson>().Where(global::Shop.Persistence.LessonColumns.Class.Eq(@class)).CountAsync();"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AParameterNamedAsAGeneratedMemberDoesNotHideIt()
    {
        var context = ContextSources.PersistenceFile(
            """
            internal sealed class Search
            {
                private int _id;
                private string _query = "";
                private string _session = "";
            }

            internal sealed class SearchMapping : Torpor.Mapping.ClassMapping<Search>
            {
                public SearchMapping()
                {
                    Table("searches");
                    Id<int>("_id");
                    Field<string>("_query");
                    Field<string>("_session");
                }
            }

            [Aggregate(typeof(Search))]
            internal sealed partial class Web
            {
                internal sealed partial class SearchRepository
                {
                    internal partial ValueTask<long> CountOf(string Query, string Session);
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(context);
        var source = ContextHarness.ContextSourceOf(run, "Web");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountOf"))
            .IsEqualTo(
                $"internal partial {Task}<long> CountOf(string Query, string Session) =>\n"
                    + "this._session.Query<global::Shop.Persistence.Search>().Where(global::Shop.Persistence.SearchColumns.Query.Eq(@Query)).Where(global::Shop.Persistence.SearchColumns.Session.Eq(@Session)).CountAsync();"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("internal partial ValueTask<bool> Any(string await);")]
    [Arguments(
        "internal partial ValueTask<long> Count(string System, string Torpor, string Shop);"
    )]
    [Arguments("internal partial ValueTask<Word> One(string @this, string global, string nameof);")]
    public async Task AParameterNamedAsAKeywordOfSomePlacesOrAsANamespaceLeavesTheBodyCompiling(
        string declaration
    )
    {
        var context = ContextSources.PersistenceFile(
            $$"""
            #pragma warning disable CS0169, CS0414
            internal sealed class Word
            {
                private int _id;
                private string _await = "";
                private string _this = "";
                private string _global = "";
                private string _nameof = "";
                private string _system = "";
                private string _torpor = "";
                private string _shop = "";
            }

            internal sealed class WordMapping : Torpor.Mapping.ClassMapping<Word>
            {
                public WordMapping()
                {
                    Table("words");
                    Id<int>("_id");
                    Field<string>("_await");
                    Field<string>("_this");
                    Field<string>("_global");
                    Field<string>("_nameof");
                    Field<string>("_system");
                    Field<string>("_torpor");
                    Field<string>("_shop");
                }
            }

            [Aggregate(typeof(Word))]
            internal sealed partial class Web
            {
                internal sealed partial class WordRepository
                {
                    {{declaration}}
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(context);

        await Assert.That(ContextHarness.Reported(context)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Web"))
            .Contains("this._session.Query<global::Shop.Persistence.Word>().Where(");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }
}
