using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Results;

/// <summary>
/// Observes what <c>ISQLQuery.UniqueResult</c>, NHibernate's single-value read, returns for zero
/// rows, several rows and an SQL NULL read as a non-nullable value type.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class UniqueResultCardinality(ReferenceDatabase database)
{
    [Test]
    public async Task NoRowGivesNull()
    {
        using var session = database.Sessions.OpenSession();

        var result = session.CreateSQLQuery("SELECT 1 WHERE false").UniqueResult<int?>();

        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task NoRowReadAsAValueTypeGivesItsDefault()
    {
        using var session = database.Sessions.OpenSession();

        var result = session.CreateSQLQuery("SELECT 1 WHERE false").UniqueResult<int>();

        await Assert.That(result).IsEqualTo(0);
    }

    [Test]
    public async Task TwoRowsThrow()
    {
        using var session = database.Sessions.OpenSession();

        await Assert
            .That(() => session.CreateSQLQuery("SELECT 1 UNION ALL SELECT 2").UniqueResult<int>())
            .Throws<NonUniqueResultException>();
    }

    [Test]
    public async Task NullReadAsAValueTypeGivesItsDefault()
    {
        using var session = database.Sessions.OpenSession();

        var result = session.CreateSQLQuery("SELECT CAST(NULL AS int)").UniqueResult<int>();

        await Assert.That(result).IsEqualTo(0);
    }
}
