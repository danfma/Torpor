using System;
using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Projections;

/// <summary>
/// What a generated projection does with a row (ADR-0006, Decision 7): each test builds an
/// application, loads it and runs the projection behind its intercepted call, with columns matched
/// as a session matches them.
/// </summary>
public sealed class ProjectionEmissionTests
{
    private static readonly Guid Id = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly DateTimeOffset Placed = new(2026, 12, 8, 9, 30, 0, TimeSpan.Zero);

    [Test]
    public async Task ARowFillsAPositionalRecordThroughTypedGettersAndValueConversions()
    {
        var projection = Summaries();

        var summary = projection.Read(
            ("placed_at", Placed),
            ("LINES", 3),
            ("notes", "fragile"),
            ("Number", "2026-0001"),
            ("id", Id)
        );

        await Assert
            .That(summary.ToString())
            .IsEqualTo(
                $"OrderSummary {{ Id = OrderId {{ Value = {Id} }}, Number = 2026-0001, Notes = fragile, Lines = 3, PlacedAt = {Placed} }}"
            );
    }

    [Test]
    public async Task ANullableMemberReadsNullAndANullableValueTypeDoesNotGoThroughTheRegistry()
    {
        var summary = Summaries()
            .Read(("id", Id), ("number", "n"), ("notes", null), ("lines", 0), ("placed_at", null));

        await Assert
            .That(summary.ToString())
            .EndsWith("Number = n, Notes = , Lines = 0, PlacedAt =  }");
    }

    /// <summary>
    /// Every non-nullable member asks for NULL first, whatever reads it: a typed getter, the value
    /// conversions, or <c>GetFieldValue</c>. The mutation check of the phase removes one guard.
    /// </summary>
    [Test]
    [Arguments("id", "Id")]
    [Arguments("number", "Number")]
    [Arguments("lines", "Lines")]
    public async Task ANullInANonNullableMemberThrowsNamingTheMemberAndTheColumn(
        string column,
        string member
    )
    {
        var row = new (string Name, object? Value)[]
        {
            ("id", Id),
            ("number", "n"),
            ("notes", null),
            ("lines", 1),
            ("placed_at", null),
        };

        var index = Array.FindIndex(row, cell => cell.Name == column);

        row[index] = (column, null);

        await Assert
            .That(() => Summaries().Read(row))
            .Throws<InvalidOperationException>()
            .WithMessage(
                $"Column '{column}' is NULL but member '{member}' of 'Shop.OrderSummary' is not nullable. "
                    + "Declare the member nullable, or leave the NULLs out in SQL."
            );
    }

    [Test]
    public async Task MembersWithoutATypedGetterAreReadThroughTheValueConversions()
    {
        const string dto = """
            public sealed record Reading(Grade Grade, Grade? Previous, uint? Count, byte[] Payload, TimeSpan Took);
            """;

        var projection = Behind(dto, "Reading");

        var reading = projection.Read(
            ("grade", projection.EnumValue("Shop.Grade", 1)),
            ("previous", null),
            ("count", 7u),
            ("payload", new byte[] { 1, 2 }),
            ("took", TimeSpan.FromSeconds(2))
        );

        await Assert
            .That(reading.ToString())
            .IsEqualTo(
                "Reading { Grade = High, Previous = , Count = 7, Payload = System.Byte[], Took = 00:00:02 }"
            );
    }

    /// <summary>
    /// Only members read through the registry are validated: a provider type never is, and a
    /// nullable member validates its underlying type.
    /// </summary>
    [Test]
    public async Task ValidateRejectsAComponentMemberNullableOrNotAndAcceptsAConvertedOne()
    {
        Summaries().Validate();

        await Assert
            .That(() => Behind("public sealed record Priced(Money Total);", "Priced").Validate())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Member 'Total'")
            .And.WithMessageContaining("Shop.Money");

        await Assert
            .That(() => Behind("public sealed record Priced(Money? Total);", "Priced").Validate())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Member 'Total'");
    }

    /// <summary>
    /// A parameter takes the columns of the property whose name equals its own ignoring case, and
    /// that property is not set again.
    /// </summary>
    [Test]
    public async Task AConstructorParameterMatchesItsPropertyIgnoringCase()
    {
        const string dto = """
            public sealed class Shipment
            {
                public Shipment(DateTime placedAt, string trackingCODE) =>
                    (PlacedAt, TrackingCode) = (placedAt, trackingCODE + "!");

                public DateTime PlacedAt { get; }

                public string TrackingCode { get; set; }

                public override string ToString() => $"{PlacedAt:yyyy-MM-dd} {TrackingCode}";
            }
            """;

        var projection = Behind(dto, "Shipment");

        await Assert.That(projection.Members).IsEqualTo("PlacedAt!, TrackingCode!");

        await Assert
            .That(
                projection
                    .Read(("placed_at", new DateTime(2026, 12, 8)), ("tracking_code", "TC"))
                    .ToString()
            )
            .IsEqualTo("2026-12-08 TC!");
    }

