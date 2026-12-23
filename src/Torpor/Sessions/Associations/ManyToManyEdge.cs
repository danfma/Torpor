using System;
using Torpor.Mapping;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>
/// One side of a many-to-many association through a join table (ADR-0035). The owning side writes
/// the join table; the inverse side names the owning field and carries the same table with the two
/// key column lists swapped, so both sides read one table and only one writes it.
/// </summary>
/// <remarks>
/// Part of the binary contract with generated code, which breaks before 1.0 as
/// <see cref="MappingCatalog"/> documents. Immutable, so one instance serves every session. What a
/// single edge can tell is checked here; what needs the other mappings is checked when the session
/// factory compiles the catalog.
/// </remarks>
public sealed class ManyToManyEdge
{
    private ManyToManyEdge(
        Type target,
        string collection,
        CollectionFieldReader field,
        BatchSize batchSize,
        TableName joinTable,
        KeyColumns ownerKey,
        KeyColumns targetKey,
        string? tenantColumn,
        string? inverseField,
        Cascade cascade,
        bool optimisticLock
    )
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);
        ArgumentNullException.ThrowIfNull(field);
        TableName.ThrowIfDefault(joinTable, nameof(joinTable));
        ThrowIfIncomplete(ownerKey, nameof(ownerKey));
        ThrowIfIncomplete(targetKey, nameof(targetKey));

        if (tenantColumn is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tenantColumn);
        }

        if (!batchSize.IsValid)
        {
            throw new ArgumentException(
                "A many-to-many edge requires a batch size made by BatchSize.From or BatchSize.One.",
                nameof(batchSize)
            );
        }

        Target = target;
        Collection = collection;
        Field = field;
        BatchSize = batchSize;
        JoinTable = joinTable;
        OwnerKey = ownerKey;
        TargetKey = targetKey;
        TenantColumn = tenantColumn;
        InverseField = inverseField;
        Cascade = cascade;
        OptimisticLock = optimisticLock;
    }

    /// <summary>Gets the CLR type of the member entity.</summary>
    public Type Target { get; }

    /// <summary>Gets the name of the mapped collection field.</summary>
    public string Collection { get; }

    /// <summary>Gets the reader of the collection field of an owner.</summary>
    public CollectionFieldReader Field { get; }

    /// <summary>Gets how many owners' lazy collections one load joins.</summary>
    public BatchSize BatchSize { get; }

    /// <summary>Gets the join table.</summary>
    public TableName JoinTable { get; }

    /// <summary>Gets the join table columns that hold this side's owner key, in key leaf order.</summary>
    public KeyColumns OwnerKey { get; }

    /// <summary>Gets the join table columns that hold this side's target key, in key leaf order.</summary>
    public KeyColumns TargetKey { get; }

    /// <summary>Gets the tenant column of the join table, when the mapping names or implies one.</summary>
    public string? TenantColumn { get; }

    /// <summary>Gets the owning field on the target, for an inverse edge; <see langword="null"/> for the owning side.</summary>
    public string? InverseField { get; }

    /// <summary>Gets whether this side writes nothing, because the other one owns the join table.</summary>
    public bool IsInverse => InverseField is not null;

    /// <summary>Gets what the collection cascades at the flush: <see cref="Mapping.Cascade.None"/> or <see cref="Mapping.Cascade.Persist"/>.</summary>
    public Cascade Cascade { get; }

    /// <summary>Gets whether a membership change writes the owner's version (ADR-0024); <see langword="false"/> on the inverse side.</summary>
    public bool OptimisticLock { get; }

    /// <summary>Creates the owning side of a many-to-many association.</summary>
    /// <param name="target">The CLR type of the member entity.</param>
    /// <param name="collection">The name of the collection field, for messages.</param>
    /// <param name="field">Reads the collection field of an owner.</param>
    /// <param name="batchSize">How many owners' lazy collections one load joins.</param>
    /// <param name="joinTable">The join table.</param>
    /// <param name="ownerKey">The join table columns holding the owner's key, in key leaf order.</param>
    /// <param name="targetKey">The join table columns holding the target's key, in key leaf order.</param>
    /// <param name="tenantColumn">The join table's tenant column; the owner's tenant column name when omitted.</param>
    /// <param name="cascade"><see cref="Mapping.Cascade.None"/> or <see cref="Mapping.Cascade.Persist"/>.</param>
    /// <param name="optimisticLock">Whether a membership change writes the owner's version.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentException">An argument is incomplete, or the cascade is not supported.</exception>
    public static ManyToManyEdge Owning(
        Type target,
        string collection,
        CollectionFieldReader field,
        BatchSize batchSize,
        TableName joinTable,
        KeyColumns ownerKey,
        KeyColumns targetKey,
        string? tenantColumn = null,
        Cascade cascade = Cascade.None,
        bool optimisticLock = true
    ) =>
        cascade is Cascade.None or Cascade.Persist
            ? new(
                target,
                collection,
                field,
                batchSize,
                joinTable,
                ownerKey,
                targetKey,
                tenantColumn,
                inverseField: null,
                cascade,
                optimisticLock
            )
            : throw new ArgumentException(
                $"A many-to-many collection cascades Cascade.None or Cascade.Persist, not {cascade}: its targets are shared between owners.",
                nameof(cascade)
            );

    /// <summary>Creates the inverse side of a many-to-many association: it writes nothing and cascades nothing.</summary>
    /// <param name="target">The CLR type of the member entity, which owns the association.</param>
    /// <param name="collection">The name of the collection field, for messages.</param>
    /// <param name="field">Reads the collection field of an owner.</param>
    /// <param name="batchSize">How many owners' lazy collections one load joins.</param>
    /// <param name="inverseField">The owning collection field of the target.</param>
    /// <param name="joinTable">The join table of the owning side.</param>
    /// <param name="ownerKey">The join table columns holding this entity's key: the owning side's target key.</param>
    /// <param name="targetKey">The join table columns holding the target's key: the owning side's owner key.</param>
    /// <param name="tenantColumn">The tenant column of the owning side; that one when omitted.</param>
    /// <returns>The edge.</returns>
    /// <exception cref="ArgumentException">An argument is incomplete.</exception>
    public static ManyToManyEdge Inverse(
        Type target,
        string collection,
        CollectionFieldReader field,
        BatchSize batchSize,
        string inverseField,
        TableName joinTable,
        KeyColumns ownerKey,
        KeyColumns targetKey,
        string? tenantColumn = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inverseField);

        return new(
            target,
            collection,
            field,
            batchSize,
            joinTable,
            ownerKey,
            targetKey,
            tenantColumn,
            inverseField,
            Cascade.None,
            optimisticLock: false
        );
    }

    private static void ThrowIfIncomplete(KeyColumns key, string parameter)
    {
        ArgumentNullException.ThrowIfNull(key, parameter);

        if (!key.IsComplete())
        {
            throw new ArgumentException("A join key names non-empty columns.", parameter);
        }
    }
}
