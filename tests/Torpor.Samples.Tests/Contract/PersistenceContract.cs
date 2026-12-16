using System;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Contract;

/// <summary>
/// Calls generated persistence through its runtime contract, as the session does: the generated
/// type implements the static abstract members explicitly, so they are reachable only through a
/// type parameter constrained to <see cref="IEntityPersistence{TEntity, TId, TSnapshot}"/>.
/// </summary>
internal static class PersistenceContract<TPersistence, TEntity, TId, TSnapshot>
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    public static EntityShape Shape => TPersistence.Shape;

    public static TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => TPersistence.ReadId(reader, columns);

    public static TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap => TPersistence.Hydrate(reader, columns, id);

    /// <summary>
    /// Reads the key, then hydrates the row with it, in shape order: what <c>Get</c> does with a row
    /// whose identifier is not tracked.
    /// </summary>
    public static TEntity Load(DbDataReader reader)
    {
        var columns = default(OrderedColumns);

        return TPersistence.Hydrate(reader, columns, TPersistence.ReadId(reader, columns));
    }

    public static TSnapshot Capture(TEntity entity) => TPersistence.Capture(entity);

    public static TId IdOf(TEntity entity) => TPersistence.IdOf(entity);

    public static ColumnSet Changes(TEntity entity, in TSnapshot snapshot) =>
        TPersistence.Changes(entity, in snapshot);

    public static void BindId(TId id, ParameterSink sink) => TPersistence.BindId(id, sink);

    public static void BindInsert(TEntity entity, ParameterSink sink) =>
        TPersistence.BindInsert(entity, sink);

    public static void BindUpdate(
        TEntity entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    ) => TPersistence.BindUpdate(entity, changes, version, sink);

    public static void BindVersion(TEntity entity, ParameterSink sink) =>
        TPersistence.BindVersion(entity, sink);

    public static void Refresh<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => TPersistence.Refresh(entity, reader, columns);

    public static void RefreshVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => TPersistence.RefreshVersion(entity, reader, columns);

    public static bool MatchesRowVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        TPersistence.MatchesRowVersion(entity, reader, columns);

    public static void AdvanceVersion(TEntity entity) => TPersistence.AdvanceVersion(entity);

    public static void AcceptGeneratedVersion(TEntity entity, uint version) =>
        TPersistence.AcceptGeneratedVersion(entity, version);

    public static void AcceptInsertedVersion(TEntity entity) =>
        TPersistence.AcceptInsertedVersion(entity);

    public static void VerifyGeneratedVersion(uint version) =>
        TPersistence.VerifyGeneratedVersion(version);

    public static void Verify() => TPersistence.Verify();

    /// <summary>The changed ordinals of <paramref name="entity"/>, ascending, comma-separated.</summary>
    public static string ChangedOrdinals(TEntity entity, in TSnapshot snapshot) =>
        ColumnOrdinals.Of(TPersistence.Changes(entity, in snapshot));
}