    /// <summary>
    /// C# requires a <c>required</c> property in the object initializer unless the constructor has
    /// <c>[SetsRequiredMembers]</c> (<c>CS9035</c>): the column is read once and given to both.
    /// </summary>
    [Test]
    public async Task ARequiredPropertyMatchedByAParameterIsAlsoInitialized()
    {
        const string dto = """
            public sealed class Parcel
            {
                public Parcel(string code) => Seen = code;

                public string Seen { get; }

                public required string Code { get; set; }

                public override string ToString() => $"{Seen}/{Code}";
            }
            """;

        var projection = Behind(dto, "Parcel");

        await Assert.That(projection.Members).IsEqualTo("Code!");
        await Assert.That(projection.Read(("code", "P1")).ToString()).IsEqualTo("P1/P1");
    }

    [Test]
    public async Task WithSetsRequiredMembersARequiredPropertyFollowsTheSetAndInitRules()
    {
        const string dto = """
            public sealed class Parcel
            {
                [SetsRequiredMembers]
                public Parcel(string code) => Code = code + "!";

                public required string Code { get; set; }

                public required string Label { get; set; } = "unset";

                public required int Weight { get; init; }

                public override string ToString() => $"{Code} {Label} {Weight}";
            }
            """;

        var projection = Behind(dto, "Parcel");

        await Assert.That(projection.Members).IsEqualTo("Code!, Label?, Weight!");

        await Assert
            .That(projection.Read(("code", "P1"), ("weight", 4)).ToString())
            .IsEqualTo("P1! unset 4");
    }

    /// <summary>
    /// What a result may leave out: an optional parameter takes its default and a <c>set</c>
    /// property stays as constructed; a parameter without a default, a <c>required</c> property and
    /// an <c>init</c> property need their column.
    /// </summary>
    [Test]
    public async Task AbsentColumnsFollowEachMembersRule()
    {
        const string dto = """
            public sealed class Ticket
            {
                public Ticket(
                    Guid id,
                    string status = "open",
                    int priority = 3,
                    Grade grade = Grade.High,
                    decimal fee = 1.5m,
                    OrderId order = default,
                    string? owner = null
                ) => Text = $"{id} {status} {priority} {grade} {fee.ToString(System.Globalization.CultureInfo.InvariantCulture)} {order.Value} {owner ?? "nobody"}";

                public string Text { get; }

                public required string Queue { get; set; }

                public string Channel { get; init; } = "mail";

                public string Remark { get; set; } = "untouched";

                public override string ToString() => $"{Text} {Queue} {Channel} {Remark}";
            }
            """;

        var projection = Behind(dto, "Ticket");

        await Assert
            .That(projection.Members)
            .IsEqualTo(
                "id!, status?, priority?, grade?, fee?, order?, owner?, Queue!, Channel!, Remark?"
            );

        await Assert
            .That(projection.Read(("id", Id), ("queue", "q"), ("channel", "web")).ToString())
            .IsEqualTo($"{Id} open 3 High 1.5 {Guid.Empty} nobody q web untouched");

        await Assert
            .That(
                projection
                    .Read(
                        ("remark", "set"),
                        ("status", "closed"),
                        ("id", Id),
                        ("queue", "q"),
                        ("channel", "web"),
                        ("owner", "ana")
                    )
                    .ToString()
            )
            .IsEqualTo($"{Id} closed 3 High 1.5 {Guid.Empty} ana q web set");

        await Assert
            .That(() => projection.Read(("id", Id), ("queue", "q")))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no column for 'Channel'");

        await Assert
            .That(() => projection.Read(("queue", "q"), ("channel", "web")))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no column for 'id'");

        await Assert
            .That(() => projection.Read(("id", Id), ("channel", "web")))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no column for 'Queue'");
    }

    /// <summary>A required property matched by a parameter of another type is another member than its parameter, which the generator reports instead of emitting code that does not compile.</summary>
    [Test]
    public async Task ARequiredPropertyOfAnotherTypeThanItsParameterIsNotInitializedTwice()
    {
        const string dto = """
            public sealed class Mismatch
            {
                public Mismatch(int id) => Seen = id;

                public int Seen { get; }

                public required string Id { get; set; }
            }
            """;

        var (run, output) = ProjectionHarness.Run(
            ShopDtos.Declaring(dto),
            ShopDtos.CallOf("Mismatch")
        );

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("TORP0053");
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
    }

