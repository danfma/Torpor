using System;
using NHibernate;
using NHibernate.Criterion;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// The parcel queries the read-only observations run: a criteria and a native entity query, each
/// either in the session's default mode or with <c>SetReadOnly</c> called with the mode given.
/// </summary>
internal static class ReadOnlyParcelQueries
{
    /// <summary>Loads a parcel with a criteria (<c>ICriteria</c>).</summary>
    /// <param name="session">The session under observation.</param>
    /// <param name="id">The parcel.</param>
    /// <param name="readOnly">The argument of <c>SetReadOnly</c>; <see langword="null"/> calls nothing.</param>
    /// <returns>The parcel, or <see langword="null"/> without a row.</returns>
    public static Parcel? ByCriteria(ISession session, Guid id, bool? readOnly = null)
    {
        var criteria = session.CreateCriteria<Parcel>().Add(Restrictions.IdEq(id));

        if (readOnly is { } mode)
        {
            criteria.SetReadOnly(mode);
        }

        return criteria.UniqueResult<Parcel>();
    }

    /// <summary>Loads a parcel with a native entity query (<c>AddEntity</c>).</summary>
    /// <param name="session">The session under observation.</param>
    /// <param name="id">The parcel.</param>
    /// <param name="readOnly">The argument of <c>SetReadOnly</c>; <see langword="null"/> calls nothing.</param>
    /// <returns>The parcel, or <see langword="null"/> without a row.</returns>
    public static Parcel? ByNativeSql(ISession session, Guid id, bool? readOnly = null)
    {
        // IQuery.SetReadOnly returns IQuery, not ISQLQuery, so NHibernate's own order is AddEntity first.
        IQuery query = session
            .CreateSQLQuery($"SELECT {{p.*}} FROM {ParcelMapping.Table} p WHERE p.id = :id")
            .AddEntity("p", typeof(Parcel))
            .SetParameter("id", id);

        if (readOnly is { } mode)
        {
            query.SetReadOnly(mode);
        }

        return query.UniqueResult<Parcel>();
    }
}
