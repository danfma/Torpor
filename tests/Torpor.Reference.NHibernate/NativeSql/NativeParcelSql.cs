using System;
using System.Collections.Generic;
using NHibernate;
using Torpor.NHibernateReference.Parcels;

namespace Torpor.NHibernateReference.NativeSql;

/// <summary>
/// The native SQL statements the observations send through <c>ISession.CreateSQLQuery</c>. Whether
/// a statement sees a parcel saved or changed in the session tells whether NHibernate flushed first.
/// </summary>
internal static class NativeParcelSql
{
    /// <summary>Counts the rows of a parcel the statement can see, a scalar query.</summary>
    /// <param name="session">The session under observation.</param>
    /// <param name="id">The parcel.</param>
    /// <param name="synchronizedSpaces">The query spaces declared with <c>AddSynchronizedQuerySpace</c>.</param>
    /// <returns>1 if the row is visible to the statement, otherwise 0.</returns>
    public static long CountRows(ISession session, Guid id, params string[] synchronizedSpaces)
    {
        var query = session.CreateSQLQuery(
            $"SELECT count(*) FROM {ParcelMapping.Table} WHERE id = :id"
        );

        Synchronize(query, synchronizedSpaces);

        return query.SetParameter("id", id).UniqueResult<long>();
    }

    /// <summary>Reads the label of a parcel as the statement sees it, a scalar query.</summary>
    /// <param name="session">The session under observation.</param>
    /// <param name="id">The parcel.</param>
    /// <param name="synchronizedSpaces">The query spaces declared with <c>AddSynchronizedQuerySpace</c>.</param>
    /// <returns>The label in the database, or <see langword="null"/> without a visible row.</returns>
    public static string? Label(ISession session, Guid id, params string[] synchronizedSpaces)
    {
        var query = session.CreateSQLQuery(
            $"SELECT label FROM {ParcelMapping.Table} WHERE id = :id"
        );

        Synchronize(query, synchronizedSpaces);

        return query.SetParameter("id", id).UniqueResult<string?>();
    }

    /// <summary>Loads parcels as entities (<c>AddEntity</c>), with no declared query space.</summary>
    /// <param name="session">The session under observation.</param>
    /// <param name="id">The parcel.</param>
    /// <returns>The parcels the statement returned.</returns>
    public static IList<Parcel> Entities(ISession session, Guid id) =>
        session
            .CreateSQLQuery($"SELECT {{p.*}} FROM {ParcelMapping.Table} p WHERE p.id = :id")
            .AddEntity("p", typeof(Parcel))
            .SetParameter("id", id)
            .List<Parcel>();

    /// <summary>Changes the label of a parcel with a native command (<c>ExecuteUpdate</c>).</summary>
    /// <param name="session">The session under observation.</param>
    /// <param name="id">The parcel.</param>
    /// <param name="label">The new label.</param>
    /// <param name="synchronizedSpaces">The query spaces declared with <c>AddSynchronizedQuerySpace</c>.</param>
    /// <returns>The rows the command changed: 0 when the parcel was not flushed before it.</returns>
    public static int Relabel(
        ISession session,
        Guid id,
        string label,
        params string[] synchronizedSpaces
    )
    {
        var command = session.CreateSQLQuery(
            $"UPDATE {ParcelMapping.Table} SET label = :label WHERE id = :id"
        );

        Synchronize(command, synchronizedSpaces);

        return command.SetParameter("label", label).SetParameter("id", id).ExecuteUpdate();
    }

    private static void Synchronize(ISQLQuery query, string[] spaces)
    {
        foreach (var space in spaces)
        {
            query.AddSynchronizedQuerySpace(space);
        }
    }
}
