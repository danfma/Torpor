using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// What it takes to write one entity type that does not depend on a unit of work: the statements of
/// the factory and the session's ownership, with the binding of an insert, an update and a delete
/// into a sink the caller passes, and the exceptions a failed write raises, built from an identifier
/// instead of an entry. The tracker composes it around the knowledge only a unit of work has
/// (finding the entity of an entry, the owner key of a child, the version guards, the returned
/// versions kept until the flush is accepted).
/// </summary>
/// <remarks>
/// A read-only struct held by value, closed over the generated persistence like the tracker, so
/// every call through <typeparamref name="TPersistence"/> is static.
/// </remarks>
[SuppressMessage(
    "Performance",
    "CA1822",
    Justification = "Members that read no field stay members: the holders of a writer call them without spelling its five type arguments."
)]
internal readonly struct EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    private readonly EntityStatements _statements;
    private readonly TOwnership _ownership;

    /// <summary>Initializes the writer with the statements of the factory and the session's ownership.</summary>
    /// <param name="statements">The statements of the entity type.</param>
    /// <param name="ownership">Whether and how the type is tenant-scoped in this session.</param>
    public EntityWriter(EntityStatements statements, TOwnership ownership)
    {
        _statements = statements;
        _ownership = ownership;
    }

    /// <summary>Gets whether the dialect and definitions support single-statement column-array updates.</summary>
    public bool SupportsColumnArrayUpdate => _statements.SupportsColumnArrayUpdate;

    /// <summary>Gets whether column-array updates were disabled for <paramref name="dataSource"/> after a local driver rejection.</summary>
    public bool IsColumnArrayUpdateDisabledFor(DbDataSource dataSource) =>
        _statements.IsColumnArrayUpdateDisabledFor(dataSource);

    /// <summary>Gets whether column-array updates of one concrete type were disabled for <paramref name="dataSource"/>.</summary>
    public bool IsColumnArrayUpdateDisabledFor(DbDataSource dataSource, byte typeTag) =>
        _statements.IsColumnArrayUpdateDisabledFor(dataSource, typeTag);

    /// <summary>Gets the SQL text of the full column-array update statement.</summary>
    public string ColumnArrayFullUpdate => _statements.ColumnArrayFullUpdate;

    /// <summary>Gets the SQL text of the full column-array update of one concrete type of a hierarchy.</summary>
    public string ColumnArrayFullUpdateFor(byte typeTag) =>
        _statements.ColumnArrayFullUpdateFor(typeTag);

    /// <summary>Gets the columns a full update of one concrete type of a hierarchy sets.</summary>
    public ColumnSet UpdatableColumnsFor(byte typeTag) => _statements.UpdatableColumnsFor(typeTag);

    /// <summary>Gets the session's tenant identifier when tenant-scoped, or <see langword="null"/> otherwise.</summary>
    public Guid? TenantGuid => _ownership.TenantGuid;

    /// <summary>Disables column-array updates for this entity on <paramref name="dataSource"/>.</summary>
    public void DisableColumnArrayUpdateFor(DbDataSource dataSource) =>
        _statements.DisableColumnArrayUpdateFor(dataSource);

    /// <summary>Disables column-array updates of one concrete type on <paramref name="dataSource"/>.</summary>
    public void DisableColumnArrayUpdateFor(DbDataSource dataSource, byte typeTag) =>
        _statements.DisableColumnArrayUpdateFor(dataSource, typeTag);

    /// <summary>Appends the trailing scalar tenant parameter when the entity is tenant-scoped.</summary>
    /// <param name="sink">The command's parameter sink.</param>
    public void BindTenant(ParameterSink sink) => _ownership.Bind(sink);

    /// <summary>
    /// Tells whether a write returns the generated version it stored (<c>RETURNING</c>): an insert,
    /// an update, or a guard of a type with a generated version. Deletes and element writes return
    /// nothing.
    /// </summary>
    /// <param name="kind">The kind of the write.</param>
    /// <returns><see langword="true"/> if the execution must read a version for this kind.</returns>
    public bool ReturnsVersion(WriteKind kind) =>
        TPersistence.Shape.IsVersionGenerated
        && kind is WriteKind.Insert or WriteKind.Update or WriteKind.VersionOnly;

    /// <summary>Verifies or fills the tenant of an entity about to be written, as the caller's assignment says.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="assignment">What an unset tenant, or a target not admitted yet, may do.</param>
    /// <param name="operation">The operation named by a refusal.</param>
    public void Ensure(TEntity entity, TenantAssignment assignment, string operation) =>
        _ownership.Ensure(entity, assignment, operation);

    /// <summary>
    /// Binds every mapped column of an insert (the generated version excluded). The tenant is one of
    /// the columns; the owner key of a key-owning collection's child is not: the statement of such a
    /// child carries it, and the caller appends it.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="sink">The parameters of the command, or of one command of a batch.</param>
    /// <returns>The statement.</returns>
    public string Insert(TEntity entity, ParameterSink sink)
    {
        if (TPersistence.Shape.DiscriminatorOrdinal >= 0)
        {
            var typeTag = TPersistence.TypeTagOf(entity);

            TPersistence.BindInsertFor(typeTag, entity, sink);

            return _statements.InsertFor(typeTag);
        }

        TPersistence.BindInsert(entity, sink);

        return _statements.Insert;
    }

    /// <summary>
    /// Binds the insert of a member of a hierarchy that is outside the subtree a key-owning
    /// collection holds (ADR-0034, §4.2): the statement leaves the owner key columns out. A flat
    /// entity has no such member, so its owner key is never optional.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="sink">The parameters of the command, or of one command of a batch.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="InvalidOperationException">The entity type is flat.</exception>
    public string InsertUnowned(TEntity entity, ParameterSink sink)
    {
        if (TPersistence.Shape.DiscriminatorOrdinal < 0)
        {
            throw new InvalidOperationException(
                $"Invariant: the flat entity {typeof(TEntity)} has no member that a key-owning collection leaves without its owner key."
            );
        }

        var typeTag = TPersistence.TypeTagOf(entity);

        TPersistence.BindInsertFor(typeTag, entity, sink);

        return _statements.InsertFor(typeTag, withOwnerKey: false);
    }

    /// <summary>Binds an update of a set of columns, then the tenant.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="changes">The columns to set; empty for a write that only advances the version.</param>
    /// <param name="version">How the version is written and checked.</param>
    /// <param name="sink">The parameters of the command, or of one command of a batch.</param>
    /// <returns>The statement.</returns>
    public string Update(
        TEntity entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        TPersistence.BindUpdate(entity, changes, version, sink);
        _ownership.Bind(sink);

        return _statements.Update(changes, version);
    }

    /// <summary>
    /// Fills the session's tenant into an entity whose tenant is still unset, after
    /// <see cref="Ensure"/> admitted it. A type with no tenant column does nothing.
    /// </summary>
    /// <param name="entity">The entity.</param>
    public void Fill(TEntity entity) => _ownership.Fill(entity);

    /// <summary>
    /// Binds an update of every updatable column (<see cref="EntityStatements.UpdatableColumns"/>),
    /// the key, the version it checks and the tenant: the update of a write that has no snapshot.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="sink">The parameters of the command, or of one command of a batch.</param>
    /// <returns>The statement, <see cref="EntityStatements.FullUpdateFor"/>, outside the cache of sets.</returns>
    public string FullUpdate(TEntity entity, ParameterSink sink)
    {
        // A flat entity is the one type of tag zero.
        var typeTag = TPersistence.TypeTagOf(entity);
        var updatable = _statements.UpdatableColumnsFor(typeTag);

        TPersistence.BindUpdate(entity, updatable, VersionWrite.Checked, sink);
        _ownership.Bind(sink);

        return _statements.FullUpdateFor(typeTag);
    }

    /// <summary>Binds a delete by identifier, then the version the entity carries, then the tenant.</summary>
    /// <param name="id">The identifier to delete; the caller's own when the entity's may have been altered.</param>
    /// <param name="entity">The entity, which carries the version.</param>
    /// <param name="sink">The parameters of the command, or of one command of a batch.</param>
    /// <returns>The statement.</returns>
    public string Delete(TId id, TEntity entity, ParameterSink sink)
    {
        TPersistence.BindId(id, sink);
        TPersistence.BindVersion(entity, sink);
        _ownership.Bind(sink);

        return _statements.Delete;
    }

    /// <summary>
    /// Tells whether a write the execution sent found no row, where <see cref="WriteKindExtensions.ChecksRows"/>
    /// holds for it: the one place that rule, and the provider's duty to report a row count, are
    /// decided. The caller builds the exception from an identifier it reads only when this answers
    /// <see langword="true"/>, so a checked write that succeeded pays for no lookup.
    /// </summary>
    /// <param name="kind">The kind of the write.</param>
    /// <param name="affected">The rows the statement affected.</param>
    /// <returns><see langword="true"/> if a checked write affected no row.</returns>
    /// <exception cref="InvalidOperationException">
    /// The provider did not report affected rows for the checked write (a contract violation).
    /// </exception>
    public bool FoundNoRow(WriteKind kind, int affected)
    {
        if (!kind.ChecksRows())
        {
            return false;
        }

        if (affected < 0)
        {
            throw new InvalidOperationException(
                $"The database provider did not report the rows affected by the write of {typeof(TEntity)}, so the write cannot be checked. A provider must report the affected rows of every update and delete (DatabaseProvider)."
            );
        }

        return affected == 0;
    }

    /// <summary>Builds the exception of a write that found no row, or a row at another version.</summary>
    /// <param name="id">The identifier of the row.</param>
    /// <returns>The exception, not thrown.</returns>
    public StaleObjectStateException Stale(TId id) => new(typeof(TEntity), id);

    /// <summary>Builds the exception of a write that had to return its generated version and returned none.</summary>
    /// <param name="affected">The rows the statement affected.</param>
    /// <returns>The exception, not thrown.</returns>
    public InvalidOperationException NoReturnedVersion(int affected) =>
        new NoReturnedVersionException(
            $"The write of {typeof(TEntity)} returned no generated version (affected rows: {affected}), so its entity cannot learn the new version. The database or the dialect must return it: a dialect must render the RETURNING list of the statement (ADR-0016)."
        );
}
