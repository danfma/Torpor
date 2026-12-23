using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Layout;

namespace Torpor.Sql.Schema;

/// <summary>
/// A table the mappings use, with every column they read or write (ADR-0029) and the keys and
/// indexes they imply (ADR-0040, Decision 4), which validation does not compare. Two entities that
/// map one table share one expected table: the first one names it in messages, and a column, a
/// foreign key and an index are expected once.
/// </summary>
internal sealed class ExpectedTable(TableName table, string entity)
{
    private readonly List<ExpectedColumn> _columns = [];
    private readonly List<ExpectedForeignKey> _foreignKeys = [];
    private readonly List<ExpectedIndex> _indexes = [];
    private readonly List<DeclaredColumn> _declarations = [];
    private readonly List<DeclaredKey> _keys = [];
    private readonly List<UnreferenceableOwner> _unreferenceable = [];
    private readonly HashSet<string> _discriminators = new(StringComparer.Ordinal);

    /// <summary>Gets the table as the mapping names it.</summary>
    public TableName Table { get; } = table;

    /// <summary>Gets the entity that names the table in messages.</summary>
    public string Entity { get; } = entity;

    /// <summary>Gets the expected columns, in the order they were added.</summary>
    public IReadOnlyList<ExpectedColumn> Columns => _columns;

    /// <summary>Gets every declaration of every column, those validation ignores included.</summary>
    public IReadOnlyList<DeclaredColumn> Declarations => _declarations;

    /// <summary>Gets the primary key each entity of the table declares.</summary>
    public IReadOnlyList<DeclaredKey> DeclaredKeys => _keys;

    /// <summary>Gets the key-owning collections whose foreign key this table cannot hold.</summary>
    public IReadOnlyList<UnreferenceableOwner> UnreferenceableOwners => _unreferenceable;

    /// <summary>Gets the discriminator columns of the class hierarchies the table stores.</summary>
    public IReadOnlyCollection<string> Discriminators => _discriminators;

    /// <summary>Gets the primary key; <see langword="null"/> for an element table, which has none.</summary>
    public ExpectedPrimaryKey? PrimaryKey { get; private set; }

    /// <summary>Gets the foreign keys, in the order they were added.</summary>
    public IReadOnlyList<ExpectedForeignKey> ForeignKeys => _foreignKeys;

    /// <summary>
    /// Gets the indexes, in the order they were added, without those whose columns the primary key
    /// starts with.
    /// </summary>
    public IReadOnlyList<ExpectedIndex> Indexes =>
        _indexes.FindAll(index => !PrimaryKeyStartsWith(index.Columns));

    /// <summary>
    /// Records the primary key as <paramref name="entity"/> declares it. Of the entities of a shared
    /// table, the first by ordinal name wins, so the key does not depend on the order entity types
    /// were first used in.
    /// </summary>
    /// <param name="entity">The entity that declares the key.</param>
    /// <param name="columns">The columns, in key order.</param>
    public void ClaimPrimaryKey(string entity, KeyColumns columns)
    {
        _keys.Add(new DeclaredKey(entity, columns));

        var winner = _keys.MinBy(key => key.Entity, StringComparer.Ordinal)!;

        PrimaryKey = new ExpectedPrimaryKey(
            DerivedIdentifier.For(Table.Name, "_pkey"),
            winner.Columns
        );
    }

    /// <summary>Records that the table stores a hierarchy told apart by a column.</summary>
    /// <param name="column">The discriminator column.</param>
    public void StoreDiscriminator(string column) => _discriminators.Add(column);

    /// <summary>Records that a foreign key to a tenant-owned owner cannot be written here.</summary>
    /// <param name="conflict">The collection, its owner and its child.</param>
    public void AddUnreferenceableOwner(UnreferenceableOwner conflict) =>
        _unreferenceable.Add(conflict);

    /// <summary>Adds a foreign key, unless an identical one is expected already.</summary>
    /// <param name="columns">The referencing columns.</param>
    /// <param name="target">The referenced table.</param>
    /// <param name="targetColumns">The referenced columns.</param>
    public void AddForeignKey(KeyColumns columns, TableName target, KeyColumns targetColumns)
    {
        var foreignKey = new ExpectedForeignKey(
            NameOf(columns, "_fkey"),
            columns,
            target,
            targetColumns
        );

        if (!_foreignKeys.Contains(foreignKey))
        {
            _foreignKeys.Add(foreignKey);
        }
    }

    /// <summary>Adds an index, unless an identical one is expected already.</summary>
    /// <param name="columns">The indexed columns.</param>
    public void AddIndex(KeyColumns columns)
    {
        var index = new ExpectedIndex(NameOf(columns, "_idx"), columns);

        if (!_indexes.Contains(index))
        {
            _indexes.Add(index);
        }
    }

    /// <summary>
    /// Records a declaration of a column and expects the column, unless a column of that name is
    /// expected already: the first declaration is the one validation compares. A later one adds only
    /// that some rows do not write the column (<see cref="ExpectedColumn.OnlyWriter"/>).
    /// </summary>
    /// <param name="entity">The entity, or the collection, that declares it.</param>
    /// <param name="column">The column.</param>
    /// <param name="origin">Why it declares it.</param>
    public void Add(string entity, ExpectedColumn column, ColumnOrigin origin)
    {
        _declarations.Add(new DeclaredColumn(entity, column, origin));

        var position = PositionOf(column.Name);

        if (position < 0)
        {
            _columns.Add(column);
        }
        else if (column.OnlyWriter is { } writer && ComesBefore(writer, _columns[position]))
        {
            _columns[position] = _columns[position] with { OnlyWriter = writer };
        }
    }

    /// <summary>Whether a column of that exact name is expected.</summary>
    /// <param name="name">The column name.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool Contains(string name) => PositionOf(name) >= 0;

    private int PositionOf(string name) =>
        _columns.FindIndex(column => string.Equals(column.Name, name, StringComparison.Ordinal));

    private bool PrimaryKeyStartsWith(KeyColumns columns) =>
        PrimaryKey is { } key
        && key.Columns.Names.StartsWith(columns.Names, StringComparer.Ordinal);

    private string NameOf(KeyColumns columns, string suffix)
    {
        var parts = (string[])[Table.Name, .. columns.Names];

        return DerivedIdentifier.For(string.Join('_', parts), suffix);
    }

    // Of several partial writers the first by ordinal text is named, whatever order they came in.
    private static bool ComesBefore(string writer, ExpectedColumn kept) =>
        kept.OnlyWriter is null || string.CompareOrdinal(writer, kept.OnlyWriter) < 0;
}
