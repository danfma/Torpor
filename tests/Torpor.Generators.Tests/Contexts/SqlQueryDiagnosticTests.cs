using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// TORP0083 to TORP0088 and what <c>[Sql]</c> reuses of TORP0077, TORP0078 and TORP0082 (ADR-0023,
/// Decisions 6 and 13). A refusal is pinned by its id, its message, the text it is reported on (the
/// placeholder, the parameter, the type) and the throwing body its method gets, in an output that
/// still compiles.
/// </summary>
public sealed class SqlQueryDiagnosticTests
{
    private const string Forms =
        "write {Entity}, {Entity alias}, {Entity.Member}, {alias.Member}, {alias.*} or {Entity.*}";

    private const string Entities =
        "Attachment, Customer, Order, OrderEvent, OrderLine, OrderRemark";

    private const string OrderMembers =
        "Id, Number, Status, Quantity, Weight, Priority, Notes, Total.Amount, Total.Currency, CustomerId";

    [Test]
    [Arguments("a } b", "}", "'}' closes no placeholder; write '}}' for a literal brace")]
    [Arguments("{Order x y}", "{Order x y}", "'{Order x y}' is not a placeholder; " + Forms)]
    [Arguments("{ Order }", "{ Order }", "'{ Order }' is not a placeholder; " + Forms)]
    [Arguments("{o.Id.}", "{o.Id.}", "'{o.Id.}' is not a placeholder; " + Forms)]
    [Arguments("{*}", "{*}", "'{*}' is not a placeholder; " + Forms)]
    [Arguments("{}", "{}", "'{}' is not a placeholder; " + Forms)]
    [Arguments("{Order", "{Order", "'{Order' is not a placeholder; " + Forms)]
    [Arguments("a /* b", "/* b", "the comment that starts here is never closed")]
    [Arguments("a 'b", "'b", "the string that starts here is never closed")]
    [Arguments("a $$ b", "$$ b", "the dollar-quoted string that starts here is never closed")]
    [Arguments(
        "{Order o} {Customer o}",
        "{Customer o}",
        "the alias 'o' is registered for both 'Order' and 'Customer'"
    )]
    [Arguments(
        "{Order Customer}",
        "{Order Customer}",
        "the alias 'Customer' is also the name of a mapped entity"
    )]
    public async Task AMalformedPlaceholderIsTorp0083OnThePlaceholder(
        string sql,
        string located,
        string reason
    )
    {
        var declaration = $"[Sql(\"{sql}\")] public partial ValueTask<long?> Find();";
        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0083");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(MessageOf(diagnostic)).IsEqualTo($"SQL: {reason}");
        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(located);
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    [Test]
    [Arguments("{Orderr}", "Orderr", "names no mapped entity or alias", "none")]
    [Arguments("{x.Id}", "x.Id", "names no mapped entity or alias", "none")]
    [Arguments("{Order o}{x.Id}", "x.Id", "names no mapped entity or alias", "o")]
    [Arguments("{Order.*}{Billing.*}", "Billing.*", "names no mapped entity or alias", "none")]
    public async Task ANameThatIsNoEntityNorAliasIsTorp0084OnThePlaceholder(
        string sql,
        string body,
        string what,
        string aliases
    )
    {
        var declaration = $"[Sql(\"{sql}\")] public partial ValueTask<long?> Find();";
        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0084");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"SQL placeholder '{body}' {what}; entities: {Entities}; aliases registered with {{Entity alias}}: {aliases}"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("{" + body + "}");
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    [Test]
    [Arguments("{Order o}{o.Colour}", "Colour")]
    [Arguments("{Order.Colour}", "Colour")]
    [Arguments("{Order o}{o.Total.Colour}", "Total.Colour")]
    [Arguments("{Order o}{o.Customer}", "Customer")]
    public async Task AnUnknownMemberIsTorp0085OnThePlaceholderWithTheMembers(
        string sql,
        string member
    )
    {
        var declaration = $"[Sql(\"{sql}\")] public partial ValueTask<long?> Find();";
        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0085");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"SQL: 'Order' has no mapped member '{member}'; the members are: {OrderMembers}"
            );

        await Assert.That(TextAt(diagnostic, declaration)).StartsWith("{").And.EndsWith("}");
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    [Test]
    public async Task AWholeComponentIsTorp0082WithItsMembers()
    {
        const string declaration =
            """[Sql("{Order o}{o.Total}")] public partial ValueTask<long?> Find();""";

        var (diagnostics, _) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0082");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "SQL: 'Total' cannot be compared: it is a component; name one of its members: Total.Amount, Total.Currency"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("{o.Total}");
    }

    [Test]
    [Arguments(":nope", ":nope", "status")]
    [Arguments(":cancellationToken", ":cancellationToken", "status")]
    public async Task ANameThatIsNoParameterIsTorp0086OnTheName(
        string sql,
        string located,
        string known
    )
    {
        var declaration =
            $"[Sql(\"SELECT {sql}, :status\")] public partial ValueTask<long?> Find(OrderStatus status, CancellationToken cancellationToken = default);";
        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0086");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"SQL: '{located}' is not a parameter of 'Find'; the parameters are: {known}; a cast is written '::', and a ':' that is not a parameter is followed by a space"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(located);
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    [Test]
    public async Task AParameterNeverNamedIsTorp0087OnTheParameter()
    {
        const string declaration =
            """[Sql("SELECT :status")] public partial ValueTask<long?> Find(OrderStatus status, string colour);""";

        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0087");
        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo("Parameter 'colour' of 'Find' is not used by its query");
        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("string colour");
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    /// <summary>
    /// ADR-0042, Decision 7: a <c>:name</c> value is never text. Without the refusal the first type
    /// would be spliced by the overload of the handler, and the others would fail at run time.
    /// </summary>
    [Test]
    [Arguments("Torpor.Sessions.Queries.SqlFragment")]
    [Arguments("Torpor.Sessions.Queries.SqlFragment?")]
    [Arguments("Torpor.Sessions.Queries.SqlFragment[]")]
    [Arguments("System.Collections.Generic.List<Torpor.Sessions.Queries.SqlFragment>")]
    public async Task AFragmentParameterIsTorp0088OnTheParameter(string type)
    {
        var declaration =
            $"[Sql(\"SELECT :parts\")] public partial ValueTask<long?> Find({type} parts);";

        var (diagnostics, _) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0088");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"Parameter 'parts' is '{type}', which is SQL text, not a value; a [Sql] method takes values only, so write this query by hand with CreateSQLQuery"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo($"{type} parts");
    }

    [Test]
    [Arguments("Order order", "Shop.Order", "entity")]
    [Arguments("Money total", "Shop.Money", "component")]
    public async Task AParameterNoHoleCanBindIsTorp0088OnTheParameter(
        string parameter,
        string type,
        string kind
    )
    {
        var declaration = $"[Sql(\"SELECT 1\")] public partial ValueTask<long?> Find({parameter});";
        var (diagnostics, _) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0088");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"Parameter '{parameter.Split(' ')[1]}' is '{type}', a mapped {kind}, which SQL cannot bind; pass its identifier or one of its members"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(parameter);
    }

    /// <summary>The same text, written in each way a diagnostic can be located inside it, and with the escapes it writes.</summary>
    [Test]
    [Arguments("\"a {Orderr} b\"", "{Orderr}")]
    [Arguments("\"a \" + \"{Orderr}\" + \" b\"", "{Orderr}")]
    [Arguments("(\"a \" + \"{Orderr}\")", "{Orderr}")]
    [Arguments("@\"a {Orderr} b\"", "{Orderr}")]
    [Arguments("\"\"\"a {Orderr} b\"\"\"", "{Orderr}")]
    [Arguments("\"\"\"\"a {Orderr} b\"\"\"\"", "{Orderr}")]
    [Arguments("\"a\\n{Orderr}\"", "{Orderr}")]
    [Arguments("@\"a \"\"b\"\" {Orderr}\"", "{Orderr}")]
    [Arguments("\"a \\t \\\\ \\x41 \\U0001F600 {Orderr}\"", "{Orderr}")]
    [Arguments("\"a \\u007BOrderr}\"", "\\u007BOrderr}")]
    [Arguments("\"\\n\" + \"{Orderr}\"", "{Orderr}")]
    public async Task AFindingIsLocatedOnTheTokenInsideTheLiteral(string argument, string located)
    {
        var declaration = $"[Sql({argument})] public partial ValueTask<long?> Find();";
        var (diagnostics, _) = Run(declaration);

        await Assert.That(diagnostics.Single().Id).IsEqualTo("TORP0084");
        await Assert.That(TextAt(diagnostics.Single(), declaration)).IsEqualTo(located);
    }

    /// <summary>The lines of a multi-line raw literal are placed one by one, without their indentation.</summary>
    [Test]
    [Arguments("\n")]
    [Arguments("\r\n")]
    public async Task AFindingInAMultiLineRawLiteralIsLocatedOnItsToken(string newLine)
    {
        var declaration = """"
            [Sql("""
                SELECT 1,

                  {Orderr}
                """)]
            public partial ValueTask<long?> Find();
            """".ReplaceLineEndings(newLine);

        var (diagnostics, _) = Run(declaration);

        await Assert.That(TextAt(diagnostics.Single(), declaration)).IsEqualTo("{Orderr}");
    }

    /// <summary>A constant or <c>nameof</c> in the argument is located on the whole argument.</summary>
    [Test]
    public async Task AConstantIsLocatedOnTheWholeArgument()
    {
        const string constant = """
            private const string Text = "{Orderr}";

            [Sql(Text)]
            public partial ValueTask<long?> Find();
            """;

        var (viaConstant, _) = Run(constant);

        await Assert.That(TextAt(viaConstant.Single(), constant)).IsEqualTo("Text");
    }

    [Test]
    [Arguments("ValueTask<int[]>")]
    [Arguments("Task<long>")]
    [Arguments("ValueTask<IList<long>>")]
    [Arguments("ValueTask<IList<Order?>>")]
    [Arguments("ValueTask<IList<Order>?>")]
    [Arguments("long")]
    public async Task AReturnTypeNoSqlQueryProducesIsTorp0078OnTheType(string type)
    {
        var declaration = $"[Sql(\"SELECT 1\")] public partial {type} Find();";
        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0078");
        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(type);
        await Assert.That(MessageOf(diagnostic)).StartsWith($"'Find' returns '{type}'");
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    [Test]
    public async Task AScalarListNeedsANullableElementAndTheMessageSaysSo()
    {
        const string declaration =
            """[Sql("SELECT 1")] public partial ValueTask<IList<long>> Find();""";

        var (diagnostics, _) = Run(declaration);

        await Assert
            .That(MessageOf(diagnostics.Single()))
            .IsEqualTo(
                "'Find' returns 'ValueTask<IList<long>>', which a [Sql] query cannot produce; a scalar list is declared as the session returns it, with a nullable element: return ValueTask<IList<long?>>"
            );
    }

    [Test]
    public async Task ARowOfEntitiesOrOfAClassNeedsNullableReferenceTypesEnabled()
    {
        const string declaration = """
            #nullable disable
            [Sql("SELECT 1")]
            public partial ValueTask<Order> Find();
            #nullable restore
            """;

        var (diagnostics, _) = Run(declaration);

        await Assert
            .That(MessageOf(diagnostics.Single()))
            .IsEqualTo(
                "'Find' returns 'ValueTask<Order>' where nullable reference types are disabled; enable them and return Order? (zero or one) or Order (exactly one)"
            );
    }

    [Test]
    [Arguments("ValueTask<long>")]
    [Arguments("ValueTask<IList<Guid?>>")]
    [Arguments("ValueTask")]
    public async Task RefreshEntityNeedsAnEntityResultAndTheRefusalIsTorp0077(string type)
    {
        var declaration =
            $"[Sql(\"SELECT 1\", RefreshEntity = Torpor.Sessions.EntityRefresh.Full)] public partial {type} Find();";
        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");

        await Assert
            .That(MessageOf(diagnostic))
            .StartsWith(
                "'Find' cannot be a repository query: it sets RefreshEntity, which only a query that returns entities can use; "
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("Find");
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    /// <summary>
    /// <c>ReadOnly = true</c> on a query that returns no entity is TORP0077 with a reason of its own
    /// (ADR-0032, Decision 8): a class, a scalar or a command tracks nothing.
    /// </summary>
    [Test]
    [Arguments("ValueTask<IList<Summary>>")]
    [Arguments("ValueTask<long>")]
    [Arguments("ValueTask<IList<Guid?>>")]
    [Arguments("ValueTask")]
    public async Task ReadOnlyNeedsAnEntityResultAndTheRefusalIsTorp0077(string type)
    {
        var declaration = $$"""
            [Sql("SELECT 1 AS number", ReadOnly = true)] public partial {{type}} Find();

            public sealed class Summary
            {
                public OrderNumber Number { get; set; }
            }
            """;
        var (diagnostics, source) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");

        await Assert
            .That(MessageOf(diagnostic))
            .StartsWith(
                "'Find' cannot be a repository query: it sets ReadOnly, which only a query that returns entities can use; "
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("Find");
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));

        // ReadOnly = false asks nothing, so the same method is a query.
        var (writable, _) = Run(declaration.Replace("ReadOnly = true", "ReadOnly = false"));

        await Assert.That(writable).IsEmpty();
    }

    [Test]
    public async Task AVersionRefreshOfAnEntityWithNoVersionIsTorp0077WithItsOwnReason()
    {
        const string declaration =
            """[Sql("SELECT 1", RefreshEntity = Torpor.Sessions.EntityRefresh.Version)] public partial ValueTask<IList<Order>> Find();""";

        var (diagnostics, source) = Run(declaration);

        await Assert.That(diagnostics.Single().Id).IsEqualTo("TORP0077");

        await Assert
            .That(MessageOf(diagnostics.Single()))
            .StartsWith(
                "'Find' cannot be a repository query: it sets RefreshEntity to Version, but Order has no version; use Full; "
            );

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));

        // A full refresh of the same entity, and a version refresh of an entity with a version, are fine.
        var (full, _) = Run(
            """[Sql("SELECT 1", RefreshEntity = Torpor.Sessions.EntityRefresh.Full)] public partial ValueTask<IList<Order>> Find();"""
        );

        await Assert.That(full).IsEmpty();
    }

    [Test]
    public async Task ARefreshNumberTheEnumDoesNotDefineIsTorp0077()
    {
        const string declaration =
            """[Sql("SELECT 1", RefreshEntity = (Torpor.Sessions.EntityRefresh)9)] public partial ValueTask<IList<Order>> Find();""";

        var (diagnostics, _) = Run(declaration);

        await Assert
            .That(MessageOf(diagnostics.Single()))
            .StartsWith(
                "'Find' cannot be a repository query: it sets RefreshEntity to a value that EntityRefresh does not define; "
            );
    }

    /// <summary>The rules every repository query shares are reported for <c>[Sql]</c> too.</summary>
    [Test]
    public async Task TheDeclarationRulesApplyToSqlQueries()
    {
        const string declaration =
            """[Sql("SELECT 1")] public partial ValueTask<long?> Find<TMarker>() where TMarker : struct;""";

        var (diagnostics, _) = Run(declaration);

        await Assert.That(diagnostics.Single().Id).IsEqualTo("TORP0077");
        await Assert.That(MessageOf(diagnostics.Single())).Contains("it is generic");
    }

    [Test]
    public async Task EveryProblemOfOneMethodIsReportedAtOnce()
    {
        const string declaration =
            """[Sql("{Orderr} :nope {o.Id} }")] public partial ValueTask<long?> Find(string colour);""";

        var (diagnostics, _) = Run(declaration);

        await Assert
            .That(string.Join(",", diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0084,TORP0086,TORP0084,TORP0083,TORP0087");
    }

    /// <summary>A class result is read with the rules of ADR-0015, and each finding lands on the return type.</summary>
    [Test]
    public async Task AClassTheProjectionCannotReadIsRefusedOnTheReturnType()
    {
        const string declaration = """
            [Sql("SELECT 1")]
            public partial ValueTask<NoConstructor?> Find();

            public sealed class NoConstructor
            {
                private NoConstructor() { }

                public string Name { get; set; } = "";
            }
            """;

        var (_, source) = Run(declaration);

        var diagnostic = ContextHarness
            .Run(ContextSources.TradingSession, ContextSources.OrderRepositoryPart(declaration))
            .Run.Diagnostics.Single(found =>
                found.Id.StartsWith("TORP005", StringComparison.Ordinal)
            );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0050");
        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("ValueTask<NoConstructor?>");
        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, string Source) Run(string members)
    {
        var (source, output) = ContextHarness.RunOrderRepository(members);

        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members)
        );

        return ContextHarness.ErrorsOf(output) is { Length: > 0 } errors
            ? throw new InvalidOperationException($"The output does not compile:\n{errors}")
            : (diagnostics, source);
    }

    private static string TextAt(Diagnostic diagnostic, string members) =>
        ContextHarness.TextAt(
            diagnostic,
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members)
        );

    private static string Refusal(string method) =>
        $"throw new global::System.NotSupportedException(\"TradingSession.OrderRepository.{method} was not generated: its declaration has a Torpor build error.\");";

    private static string MessageOf(Diagnostic diagnostic) =>
        diagnostic.GetMessage(CultureInfo.InvariantCulture);
}
