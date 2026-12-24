using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests;

/// <summary>
/// What building a native query allocates, with and without fragments (ADR-0042, Decision 8), over
/// the scripted driver and a binder that binds nothing, so the bytes are Torpor's and the command's.
/// </summary>
[NotInParallel]
public sealed class SqlFragmentAllocationTests
{
    private const int Warmups = 4;

    // The two without a fragment were measured on main before fragments existed, and did not move.
    private const long ThreeHolesBytes = 320;
    private const long NoHoleBytes = 272;
    private const long ThreeFragmentsBytes = 1352;

    private static readonly SqlFragment Constant = SqlFragment.Of($"x = 1");

    [Test]
    public async Task AQueryWithoutFragmentsAllocatesWhatItDidBeforeThem()
    {
        using var session = Factory().OpenSession();
        var number = 7;
        var id = Guid.Empty;
        var text = "t";

        var threeHoles = Measured(() =>
            session.CreateSQLQuery($"SELECT 1 WHERE a = {number} AND b = {id} AND c = {text}")
        );

        var noHole = Measured(() => session.CreateSQLQuery($"SELECT 1 WHERE x = 1"));

        await Assert.That(threeHoles).IsEqualTo(ThreeHolesBytes);
        await Assert.That(noHole).IsEqualTo(NoHoleBytes);
    }

    [Test]
    public async Task AFragmentCostsItsOwnObjectsAndAConstantOneNothing()
    {
        using var session = Factory().OpenSession();
        var number = 7;
        var id = Guid.Empty;
        var text = "t";

        var composed = Measured(() =>
            session.CreateSQLQuery(
                $"SELECT 1 {SqlFragment.Where(SqlFragment.Of($"a = {number}"), SqlFragment.Of($"b = {id}"), SqlFragment.Of($"c = {text}"))}"
            )
        );

        var constant = Measured(() => session.CreateSQLQuery($"SELECT 1 WHERE {Constant}"));

        await Assert.That(composed).IsEqualTo(ThreeFragmentsBytes);
        await Assert.That(constant).IsEqualTo(NoHoleBytes);
    }

    private static long Measured(Func<ISQLQuery> build)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            _ = build();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();

        _ = build();

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static SessionFactory Factory() =>
        SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(new ScriptedDriver { RecordsEvents = false })
            ),
            static catalog => catalog.Add<TagPersistence, Tag, Guid, TagSnapshot>()
        );
}
