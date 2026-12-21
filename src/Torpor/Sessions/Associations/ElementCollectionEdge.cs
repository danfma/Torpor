using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Collections;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Describes an element collection edge of an entity without reflection or element boxing
/// (ADR-0036): table metadata, owner key columns, optional tenant discriminator override, element
/// column definitions, field accessor, row reader, and parameter binder.
/// </summary>
public abstract class ElementCollectionEdge
{
    private readonly ElementTable _table;

    private protected ElementCollectionEdge(
        Type ownerType,
        Type elementType,
        TableName table,
        KeyColumns foreignKey,
        IReadOnlyList<ColumnDefinition> elementColumns,
        string collection,
        BatchSize batchSize,
        bool optimisticLock,
        string? tenantColumn
    )
    {
        ArgumentNullException.ThrowIfNull(ownerType);
        ArgumentNullException.ThrowIfNull(elementType);
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);

        if (!batchSize.IsValid)
        {
            throw new ArgumentException(
                "An element collection edge requires a batch size made by BatchSize.From or BatchSize.One.",
                nameof(batchSize)
            );
        }

        _table = new ElementTable(table, foreignKey, elementColumns, tenantColumn);

        OwnerType = ownerType;
        ElementType = elementType;
        Collection = collection;
        BatchSize = batchSize;
        OptimisticLock = optimisticLock;
    }

    /// <summary>Gets the owner entity CLR type.</summary>
    public Type OwnerType { get; }

    /// <summary>Gets the element CLR type.</summary>
    public Type ElementType { get; }

    /// <summary>Gets the child table name, with optional schema.</summary>
    public TableName Table => _table.Table;

    /// <summary>Gets the foreign key columns referencing the owner's key, in key leaf order.</summary>
    public KeyColumns ForeignKey => _table.ForeignKey;

    /// <summary>Gets the optional tenant column override under <c>TenantIsolation.Column</c>.</summary>
    public string? TenantColumn => _table.TenantColumn;

    /// <summary>Gets the element column definitions in table order.</summary>
    public IReadOnlyList<ColumnDefinition> ElementColumns => _table.ElementColumns;

    /// <summary>Gets the name of the mapped collection field, for messages.</summary>
    public string Collection { get; }

    /// <summary>Gets how many owners' lazy element bags one batched load joins.</summary>
    public BatchSize BatchSize { get; }

    /// <summary>Gets whether a change of this bag increments and checks the owner's version (ADR-0024).</summary>
    public bool OptimisticLock { get; }

    internal ElementTable ElementTable => _table;

    internal ElementTable ResolveTable(string? defaultTenantColumn) =>
        _table.TenantColumn is null && defaultTenantColumn is not null
            ? _table.WithTenantColumn(defaultTenantColumn)
            : _table;

    internal abstract object? ReadField(object owner);

    internal abstract void BindElementAt(object owner, int elementIndex, ParameterSink sink);

    internal IElementRowReader<TElement> AsRowReader<TElement>() =>
        this as IElementRowReader<TElement>
        ?? throw new InvalidOperationException(
            $"The element collection '{Collection}' of '{OwnerType.FullName}' holds '{ElementType}', not '{typeof(TElement)}'."
        );
}

internal interface IElementRowReader<out TElement>
{
    IReadOnlyList<ColumnDefinition> ElementColumns { get; }

    TElement ReadElement(DbDataReader reader, int[] ordinals);
}

/// <summary>Typed element collection edge closed over owner and element types.</summary>
/// <typeparam name="TOwner">The entity that owns the bag.</typeparam>
/// <typeparam name="TElement">The scalar, converted, enum, or component element type.</typeparam>
public sealed class ElementCollectionEdge<TOwner, TElement>
    : ElementCollectionEdge,
        IElementRowReader<TElement>
    where TOwner : class
{
    private readonly Func<TOwner, IList<TElement>> _readField;
    private readonly Func<DbDataReader, int[], TElement> _readElement;
    private readonly Action<TElement, ParameterSink> _bindElement;

    /// <summary>Initializes an element collection edge closed over its owner and element types.</summary>
    /// <param name="table">The child table name.</param>
    /// <param name="foreignKey">The foreign key columns referencing the owner's key.</param>
    /// <param name="elementColumns">The scalar or component element column definitions.</param>
    /// <param name="collection">The name of the collection field, for messages.</param>
    /// <param name="batchSize">The lazy-load batch size.</param>
    /// <param name="readField">Reads the collection field from an owner instance.</param>
    /// <param name="readElement">Reads one element from a reader using pre-resolved column ordinals.</param>
    /// <param name="bindElement">Binds one element's parameter values into a sink.</param>
    /// <param name="optimisticLock">Whether dirty changes bump the owner's version.</param>
    /// <param name="tenantColumn">Optional tenant column override under <c>TenantIsolation.Column</c>.</param>
    public ElementCollectionEdge(
        TableName table,
        KeyColumns foreignKey,
        IReadOnlyList<ColumnDefinition> elementColumns,
        string collection,
        BatchSize batchSize,
        Func<TOwner, IList<TElement>> readField,
        Func<DbDataReader, int[], TElement> readElement,
        Action<TElement, ParameterSink> bindElement,
        bool optimisticLock = true,
        string? tenantColumn = null
    )
        : base(
            typeof(TOwner),
            typeof(TElement),
            table,
            foreignKey,
            elementColumns,
            collection,
            batchSize,
            optimisticLock,
            tenantColumn
        )
    {
        ArgumentNullException.ThrowIfNull(readField);
        ArgumentNullException.ThrowIfNull(readElement);
        ArgumentNullException.ThrowIfNull(bindElement);

        _readField = readField;
        _readElement = readElement;
        _bindElement = bindElement;
    }

    internal override object? ReadField(object owner) => _readField((TOwner)owner);

    internal TElement ReadElement(DbDataReader reader, int[] ordinals) =>
        _readElement(reader, ordinals);

    TElement IElementRowReader<TElement>.ReadElement(DbDataReader reader, int[] ordinals) =>
        _readElement(reader, ordinals);

    internal override void BindElementAt(object owner, int elementIndex, ParameterSink sink)
    {
        var field = _readField((TOwner)owner)
            ?? throw new InvalidOperationException(
                $"The element collection '{Collection}' of '{typeof(TOwner).FullName}' is null."
            );

        var value = field is PersistentElementBag<TElement> bag
            ? bag.ItemAt(elementIndex)
            : field[elementIndex];

        _bindElement(value, sink);
    }
}
