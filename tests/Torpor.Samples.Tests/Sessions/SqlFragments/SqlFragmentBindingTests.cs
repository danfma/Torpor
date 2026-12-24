using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Appointments;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>
/// A hole of a fragment is bound as a direct hole (ADR-0042, Decision 2): the same parameter type,
/// value and database type, or the same exception, for every kind of value.
/// </summary>
public sealed class SqlFragmentBindingTests
{
    private static readonly OrderId Id = OrderId.From(
        Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff")
    );

    private delegate ISQLQuery Hole(ISession session);

    private static Dictionary<string, (Hole Direct, Hole Spliced)> Cases { get; } =
        new()
        {
            ["struct value object"] = (
                s => s.CreateSQLQuery($"{Id}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{Id}")}")
            ),
            ["null struct value object"] = (
                s => s.CreateSQLQuery($"{(OrderId?)null}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{(OrderId?)null}")}")
            ),
            ["class value object"] = (
                s => s.CreateSQLQuery($"{new TrackingMark("a")}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new TrackingMark("a")}")}")
            ),
            ["null class value object"] = (
                s => s.CreateSQLQuery($"{(TrackingMark?)null}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{(TrackingMark?)null}")}")
            ),
            ["enum as text"] = (
                s => s.CreateSQLQuery($"{OrderStatus.Placed}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{OrderStatus.Placed}")}")
            ),
            ["native enum"] = (
                s => s.CreateSQLQuery($"{Mood.Sad}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{Mood.Sad}")}")
            ),
            ["null native enum"] = (
                s => s.CreateSQLQuery($"{(Mood?)null}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{(Mood?)null}")}")
            ),
            ["int with a value"] = (
                s => s.CreateSQLQuery($"{(int?)5}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{(int?)5}")}")
            ),
            ["int without a value"] = (
                s => s.CreateSQLQuery($"{(int?)null}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{(int?)null}")}")
            ),
            ["null string"] = (
                s => s.CreateSQLQuery($"{(string?)null}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{(string?)null}")}")
            ),
            ["component"] = (
                s => s.CreateSQLQuery($"{Price()}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{Price()}")}")
            ),
            ["array of struct value objects"] = (
                s => s.CreateSQLQuery($"{new[] { Id }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new[] { Id }}")}")
            ),
            ["list of struct value objects"] = (
                s => s.CreateSQLQuery($"{new List<OrderId> { Id }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new List<OrderId> { Id }}")}")
            ),
            ["array of nullable struct value objects"] = (
                s => s.CreateSQLQuery($"{new OrderId?[] { Id, null }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new OrderId?[] { Id, null }}")}")
            ),
            ["array of class value objects"] = (
                s => s.CreateSQLQuery($"{new[] { new TrackingMark("a") }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new[] { new TrackingMark("a") }}")}")
            ),
            ["list of class value objects"] = (
                s => s.CreateSQLQuery($"{new List<TrackingMark> { new("a") }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new List<TrackingMark> { new("a") }}")}")
            ),
            ["array of text enums"] = (
                s => s.CreateSQLQuery($"{new[] { OrderStatus.Placed }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new[] { OrderStatus.Placed }}")}")
            ),
            ["list of text enums"] = (
                s => s.CreateSQLQuery($"{new List<OrderStatus> { OrderStatus.Placed }}"),
                s =>
                    s.CreateSQLQuery(
                        $"{SqlFragment.Of($"{new List<OrderStatus> { OrderStatus.Placed }}")}"
                    )
            ),
            ["array of native enums"] = (
                s => s.CreateSQLQuery($"{new[] { Mood.Sad }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new[] { Mood.Sad }}")}")
            ),
            ["list of native enums"] = (
                s => s.CreateSQLQuery($"{new List<Mood> { Mood.Sad }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new List<Mood> { Mood.Sad }}")}")
            ),
            ["list of nullable struct value objects"] = (
                s => s.CreateSQLQuery($"{new List<OrderId?> { Id, null }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new List<OrderId?> { Id, null }}")}")
            ),
            ["array of nullable text enums"] = (
                s => s.CreateSQLQuery($"{new OrderStatus?[] { OrderStatus.Placed, null }}"),
                s =>
                    s.CreateSQLQuery(
                        $"{SqlFragment.Of($"{new OrderStatus?[] { OrderStatus.Placed, null }}")}"
                    )
            ),
            ["list of nullable text enums"] = (
                s => s.CreateSQLQuery($"{new List<OrderStatus?> { OrderStatus.Placed, null }}"),
                s =>
                    s.CreateSQLQuery(
                        $"{SqlFragment.Of($"{new List<OrderStatus?> { OrderStatus.Placed, null }}")}"
                    )
            ),
            ["array of nullable native enums"] = (
                s => s.CreateSQLQuery($"{new Mood?[] { Mood.Sad, null }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new Mood?[] { Mood.Sad, null }}")}")
            ),
            ["list of nullable native enums"] = (
                s => s.CreateSQLQuery($"{new List<Mood?> { Mood.Sad, null }}"),
                s => s.CreateSQLQuery($"{SqlFragment.Of($"{new List<Mood?> { Mood.Sad, null }}")}")
            ),
        };

    [Test]
    [MethodDataSource(nameof(Kinds))]
    public async Task AHoleOfAFragmentBindsAsADirectHole(string kind)
    {
        var (direct, spliced) = Cases[kind];

        var expected = await OutcomeOf(direct);

        await Assert.That(await OutcomeOf(spliced)).IsEqualTo(expected);
    }

    public static IEnumerable<string> Kinds() => Cases.Keys;

    private static async Task<string> OutcomeOf(Hole query)
    {
        var scenario = new SessionScenario(register: static catalog =>
        {
            SessionScenario.RegisterOrdersAndLabels(catalog);
            AppointmentMappings.AddTo(catalog);
            catalog.AddClassConversion<TrackingMark, string, TrackingMarkConverter>();
        });

        await using var session = scenario.Factory.OpenSession();

        try
        {
            _ = query(session).ExecuteUpdate();
        }
        catch (Exception refused)
            when (refused is InvalidOperationException or NotSupportedException)
        {
            return $"{refused.GetType().Name}: {refused.Message}";
        }

        var command = scenario.Database.Commands.Single();

        return $"{command.Sql} / {command.ParameterText}";
    }

    private static Money Price() => Money.From(1m, CurrencyCode.From("EUR"));
}
