using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// TORP0077 to TORP0082: the partial methods of a repository as signature queries (ADR-0023,
/// Decisions 4, 5 and 13). A refusal is pinned by its id, its message, the text it is reported on
/// and the throwing body its method gets, in an output that still compiles.
/// </summary>
public sealed class SignatureQueryDiagnosticTests
{
    private const string QueryRule =
        "; a repository query is a partial instance method whose value parameters are equality filters by name, with at most one CancellationToken; write anything else by hand over Query()";

    private const string ReturnOneOf =
        ", which a repository query cannot produce; return ValueTask<IList<Order>>, ValueTask<Order?>, ValueTask<Order>, ValueTask<long> (count) or ValueTask<bool> (exists)";

    private const string OrderMembers =
        "Id, Number, Status, Quantity, Weight, Priority, Notes, TotalAmount, TotalCurrency, CustomerId";

    [Test]
    [Arguments(
        "public partial ValueTask<long> Tally<TMarker>(OrderStatus status) where TMarker : struct;",
        "it is generic"
    )]
    [Arguments(
        "public partial ref ValueTask<long> Tally(OrderStatus status);",
        "it returns by reference"
    )]
    [Arguments(
        "public partial ref readonly ValueTask<long> Tally(OrderStatus status);",
        "it returns by reference"
    )]
    [Arguments(
        "public partial ValueTask<long> Tally(in OrderStatus status);",
        "parameter 'status' is ref, in or out"
    )]
    [Arguments(
        "public partial ValueTask<long> Tally(OrderStatus status, CancellationToken first, CancellationToken second);",
        "it has two CancellationToken parameters"
    )]
    public async Task AMethodThatCannotBeAQueryIsRefusedOnItsNameAndThrows(
        string declaration,
        string reason
    )
    {
        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo($"'Tally' cannot be a repository query: {reason}{QueryRule}");

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("Tally");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Tally"))
            .Contains(Refusal("Tally"));

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("Task<Order>")]
    [Arguments("ValueTask")]
    [Arguments("ValueTask<int>")]
    [Arguments("ValueTask<string>")]
    [Arguments("ValueTask<IList<Order?>>")]
    [Arguments("ValueTask<IList<Order>?>")]
    [Arguments("ValueTask<List<Order>>")]
    [Arguments("IList<Order>")]
    public async Task AReturnTypeNoQueryProducesIsRefusedOnTheTypeAndThrows(string type)
    {
        var declaration = $"public partial {type} Find(OrderStatus status);";

        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0078");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert.That(MessageOf(diagnostic)).IsEqualTo($"'Find' returns '{type}'{ReturnOneOf}");
        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(type);

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AnEntityReturnedWhereNullableReferenceTypesAreDisabledIsRefused()
    {
        const string declaration = """
            #nullable disable
            public partial ValueTask<Order> Find(OrderNumber number);
            #nullable restore
            """;

        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0078");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "'Find' returns 'ValueTask<Order>' where nullable reference types are disabled; enable them and return Order? (zero or one) or Order (exactly one)"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("ValueTask<Order>");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AListReturnedWhereNullableReferenceTypesAreDisabledIsAccepted()
    {
        const string declaration = """
            #nullable disable
            public partial ValueTask<IList<Order>> Find(OrderNumber number);
            #nullable restore
            """;

        var (diagnostics, source, output) = Run(declaration);

        await Assert.That(diagnostics).IsEmpty();

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(".ListAsync();");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("ValueTask<IList<Customer>>", "Customer")]
    [Arguments("ValueTask<Customer?>", "Customer")]
    [Arguments("ValueTask<Customer>", "Customer")]
    [Arguments("ValueTask<IList<OrderLine>>", "OrderLine")]
    public async Task AnotherMappedEntityThanTheRepositorysIsRefusedOnTheReturnType(
        string type,
        string returned
    )
    {
        var declaration = $"public partial {type} Find(OrderStatus status);";

        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0079");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo($"'Find' returns '{returned}' rows, but its query reads 'Order'");

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(type);

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(Refusal("Find"));

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("string colour")]
    [Arguments("Money total")]
    [Arguments("IList<OrderLine> lines")]
    public async Task AParameterThatNamesNoMemberIsRefusedOnTheParameterWithTheMembers(
        string parameter
    )
    {
        var declaration = $"public partial ValueTask<long> Tally({parameter});";
        var name = parameter.Split(' ').Last();

        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0080");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"Parameter '{name}' of 'Tally' matches no mapped member of 'Order', so it cannot be an equality filter; the members are: {OrderMembers}; write anything else by hand over Query()"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(parameter);

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Tally"))
            .Contains(Refusal("Tally"));

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task TwoParametersThatNameOneMemberAreRefusedOnTheSecond()
    {
        const string declaration =
            "public partial ValueTask<long> Tally(OrderStatus status, OrderStatus Status);";

        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0080");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"Parameter 'Status' of 'Tally' matches the member 'Status' of 'Order', as parameter 'status' does, so it cannot be an equality filter; the members are: {OrderMembers}; write anything else by hand over Query()"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("OrderStatus Status");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Tally"))
            .Contains(Refusal("Tally"));

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("string orderid", "TORP0080", "")]
    [Arguments("string Orderid", "", "OrderLineColumns.Orderid.Eq(@Orderid)")]
    [Arguments("Guid OrderId", "", "OrderLineColumns.OrderId.Eq(@OrderId)")]
    public async Task AParameterThatMatchesTwoMembersOnlyByIgnoringCaseIsRefused(
        string parameter,
        string reported,
        string filter
    )
    {
        // A mapping refuses two members that differ only by case (TORP0008), but the key of a
        // reference is named by the columns alone, so OrderId and Orderid can stand side by side.
        var source = ContextSources.PersistenceFile(
            $$"""
            #pragma warning disable TORP0075
            [Aggregate(typeof(OrderLine))]
            #pragma warning restore TORP0075
            public sealed partial class Ledger
            {
                public sealed partial class OrderLineRepository
                {
                    public partial ValueTask<long> Tally({{parameter}});
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        var diagnostics = ContextHarness
            .Reported(source)
            .Where(diagnostic => diagnostic.Id != "TORP0075")
            .ToList();

        await Assert
            .That(string.Join(",", diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo(reported);

        await Assert
            .That(string.Join("|", diagnostics.Select(MessageOf)))
            .IsEqualTo(
                reported.Length == 0
                    ? ""
                    : "Parameter 'orderid' of 'Tally' matches the members OrderId and Orderid of 'OrderLine', which differ only by case, so it cannot be an equality filter; the members are: Id, OrderId, Orderid; write anything else by hand over Query()"
            );

        await Assert
            .That(ContextHarness.ImplementationOf(generated, "Tally"))
            .Contains(filter.Length == 0 ? "was not generated" : filter);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("int quantity")]
    [Arguments("int weight")]
    [Arguments("byte priority")]
    [Arguments("long quantity")]
    [Arguments("string notes")]
    public async Task AParameterOfTheColumnsTypeOrOfANumericTypeThatConvertsToItIsAccepted(
        string parameter
    )
    {
        var (diagnostics, source, output) = Run(
            $"public partial ValueTask<long> Tally({parameter});"
        );

        await Assert.That(diagnostics).IsEmpty();

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Tally"))
            .Contains(".CountAsync();");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("decimal priority", "decimal", "Priority", "int")]
    [Arguments("long priority", "long", "Priority", "int")]
    [Arguments("double weight", "double", "Weight", "decimal")]
    [Arguments("string number", "string", "Number", "Shop.OrderNumber")]
    [Arguments("OrderStatus? status", "Shop.OrderStatus?", "Status", "Shop.OrderStatus")]
    [Arguments("long? quantity", "long?", "Quantity", "long")]
    [Arguments("string? notes", "string?", "Notes", "string")]
    public async Task AParameterOfAnotherTypeOrANullableOneIsRefusedOnTheParameter(
        string parameter,
        string type,
        string member,
        string compared
    )
    {
        var declaration = $"public partial ValueTask<long> Tally({parameter});";
        var name = parameter.Split(' ').Last();

        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0081");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"Parameter '{name}' is '{type}', but 'Order.{member}' compares with '{compared}' or a numeric type C# converts to it implicitly"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(parameter);

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Tally"))
            .Contains(Refusal("Tally"));

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ADatabaseGeneratedVersionIsRefusedOnTheParameter()
    {
        const string declaration = "public partial ValueTask<long> Tally(uint rowVersion);";

        var part = ContextSources.CustomerRepositoryPart(declaration);
        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var diagnostic = ContextHarness.Reported(ContextSources.TradingSession, part).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0082");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "Parameter 'rowVersion': 'RowVersion' cannot be compared: it is a database-generated version (ADR-0016)"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part))
            .IsEqualTo("uint rowVersion");

        await Assert
            .That(
                ContextHarness.ImplementationOf(
                    ContextHarness.ContextSourceOf(run, "TradingSession"),
                    "Tally"
                )
            )
            .Contains("TradingSession.CustomerRepository.Tally was not generated");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("public partial Order? Get(Guid id);", "Get(TId)")]
    [Arguments(
        "public partial ValueTask<Order?> GetAsync(Guid id, CancellationToken cancellationToken = default);",
        "GetAsync(TId, CancellationToken)"
    )]
    [Arguments(
        "public partial ValueTask<long> Get(Guid id, Torpor.Sessions.Associations.Association<Order> fetch);",
        "Get(TId, Association<TEntity>)"
    )]
    [Arguments("public partial void Add(Order? entity);", "Add(TEntity)")]
    [Arguments("public partial ValueTask<long> Delete(Order order);", "Delete(TEntity)")]
    [Arguments("public partial ValueTask<long> Query();", "Query()")]
    public async Task AMethodThatDeclaresAGeneratedMemberAgainIsRefusedAndStandsInItsPlace(
        string declaration,
        string member
    )
    {
        var (diagnostics, source, output) = Run(declaration);
        var diagnostic = diagnostics.First(reported => reported.Id == "TORP0077");
        var name = member.Split('(')[0];

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"'{name}' cannot be a repository query: it has the name and the parameters of the generated member '{member}'{QueryRule}"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo(name);
        await Assert.That(source).Contains(Refusal(name));

        // The forwarder is left out, so the compiler has no second declaration to refuse.
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AMethodOfAGeneratedMembersNameAndOtherParametersIsAQuery()
    {
        var (diagnostics, source, output) = Run(
            "public partial ValueTask<Order?> Get(OrderNumber number);"
        );

        await Assert.That(diagnostics).IsEmpty();
        await Assert.That(source).Contains(".Number.Eq(@number)).UniqueResultAsync();");

        await Assert
            .That(source)
            .Contains("this.Session.Get<global::Shop.Order, global::System.Guid>(id);");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AMethodNamedAsTheSessionPropertyIsRefused()
    {
        const string declaration = "public partial ValueTask<long> Session();";

        var (diagnostics, _, _) = Run(declaration);
        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"'Session' cannot be a repository query: it has the name of the generated property 'Session'{QueryRule}"
            );

        await Assert.That(TextAt(diagnostic, declaration)).IsEqualTo("Session");
    }

    [Test]
    public async Task TheProblemsOfOneMethodAccumulate()
    {
        var (diagnostics, _, output) = Run(
            "public partial Task<Order> Find<TMarker>(string colour, long? quantity, CancellationToken cancellationToken);"
        );

        await Assert
            .That(string.Join(",", diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0077,TORP0078,TORP0080,TORP0081");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task APartialMethodThatStatesNoAccessibilityIsNotAQuery()
    {
        var (diagnostics, source, output) = Run("partial void Changed(string colour);");

        await Assert.That(diagnostics).IsEmpty();
        await Assert.That(ContextHarness.ImplementationOf(source, "Changed")).IsEqualTo("");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    private static (ImmutableArray<Diagnostic> Diagnostics, string Source, Compilation Output) Run(
        string members
    )
    {
        var (source, output) = ContextHarness.RunOrderRepository(members);

        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members)
        );

        return (diagnostics, source, output);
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
