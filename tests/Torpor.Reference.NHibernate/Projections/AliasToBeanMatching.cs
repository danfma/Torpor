using System;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Transform;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Projections;

/// <summary>
/// Observes how <c>Transformers.AliasToBean</c> matches the columns of a native SQL result to the
/// members of a DTO: case, snake_case, extra columns, missing members and an SQL NULL.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class AliasToBeanMatching(ReferenceDatabase database)
{
    [Test]
    public async Task AQuotedAliasFillsThePropertyAndLeavesTheOthersUnset()
    {
        var summary = Single("""SELECT 'a' AS "Label" """);

        await Assert.That(summary.Label).IsEqualTo("a");
        await Assert.That(summary.Id).IsEqualTo(Guid.Empty);
        await Assert.That(summary.PlacedLabel).IsNull();
    }

    [Test]
    public async Task AnUnquotedAliasFoldedToLowerCaseFillsTheProperty()
    {
        var summary = Single("SELECT 'a' AS Label");

        await Assert.That(summary.Label).IsEqualTo("a");
    }

    [Test]
    public async Task ASnakeCaseColumnDoesNotMatchAPascalCaseProperty()
    {
        await Assert
            .That(() => Single("SELECT 'a' AS placed_label"))
            .ThrowsExactly<PropertyNotFoundException>();
    }

    [Test]
    public async Task AnExtraColumnThrows()
    {
        await Assert
            .That(() => Single("""SELECT 'a' AS "Label", 1 AS "Extra" """))
            .ThrowsExactly<PropertyNotFoundException>();
    }

    [Test]
    public async Task ANullReadIntoAValueTypePropertyGivesItsDefault()
    {
        var summary = Single("""SELECT CAST(NULL AS int) AS "Count" """);

        await Assert.That(summary.Count).IsEqualTo(0);
    }

    private ParcelSummary Single(string sql)
    {
        using var session = database.Sessions.OpenSession();

        var summaries = session
            .CreateSQLQuery(sql)
            .SetResultTransformer(Transformers.AliasToBean<ParcelSummary>())
            .List<ParcelSummary>();

        return summaries[0];
    }
}
