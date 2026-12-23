using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>The constants <c>[Query]</c> compares a member with (ADR-0023, Open question 6).</summary>
public sealed class TextQueryLiteralTests
{
    private const string Orders = "global::Shop.Persistence.OrderColumns";
    private const string Rows = "public partial ValueTask<IList<Order>> Find";

    [Test]
    [Arguments("o.Priority == 3", "Priority.Eq(3)")]
    [Arguments("3 < o.Priority", "Priority.Gt(3)")]
    [Arguments("o.Priority != -3", "Priority.Ne(-3)")]
    [Arguments("o.Priority == 0x1F", "Priority.Eq(0x1F)")]
    // The one number that is an int only with its sign.
    [Arguments("o.Priority > -2147483648", "Priority.Gt(-2147483648)")]
    [Arguments("o.Quantity > -9223372036854775808L", "Quantity.Gt(-9223372036854775808L)")]
    [Arguments("o.Quantity >= 1_000L", "Quantity.Ge(1_000L)")]
    [Arguments("o.Weight < 2.5m", "Weight.Lt(2.5m)")]
    [Arguments("o.Total.Amount > 100m", "TotalAmount.Gt(100m)")]
    [Arguments("o.Notes == \"a\\\\b\"", "Notes.Eq(\"a\\\\b\")")]
    [Arguments(
        "o.Status == OrderStatus.Draft",
        "Status.Eq((global::Shop.OrderStatus)(0) /* Draft */)"
    )]
    [Arguments(
        "Shop.OrderStatus.Draft != o.Status",
        "Status.Ne((global::Shop.OrderStatus)(0) /* Draft */)"
    )]
    public async Task AConstantIsWrittenIntoTheCall(string condition, string call)
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            $"[Query(\"\"\"from o in Orders where {condition} select o\"\"\")] {Rows}();"
        );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "Find"))
            .Contains($".Where({Orders}.{call})");
    }

    [Test]
    [Arguments(
        "o.Status == OrderStatus.Nope",
        "Query: 'OrderStatus.Nope' is neither the range variable 'o' nor a parameter of 'Find'; 'Shop.OrderStatus' has the constants: "
    )]
    [Arguments(
        "o.Status == Draft",
        "Query: 'Draft' is neither the range variable 'o' nor a parameter of 'Find'; write 'OrderStatus.Draft' for the constant"
    )]
    public async Task AConstantThatIsNoneSaysWhatIsOne(string condition, string message)
    {
        var members = $"[Query(\"from o in Orders where {condition} select o\")] {Rows}();";
        var diagnostic = TextQueryLocations.Reported(members).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0091");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).StartsWith(message);
    }

    [Test]
    public async Task TheSameRefusalTwiceIsReportedOnce()
    {
        var diagnostics = TextQueryLocations.Reported(
            $"[Query(\"from o in Orders where o.Priority == s && o.Priority == s select o\")] {Rows}(string s);"
        );

        await Assert.That(diagnostics.Count(found => found.Id == "TORP0081")).IsEqualTo(1);
    }

    /// <summary>A query reads a name without its <c>@</c>, which the type's own name keeps.</summary>
    [Test]
    public async Task AConstantIsNamedThroughANamespaceThatIsAReservedWord()
    {
        const string entity = """
            namespace Shop.@event
            {
                public enum Kind
                {
                    Draft,
                }
            }

            namespace Shop
            {
                public sealed class Note
                {
                    private System.Guid _id;

                    private @event.Kind _kind;

                    public System.Guid Id => _id;

                    public @event.Kind Kind => _kind;
                }

                public sealed class NoteMapping : Torpor.Mapping.ClassMapping<Note>
                {
                    public NoteMapping()
                    {
                        Table("notes");
                        Id<System.Guid>("_id");
                        Field<@event.Kind>("_kind");
                    }
                }

                [Torpor.Contexts.Aggregate(typeof(Note))]
                public sealed partial class NoteSession;
            }
            """;

        const string repository = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop;

            public sealed partial class NoteSession
            {
                public sealed partial class NoteRepository
                {
                    [Query("from n in Notes where n.Kind == Shop.@event.Kind.Draft select n")]
                    public partial ValueTask<IList<Note>> Find();
                }
            }
            """;

        var (run, output) = ContextHarness.Run(entity, repository);

        await Assert.That(string.Join("\n", run.Diagnostics)).IsEqualTo("");
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>A name is compared by its value, and the advice writes it as C# takes it.</summary>
    [Test]
    [Arguments("o.Kind == Draft", "Draft")]
    [Arguments("o.Kind == @Draft", "Draft")]
    [Arguments("o.Kind == @class", "@class")]
    public async Task AConstantNamedAloneIsPointedAtItsType(string condition, string written)
    {
        const string entity = """
            namespace Shop;

            public enum Kind
            {
                Draft,
                @class,
            }

            public sealed class Note
            {
                private System.Guid _id;

                private Kind _kind;

                public System.Guid Id => _id;

                public Kind Kind => _kind;
            }

            public sealed class NoteMapping : Torpor.Mapping.ClassMapping<Note>
            {
                public NoteMapping()
                {
                    Table("notes");
                    Id<System.Guid>("_id");
                    Field<Kind>("_kind");
                }
            }

            [Torpor.Contexts.Aggregate(typeof(Note))]
            public sealed partial class NoteSession;
            """;

        var repository = $$"""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop;

            public sealed partial class NoteSession
            {
                public sealed partial class NoteRepository
                {
                    [Query("from n in Notes where {{condition.Replace("o.", "n.")}} select n")]
                    public partial ValueTask<IList<Note>> Find();
                }
            }
            """;

        var diagnostic = ContextHarness
            .Reported(entity, repository)
            .Single(found => found.Id == "TORP0091");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .Contains($"; write 'Kind.{written}' for the constant");
    }

    /// <summary>C# makes a negated <c>uint</c> a <c>long</c>, which a long column takes.</summary>
    [Test]
    public async Task ANegatedUnsignedNumberIsAcceptedByALongColumn()
    {
        var diagnostics = TextQueryLocations.Reported(
            $"[Query(\"from o in Orders where o.Quantity == -5u select o\")] {Rows}();"
        );

        await Assert.That(diagnostics).IsEmpty();
    }

    [Test]
    // C# makes a negated uint a long, so it is not the uint it looks like.
    [Arguments("o.Priority == -5u", "-5u", "pass it as a parameter of type 'int'")]
    [Arguments("o.Total.Amount == 1.5d", "1.5d", "write '1.5m'")]
    [Arguments("o.Total.Amount == 0xFF", "0xFF", "pass it as a parameter of type 'decimal'")]
    [Arguments("o.Quantity == 0b1", "0b1", "write '0b1L'")]
    public async Task ARefusedLiteralIsNeverToldToBecomeAnotherNumber(
        string condition,
        string literal,
        string instead
    )
    {
        var members = $"[Query(\"from o in Orders where {condition} select o\")] {Rows}();";
        var diagnostic = TextQueryLocations.Reported(members).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");
        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo(literal);
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).Contains("; " + instead + ";");
    }

    [Test]
    public async Task AnEnumIsNotOrderedByAConstantEither()
    {
        var diagnostic = TextQueryLocations
            .Reported(
                $"[Query(\"from o in Orders where o.Status < OrderStatus.Draft select o\")] {Rows}();"
            )
            .Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");
    }

    [Test]
    public async Task ANullableMemberUnequalToAConstantWarnsAsWithAParameter()
    {
        var diagnostic = TextQueryLocations
            .Reported(
                $"[Query(\"\"\"from o in Orders where o.Notes != \"x\" select o\"\"\")] {Rows}();"
            )
            .Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0230");
    }
}
