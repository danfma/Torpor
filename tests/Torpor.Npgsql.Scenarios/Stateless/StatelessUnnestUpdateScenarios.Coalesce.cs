using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Npgsql.Scenarios.Stateless;

public abstract partial class StatelessUnnestUpdateScenarios
{
    /// <summary>
    /// The fallback of <c>coalesce</c> is bound as the column binds its values, which PostgreSQL
    /// has to accept beside the column for each way a column stores them.
    /// </summary>
    [Test]
    public async Task CoalesceTakesAFallbackForEveryEnumStorageAndAConvertedColumn()
    {
        await EnsureQualifiedEnumAsync(database);
        await using var schema = await UnnestSchema.CreateAsync(database, MatrixDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = MatrixFactory(dataSource);

        var filled = new UnnestMatrixRow(2)
        {
            CIntEnum = UnnestPriority.High,
            CFlagsEnum = UnnestPermissions.Write,
            CTextEnum = UnnestTextState.Published,
            CMood = UnnestMood.Focused,
            CQualifiedEnum = UnnestOrderStatus.Active,
            CTag = new UnnestTag("kept"),
        };

        await using (var writing = factory.OpenStatelessSession())
        {
            await writing.InsertMultipleAsync([new UnnestMatrixRow(1), filled]);
        }

        await using var session = factory.OpenSession();

        await AssertOnlyTheEmptyRowFallsBackAsync(
            session,
            UnnestMatrixRowColumns.CIntEnum,
            UnnestPriority.Low
        );

        await AssertOnlyTheEmptyRowFallsBackAsync(
            session,
            UnnestMatrixRowColumns.CFlagsEnum,
            UnnestPermissions.Read
        );

        await AssertOnlyTheEmptyRowFallsBackAsync(
            session,
            UnnestMatrixRowColumns.CTextEnum,
            UnnestTextState.Draft
        );

        await AssertOnlyTheEmptyRowFallsBackAsync(
            session,
            UnnestMatrixRowColumns.CMood,
            UnnestMood.Calm
        );

        await AssertOnlyTheEmptyRowFallsBackAsync(
            session,
            UnnestMatrixRowColumns.CQualifiedEnum,
            UnnestOrderStatus.Pending
        );

        await AssertOnlyTheEmptyRowFallsBackAsync(
            session,
            UnnestMatrixRowColumns.CTag,
            new UnnestTag("none")
        );
    }

    private static async Task AssertOnlyTheEmptyRowFallsBackAsync<TValue>(
        ISession session,
        Column<UnnestMatrixRow, TValue> column,
        TValue fallback
    )
        where TValue : notnull
    {
        IList<UnnestMatrixRow> rows = await session
            .Query<UnnestMatrixRow>()
            .Where(Functions.Coalesce(column, fallback).Eq(fallback))
            .ListAsync();

        await Assert.That(string.Join(",", rows.Select(row => row.Id))).IsEqualTo("1");
    }
}
