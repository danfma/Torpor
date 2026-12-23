using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Customers;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;

namespace Torpor.Samples.Tests.Contexts;

/// <summary>
/// The criteria functions over the fake database (ADR-0023, Decision 9): the statement of each, and
/// its parameters in the order they are written.
/// </summary>
public sealed class FunctionCriteriaTests
{
    [Test]
    public async Task ATextFunctionIsComparedAsAColumnIs()
    {
        var (where, parameters) = await Sent(Functions.Lower(CustomerColumns.Name).Eq("ada"));

        await Assert.That(where).IsEqualTo("(lower(\"name\")) = $1");
        await Assert.That(parameters).IsEqualTo("String:ada");
    }

    [Test]
    public async Task EveryComparisonOfAComputedValueIsWritten()
    {
        var length = Functions.Length(CustomerColumns.Name);

        var (where, parameters) = await Sent(
            Restrictions.And(
                length.Eq(1),
                length.Ne(2),
                length.Lt(3),
                length.Le(4),
                length.Gt(5),
                length.Ge(6),
                length.IsNull(),
                length.IsNotNull()
            )
        );

        await Assert
            .That(where)
            .IsEqualTo(
                "(length(\"name\")) = $1 AND (length(\"name\")) <> $2 AND (length(\"name\")) < $3 "
                    + "AND (length(\"name\")) <= $4 AND (length(\"name\")) > $5 AND (length(\"name\")) >= $6 "
                    + "AND (length(\"name\")) IS NULL AND (length(\"name\")) IS NOT NULL"
            );

        await Assert
            .That(parameters)
            .IsEqualTo("Int32:1 | Int32:2 | Int32:3 | Int32:4 | Int32:5 | Int32:6");
    }

    [Test]
    public async Task CallsNestAndBindTheirValuesInOrder()
    {
        var (where, parameters) = await Sent(
            Functions
                .Upper(Functions.Trim(Functions.Coalesce(OrderColumns.Notes, "none")))
                .Eq("NONE")
        );

        await Assert.That(where).IsEqualTo("(upper(trim(coalesce(\"notes\", $1)))) = $2");
        await Assert.That(parameters).IsEqualTo("String:none | String:NONE");
    }

    [Test]
    public async Task ATextConditionTakesItsArgumentLiterally()
    {
        var (where, parameters) = await Sent(
            Restrictions.And(
                Restrictions.StartsWith(CustomerColumns.Name, "a%"),
                Restrictions.EndsWith(CustomerColumns.Name, "_b"),
                Restrictions.Contains(CustomerColumns.Name, "c")
            )
        );

        await Assert
            .That(where)
            .IsEqualTo(
                "starts_with(\"name\", $1) AND starts_with(reverse(\"name\"), reverse($2)) "
                    + "AND strpos(\"name\", $3) > 0"
            );

        await Assert.That(parameters).IsEqualTo("String:a% | String:_b | String:c");
    }

    [Test]
    public async Task LikeIsThePredicateCriteriaHaveOverAComputedValue()
    {
        var (where, _) = await Sent(Restrictions.Like(Functions.Lower(CustomerColumns.Name), "a%"));

        await Assert.That(where).IsEqualTo("(lower(\"name\")) LIKE $1");
    }

    [Test]
    public async Task ADeclaredFunctionTakesColumnsAndValues()
    {
        var day = Functions.SqlFunction<Order, DateTimeOffset>(
            "date_trunc",
            Functions.Value<Order, string>("day"),
            OrderColumns.PlacedAt
        );

        var moment = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);

        var (where, parameters) = await Sent(day.Eq(moment));

