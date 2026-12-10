using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// TORP0072 to TORP0076: the class that carries <c>[Aggregate]</c>, the entities it lists and the
/// repositories nested in it (ADR-0023, Decisions 1 to 3 and 13). A refusal is pinned by its id,
/// by its message, whole or the part that varies, and by the text it is reported on.
/// </summary>
public sealed class ContextDiagnosticTests
{
    private const string DeclareLedger =
        "; declare it as 'public sealed partial class Ledger' and let the generator add the base class and the constructor";

    [Test]
    [Arguments("public sealed class Ledger;", "it is not partial")]
    [Arguments("public static partial class Ledger;", "it is static")]
    [Arguments(
        "public sealed partial class Ledger : Exception;",
        "it has the base class 'Exception'"
    )]
    [Arguments(
        "public sealed partial class Ledger { public Ledger(ISession session, int size) { } }",
        "it declares a constructor taking ISession"
    )]
    [Arguments(
        "public sealed partial class Ledger { public Ledger(ISession? session) : base(session!) { } }",
        "it declares a constructor taking ISession"
    )]
    [Arguments("file sealed partial class Ledger;", "it is a file-local type")]
    [Arguments(
        "public sealed partial class Ledger(int size);",
        "it declares a primary constructor"
    )]
    [Arguments(
        "public sealed partial class Ledger(ISession session);",
        "it declares a primary constructor"
    )]
    public async Task AClassThatCannotBeAContextIsRefusedOnItsName(
        string declaration,
        string reason
    )
    {
        var source = ContextSources.PersistenceFile("[Aggregate(typeof(Order))]\n" + declaration);

        var (run, _) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0072");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"'Ledger' has [Aggregate] but cannot be a session context: {reason}{DeclareLedger}"
            );

