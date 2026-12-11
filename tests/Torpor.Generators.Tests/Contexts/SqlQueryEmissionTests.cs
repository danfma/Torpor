using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// A partial method with <c>[Sql]</c> becomes <c>CreateSQLQuery($"...")</c> (ADR-0023, Decisions 4,
/// 6 and 7): every placeholder of the grammar is a mapped-name hole the dialect writes, every
/// <c>:name</c> is a parameter's hole, and the return type decides the result.
/// </summary>
public sealed class SqlQueryEmissionTests
{
    private const string Shape = "global::Shop.Persistence.OrderPersistence.CriteriaShape";

    private const string CustomerShape =
        "global::Shop.Persistence.CustomerPersistence.CriteriaShape";

    private const string Name = "global::Torpor.Sql.MappedName";

    private const string Task = "global::System.Threading.Tasks.ValueTask";

    private const string Order = "global::Shop.Order";

    private const string Refresh = "global::Torpor.Sessions.EntityRefresh";

    [Test]
    [Arguments("{Order}", "{(" + Name + ".Table(" + Shape + "))}")]
    [Arguments("{Shop.Order}", "{(" + Name + ".Table(" + Shape + "))}")]
    [Arguments("{Order o}", "{(" + Name + ".Table(" + Shape + "))} o")]
    [Arguments(
        "SELECT {o.Status} FROM {Order o}",
        "SELECT {("
            + Name
            + ".Column("
            + Shape
            + ", 2, \"o\"))} FROM {("
            + Name
            + ".Table("
            + Shape
            + "))} o"
    )]
    [Arguments("{Order.Status}", "{(" + Name + ".Column(" + Shape + ", 2))}")]
    [Arguments(
        "{Order o}{o.*}",
        "{(" + Name + ".Table(" + Shape + "))} o{(" + Name + ".Columns(" + Shape + ", \"o\"))}"
    )]
    [Arguments("{Order.*}", "{(" + Name + ".Columns(" + Shape + "))}")]
    [Arguments(
        "{Order o}{o.Total.Amount}",
        "{(" + Name + ".Table(" + Shape + "))} o{(" + Name + ".Column(" + Shape + ", 7, \"o\"))}"
    )]
    [Arguments(
        "{Order o}{o.TotalAmount}",
        "{(" + Name + ".Table(" + Shape + "))} o{(" + Name + ".Column(" + Shape + ", 7, \"o\"))}"
    )]
    [Arguments("{Order.CustomerId}", "{(" + Name + ".Column(" + Shape + ", 9))}")]
    [Arguments("a {{b}} c", "a {{b}} c")]
    public async Task EveryPlaceholderOfTheGrammarIsAMappedNameHole(string sql, string expected)
    {
        var (source, output) = Run($"[Sql(\"{sql}\")] public partial ValueTask<long> Count();");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Count"))
            .Contains($"CreateSQLQuery($\"{expected}\")");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>His form: the table is dereferenced and the alias, the columns and the keywords are his own SQL.</summary>
    [Test]
    public async Task HisFormDereferencesTheTableAndLeavesTheRestAsWritten()
    {
        var (source, output) = Run(
            """"
            [Sql("""SELECT o.id AS "Id", o.number AS "Number" FROM {Order} o WHERE o.status = :status""")]
            public partial ValueTask<long> Count(OrderStatus status);
            """"
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Count"))
            .Contains(
                $"CreateSQLQuery($\"SELECT o.id AS \\\"Id\\\", o.number AS \\\"Number\\\" FROM {{({Name}.Table({Shape}))}} o WHERE o.status = {{@status}}\")"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>The alias-registering form, with a join, an alias used before the placeholder that registers it, and a parameter.</summary>
    [Test]
    public async Task AnAliasMayBeUsedBeforeThePlaceholderThatRegistersIt()
    {
        var (source, output) = Run(
            """"
            [Sql("""
                SELECT {o.*} FROM {Order o} JOIN {Customer c} ON {c.Id} = {o.CustomerId}
                WHERE {c.Name} = :customerName AND {o.Status} = :status
                ORDER BY {o.Number} FOR UPDATE OF o SKIP LOCKED
                """)]
            public partial ValueTask<IList<Order>> LockPendingOf(string customerName, OrderStatus status, CancellationToken cancellationToken = default);

            [Sql("SELECT {o.Number} FROM {Order o}")]
            public partial ValueTask<IList<string?>> Numbers();

            [Sql("SELECT {a.Number} FROM {Order a}, {Order b} WHERE {b.Id} = {a.Id}")]
            public partial ValueTask<IList<string?>> Pairs();
            """"
        );

        var lock_ = ContextHarness.ImplementationOf(source, "LockPendingOf");

        await Assert
            .That(lock_)
            .Contains(
                $"CreateSQLQuery($\"SELECT {{({Name}.Columns({Shape}, \"o\"))}} FROM {{({Name}.Table({Shape}))}} o JOIN {{({Name}.Table({CustomerShape}))}} c ON {{({Name}.Column({CustomerShape}, 0, \"c\"))}} = {{({Name}.Column({Shape}, 9, \"o\"))}}\\nWHERE {{({Name}.Column({CustomerShape}, 1, \"c\"))}} = {{@customerName}} AND {{({Name}.Column({Shape}, 2, \"o\"))}} = {{@status}}\\nORDER BY {{({Name}.Column({Shape}, 1, \"o\"))}} FOR UPDATE OF o SKIP LOCKED\")"
            );

        await Assert
            .That(lock_)
            .Contains(
                ".AddEntity<" + Order + ">(" + Refresh + ".None).ListAsync(@cancellationToken);"
            );
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments(
        "public partial ValueTask<IList<Order>> Find();",
        "",
        ".AddEntity<" + Order + ">(" + Refresh + ".None).ListAsync();"
    )]
    [Arguments(
        "public partial ValueTask<Order?> Find();",
        "",
        ".AddEntity<" + Order + ">(" + Refresh + ".None).UniqueResultAsync();"
    )]
    [Arguments("public partial ValueTask<long> Find();", "async ", ".UniqueResultAsync<long?>()")]
    [Arguments("public partial ValueTask<bool> Find();", "async ", ".UniqueResultAsync<bool?>()")]
    [Arguments(
        "public partial ValueTask<Guid?> Find();",
        "",
        ".UniqueResultAsync<global::System.Guid?>();"
    )]
    [Arguments(
        "public partial ValueTask<IList<Guid?>> Find();",
        "",
        ".ListAsync<global::System.Guid?>();"
    )]
    [Arguments("public partial ValueTask<string?> Find();", "", ".UniqueResultAsync<string>();")]
    [Arguments(
        "public partial ValueTask<string> Find();",
        "async ",
        ".UniqueResultAsync<string>()"
    )]
    [Arguments("public partial ValueTask<IList<string?>> Find();", "", ".ListAsync<string>();")]
    [Arguments(
        "public partial ValueTask<OrderStatus?> Find();",
        "",
        ".UniqueResultAsync<global::Shop.OrderStatus?>();"
    )]
    [Arguments(
        "public partial ValueTask<IList<OrderNumber?>> Find();",
        "",
        ".ListAsync<global::Shop.OrderNumber?>();"
    )]
    public async Task TheReturnTypeDecidesTheResult(string declaration, string async, string result)
    {
        var (source, output) = Run($"[Sql(\"SELECT 1\")] {declaration}");
        var implementation = ContextHarness.ImplementationOf(source, "Find");

        await Assert.That(implementation).Contains(result);
        await Assert.That(implementation).StartsWith($"public {async}partial");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AnExactlyOneRowResultThrowsNamingTheMethodWhenNoRowComes()
    {
        var (source, output) = Run("""[Sql("SELECT 1")] public partial ValueTask<Order> Find();""");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(
                "?? throw new global::System.InvalidOperationException(\"TradingSession.OrderRepository.Find found no row, or a NULL, and its return type promises exactly one.\");"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>A statement with no result runs <c>ExecuteUpdate</c> and discards the count (Open question 8).</summary>
    [Test]
    public async Task AStatementWithNoResultRunsExecuteUpdateAndDiscardsTheCount()
    {
        var (source, output) = Run(
            """[Sql("DELETE FROM {Order} WHERE {Order.Id} = :id")] public partial ValueTask Purge(Guid id, CancellationToken cancellationToken = default);"""
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Purge"))
            .Contains(
                "_ = await this._session.CreateSQLQuery($\"DELETE FROM {("
                    + Name
                    + ".Table("
                    + Shape
                    + "))} WHERE {("
                    + Name
                    + ".Column("
                    + Shape
                    + ", 0))} = {@id}\").ExecuteUpdateAsync(@cancellationToken).ConfigureAwait(false);"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("", "None")]
    [Arguments(", RefreshEntity = Torpor.Sessions.EntityRefresh.None", "None")]
    [Arguments(", RefreshEntity = Torpor.Sessions.EntityRefresh.Version", "Version")]
    [Arguments(", RefreshEntity = Torpor.Sessions.EntityRefresh.Full", "Full")]
    public async Task TheRefreshOfTrackedRowsIsPassedToAddEntity(string argument, string member)
    {
        var (source, output) = Run(
            $"[Sql(\"SELECT * FROM {{Customer}}\"{argument})] public partial ValueTask<IList<Customer>> Find();"
        );

        // Customer has a version, so every refresh is allowed.
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains($".AddEntity<global::Shop.Customer>({Refresh}.{member})");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>
    /// <c>ReadOnly = true</c> makes the query read its entities read-only, with <c>SetReadOnly(true)</c>
    /// before the <c>AddEntity</c> that consumes the query (ADR-0032, Decision 1); left out or
    /// <see langword="false"/>, the query reads in the session's default and says nothing.
    /// </summary>
    [Test]
    [Arguments("", "")]
    [Arguments(", ReadOnly = false", "")]
    [Arguments(", ReadOnly = true", ".SetReadOnly(true)")]
    [Arguments(
        ", ReadOnly = true, RefreshEntity = Torpor.Sessions.EntityRefresh.Full",
        ".SetReadOnly(true)"
    )]
    public async Task AReadOnlyEntityQuerySetsItsModeBeforeAddEntity(
        string argument,
        string modifier
    )
    {
        var (source, output) = Run(
            $"[Sql(\"SELECT * FROM {{Customer}}\"{argument})] public partial ValueTask<IList<Customer>> Find();"
        );
        var refresh = argument.Contains("Full", System.StringComparison.Ordinal) ? "Full" : "None";

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(
                $"\"){modifier}.AddEntity<global::Shop.Customer>({Refresh}.{refresh}).ListAsync()"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>A name bound twice is bound twice; <c>::</c>, <c>:=</c> and <c>[1:2]</c> are left alone, and so is a positional marker.</summary>
    [Test]
    public async Task ParametersAreHolesAndCastsSlicesAndAssignmentsAreLeftAlone()
    {
        var (source, output) = Run(
            """[Sql("SELECT :status::text, a[1:2], a[lo : hi], b := 1, $1 FROM {Order} WHERE x = :status")] public partial ValueTask<long> Find(OrderStatus status);"""
        );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(
                $"CreateSQLQuery($\"SELECT {{@status}}::text, a[1:2], a[lo : hi], b := 1, $1 FROM {{({Name}.Table({Shape}))}} WHERE x = {{@status}}\")"
            );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>The generator never reads inside a string, a quoted identifier, a comment or a dollar-quoted string.</summary>
    [Test]
    [Arguments("SELECT '{Order} :status', 1")]
    [Arguments("SELECT 'it''s {Order} :status', 1")]
    [Arguments("SELECT E'it\\\\'s {Order} :status', 1")]
    [Arguments("SELECT \\\"{Order} :status\\\", 1")]
    [Arguments("SELECT 1 -- {Order} :status")]
    [Arguments("SELECT 1 /* {Order} /* :status */ {Order} */")]
    [Arguments("SELECT $$ {Order} :status $$, 1")]
    [Arguments("SELECT $q$ {Order} $$ :status $q$, 1")]
    public async Task NothingInsideASkippedRegionIsRead(string sql)
    {
        var (source, output) = Run($"[Sql(\"{sql}\")] public partial ValueTask<long?> Find();");
        var implementation = ContextHarness.ImplementationOf(source, "Find");

        await Assert.That(implementation).Contains("CreateSQLQuery($\"SELECT ");
        await Assert.That(implementation).DoesNotContain("was not generated");
        await Assert.That(implementation).DoesNotContain("MappedName");
        await Assert.That(implementation).DoesNotContain("@status");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AParameterNamedAsAKeywordIsEscapedAndSqlWithQuotesAndBackslashesCompiles()
    {
        var (source, output) = Run(
            """[Sql("SELECT \"a\", 'b\\c' FROM {Order} WHERE x = :class")] public partial ValueTask<long?> Find(string @class);"""
        );

        await Assert.That(ContextHarness.ImplementationOf(source, "Find")).Contains("{@class}");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>A class result is projected by a struct the context's own file declares; the call has no interceptor.</summary>
    [Test]
    public async Task AClassResultIsProjectedByAFileStructInTheContextsFile()
    {
        var (source, output) = Run(
            """"
            [Sql("SELECT {o.Number} AS number, {o.Status} AS status FROM {Order o}")]
            public partial ValueTask<IList<Summary>> Summaries();

            [Sql("SELECT {o.Number} AS number FROM {Order o} WHERE {o.Id} = :id")]
            public partial ValueTask<Summary?> SummaryOf(Guid id);

            public sealed class Summary
            {
                public OrderNumber Number { get; set; }

                public OrderStatus Status { get; set; }
            }
            """"
        );

        var list = ContextHarness.ImplementationOf(source, "Summaries");

        await Assert
            .That(list)
            .Contains(
                ".SetResultTransformer(global::Torpor.Sessions.Queries.ResultTransformer<global::Shop.Persistence.TradingSession.OrderRepository.Summary>.Generated<SummaryProjection_"
            );

        await Assert.That(list).EndsWith(".ListAsync();");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "SummaryOf"))
            .EndsWith(".UniqueResultAsync();");

        // One struct for the class, however many methods return it, and it is a file type.
        await Assert.That(CountOf(source, "file readonly struct SummaryProjection_")).IsEqualTo(1);
        await Assert.That(source).DoesNotContain("InterceptsLocation");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    private static int CountOf(string text, string fragment)
    {
        var count = 0;

        for (
            var at = text.IndexOf(fragment, System.StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(fragment, at + 1, System.StringComparison.Ordinal)
        )
        {
            count++;
        }

        return count;
    }

    private static (string Source, Microsoft.CodeAnalysis.Compilation Output) Run(string members) =>
        ContextHarness.RunOrderRepository(members);
}
