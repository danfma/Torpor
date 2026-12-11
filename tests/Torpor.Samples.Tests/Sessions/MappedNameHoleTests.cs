using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Dialects;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Samples.Tests.Modules;
using Torpor.Sql;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// The mapped-name hole of a native query (ADR-0023, Decision 7) over the fake database: a hole of
/// the type is text written by the session's dialect, and every other hole is still a parameter.
/// </summary>
public sealed class MappedNameHoleTests
{
    private const string AllOrderColumns =
        "\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\"";

    /// <summary>
    /// The overload resolution the design assumed: for an argument of type <c>MappedName</c> both
    /// <c>AppendFormatted&lt;T&gt;(T)</c> and the dedicated overload apply by identity, and C# prefers
    /// the non-generic one, so the name is text and the neighbouring hole is a bound parameter.
    /// </summary>
    [Test]
    public async Task AMappedNameHoleIsTextAndANeighbouringHoleIsBound()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var minimum = 7;

        _ = session
            .CreateSQLQuery(
                $"SELECT {OrderColumns.Status.Name} FROM {OrderColumns.Table} WHERE {OrderColumns.Version.Name} > {minimum}"
            )
            .ExecuteUpdate();

        var command = scenario.Database.Commands.Single();

        await Assert
            .That(command.Sql)
            .IsEqualTo("SELECT \"status\" FROM \"orders\" WHERE \"version\" > $1");

        await Assert.That(command.ParameterText).IsEqualTo("Int32:7");
    }

    [Test]
    public async Task EveryKindOfNameIsWrittenWithAndWithoutAnAlias()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        _ = session
            .CreateSQLQuery(
                $"SELECT {OrderColumns.All()} | {OrderColumns.All("o")} | {OrderColumns.Number.Of("o")} | {OrderColumns.Number.Name} FROM {OrderColumns.Table} o"
            )
            .ExecuteUpdate();

        var qualified = string.Join(
            ", ",
            AllOrderColumns.Split(", ").Select(column => "o." + column)
        );

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo(
                $"SELECT {AllOrderColumns} | {qualified} | o.\"number\" | \"number\" FROM \"orders\" o"
            );
    }

    [Test]
    public async Task ASchemaQualifiedTableIsQuotedPartByPart()
    {
        var scenario = new SessionScenario(register: static catalog =>
        {
            catalog.Add<
                CourseEnrollmentPersistence,
                Torpor.Testing.Publishing.Modules.CourseEnrollment,
                Guid,
                CourseEnrollmentSnapshot
            >();
            catalog.Add<
                BilledEnrollmentPersistence,
                Torpor.Testing.Publishing.Modules.BilledEnrollment,
                Guid,
                BilledEnrollmentSnapshot
            >();
        });

        await using var session = scenario.Factory.OpenSession();

        _ = session
            .CreateSQLQuery(
                $"SELECT {CourseEnrollmentColumns.Student.Of("c")} FROM {CourseEnrollmentColumns.Table} c JOIN {BilledEnrollmentColumns.Table} b ON b.\"course_id\" = c.\"id\""
            )
            .ExecuteUpdate();

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo(
                "SELECT c.\"student\" FROM \"academic\".\"enrollments\" c JOIN \"billing\".\"enrollments\" b ON b.\"course_id\" = c.\"id\""
            );
    }

    /// <summary>ADR-0019 derives a second shape for a key-owning child's statements; its generated columns still resolve.</summary>
    [Test]
    public async Task AKeyOwningChildResolves()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();

        _ = session
            .CreateSQLQuery($"SELECT {PostingColumns.Memo.Name} FROM {PostingColumns.Table}")
            .ExecuteUpdate();

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo("SELECT \"memo\" FROM \"postings\"");
    }

    /// <summary>A second dialect of the suite quotes its own way: the hole holds no quote character of its own.</summary>
    [Test]
    public async Task AnotherDialectQuotesItsOwnWay()
    {
        var scenario = new SessionScenario(dialect: new BracketDialect());
        await using var session = scenario.Factory.OpenSession();

        _ = session
            .CreateSQLQuery(
                $"SELECT {OrderColumns.Status.Of("o")}, {OrderColumns.Id.Name} FROM {OrderColumns.Table} o"
            )
            .ExecuteUpdate();

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo("SELECT o.[status], [id] FROM [orders] o");
    }

    [Test]
    [Arguments("")]
    [Arguments("1o")]
    [Arguments("o x")]
    [Arguments("o\"")]
    [Arguments("o;--")]
    [Arguments("é")]
    public async Task AnAliasThatIsNotAPlainIdentifierThrows(string alias)
    {
        await Assert.That(() => OrderColumns.Status.Of(alias)).Throws<ArgumentException>();
        await Assert.That(() => OrderColumns.All(alias)).Throws<ArgumentException>();
    }

    [Test]
    public async Task ANullAliasThrows()
    {
        await Assert.That(() => OrderColumns.Status.Of(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AnOrdinalOutsideTheShapeThrows()
    {
        await Assert
            .That(() => MappedName.Column(OrderColumns.Status.Shape, 99))
            .Throws<ArgumentOutOfRangeException>();
    }

    /// <summary>A shape the factory did not compile (another factory's, or one made by hand) is refused, and the command is disposed.</summary>
    [Test]
    public async Task AShapeOfAnotherFactoryThrowsAndDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        var foreign = EntityShape.Create(TableName.From("foreign"), ["id"], ["id"]);

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT 1 FROM {MappedName.Table(foreign)}"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("foreign");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task ADefaultNameThrowsAndDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var nothing = default(MappedName);

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT 1 FROM {nothing}"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("default(MappedName)");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
    }
}