        await Assert.That(where).IsEqualTo("(date_trunc($1, \"placed_at\")) = $2");
        await Assert.That(parameters).StartsWith("String:day | DateTimeOffset:");
    }

    [Test]
    public async Task ABooleanFunctionIsAConditionByItself()
    {
        var (where, parameters) = await Sent(
            Restrictions.IsTrue(
                Functions.SqlFunction<Customer, bool>(
                    "ext.matches",
                    CustomerColumns.Name,
                    Functions.Value<Customer, int>(3)
                )
            )
        );

        await Assert.That(where).IsEqualTo("ext.matches(\"name\", $1)");
        await Assert.That(parameters).IsEqualTo("Int32:3");
    }

    [Test]
    public async Task ACoalesceOfTwoColumnsBindsNothing()
    {
        var (where, parameters) = await Sent(
            Functions.Coalesce(OrderColumns.Notes, OrderColumns.Notes).IsNull()
        );

        await Assert.That(where).IsEqualTo("(coalesce(\"notes\", \"notes\")) IS NULL");
        await Assert.That(parameters).IsEqualTo("");
    }

    [Test]
    public async Task ANullTestOfACallBindsTheValuesOfTheCall()
    {
        var call = Functions.Coalesce(OrderColumns.Notes, "none");

        var (where, parameters) = await Sent(Restrictions.And(call.IsNull(), call.IsNotNull()));

        await Assert
            .That(where)
            .IsEqualTo(
                "(coalesce(\"notes\", $1)) IS NULL AND (coalesce(\"notes\", $2)) IS NOT NULL"
            );

        await Assert.That(parameters).IsEqualTo("String:none | String:none");
    }

    /// <summary>A column of another shape of the same entity is refused, as in any criterion.</summary>
    [Test]
    public async Task AFunctionOverAColumnOfAnotherShapeIsRefused()
    {
        var foreign = TextColumn<Customer, string>.Generated(
            EntityShape.Create(TableName.From("elsewhere"), ["id", "name"], ["id"]),
            1,
            "C1",
            static (value, sink) => sink.Add(value),
            static (reader, ordinal) => reader.GetString(ordinal)
        );

        var call = Functions.Lower(foreign);

        var criteria = new Criterion<Customer>[]
        {
            call.Eq("ada"),
            call.IsNull(),
            Restrictions.StartsWith(foreign, "a"),
            Restrictions.Like(call, "a%"),
        };

        foreach (var criterion in criteria)
        {
            await Assert
                .That(async () => await Sent(criterion))
                .Throws<InvalidOperationException>();
        }
    }

    [Test]
    public async Task ANullArgumentIsRefused()
    {
        await Assert
            .That(() => Restrictions.StartsWith(CustomerColumns.Name, (string)null!))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => Functions.Lower(CustomerColumns.Name).Eq(null!))
            .Throws<ArgumentNullException>();
    }

    /// <summary>What meets a coalesce of a converted column is bound as the column binds.</summary>
    [Test]
    public async Task ACoalesceOfAConvertedColumnBindsThroughItsConverter()
    {
        var (_, parameters) = await Sent(
            Functions.Coalesce(OrderColumns.Status, OrderStatus.Placed).Eq(OrderStatus.Draft)
        );

        await Assert.That(parameters).IsEqualTo("String:placed | String:draft");
    }

    [Test]
    public async Task ANullArgumentIsNamedAsTheCallerNamesIt()
    {
        var name = CustomerColumns.Name;

        await Assert
            .That(Named(() => Restrictions.StartsWith(name, (string)null!)))
            .IsEqualTo("prefix");

        await Assert
            .That(Named(() => Restrictions.EndsWith(name, (string)null!)))
            .IsEqualTo("suffix");

        await Assert
            .That(Named(() => Restrictions.Contains(name, (string)null!)))
            .IsEqualTo("part");

        await Assert.That(Named(() => Restrictions.Like(name, (string)null!))).IsEqualTo("pattern");
        await Assert.That(Named(() => Functions.Lower<Customer>(null!))).IsEqualTo("value");
        await Assert.That(Named(() => Functions.Length<Customer>(null!))).IsEqualTo("value");

        await Assert
            .That(Named(() => Functions.SqlFunction<Customer, bool>("ext.f", name, null!)))
            .IsEqualTo("arguments");
    }

    private static string? Named(Action call)
    {
        try
        {
            call();
        }
        catch (ArgumentNullException thrown)
        {
            return thrown.ParamName;
        }

        return null;
    }

    private static async Task<(string Where, string Parameters)> Sent<TEntity>(
        Criterion<TEntity> criterion
    )
        where TEntity : class
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("count", 0L)]);
        await session.Query<TEntity>().Where(criterion).CountAsync();

        var command = scenario.Database.Commands.Single();
        var where = command.Sql[(command.Sql.IndexOf(" WHERE ", StringComparison.Ordinal) + 7)..];

        return (where, command.ParameterText);
    }
}
