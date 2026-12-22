using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions;

/// <summary>
/// The runtime contract of generated persistence for one entity. Every member is CPU-only: nothing
/// here performs or assumes I/O, so the session can use it from both its sync and async paths.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
/// <typeparam name="TSnapshot">The per-entity snapshot compared at flush.</typeparam>
public interface IEntityPersistence<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    /// <summary>Gets the table, columns and key of the entity.</summary>
    static abstract EntityShape Shape { get; }

    /// <summary>
    /// Gets what the mapping says about each column of <see cref="Shape"/>, in shape order: its
    /// provider type, whether it accepts NULL and the database type it is bound as, which
    /// <c>SessionFactory.ValidateSchemaAsync</c> compares with the database (ADR-0029). Generated
    /// persistence lists every column; the default lists none, and the columns of such an entity
    /// are then compared by name only.
    /// </summary>
    static virtual IReadOnlyList<ColumnDefinition> ColumnDefinitions => [];

    /// <summary>
    /// Verifies the canonical ownership of an entity and of the targets it holds, without changing
    /// anything. A tenant that is set must equal <paramref name="tenant"/>;
    /// <paramref name="assignment"/> says whether one that is still unset is accepted.
    /// </summary>
    /// <param name="entity">The entity to admit or write.</param>
    /// <param name="tenant">The fixed session uuid.</param>
    /// <param name="assignment">Whether an unset tenant is accepted, on the entity and on its held targets.</param>
    /// <param name="operation">The operation for ownership diagnostics.</param>
    /// <exception cref="TenantMismatchException">The ownership is not what <paramref name="assignment"/> accepts.</exception>
    static abstract void EnsureTenant(
        TEntity entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    );

    /// <summary>
    /// Assigns the session's tenant to an entity whose tenant member is unset, and does nothing to
    /// one that is set. The session calls it as the last step of an admission, after
    /// <see cref="EnsureTenant"/> accepted the entity with <see cref="TenantAssignment.AcceptUnset"/>,
    /// so it has nothing left to refuse. An entity that is not tenant-scoped does nothing.
    /// </summary>
    /// <param name="entity">The admitted entity.</param>
    /// <param name="tenant">The fixed session uuid.</param>
    static abstract void FillTenant(TEntity entity, Guid tenant);

    /// <summary>
    /// Gets the associations of the entity: the many-to-one edges the session ranks flushes by and
    /// sizes its loaders from (ADR-0008). <see cref="EntityAssociations.None"/> for an entity that
    /// references nothing.
    /// </summary>
    static abstract EntityAssociations Associations { get; }

    /// <summary>Reads the identifier of the current row from its key column, and nothing else.</summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    /// <returns>The identifier of the row.</returns>
    static abstract TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// Creates an entity from the current row. The key column is neither read nor converted again:
    /// the entity takes <paramref name="id"/>, which <see cref="ReadId"/> read from the same row.
    /// </summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="reader">The reader positioned on a row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    /// <param name="id">The identifier of the row.</param>
    /// <returns>The hydrated entity.</returns>
    static abstract TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// Overwrites a tracked entity with the current row, every member but the key, as
    /// <see cref="Hydrate"/> writes them, and a reference forgets the target it had loaded
    /// (<see cref="EntityRefresh.Full"/>, ADR-0023, Amendment 2). A collection is not touched, and
    /// the session captures the snapshot afterwards. A persistence of a hierarchy first compares the
    /// row's discriminator with the entity's type and throws <see cref="WrongClassException"/> when
    /// they differ, before changing anything.
    /// </summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="entity">The tracked entity.</param>
    /// <param name="reader">The reader positioned on the entity's row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    static abstract void Refresh<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// Writes the version of the current row into the version member of a tracked entity, and
    /// nothing else (<see cref="EntityRefresh.Version"/>, ADR-0023, Amendment 2). The snapshot's own
    /// copy of the version is never compared, so it is left as loaded.
    /// </summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="entity">The tracked entity.</param>
    /// <param name="reader">The reader positioned on the entity's row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    /// <remarks>
    /// Unlike its version-lifecycle siblings <see cref="AdvanceVersion"/>,
    /// <see cref="AcceptGeneratedVersion"/>, <see cref="AcceptInsertedVersion"/> and
    /// <see cref="VerifyGeneratedVersion"/>, which are empty for entities that do not use them, this
    /// member throws: asking an unversioned entity to refresh its version is a mistake the session
    /// refuses earlier, and a silent no-op would hide it.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The entity has no version.</exception>
    static abstract void RefreshVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap;

    /// <summary>Captures the persisted state of an entity.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The snapshot.</returns>
    static abstract TSnapshot Capture(TEntity entity);

    /// <summary>Gets the identifier of an entity.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The identifier.</returns>
    static abstract TId IdOf(TEntity entity);

    /// <summary>Compares an entity with its snapshot.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="snapshot">The snapshot captured when it was loaded.</param>
    /// <returns>The ordinals of the columns whose member changed.</returns>
    static abstract ColumnSet Changes(TEntity entity, in TSnapshot snapshot);

    /// <summary>Binds the key parameters, in key order.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="sink">Where to add the parameters.</param>
    static abstract void BindId(TId id, ParameterSink sink);

    /// <summary>Binds every column, in shape order.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="sink">Where to add the parameters.</param>
    static abstract void BindInsert(TEntity entity, ParameterSink sink);

    /// <summary>
    /// Binds the changed columns in ascending ordinal order, then the key. For a versioned shape
    /// (ADR-0010) and <see cref="VersionWrite.Checked"/> it binds the next version after the changed
    /// columns and the current version after the key, in the order <c>EntityStatementSyntax.Update</c>
    /// numbers them; a generated version binds only the current one, after the key. An empty
    /// <paramref name="changes"/> is valid for a versioned shape and <see cref="VersionWrite.Checked"/>:
    /// it binds the version alone, for the statement that only writes the version (ADR-0024). With
    /// <see cref="VersionWrite.AlreadyWritten"/> no version is bound, because the version was already
    /// written in this transaction.
    /// Tenant ownership is never updatable; the tracker appends its canonical tenant after this method.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="changes">The columns to bind; never holds a key column.</param>
    /// <param name="version">Whether the update still writes and checks the version.</param>
    /// <param name="sink">Where to add the parameters.</param>
    /// <exception cref="System.ArgumentException">
    /// <paramref name="changes"/> is empty for an unversioned shape, or with <see cref="VersionWrite.AlreadyWritten"/>.
    /// </exception>
    /// <exception cref="System.ArgumentOutOfRangeException"><paramref name="changes"/> holds a key ordinal or one outside the shape.</exception>
    static abstract void BindUpdate(
        TEntity entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    );

    /// <summary>
    /// Gets whether this persistence can bind a full checked update across several rows as pooled
    /// column array slices (<see cref="BindUpdateSlices"/>).
    /// </summary>
    static virtual bool SupportsUpdateSlices => false;

    /// <summary>
    /// Populates and binds pooled column array slices for a full checked update of
    /// <paramref name="entities"/> in parameter order matching <see cref="BindUpdate"/> (without
    /// the trailing scalar tenant parameter, which the session appends).
    /// </summary>
    /// <param name="entities">The rows to update in input order.</param>
    /// <param name="tenant">
    /// The session's tenant when the entity is tenant-scoped; verified against each row before its
    /// values are read into the pooled slices.
    /// </param>
    /// <param name="parameters">The command's parameter collection.</param>
    /// <param name="binder">The column-array binder receiving each slice.</param>
    /// <returns>A lease that returns all rented arrays when disposed.</returns>
    /// <exception cref="NotSupportedException">The persistence does not support slice binding.</exception>
    static virtual ColumnSliceLease BindUpdateSlices(
        ReadOnlySpan<TEntity> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    ) =>
        throw new NotSupportedException(
            $"'{typeof(TEntity).FullName}' does not support pooled column-slice binding for updates."
        );

    /// <summary>
    /// Binds the current version of an entity of a versioned shape, for the <c>DELETE</c> predicate
    /// (ADR-0010). An update binds the versions itself, inside <see cref="BindUpdate"/>. Empty for
    /// an unversioned entity.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="sink">Where to add the parameter.</param>
    static abstract void BindVersion(TEntity entity, ParameterSink sink);

    /// <summary>
    /// Tells whether the current row holds the version the entity has (ADR-0020, Decisions 3 and 5):
    /// a locked read that returns the row of an entity the session already tracks compares the two,
    /// because it never overwrites the entity. It reads the version column and nothing else, and is
    /// always <see langword="true"/> for an unversioned entity.
    /// </summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="entity">The tracked entity.</param>
    /// <param name="reader">The reader positioned on the entity's row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    /// <returns><see langword="true"/> if the row's version is the entity's, or the entity has no version.</returns>
    static abstract bool MatchesRowVersion<TColumns>(
        TEntity entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// Moves the version of an entity to the value its accepted <c>UPDATE</c> stored, the old value
    /// plus one (ADR-0010). The session calls it once the whole flush succeeded, before it captures the
    /// snapshot. <c>LockMode.Force</c> (ADR-0020, Amendment 4) also calls it, right after its
    /// statement, and changes only the version: it captures no snapshot, so a column change still
    /// pending stays pending. Empty for an unversioned entity.
    /// </summary>
    /// <param name="entity">The entity.</param>
    static abstract void AdvanceVersion(TEntity entity);

    /// <summary>
    /// Stores the version a database-generated version (ADR-0016) got from its accepted <c>INSERT</c>
    /// or <c>UPDATE</c>, which returned it. The session calls it once the whole flush succeeded, before
    /// it captures the snapshot. <c>LockMode.Force</c> (ADR-0020, Amendment 4) also calls it, right
    /// after its statement, and changes only the version, with no snapshot captured. Empty for an
    /// entity without a generated version.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="version">The value the statement returned.</param>
    static abstract void AcceptGeneratedVersion(TEntity entity, uint version);

    /// <summary>
    /// Sets the initial seed of a nullable counter version after its <c>INSERT</c> is accepted
    /// (ADR-0030, Decision 4): called on every accepted insert of a counter-versioned entity, before
    /// capturing the snapshot. Implementations must preserve any already non-null version and assign
    /// seed <c>1</c> only when a nullable counter is <see langword="null"/>; empty for non-nullable
    /// counters, generated versions and unversioned entities, so the JIT inlines it away.
    /// </summary>
    /// <param name="entity">The inserted entity.</param>
    static abstract void AcceptInsertedVersion(TEntity entity);

    /// <summary>
    /// Verifies before a write commits (or right before <see cref="AcceptGeneratedVersion"/> when no
    /// transaction is active) that a database-generated version (ADR-0016) converts to the entity's
    /// version type without throwing (ADR-0030). Shared by stateful and stateless writes (<c>Insert</c>
    /// and <c>Update</c>); empty for unconverted, counter and unversioned entities, so the JIT
    /// inlines it away.
    /// </summary>
    /// <param name="version">The value returned by <c>RETURNING</c>.</param>
    static abstract void VerifyGeneratedVersion(uint version);

    /// <summary>
    /// Wires the lazy associations of an entity to the session's loaders, as it is hydrated and as it
    /// is added (ADR-0008, Decision 3). Generated persistence always implements it, with an empty
    /// body for an entity without associations, which the JIT inlines away: an implementation cannot
    /// forget it, so no association is left unable to load without notice.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="loaders">The loaders of the session for this entity type.</param>
    /// <param name="origin">
    /// Whether the entity was hydrated or added (ADR-0009, Decision 2): a collection of a loaded
    /// entity is uninitialized; one of an added entity wraps what the domain holds.
    /// </param>
    static abstract void AttachLoaders(
        TEntity entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    );

    /// <summary>
    /// Hands each collection field of the entity to the session's cascade pass at the flush
    /// (ADR-0009, Decision 5): the field, the owner's key and how to read a member's back-reference.
    /// Generated code stays thin; every rule lives in <see cref="CollectionCascadePass"/>. Empty for
    /// an entity without collections, which the session never calls.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="cascade">The pass as this entity sees it: how it stands, and where its collections are visited.</param>
    static abstract void CascadeCollections(TEntity entity, CollectionCascade cascade);

    /// <summary>Gets the number of concrete mapped types in the entity hierarchy (1 for flat entities).</summary>
    static virtual int ConcreteTypeCount => 1;

    /// <summary>Gets the zero-based concrete type tag for <paramref name="entity"/> (0 for flat entities).</summary>
    /// <param name="entity">The entity instance.</param>
    /// <returns>The zero-based concrete type tag.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity's runtime type is an unmapped subclass of a TPH hierarchy.
    /// </exception>
    static virtual byte TypeTagOf(TEntity entity) => 0;

    /// <summary>
    /// Gets the updatable columns belonging to <paramref name="typeTag"/> in a TPH hierarchy;
    /// callers branch on <c>Shape.DiscriminatorOrdinal &gt;= 0</c> and use
    /// <c>EntityStatements.UpdatableColumns</c> for flat entities.
    /// </summary>
    /// <param name="typeTag">The zero-based concrete type tag.</param>
    /// <returns>The updatable columns for <paramref name="typeTag"/>.</returns>
    static virtual ColumnSet UpdatableColumnsFor(byte typeTag) => default;

    /// <summary>
    /// Gets the subtype columns included in an <c>INSERT</c> for <paramref name="typeTag"/> in a
    /// TPH hierarchy (distinct from <see cref="UpdatableColumnsFor"/> so <c>Mutable(false)</c> or
    /// insert-only subtype columns are never dropped); callers branch on
    /// <c>Shape.DiscriminatorOrdinal &gt;= 0</c>.
    /// </summary>
    /// <param name="typeTag">The zero-based concrete type tag.</param>
    /// <returns>The columns included in <c>INSERT</c> for <paramref name="typeTag"/>.</returns>
    static virtual ColumnSet InsertColumnsFor(byte typeTag) => default;

    /// <summary>
    /// Verifies that the current row's discriminator column matches <paramref name="expectedTag"/>
    /// without hydrating sibling columns (ADR-0034, §3.2). Flat entities do nothing.
    /// </summary>
    /// <typeparam name="TColumns">The column map; a struct, so the code is specialized per map.</typeparam>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="columns">Where each shape column is in the reader.</param>
    /// <param name="id">The identifier of the row, for diagnostics.</param>
    /// <param name="expectedTag">The expected concrete type tag of the tracked instance.</param>
    /// <param name="expectedType">The expected runtime CLR type of the tracked instance.</param>
    /// <exception cref="WrongClassException">
    /// The discriminator column is SQL <c>NULL</c>, unknown, or belongs to a different concrete type.
    /// </exception>
    static virtual void VerifyTypeTag<TColumns>(
        DbDataReader reader,
        TColumns columns,
        TId id,
        byte expectedTag,
        Type expectedType
    )
        where TColumns : struct, IColumnMap { }

    /// <summary>
    /// Binds an <c>INSERT</c> for the concrete <paramref name="typeTag"/> in a TPH hierarchy,
    /// including the subtype's compile-time constant discriminator value. Flat entities call
    /// <see cref="BindInsert"/> instead.
    /// </summary>
    /// <param name="typeTag">The zero-based concrete type tag.</param>
    /// <param name="entity">The entity instance.</param>
    /// <param name="sink">Where to add the parameters.</param>
    static virtual void BindInsertFor(byte typeTag, TEntity entity, ParameterSink sink) =>
        throw new NotSupportedException(
            $"'{typeof(TEntity).FullName}' does not support per-type-tag insert binding."
        );

    /// <summary>
    /// Gets whether <paramref name="entity"/> is an instance of the concrete type identified by
    /// <paramref name="expectedTag"/> (<see langword="true"/> for flat entities).
    /// </summary>
    /// <param name="entity">The entity instance.</param>
    /// <param name="expectedTag">The expected concrete type tag.</param>
    /// <returns><see langword="true"/> when the entity belongs to <paramref name="expectedTag"/>.</returns>
    static virtual bool IsInstanceOfTag(TEntity entity, byte expectedTag) => true;

    /// <summary>
    /// Gets whether pooled column-slice update binding is supported for <paramref name="typeTag"/>
    /// in a TPH hierarchy; callers branch on <c>Shape.DiscriminatorOrdinal &gt;= 0</c> and use
    /// <see cref="SupportsUpdateSlices"/> for flat entities.
    /// </summary>
    /// <param name="typeTag">The zero-based concrete type tag.</param>
    /// <returns><see langword="true"/> when slice binding is supported for <paramref name="typeTag"/>.</returns>
    static virtual bool SupportsUpdateSlicesFor(byte typeTag) => false;

    /// <summary>
    /// Populates and binds pooled column array slices for a full checked update of
    /// <paramref name="entities"/> belonging to <paramref name="typeTag"/> in a TPH hierarchy.
    /// </summary>
    /// <param name="typeTag">The zero-based concrete type tag.</param>
    /// <param name="entities">The rows to update in input order.</param>
    /// <param name="tenant">The session's tenant when tenant-scoped, or <see langword="null"/> otherwise.</param>
    /// <param name="parameters">The command's parameter collection.</param>
    /// <param name="binder">The column-array binder receiving each slice.</param>
    /// <returns>A lease that returns all rented arrays when disposed.</returns>
    static virtual ColumnSliceLease BindUpdateSlicesFor(
        byte typeTag,
        ReadOnlySpan<TEntity> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    ) =>
        throw new NotSupportedException(
            $"'{typeof(TEntity).FullName}' does not support per-type-tag pooled column-slice binding for updates."
        );

    /// <summary>Checks that the mapping agrees with the entity type; throws when it does not.</summary>
    static abstract void Verify();
}
