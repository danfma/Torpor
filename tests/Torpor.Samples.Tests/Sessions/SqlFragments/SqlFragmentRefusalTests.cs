using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>
/// A fragment is SQL text and never a value (ADR-0042, Decision 4): every other way into a hole
/// throws, in both session kinds, directly and inside a fragment, and the command is disposed.
/// </summary>
public sealed class SqlFragmentRefusalTests
{
    private const string Value = "is SQL text, not a value: declare the variable as SqlFragment";

    private const string Collection = "is SQL text, not a value: combine it with And or Or";

    [Test]
    [MatrixDataSource]
    public async Task AHoleThatWouldBindAFragmentThrows(
        [Matrix] RefusedHole hole,
        [Matrix] bool stateless,
        [Matrix] bool insideAFragment
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var statelessSession = scenario.Factory.OpenStatelessSession();

        var expected = hole
            is RefusedHole.Array
                or RefusedHole.NullArray
                or RefusedHole.List
                or RefusedHole.NullList
            ? Collection
            : Value;

        await Assert
            .That(() =>
                stateless
                    ? Query(statelessSession, hole, insideAFragment)
                    : Query(session, hole, insideAFragment)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(expected);

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    /// <summary>A hole that cannot bind after others bound: the command is disposed once.</summary>
    [Test]
    public async Task AFragmentWithAHoleThatCannotBindDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Guid.NewGuid());
        var number = 1;
        var filter = SqlFragment.Of($"a = {number} AND b = {order}");

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT {number} WHERE {filter}"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is a mapped entity");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    /// <summary>
    /// The pool hands the buffer it was last given back to the same thread, so renting it again
    /// after the failure shows the handler returned it.
    /// </summary>
    [Test]
    public async Task AHoleThatCannotBindReturnsTheBuffer()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await Assert.That(ReturnsTheBufferOnFailure(session)).IsTrue();
    }

    private static bool ReturnsTheBufferOnFailure(ISession session)
    {
        var filter = SqlFragment.Of($"a = {SessionScenario.NewOrder(Guid.NewGuid())}");
        var buffer = ArrayPool<char>.Shared.Rent(256);

        ArrayPool<char>.Shared.Return(buffer);

        try
        {
            _ = session.CreateSQLQuery($"SELECT {filter}");
        }
        catch (InvalidOperationException)
        {
            var rented = ArrayPool<char>.Shared.Rent(256);

            ArrayPool<char>.Shared.Return(rented);

            return ReferenceEquals(rented, buffer);
        }

        return false;
    }

    private static ISQLQuery Query(ISession session, RefusedHole hole, bool insideAFragment) =>
        insideAFragment
            ? session.CreateSQLQuery($"SELECT {Holding(hole)}")
            : hole switch
            {
                RefusedHole.Nullable => session.CreateSQLQuery($"SELECT {Present()}"),
                RefusedHole.NullNullable => session.CreateSQLQuery($"SELECT {Missing()}"),
                RefusedHole.Generic => Generic(session, Part()),
                RefusedHole.GenericNullable => Generic(session, Present()),
                RefusedHole.GenericNullNullable => Generic(session, Missing()),
                RefusedHole.BoxedAsObject => session.CreateSQLQuery($"SELECT {(object)Part()}"),
                RefusedHole.Array => session.CreateSQLQuery($"SELECT {Parts()}"),
                RefusedHole.NullArray => session.CreateSQLQuery($"SELECT {NoParts()}"),
                RefusedHole.List => session.CreateSQLQuery($"SELECT {PartList()}"),
                _ => session.CreateSQLQuery($"SELECT {NoPartList()}"),
            };

    private static ISQLQuery Query(
        IStatelessSession session,
        RefusedHole hole,
        bool insideAFragment
    ) =>
        insideAFragment
            ? session.CreateSQLQuery($"SELECT {Holding(hole)}")
            : hole switch
            {
                RefusedHole.Nullable => session.CreateSQLQuery($"SELECT {Present()}"),
                RefusedHole.NullNullable => session.CreateSQLQuery($"SELECT {Missing()}"),
                RefusedHole.Generic => Generic(session, Part()),
                RefusedHole.GenericNullable => Generic(session, Present()),
                RefusedHole.GenericNullNullable => Generic(session, Missing()),
                RefusedHole.BoxedAsObject => session.CreateSQLQuery($"SELECT {(object)Part()}"),
                RefusedHole.Array => session.CreateSQLQuery($"SELECT {Parts()}"),
                RefusedHole.NullArray => session.CreateSQLQuery($"SELECT {NoParts()}"),
                RefusedHole.List => session.CreateSQLQuery($"SELECT {PartList()}"),
                _ => session.CreateSQLQuery($"SELECT {NoPartList()}"),
            };

    /// <summary>A fragment whose one hole is the refused one.</summary>
    private static SqlFragment Holding(RefusedHole hole) =>
        hole switch
        {
            RefusedHole.Nullable => SqlFragment.Of($"{Present()}"),
            RefusedHole.NullNullable => SqlFragment.Of($"{Missing()}"),
            RefusedHole.Generic => GenericFragment(Part()),
            RefusedHole.GenericNullable => GenericFragment(Present()),
            RefusedHole.GenericNullNullable => GenericFragment(Missing()),
            RefusedHole.BoxedAsObject => SqlFragment.Of($"{(object)Part()}"),
            RefusedHole.Array => SqlFragment.Of($"{Parts()}"),
            RefusedHole.NullArray => SqlFragment.Of($"{NoParts()}"),
            RefusedHole.List => SqlFragment.Of($"{PartList()}"),
            _ => SqlFragment.Of($"{NoPartList()}"),
        };

    private static ISQLQuery Generic<T>(ISession session, T value) =>
        session.CreateSQLQuery($"SELECT {value}");

    private static ISQLQuery Generic<T>(IStatelessSession session, T value) =>
        session.CreateSQLQuery($"SELECT {value}");

    private static SqlFragment GenericFragment<T>(T value) => SqlFragment.Of($"{value}");

    private static SqlFragment Part() => SqlFragment.Of($"a");

    private static SqlFragment? Present() => Part();

    private static SqlFragment? Missing() => null;

    private static SqlFragment[] Parts() => [Part()];

    private static SqlFragment[]? NoParts() => null;

    private static List<SqlFragment> PartList() => [Part()];

    private static List<SqlFragment>? NoPartList() => null;
}
