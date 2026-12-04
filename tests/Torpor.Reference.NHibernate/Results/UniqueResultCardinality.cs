using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.Results;

/// <summary>
/// Observes what <c>ISQLQuery.UniqueResult</c>, NHibernate's single-value read, returns for zero
/// rows, several rows, several rows of one entity and an SQL NULL read as a non-nullable value type.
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
            .ThrowsExactly<NonUniqueResultException>();
    }

    [Test]
    public async Task TwoEqualScalarRowsThrow()
    {
        using var session = database.Sessions.OpenSession();

        await Assert
            .That(() => session.CreateSQLQuery("SELECT 1 UNION ALL SELECT 1").UniqueResult<int>())
            .ThrowsExactly<NonUniqueResultException>();
    }

    [Test]
    public async Task TwoRowsOfTheSameEntityGiveThatEntity()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        using var session = database.Sessions.OpenSession();

        var parcel = session
            .CreateSQLQuery(
                $"SELECT {{p.*}} FROM {ParcelMapping.Table} p CROSS JOIN generate_series(1, 2) WHERE p.id = :id"
            )
            .AddEntity("p", typeof(Parcel))
            .SetParameter("id", id)
            .UniqueResult<Parcel>();

        await Assert.That(parcel.Id).IsEqualTo(id);
    }

    [Test]
    public async Task NullReadAsAValueTypeGivesItsDefault()
    {
        using var session = database.Sessions.OpenSession();

        var result = session.CreateSQLQuery("SELECT CAST(NULL AS int)").UniqueResult<int>();

        await Assert.That(result).IsEqualTo(0);
    }
}
