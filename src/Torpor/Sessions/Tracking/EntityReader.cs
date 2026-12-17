using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// What it takes to select and verify rows of one entity type regardless of whether a session tracks
/// them: tenant binding, row tenant verification, verified identifier reading, single-row select
/// preparation, and batched key-array select preparation. Composed by both
/// <see cref="EntityTracker{TEntity, TId, TSnapshot, TPersistence, TOwnership}"/> and
/// <see cref="Stateless.UntrackedEntities{TEntity, TId, TSnapshot, TPersistence, TOwnership}"/>, so
/// every call through <typeparamref name="TPersistence"/> stays static and the tenant and select
/// rules live in one place.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1822",
    Justification = "Members that read no field stay members: the holders of a reader call them without spelling its five type arguments."
)]
internal readonly struct EntityReader<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
    EntityStatements statements,
    TOwnership ownership
)
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    /// <summary>Gets the tenant identifier bound as a query predicate parameter, or <see langword="null"/> when un-scoped.</summary>
    public Guid? TenantParameter => ownership.TenantParameter;

    /// <summary>Binds this session's mandatory tenant ownership parameter, if mapped.</summary>
    public void BindTenant(ParameterSink sink) => ownership.Bind(sink);

    /// <summary>Verifies that the current row belongs to the session's tenant, if scoped.</summary>
    public void VerifyRow<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => ownership.VerifyRow(reader, columns);

    /// <summary>
    /// Verifies the current row's tenant ownership and reads its non-null identifier.
    /// </summary>
    /// <exception cref="InvalidOperationException">The row's key read as null.</exception>
    public TId ReadVerifiedId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        ownership.VerifyRow(reader, columns);

        return TPersistence.ReadId(reader, columns) ?? throw NullKey();
    }

    /// <summary>
    /// Writes the <c>SELECT</c> (with optional row lock), key parameter, and tenant parameter into
    /// <paramref name="command"/>.
    /// </summary>
    public void PrepareById(TId id, SqlRowLock? rowLock, DbCommand command, IParameterBinder binder)
    {
        command.CommandText = rowLock is { } locked
            ? statements.SelectByIdLocked(locked)
            : statements.SelectById;

        var sink = new ParameterSink(command.Parameters, binder);

        TPersistence.BindId(id, sink);
        ownership.Bind(sink);
    }

    /// <summary>
    /// Writes the <c>SELECT</c> for several keys (one array parameter per key leaf column) and the
    /// tenant parameter into <paramref name="command"/>.
    /// </summary>
    public void PrepareByKeys(IReadOnlyList<TId> keys, DbCommand command, IParameterBinder binder)
    {
        var collector = new KeyCollector(binder, TPersistence.Shape.KeyOrdinals.Length);

        foreach (var key in keys)
        {
            TPersistence.BindId(key, collector.Sink());
            collector.EndKey();
        }

        command.CommandText = statements.SelectByKeys;
        collector.BindArray(command.Parameters);
        ownership.Bind(new ParameterSink(command.Parameters, binder));
    }

    /// <summary>
    /// A persistence that is not generated, or a converter that breaks its contract, can return a
    /// null key; neither the identity map nor an untracked row can hold one.
    /// </summary>
    private static InvalidOperationException NullKey() =>
        new(
            $"The key of a '{typeof(TEntity).FullName}' row was read as null by '{typeof(TPersistence).FullName}'."
        );
}