    /// <summary>One generic type written with and without annotations is two projections, so no member reads NULL by the other's rule.</summary>
    [Test]
    public async Task AnObliviousTypeArgumentDoesNotShareAProjectionWithAnAnnotatedOne()
    {
        const string box = """
            #nullable enable
            namespace Shop;

            public sealed class Box<T>
            {
                public T Value { get; set; } = default!;
            }
            """;

        const string enabled = """
            #nullable enable
            namespace Shop;

            public static class Enabled
            {
                public static object Transformer() =>
                    Torpor.Sessions.Queries.Transformers.AliasToBean<Box<string>>();
            }
            """;

        const string disabled = """
            #nullable disable
            namespace Shop;

            public static class Disabled
            {
                public static object Transformer() =>
                    Torpor.Sessions.Queries.Transformers.AliasToBean<Box<string>>();
            }
            """;

        var (run, output) = ProjectionHarness.Run(box, enabled, disabled);

        await Assert.That(ProjectionHarness.Problems(output)).DoesNotContain("error");
        await Assert
            .That(
                run.Results.Single()
                    .GeneratedSources.Count(source => source.HintName.Contains(".Box."))
            )
            .IsEqualTo(2);
    }

    /// <summary>A member named like a C# keyword is written with its escape in the generated code.</summary>
    [Test]
    public async Task AMemberNamedLikeAKeywordIsEscaped()
    {
        const string dto = """
            public sealed class Keyworded
            {
                public int @class { get; set; }

                public required string @event { get; init; }
            }
            """;

        var keyworded = (dynamic)Behind(dto, "Keyworded").Read(("class", 4), ("event", "e"));

        await Assert.That((int)keyworded.@class).IsEqualTo(4);
        await Assert.That((string)keyworded.@event).IsEqualTo("e");
    }

    /// <summary>The default of an optional parameter is written again as a C# literal of its type.</summary>
    [Test]
    public async Task AnOptionalParametersDefaultIsReproducedForEveryLiteralKind()
    {
        const string dto = """
            public enum Level { Lowest = -2, Normal = 0 }

            public sealed class Defaults
            {
                public Defaults(
                    decimal fee = 1.25m,
                    double ratio = double.NaN,
                    double scale = 0.1,
                    float limit = float.PositiveInfinity,
                    float step = 2.5f,
                    Level level = Level.Lowest,
                    char separator = '\n',
                    long big = long.MinValue,
                    bool flag = true,
                    int? maybe = 7,
                    string text = "a \"quoted\" word"
                ) =>
                    Text = FormattableString.Invariant(
                        $"{fee} {ratio} {scale} {limit} {step} {level} {(int)separator} {big} {flag} {maybe} {text}"
                    );

                public string Text { get; }
            }
            """;

        var defaults = (dynamic)Behind(dto, "Defaults").Read();

        await Assert
            .That((string)defaults.Text)
            .IsEqualTo(
                "1.25 NaN 0.1 Infinity 2.5 Lowest 10 -9223372036854775808 True 7 a \"quoted\" word"
            );
    }

    [Test]
    public async Task AnExtraColumnThrows()
    {
        await Assert
            .That(() =>
                Behind("public sealed record Tag(string Name);", "Tag")
                    .Read(("name", "a"), ("colour", "red"))
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column 'colour' matches no member of 'Shop.Tag'");
    }

    /// <summary>Only public members: an inherited settable property counts, a private setter does not.</summary>
    [Test]
    public async Task OnlyPublicSettablePropertiesAreMembersInheritedOnesIncluded()
    {
        const string dto = """
            public abstract class Audited
            {
                public string? ChangedBy { get; set; }
            }

            public sealed class Note : Audited
            {
                public string Text { get; set; } = "";

                public string Hidden { get; private set; } = "hidden";

                public string Computed => Text + Hidden;

                internal string Inner { get; set; } = "";

                public static string Shared { get; set; } = "";

                public override string ToString() => $"{Text} {ChangedBy}";
            }
            """;

        var projection = Behind(dto, "Note");

        await Assert.That(projection.Members).IsEqualTo("Text?, ChangedBy?");

        await Assert
            .That(projection.Read(("changed_by", "ana"), ("text", "t")).ToString())
            .IsEqualTo("t ana");
    }

    /// <summary>A record's primary constructor is the one used; its copy constructor never is.</summary>
    [Test]
    public async Task ARecordsPrimaryConstructorWinsOverItsOtherConstructors()
    {
        const string dto = """
            public record Label(string Text, int Size)
            {
                public Label(string text) : this(text, 12) { }

                public Label(Label other, int size) : this(other.Text, size) { }
            }
            """;

        var projection = Behind(dto, "Label");

        await Assert.That(projection.Members).IsEqualTo("Text!, Size!");
    }

    private static GeneratedProjection Summaries() =>
        GeneratedProjection.Behind(ProjectionHarness.Load(ShopDtos.Domain, ShopDtos.SummaryCall));

    /// <summary>The projection of a DTO declared for one test, beside the shop's value objects.</summary>
    private static GeneratedProjection Behind(string declarations, string type) =>
        GeneratedProjection.Behind(
            ProjectionHarness.Load(
                ShopDtos.Domain,
                ShopDtos.Declaring(declarations),
                ShopDtos.CallOf(type)
            )
        );
}