        await Assert.That(ContextHarness.TextAt(diagnostic, source)).IsEqualTo("Ledger");
        await Assert.That(ContextHarness.ContextSourceOf(run, "Ledger")).IsEqualTo("");
    }

    [Test]
    public async Task AGenericClassIsRefused()
    {
        var source = ContextSources.PersistenceFile(
            "[Aggregate(typeof(Order))]\npublic sealed partial class Ledger<TMarker>;"
        );

        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0072");
        await Assert.That(MessageOf(diagnostic)).Contains(": it is generic; declare it as");
        await Assert.That(ContextHarness.TextAt(diagnostic, source)).IsEqualTo("Ledger");
    }

    [Test]
    public async Task AClassNestedInATypeThatIsNotPartialIsRefused()
    {
        var source = ContextSources.PersistenceFile(
            """
            public static class Modules
            {
                [Aggregate(typeof(Order))]
                public sealed partial class Ledger;
            }
            """
        );

        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0072");

        await Assert
            .That(MessageOf(diagnostic))
            .Contains(": it is nested in a type that is not partial; declare it as");

        await Assert.That(ContextHarness.TextAt(diagnostic, source)).IsEqualTo("Ledger");
    }

    [Test]
    public async Task AClassNestedInAFileLocalTypeIsRefused()
    {
        var source = ContextSources.PersistenceFile(
            """
            file static partial class Modules
            {
                [Aggregate(typeof(Customer))]
                public sealed partial class Ledger;
            }
            """
        );

        var (run, _) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0072");

        await Assert
            .That(MessageOf(diagnostic))
            .Contains(": it is nested in a file-local type; declare it as");

        await Assert.That(ContextHarness.TextAt(diagnostic, source)).IsEqualTo("Ledger");
        await Assert.That(ContextHarness.ContextSourceOf(run, "Ledger")).IsEqualTo("");
    }

    [Test]
    public async Task AClassThatAlreadyDerivesFromSessionContextIsAccepted()
    {
        var source = ContextSources.PersistenceFile(
            "[Aggregate(typeof(Order))]\npublic sealed partial class Ledger : SessionContext;"
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("OrderRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AnEntityWithoutAMappingIsRefusedOnItsAttributeAndTheOthersAreGenerated()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            [Aggregate(typeof(Person))]
            public sealed partial class Ledger;
            """
        );

        var (run, _) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0073");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "'Person' is listed as an aggregate of 'Ledger' but has no ClassMapping in this assembly; the context must live in the assembly of its mappings"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .IsEqualTo("Aggregate(typeof(Person))");

        await Assert.That(generated).Contains("class OrderRepository");
        await Assert.That(generated).DoesNotContain("PersonRepository");
    }

    [Test]
    public async Task AnEntityWhoseMappingWasRejectedIsNotReportedAsUnmapped()
    {
        var rejected = ContextSources.PersistenceFile(
            """
            public sealed class PersonMapping : Torpor.Mapping.ClassMapping<Person>
            {
                public PersonMapping()
                {
                    Table("people");
                }
            }

            [Aggregate(typeof(Person))]
            public sealed partial class Ledger;
            """
        );

        var (run, _) = ContextHarness.Run(rejected);

        await Assert.That(run.Diagnostics.Select(diagnostic => diagnostic.Id)).Contains("TORP0004");
        await Assert.That(ContextHarness.Reported(rejected)).IsEmpty();
    }

    [Test]
    public async Task AnEntityListedTwiceIsRefusedOnTheSecondAttribute()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            [Aggregate(typeof(Order), Property = "Orders")]
            public sealed partial class Ledger;
            """
        );

        var (_, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0074");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "Aggregates 'Order' and 'Order' of 'Ledger' both produce the member 'Orders'; list each entity once, and set Property = \"…\" or Repository = \"…\" on one [Aggregate] when two entities share a name"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .IsEqualTo("""Aggregate(typeof(Order), Property = "Orders")""");

        // The first aggregate is still generated, so the only error is the Torpor one.
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("""Property = "Orders" """, "Orders")]
    [Arguments("""Repository = "OrderRepository" """, "OrderRepository")]
    public async Task TwoEntitiesThatProduceTheSameMemberAreRefused(string naming, string member)
    {
        var source = ContextSources.PersistenceFile(
            $$"""
            [Aggregate(typeof(Order))]
            [Aggregate(typeof(Customer), {{naming}})]
            public sealed partial class Ledger;
            """
        );

        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0074");

        await Assert
            .That(MessageOf(diagnostic))
            .StartsWith(
                $"Aggregates 'Order' and 'Customer' of 'Ledger' both produce the member '{member}'; "
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .StartsWith("Aggregate(typeof(Customer), ");
    }

    [Test]
    public async Task AChildOfAnOwningCollectionListedAsAnAggregateIsAWarningAndIsStillGenerated()
    {
        var source = ChildSession("OrderLine");

        var (run, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0075");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Warning);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "'OrderLine' is listed as an aggregate of 'Ledger', but it is a child of the collection Order.Lines (Cascade.All | Cascade.DeleteOrphans) and its rows are normally reached through 'Order'; remove the [Aggregate], or suppress this warning if 'OrderLine' is also read on its own"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .IsEqualTo("Aggregate(typeof(OrderLine))");

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("class OrderLineRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AChildOfACollectionThatOwnsItsKeyGetsARepositoryWithoutAdd()
    {
        var source = ChildSession("OrderRemark");

        var (run, output) = ContextHarness.Run(source);
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");
        var diagnostic = ContextHarness.Reported(source).Single();

        // The session refuses at flush a child that is in no collection (ADR-0019), so the typed
        // repository does not offer the call; the rest of it is there.
        await Assert.That(diagnostic.Id).IsEqualTo("TORP0075");
        await Assert.That(MessageOf(diagnostic)).Contains("the collection Order.Remarks (");
        await Assert.That(generated).Contains("class OrderRemarkRepository");

        await Assert
            .That(generated)
            .Contains("public void Delete(global::Shop.OrderRemark entity)");

        await Assert.That(generated).Contains("public global::Shop.OrderRemark? Get(");
        await Assert.That(generated).DoesNotContain("public void Add(");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AChildOfAnInverseCollectionKeepsAdd()
    {
        var (run, _) = ContextHarness.Run(ChildSession("OrderLine"));

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("public void Add(global::Shop.OrderLine entity)");
    }

    [Test]
    public async Task AChildOfACollectionThatDoesNotDeleteOrphansIsNoWarning()
    {
        await Assert.That(ContextHarness.Reported(ChildSession("OrderEvent"))).IsEmpty();
    }

    [Test]
    public async Task TheWarningOfAListedChildIsSuppressedByAPragmaAroundItsAttribute()
    {
        var source = ContextSources.PersistenceFile(
            """
            #pragma warning disable TORP0075
            [Aggregate(typeof(OrderLine))]
            #pragma warning restore TORP0075
            public sealed partial class Ledger;
            """
        );

        var unsuppressed = ContextHarness.Run(ChildSession("OrderLine"));
        var suppressed = ContextHarness.Run(source);

        // The generator reports the warning both times, and the driver hands both to the build.
        // It does not drop the second: it marks it as suppressed in source, in its run result and
        // in what it delivers, and a suppressed diagnostic is one the compiler does not show.
        await Assert.That(StatesOf(unsuppressed.Run.Diagnostics)).IsEqualTo("TORP0075:shown");
        await Assert.That(StatesOf(unsuppressed.Delivered)).IsEqualTo("TORP0075:shown");
        await Assert.That(StatesOf(suppressed.Run.Diagnostics)).IsEqualTo("TORP0075:suppressed");
        await Assert.That(StatesOf(suppressed.Delivered)).IsEqualTo("TORP0075:suppressed");
    }

    [Test]
    public async Task ARepositoryOfAnEntityThatIsNotAnAggregateIsRefusedOnItsName()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            [Aggregate(typeof(Customer))]
            public sealed partial class Ledger
            {
                public sealed partial class PersonRepository
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (_, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0076");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "'Ledger.PersonRepository' declares partial methods, but 'Person' is not an aggregate of 'Ledger'; the aggregates are: Order, Customer; add [Aggregate(typeof(Person))] or implement them by hand"
            );

        await Assert.That(ContextHarness.TextAt(diagnostic, source)).IsEqualTo("PersonRepository");

        // Nothing is generated for a repository that is not one of the context's, so the compiler
        // also reports the method as not implemented.
        await Assert.That(ContextHarness.ErrorsOf(output)).Contains("CS8795");
    }

    [Test]
    public async Task ARepositoryNamedAfterAnAggregateWhoseRepositoryWasRenamedIsToldItsName()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            [Aggregate(typeof(Customer), Repository = "Buyers")]
            public sealed partial class Ledger
            {
                public sealed partial class CustomerRepository
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0076");

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                "'Ledger.CustomerRepository' declares partial methods, but the repository of 'Customer' in 'Ledger' is named 'Buyers'; declare the methods in 'Buyers' or implement them by hand"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .IsEqualTo("CustomerRepository");
    }

    [Test]
    public async Task AChildOfTwoOwningCollectionsIsNamedByTheOneThatOwnsItsKey()
    {
        var source = ChildSession("Attachment");

        var (run, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        // Customer.Attachments owns the rows through the child's reference and comes first by
        // name; Order.Attachments owns the key too, which is what decides.
        await Assert.That(diagnostic.Id).IsEqualTo("TORP0075");
        await Assert.That(MessageOf(diagnostic)).Contains("the collection Order.Attachments (");
        await Assert.That(generated).Contains("class AttachmentRepository");
        await Assert.That(generated).DoesNotContain("public void Add(");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("public sealed partial record Ledger;")]
    [Arguments("public sealed record Ledger(int Size);")]
    public async Task ARecordIsRefused(string declaration)
    {
        var source = ContextSources.PersistenceFile($"[Aggregate(typeof(Order))]\n{declaration}");

        var (run, _) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0072");
        await Assert.That(MessageOf(diagnostic)).Contains(": it is a record; declare it as");
        await Assert.That(ContextHarness.TextAt(diagnostic, source)).IsEqualTo("Ledger");
        await Assert.That(ContextHarness.ContextSourceOf(run, "Ledger")).IsEqualTo("");
    }

    [Test]
    [Arguments("public", "Memo", "the entity 'Memo'")]
    [Arguments("protected internal", "Memo", "the entity 'Memo'")]
    [Arguments("public", "Ticket", "the identifier 'Shop.Persistence.TicketId' of 'Ticket'")]
    public async Task ARepositoryPartMoreVisibleThanWhatItExposesIsRefusedOnItsName(
        string accessibility,
        string entity,
        string lessVisible
    )
    {
        var source = VisibilitySource(
            $$"""
            [Aggregate(typeof({{entity}}))]
            public partial class Ledger
            {
                {{accessibility}} sealed partial class {{entity}}Repository;
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);
        var diagnostic = ContextHarness.Reported(source).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0098");
        await Assert.That(diagnostic.Severity).IsEqualTo(DiagnosticSeverity.Error);

        await Assert
            .That(MessageOf(diagnostic))
            .IsEqualTo(
                $"'Ledger.{entity}Repository' is declared {accessibility}, but its members expose {lessVisible}, which is less accessible; declare the part as internal"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, source))
            .IsEqualTo($"{entity}Repository");

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .DoesNotContain($"class {entity}Repository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("public partial class Ledger", "internal")]
    [Arguments("internal partial class Ledger", "public")]
    [Arguments("public partial class Ledger", "private protected")]
    public async Task ARepositoryPartNoMoreVisibleThanWhatItExposesIsAccepted(
        string context,
        string accessibility
    )
    {
        var source = VisibilitySource(
            $$"""
            [Aggregate(typeof(Memo))]
            {{context}}
            {
                {{accessibility}} sealed partial class MemoRepository;
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("class MemoRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ARepositoryPartWithoutAModifierIsPrivateAndSoIsItsProperty()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Ledger
            {
                sealed partial class OrderRepository;

                public OrderRepository? Exposed => null;
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);

        // What the user wrote: a nested class without a modifier is private. Nothing is reported;
        // the property is private with it, and the user's own public use of the class is what the
        // compiler refuses.
        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("private OrderRepository Orders => ");

        await Assert.That(ContextHarness.ErrorsOf(output)).Contains("CS0053");
    }

    [Test]
    public async Task AMemberOfTheContextNamedSessionDoesNotReachTheGeneratedBodies()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Ledger
            {
                public new int Session => 1;
            }
            """
        );

        var (_, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AMemberOfARepositoryPartNamedAsTheSessionFieldDoesNotClashWithIt()
    {
        var part = ContextSources.OrderRepositoryPart(
            """
            private int _session = 1;

            public int Twice => _session * 2;

            public partial ValueTask<long> CountAll();
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);

        await Assert.That(ContextHarness.Reported(ContextSources.TradingSession, part)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "TradingSession"))
            .Contains("private readonly global::Torpor.Sessions.ISession _session2;");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>The declarations, with an internal entity and a public entity whose identifier is internal.</summary>
    private static string VisibilitySource(string declarations) =>
        ContextSources.PersistenceFile(
            $$"""
            internal sealed class Memo
            {
                private int _id;
            }

            internal sealed class MemoMapping : Torpor.Mapping.ClassMapping<Memo>
            {
                public MemoMapping()
                {
                    Table("memos");
                    Id<int>("_id");
                }
            }

            internal readonly record struct TicketId(int Value);

            internal sealed class TicketIdConverter : Torpor.Conversion.IValueConverter<TicketId, int>
            {
                public static int ToProvider(TicketId value) => value.Value;

                public static TicketId FromProvider(int value) => new(value);
            }

            public sealed class Ticket
            {
                private TicketId _id;
            }

            internal sealed class TicketMapping : Torpor.Mapping.ClassMapping<Ticket>
            {
                public TicketMapping()
                {
                    Table("tickets");
                    Id<TicketId>("_id").ConvertedBy<TicketIdConverter, int>();
                }
            }

            {{declarations}}
            """
        );

    private static string ChildSession(string child) =>
        ContextSources.PersistenceFile(
            $$"""
            [Aggregate(typeof({{child}}))]
            public sealed partial class Ledger;
            """
        );

    private static string MessageOf(Diagnostic diagnostic) =>
        diagnostic.GetMessage(CultureInfo.InvariantCulture);

    /// <summary>Each context diagnostic among those given, with whether a build would show it.</summary>
    private static string StatesOf(ImmutableArray<Diagnostic> diagnostics) =>
        string.Join(
            ",",
            diagnostics
                .Where(diagnostic => string.CompareOrdinal(diagnostic.Id, "TORP0072") >= 0)
                .Select(diagnostic =>
                    $"{diagnostic.Id}:{(diagnostic.IsSuppressed ? "suppressed" : "shown")}"
                )
        );
}
