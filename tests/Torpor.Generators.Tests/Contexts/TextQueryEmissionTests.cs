using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>The criteria calls generated for each form <c>[Query]</c> accepts (ADR-0023, Decision 8).</summary>
public sealed class TextQueryEmissionTests
{
    private const string Orders = "global::Shop.Persistence.OrderColumns";
    private const string Restrictions = "global::Torpor.Sessions.Queries.Criteria.Restrictions";

    private const string ToArray =
        "global::System.Linq.Enumerable.ToArray<global::System.Guid>(@ids)";

    [Test]
    [Arguments("o.Priority == priority", "Priority.Eq(@priority)")]
    [Arguments("o.Priority != priority", "Priority.Ne(@priority)")]
    [Arguments("o.Priority < priority", "Priority.Lt(@priority)")]
    [Arguments("o.Priority <= priority", "Priority.Le(@priority)")]
    [Arguments("o.Priority > priority", "Priority.Gt(@priority)")]
    [Arguments("o.Priority >= priority", "Priority.Ge(@priority)")]
    [Arguments("priority == o.Priority", "Priority.Eq(@priority)")]
    [Arguments("priority != o.Priority", "Priority.Ne(@priority)")]
    [Arguments("priority < o.Priority", "Priority.Gt(@priority)")]
    [Arguments("priority <= o.Priority", "Priority.Ge(@priority)")]
    [Arguments("priority > o.Priority", "Priority.Lt(@priority)")]
    [Arguments("priority >= o.Priority", "Priority.Le(@priority)")]
    [Arguments("((o.Priority) == (priority))", "Priority.Eq(@priority)")]
    public async Task AComparisonIsTheColumnsOwnCallMirroredWhenTheParameterComesFirst(
        string condition,
        string call
    )
    {
        await Assert.That(WhereOf(condition, "int priority")).IsEqualTo($".Where({Orders}.{call})");
    }

    /// <summary>The local a collection is read into takes no parameter's name.</summary>
    [Test]
    public async Task AParameterNamedAsTheLocalOfACollectionStillCompiles()
    {
        var (_, output) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                "[Query(\"from o in Orders where ids.Contains(o.Id) || __ids.Contains(o.Id) select o\")] public partial ValueTask<IList<Order>> Find(System.Collections.Generic.List<System.Guid> ids, System.Collections.Generic.List<System.Guid> __ids);"
            )
        );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEmpty();
    }

    [Test]
    public async Task AndBindsTighterThanOrAndAChainIsOneJunction()
    {
        var where = WhereOf(
            "o.Priority == a || o.Priority == b && o.Priority == c || o.Priority == d",
            "int a, int b, int c, int d"
        );

        await Assert
            .That(where)
            .IsEqualTo(
                $".Where({Restrictions}.Or({Eq("a")}, {Restrictions}.And({Eq("b")}, {Eq("c")}), {Eq("d")}))"
            );
    }

    [Test]
    public async Task ParenthesesAndNotKeepTheirMeaning()
    {
        var where = WhereOf(
            "(o.Priority == a || o.Priority == b) && !(o.Priority == c && (o.Priority == d))",
            "int a, int b, int c, int d"
        );

        await Assert
            .That(where)
            .IsEqualTo(
                $".Where({Restrictions}.And({Restrictions}.Or({Eq("a")}, {Eq("b")}), {Restrictions}.Not({Restrictions}.And({Eq("c")}, {Eq("d")}))))"
            );
    }

    [Test]
    [Arguments("o.Notes == null", "Notes.IsNull()")]
    [Arguments("null != o.Notes", "Notes.IsNotNull()")]
    [Arguments("o.CustomerId == null", "CustomerId.IsNull()")]
    public async Task ANullTestIsIsNullOrIsNotNull(string condition, string call)
    {
        await Assert.That(WhereOf(condition, "")).IsEqualTo($".Where({Orders}.{call})");
    }

    [Test]
    public async Task ContainsIsInAndAnArrayIsPassedAsItIs()
    {
        await Assert
            .That(WhereOf("ids.Contains(o.Id)", "System.Guid[] ids"))
            .IsEqualTo($".Where({Orders}.Id.In(@ids))");
    }

    /// <summary>A collection is read once, however many tests take it: it may give its elements only once.</summary>
    [Test]
    [Arguments("List<System.Guid> ids", ToArray)]
    [Arguments("IReadOnlyCollection<System.Guid> ids", ToArray)]
    [Arguments("IEnumerable<System.Guid> ids", ToArray)]
    [Arguments("System.ArraySegment<System.Guid> ids", "[.. @ids]")]
    public async Task ACollectionThatIsNoArrayIsReadOnceIntoALocal(string parameter, string read)
    {
        var implementation = Implementation(
            "from o in Orders where ids.Contains(o.Id) || !ids.Contains(o.Id) select o",
            $"public partial ValueTask<IList<Order>> Find({parameter});"
        );

        await Assert.That(implementation).Contains($"global::System.Guid[] __ids = {read};");
        await Assert.That(implementation.Split(read).Length).IsEqualTo(2);
        await Assert.That(implementation.Split("Id.In(__ids)").Length).IsEqualTo(3);
    }

    /// <summary>A null array is an empty span to <c>In</c>, so <c>!Contains</c> would read every row.</summary>
    [Test]
    [Arguments("ValueTask<IList<Order>>")]
    [Arguments("ValueTask<Order?>")]
    [Arguments("ValueTask<Order>")]
    [Arguments("ValueTask<long>")]
    [Arguments("ValueTask<bool>")]
    public async Task ANullArrayIsRefusedBeforeTheQueryIsBuilt(string type)
    {
        var implementation = Implementation(
            "from o in Orders where !ids.Contains(o.Id) select o",
            $"public partial {type} Find(System.Guid[] ids);"
        );

        var guard = implementation.IndexOf(
            "ArgumentNullException.ThrowIfNull(@ids, nameof(@ids));",
            System.StringComparison.Ordinal
        );

        await Assert.That(guard).IsGreaterThanOrEqualTo(0);

        await Assert
            .That(guard)
            .IsLessThan(implementation.IndexOf(".Query<", System.StringComparison.Ordinal));
    }

    /// <summary>A collection's null would otherwise name no parameter of the method.</summary>
    [Test]
    public async Task ANullCollectionIsRefusedByTheNameOfItsParameter()
    {
        await Assert
            .That(
                Implementation(
                    "from o in Orders where ids.Contains(o.Id) select o",
                    "public partial ValueTask<IList<Order>> Find(List<System.Guid> ids);"
                )
            )
            .Contains("ArgumentNullException.ThrowIfNull(@ids, nameof(@ids));");
    }

    /// <summary>A struct is never null, and testing it would box it.</summary>
    [Test]
    public async Task ACollectionThatIsAStructIsSpreadAndNeedsNoGuard()
    {
        var implementation = Implementation(
            "from o in Orders where ids.Contains(o.Id) select o",
            "public partial ValueTask<IList<Order>> Find(System.ArraySegment<System.Guid> ids);"
        );

        await Assert.That(implementation).Contains("__ids = [.. @ids];");
        await Assert.That(implementation).DoesNotContain("ThrowIfNull");
    }

    /// <summary>A default <c>ImmutableArray</c> spreads as an empty span, as a null array does.</summary>
    [Test]
    public async Task ADefaultImmutableArrayIsRefusedLikeANullOne()
    {
        var implementation = Implementation(
            "from o in Orders where !ids.Contains(o.Id) select o",
            "public partial ValueTask<IList<Order>> Find(System.Collections.Immutable.ImmutableArray<System.Guid> ids);"
        );

        await Assert.That(implementation).Contains("if (@ids.IsDefault)");

        await Assert
            .That(implementation)
            .Contains("throw new global::System.ArgumentNullException(nameof(@ids));");
    }

    /// <summary>A spread takes the type's own <c>GetEnumerator</c>, which need not give the element.</summary>
    [Test]
    public async Task ACollectionIsReadThroughTheInterfaceItDeclaresItsElementsBy()
    {
        const string members = """
            public sealed class Ids : IEnumerable<System.Guid>
            {
                IEnumerator<System.Guid> IEnumerable<System.Guid>.GetEnumerator() => null!;

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!;

                public System.Collections.IEnumerator GetEnumerator() => null!;
            }

            [Query("from o in Orders where ids.Contains(o.Id) select o")]
            public partial ValueTask<IList<Order>> Find(Ids ids);
            """;

        var (_, output) = ContextHarness.RunOrderRepository(members);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>A struct whose own enumerator gives no element is read through its interface.</summary>
    [Test]
    public async Task AStructWithAnEnumeratorOfItsOwnIsReadThroughTheInterface()
    {
        const string members = """
            public readonly struct Ids : IEnumerable<System.Guid>
            {
                IEnumerator<System.Guid> IEnumerable<System.Guid>.GetEnumerator() => null!;

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!;

                public System.Collections.IEnumerator GetEnumerator() => null!;
            }

            [Query("from o in Orders where ids.Contains(o.Id) select o")]
            public partial ValueTask<IList<Order>> Find(Ids ids);
            """;

        var (_, output) = ContextHarness.RunOrderRepository(members);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>A spread of a struct with two element types does not say which it takes (CS1640).</summary>
    [Test]
    public async Task AStructWithTwoElementTypesIsReadThroughTheFirst()
    {
        const string members = """
            public readonly struct Ids : IEnumerable<System.Guid>, IEnumerable<string>
            {
                IEnumerator<System.Guid> IEnumerable<System.Guid>.GetEnumerator() => null!;

                IEnumerator<string> IEnumerable<string>.GetEnumerator() => null!;

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!;
            }

            [Query("from o in Orders where ids.Contains(o.Id) select o")]
            public partial ValueTask<IList<Order>> Find(Ids ids);
            """;

        var (_, output) = ContextHarness.RunOrderRepository(members);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>A <c>ref struct</c> cannot be read by an async method, so it is no collection here.</summary>
    [Test]
    public async Task ARefStructCollectionIsRefused()
    {
        const string members = """
            public ref struct Ids : IEnumerable<System.Guid>
            {
                IEnumerator<System.Guid> IEnumerable<System.Guid>.GetEnumerator() => null!;

                System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => null!;
            }

            [Query("from o in Orders where ids.Contains(o.Id) select o")]
            public partial ValueTask<bool> Any(Ids ids);
            """;

        var diagnostics = TextQueryLocations.Reported(members);

        await Assert.That(diagnostics.Select(diagnostic => diagnostic.Id)).Contains("TORP0081");
    }

    [Test]
    public async Task TheLocalOfACollectionTakesNoNameOfAParameter()
    {
        const string members = """
            [Query("from o in Orders where ids.Contains(o.Id) && o.Priority == __ids select o")]
            public partial ValueTask<IList<Order>> Find(List<System.Guid> ids, int __ids);
            """;

        var (_, output) = ContextHarness.RunOrderRepository(members);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>The source is a name as C# reads it: <c>@</c> is not part of it.</summary>
    [Test]
    public async Task ARepositoryNamedWithAnAtSignIsTheSameRepository()
    {
        var implementation = Implementation(
            "from o in @Orders select o",
            "public partial ValueTask<IList<Order>> Find();"
        );

        await Assert.That(implementation).Contains("Query<global::Shop.Order>()");
    }

    [Test]
    public async Task EachWhereClauseIsItsOwnWhereAndOrderingsFollowInOrder()
    {
        var implementation = Implementation(
            "from o in Orders where o.Total.Amount > minimum orderby o.Priority descending, o.Total.Amount ascending, o.Id where o.Status == status select o",
            "public partial ValueTask<IList<Order>> Find(decimal minimum, OrderStatus status, Torpor.Sessions.Associations.Association<Order> lines, CancellationToken cancellationToken);"
        );

        await Assert
            .That(implementation)
            .Contains(
                $".Query<global::Shop.Order>().Where({Orders}.TotalAmount.Gt(@minimum)).Where({Orders}.Status.Eq(@status)).OrderBy({Orders}.Priority.Desc()).OrderBy({Orders}.TotalAmount).OrderBy({Orders}.Id).Fetch(@lines).ListAsync(@cancellationToken);"
            );
    }

    [Test]
    [Arguments("ValueTask<Order?>", "UniqueResultAsync();")]
    [Arguments("ValueTask<Order>", "?? throw new global::System.InvalidOperationException(")]
    [Arguments("ValueTask<long>", ".CountAsync();")]
    [Arguments("ValueTask<bool>", ".CountAsync().ConfigureAwait(false) > 0;")]
    public async Task TheReturnTypeDecidesTheTerminalCall(string type, string terminal)
    {
        var implementation = Implementation(
            "from o in Orders where o.Priority == a && o.Priority == b orderby o.Id select o",
            $"public partial {type} Find(int a, int b);"
        );

        await Assert.That(implementation).Contains(terminal);

        // A count takes no order.
        await Assert
            .That(implementation.Contains(".OrderBy(", System.StringComparison.Ordinal))
            .IsEqualTo(!type.Contains("long") && !type.Contains("bool"));
    }

    [Test]
    public async Task AQueryWithNoWhereReadsEveryRow()
    {
        await Assert
            .That(
                Implementation(
                    "from order in Orders select order",
                    "public partial ValueTask<IList<Order>> Find();"
                )
            )
            .Contains(".Query<global::Shop.Order>().ListAsync();");
    }

    [Test]
    [Arguments("from o in Orders select o // every one")]
    [Arguments("from o in Orders select o\n/* every one */")]
    [Arguments("/* all */ from o in Orders\nselect o\n// every one\n")]
    public async Task ACommentAroundTheQueryIsReadPast(string query)
    {
        var members =
            $"[Query(\"\"\"\n    {query.Replace("\n", "\n    ")}\n    \"\"\")] public partial ValueTask<IList<Order>> Find();";

        var (source, output) = ContextHarness.RunOrderRepository(members);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains(".Query<global::Shop.Order>().ListAsync();");
    }

    private static string Eq(string parameter) => $"{Orders}.Priority.Eq(@{parameter})";

    /// <summary>The <c>Where</c> calls of the query <c>from o in Orders where … select o</c>.</summary>
    private static string WhereOf(string condition, string parameters)
    {
        var body = Implementation(
            $"from o in Orders where {condition} select o",
            $"public partial ValueTask<IList<Order>> Find({parameters});"
        );

        var start = body.IndexOf(".Where(", System.StringComparison.Ordinal);
        var end = body.IndexOf(".ListAsync(", System.StringComparison.Ordinal);

        return body[start..end];
    }

    /// <summary>The method generated for a query, in an output that compiles with no warning of its own.</summary>
    private static string Implementation(string query, string declaration)
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            $"[Query(\"{query}\")] {declaration}"
        );

        var errors = ContextHarness.ErrorsOf(output);

        return errors.Length > 0
            ? throw new System.InvalidOperationException($"{errors}\n{source}")
            : ContextHarness.ImplementationOf(source, "Find");
    }
}
