using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Joins;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions;

/// <summary>
/// The SQL of one entity for one session factory. <c>SELECT</c> by key, <c>INSERT</c> and <c>DELETE</c> are rendered
/// when the factory is built; an <c>UPDATE</c> is rendered on first use of each set of changed
/// columns and cached; a locked statement (ADR-0020) is rendered on first use of each lock node and
/// kept. Each statement is built as syntax from the entity shape and rendered by the provider's
/// dialect. Thread-safe, because every session of the factory shares it.
/// </summary>
/// <remarks>
/// The <c>UPDATE</c> cache is bounded by <see cref="MaxCachedUpdates"/>. Once it is full, a set of
/// changes not in the cache is rendered on every use and not cached, so an <c>UPDATE</c> always sets
/// only the changed columns. The bound is approximate under concurrent first use: two threads may
/// both cache before either is counted.
/// </remarks>
internal sealed class EntityStatements
{
    /// <summary>The number of distinct <c>UPDATE</c> statements cached per entity.</summary>
    public const int MaxCachedUpdates = 64;

    private readonly EntityStatementSyntax _syntax;
    private readonly SqlRenderer _renderer;
    private readonly IReadOnlyList<ColumnDefinition> _columnDefinitions;
    private readonly DatabaseTypeName?[]? _keyValueTypes;
    private readonly ConcurrentDictionary<ColumnSet, string> _updates = new();
    private readonly ConcurrentDictionary<ColumnSet, string> _updatesAfterVersionWrite = new();
    private readonly ConditionalWeakTable<DbDataSource, FallbackState> _disabledColumnArraySources =
        new();
    private readonly TypeTagStatements[]? _typeTagSlots;

    private int _cachedUpdates;
    private string? _selectByKeys;
    private string? _fullUpdate;
    private string? _columnArrayFullUpdate;
    private ConcurrentDictionary<SqlRowLock, string>? _lockedSelects;
    private ConcurrentDictionary<SqlRowLock, string>? _lockVerifications;

    public EntityStatements(
        EntityShape shape,
        ISqlDialect dialect,
        PlaceholderStyle placeholders,
        ReadOnlySpan<ChildSelection> collections = default,
        OwnerKeyEdge? ownerKey = null,
        IReadOnlyList<ColumnDefinition>? columnDefinitions = null,
        ReadOnlySpan<ElementTable> elementTables = default,
        int concreteTypeCount = 1,
        Func<byte, ColumnSet>? updatableColumnsFor = null,
        Func<byte, ColumnSet>? insertColumnsFor = null
    )
    {
        OwnerKey = ownerKey;
        UpdatableColumns = UpdatableColumnsOf(shape);
        _columnDefinitions = columnDefinitions ?? [];
        SupportsColumnArrayUpdate =
            dialect is IColumnArrayUpdateDialect && _columnDefinitions.Count == shape.ColumnCount;

        _keyValueTypes = EntityStatementSyntax.KeyValueTypes(shape, _columnDefinitions);

        _syntax = new EntityStatementSyntax(shape);
        _renderer = new SqlRenderer(dialect, placeholders);
        SelectById = _renderer.Render(_syntax.SelectById());
        Insert = _renderer.Render(_syntax.Insert());
        Delete = _renderer.Render(_syntax.Delete());
        JoinReadKeys = ReadKeysOf(collections);
        JoinFilters = FiltersOf(collections);
        Joins = RenderJoins(collections);
        CollectionSelects = RenderCollections(collections, array: false);
        CollectionArraySelects = RenderCollections(collections, array: true);
        ElementTables = elementTables.IsEmpty ? [] : elementTables.ToArray();
        ElementSelects = RenderElementSelects(ElementTables, array: false);
        ElementArraySelects = RenderElementSelects(ElementTables, array: true);
        ElementDeletes = RenderElementDeletes(ElementTables);
        ElementInserts = RenderElementInserts(ElementTables);
        JoinTables = JoinTablesOf(collections);

        if (shape.DiscriminatorOrdinal >= 0)
        {
            _typeTagSlots = BuildTypeTagSlots(
                shape,
                concreteTypeCount,
                updatableColumnsFor,
                insertColumnsFor
            );
        }
    }

    /// <summary>
    /// Gets the key-owning collection the entity is the child of (ADR-0019), whose key its
    /// <c>INSERT</c> carries; <see langword="null"/> for any other entity.
    /// </summary>
    public OwnerKeyEdge? OwnerKey { get; }

    /// <summary>
    /// Gets, for each many-to-many collection, the columns of its array select that hold the
    /// owner's key, in declaration order.
    /// </summary>
    public KeyColumns[] JoinReadKeys { get; }

    /// <summary>
    /// Gets, for each many-to-many collection, the discriminator values its select binds when the
    /// target is a subtype of a hierarchy (ADR-0034).
    /// </summary>
    public DiscriminatorFilter?[] JoinFilters { get; }

    /// <summary>Gets the writes of each many-to-many collection's join table, in declaration order.</summary>
    public JoinStatements[] Joins { get; }

    /// <summary>Gets the statement that loads one row by its key.</summary>
    public string SelectById { get; }

    /// <summary>
    /// Gets whether <see cref="SelectByKeys"/> and <see cref="CollectionArraySelects"/> bind any
    /// composite key leaf with a database type (such as a native enum), so the key collector
    /// accepts its text label and the dialect casts the unnested column.
    /// </summary>
    public bool HasDatabaseTypedKeys => _keyValueTypes is not null;

    /// <summary>
    /// Gets the statement that loads the rows of several keys with one array parameter per key
    /// column, followed by the tenant (if any) (ADR-0022, Decision 4; ADR-0026, Decision 5).
    /// </summary>
    public string SelectByKeys =>
        _selectByKeys ??= _renderer.Render(_syntax.SelectByKeys(_columnDefinitions));

    /// <summary>Gets the statement that inserts one row with every column.</summary>
    public string Insert { get; }

    /// <summary>Gets the statement that deletes one row by its key.</summary>
    public string Delete { get; }

    /// <summary>
    /// Gets the select of each collection edge of the entity, in declaration order: the child's
    /// columns by the child's foreign key column, bound by the owner's key (ADR-0009, Decision 3).
    /// </summary>
    public string[] CollectionSelects { get; }

    /// <summary>
    /// Gets the select of each collection edge by an array of owner keys (ADR-0017, Decision 3), in
    /// declaration order: the array is the first parameter, the tenant (if any) the second.
    /// </summary>
    public string[] CollectionArraySelects { get; }

    /// <summary>Gets the resolved element collection tables of the entity, in declaration order.</summary>
    internal ElementTable[] ElementTables { get; }

    /// <summary>
    /// Gets the join table of each many-to-many collection, inverse sides included, in declaration
    /// order. Position <c>i</c> is the table of <c>Associations.ManyToMany[i]</c>: readers match the
    /// two by position.
    /// </summary>
    internal JoinTable[] JoinTables { get; }

    /// <summary>Gets the single-owner element collection selects, in declaration order.</summary>
    public string[] ElementSelects { get; }

    /// <summary>Gets the array-keyed element collection selects, in declaration order.</summary>
    public string[] ElementArraySelects { get; }

    /// <summary>Gets the set-based element collection delete statements, in declaration order.</summary>
    public string[] ElementDeletes { get; }

    /// <summary>Gets the element collection insert statements, in declaration order.</summary>
    public string[] ElementInserts { get; }

    /// <summary>Gets the <c>UPDATE</c> that sets exactly the changed columns, cached while the cache has room.</summary>
    /// <param name="changes">The changed columns; never empty for an unversioned shape and never a key column.</param>
    /// <returns>The SQL text; its parameters are the changed columns in ascending order, then the key.</returns>
    public string Update(ColumnSet changes) => Update(changes, VersionWrite.Checked);

    /// <summary>
    /// Gets the columns an update with no snapshot sets: every column of the shape but its key, its
    /// version and its tenant, which <see cref="EntityStatementSyntax.Update(ColumnSet, VersionWrite)"/>
    /// refuses. Empty for a shape made of those alone.
    /// </summary>
    public ColumnSet UpdatableColumns { get; }

    /// <summary>
    /// Gets the <c>UPDATE</c> that sets <see cref="UpdatableColumns"/> and checks the version (ADR-0033,
    /// Decision 2): the update of a write that has no snapshot to tell which columns changed. Rendered
    /// on first use and kept outside the <see cref="MaxCachedUpdates"/> sets, so it takes no slot of
    /// that cache and is never rendered again once that cache is full.
    /// </summary>
    /// <returns>The SQL text; its parameters are those of <see cref="EntityStatementSyntax.Update(ColumnSet, VersionWrite)"/> for <see cref="UpdatableColumns"/>.</returns>
    /// <exception cref="ArgumentException">
    /// The shape has no updatable column and no version, so there is nothing to set.
    /// </exception>
    /// <exception cref="InvalidOperationException">Called on a TPH entity; use <see cref="FullUpdateFor"/>.</exception>
    public string FullUpdate =>
        _typeTagSlots is null
            ? _fullUpdate ??= _renderer.Render(
                _syntax.Update(UpdatableColumns, VersionWrite.Checked)
            )
            : throw RequiresTypeTag(nameof(FullUpdate));

    /// <summary>
    /// Gets whether the dialect implements <see cref="IColumnArrayUpdateDialect"/> and the entity
    /// carries full column definitions so database-type casts are never dropped silently.
    /// </summary>
    public bool SupportsColumnArrayUpdate { get; }

    /// <summary>Gets the pre-rendered <c>INSERT</c> for <paramref name="typeTag"/> (ADR-0034, §3.3).</summary>
    public string InsertFor(byte typeTag)
    {
        if (_typeTagSlots is null)
        {
            ValidateFlatTypeTag(typeTag);

            return Insert;
        }

        return SlotAt(typeTag).Insert;
    }

    /// <summary>
    /// Gets <see cref="InsertFor(byte)"/> without the owner key columns, for a sibling of a
    /// key-owning collection's member.
    /// </summary>
    /// <exception cref="InvalidOperationException">No key-owning collection holds rows of this table's hierarchy.</exception>
    public string UnownedInsertFor(byte typeTag) =>
        _typeTagSlots is not null && SlotAt(typeTag).UnownedInsert is { } statement
            ? statement
            : throw new InvalidOperationException(
                $"Invariant: type tag {typeTag} has no insert without owner key columns, because no key-owning collection holds rows of a hierarchy here."
            );

    /// <summary>Gets the updatable columns for <paramref name="typeTag"/> (ADR-0034, §3.3).</summary>
    public ColumnSet UpdatableColumnsFor(byte typeTag)
    {
        if (_typeTagSlots is null)
        {
            ValidateFlatTypeTag(typeTag);

            return UpdatableColumns;
        }

        return SlotAt(typeTag).UpdatableColumns;
    }

    /// <summary>
    /// Gets the full <c>UPDATE</c> for <paramref name="typeTag"/>, rendered on first use and kept
    /// outside <see cref="MaxCachedUpdates"/> (ADR-0034, §3.3).
    /// </summary>
    public string FullUpdateFor(byte typeTag)
    {
        if (_typeTagSlots is null)
        {
            ValidateFlatTypeTag(typeTag);

            return FullUpdate;
        }

        var slot = SlotAt(typeTag);

        if (Volatile.Read(ref slot.FullUpdate) is { } cached)
        {
            return cached;
        }

        var rendered = _renderer.Render(
            _syntax.Update(slot.UpdatableColumns, VersionWrite.Checked)
        );

        return Interlocked.CompareExchange(ref slot.FullUpdate, rendered, null) ?? rendered;
    }

    /// <summary>
    /// Gets the column-array full <c>UPDATE</c> for <paramref name="typeTag"/>, rendered on first
    /// use and kept outside <see cref="MaxCachedUpdates"/> (ADR-0034, §3.3).
    /// </summary>
    public string ColumnArrayFullUpdateFor(byte typeTag)
    {
        if (_typeTagSlots is null)
        {
            ValidateFlatTypeTag(typeTag);

            return ColumnArrayFullUpdate;
        }

        var slot = SlotAt(typeTag);

        if (Volatile.Read(ref slot.ColumnArrayFullUpdate) is { } cached)
        {
            return cached;
        }

        var rendered = _renderer.Render(
            _syntax.ColumnArrayUpdate(slot.UpdatableColumns, _columnDefinitions)
        );

        return Interlocked.CompareExchange(ref slot.ColumnArrayFullUpdate, rendered, null)
            ?? rendered;
    }

    /// <summary>
    /// Gets whether the column-array update path was disabled for this entity on
    /// <paramref name="dataSource"/> after the driver rejected array binding locally (for example,
    /// <c>NpgsqlSlimDataSourceBuilder</c> without <c>EnableArrays()</c>).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Called on a TPH entity; use <see cref="IsColumnArrayUpdateDisabledFor(DbDataSource, byte)"/>.
    /// </exception>
    public bool IsColumnArrayUpdateDisabledFor(DbDataSource dataSource)
    {
        if (_typeTagSlots is not null)
        {
            throw RequiresTypeTag(nameof(IsColumnArrayUpdateDisabledFor));
        }

        return _disabledColumnArraySources.TryGetValue(dataSource, out var state) && state.Disabled;
    }

    /// <summary>
    /// Gets whether the column-array update path was disabled for <paramref name="typeTag"/> on
    /// <paramref name="dataSource"/> (ADR-0034, §3.4).
    /// </summary>
    public bool IsColumnArrayUpdateDisabledFor(DbDataSource dataSource, byte typeTag)
    {
        if (_typeTagSlots is null)
        {
            ValidateFlatTypeTag(typeTag);

            return _disabledColumnArraySources.TryGetValue(dataSource, out var flatState)
                && flatState.Disabled;
        }

        ValidateTypeTag(typeTag);

        return _disabledColumnArraySources.TryGetValue(dataSource, out var state)
            && state.IsDisabled(typeTag);
    }

    /// <summary>
    /// Gets the single-statement multi-row <c>UPDATE</c> over parallel column arrays, rendered on
    /// first use and cached outside <see cref="MaxCachedUpdates"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Called on a TPH entity; use <see cref="ColumnArrayFullUpdateFor"/>.</exception>
    public string ColumnArrayFullUpdate =>
        _typeTagSlots is null
            ? _columnArrayFullUpdate ??= _renderer.Render(
                _syntax.ColumnArrayUpdate(UpdatableColumns, _columnDefinitions)
            )
            : throw RequiresTypeTag(nameof(ColumnArrayFullUpdate));

    /// <summary>
    /// Disables the column-array update path for this entity on <paramref name="dataSource"/> so
    /// subsequent calls on that data source go straight to the fallback execution without affecting
    /// other routes or data sources sharing this dialect.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Called on a TPH entity; use <see cref="DisableColumnArrayUpdateFor(DbDataSource, byte)"/>.
    /// </exception>
    public void DisableColumnArrayUpdateFor(DbDataSource dataSource)
    {
        if (_typeTagSlots is not null)
        {
            throw RequiresTypeTag(nameof(DisableColumnArrayUpdateFor));
        }

        _disabledColumnArraySources.GetOrCreateValue(dataSource).Disable();
    }

    /// <summary>
    /// Disables the column-array update path for <paramref name="typeTag"/> on
    /// <paramref name="dataSource"/> without affecting sibling subtypes (ADR-0034, §3.4).
    /// </summary>
    public void DisableColumnArrayUpdateFor(DbDataSource dataSource, byte typeTag)
    {
        if (_typeTagSlots is null)
        {
            ValidateFlatTypeTag(typeTag);
            _disabledColumnArraySources.GetOrCreateValue(dataSource).Disable();

            return;
        }

        ValidateTypeTag(typeTag);

        _disabledColumnArraySources
            .GetOrCreateValue(dataSource)
            .Disable(typeTag, _typeTagSlots.Length);
    }

    /// <summary>
    /// Gets the <c>UPDATE</c> that sets exactly the changed columns and writes the version as
    /// <paramref name="version"/> says (ADR-0024), cached per set and mode while the cache has room.
    /// </summary>
    /// <param name="changes">The changed columns; empty only for a versioned shape and <see cref="VersionWrite.Checked"/>.</param>
    /// <param name="version">Whether the update still writes and checks the version.</param>
    /// <returns>The SQL text; its parameters are those of <see cref="EntityStatementSyntax.Update(ColumnSet, VersionWrite)"/>.</returns>
    public string Update(ColumnSet changes, VersionWrite version)
    {
        var updates = version == VersionWrite.Checked ? _updates : _updatesAfterVersionWrite;

        if (updates.TryGetValue(changes, out var cached))
        {
            return cached;
        }

        if (Volatile.Read(ref _cachedUpdates) >= MaxCachedUpdates)
        {
            return Render(changes, version);
        }

        return updates.GetOrAdd(
            changes,
            static (mask, state) => state.Statements.Cache(mask, state.Version),
            (Statements: this, Version: version)
        );
    }

    /// <summary>Gets the statement that loads one row by its key and locks it (ADR-0020), rendered on first use of each lock.</summary>
    /// <param name="rowLock">The lock node.</param>
    /// <returns>The SQL text; its parameters are those of <see cref="SelectById"/>.</returns>
    public string SelectByIdLocked(SqlRowLock rowLock) =>
        TextsOf(ref _lockedSelects)
            .GetOrAdd(
                rowLock,
                static (node, statements) =>
                    statements._renderer.Render(statements._syntax.SelectByIdLocked(node)),
                this
            );

    /// <summary>
    /// Gets the statement that locks the row of a tracked entity and verifies its version (ADR-0020,
    /// Decision 3), rendered on first use of each lock.
    /// </summary>
    /// <param name="rowLock">The lock node.</param>
    /// <returns>The SQL text; its parameters are those of <see cref="Delete"/>.</returns>
    public string VerifyLockedRow(SqlRowLock rowLock) =>
        TextsOf(ref _lockVerifications)
            .GetOrAdd(
                rowLock,
                static (node, statements) =>
                    statements._renderer.Render(statements._syntax.VerifyLockedRow(node)),
                this
            );

    private static DiscriminatorFilter?[] FiltersOf(ReadOnlySpan<ChildSelection> collections)
    {
        var filters = new List<DiscriminatorFilter?>();

        foreach (var selection in collections)
        {
            if (selection.Join is not null)
            {
                filters.Add(selection.Filter);
            }
        }

        return [.. filters];
    }

    // The many-to-many selections follow the one-to-many ones; a batch or a fetch reads each
    // row's owner back from the join table's aliased columns.
    private static KeyColumns[] ReadKeysOf(ReadOnlySpan<ChildSelection> collections)
    {
        var keys = new List<KeyColumns>();

        foreach (var selection in collections)
        {
            if (selection.Join is { } join)
            {
                keys.Add(KeyColumns.Of([.. join.GroupColumns]));
            }
        }

        return [.. keys];
    }

    private JoinStatements[] RenderJoins(ReadOnlySpan<ChildSelection> collections)
    {
        var joins = new List<JoinStatements>();

        foreach (var selection in collections)
        {
            if (selection.Join is not { } join)
            {
                continue;
            }

            joins.Add(
                new JoinStatements(
                    _renderer.Render(join.Insert()),
                    _renderer.Render(join.DeletePair()),
                    _renderer.Render(join.DeleteByOwner()),
                    join.HasSharedColumns ? join.SharedOwnerIndices.ToArray() : null,
                    join.ArrayShape() is { } shape ? _renderer.RenderJoinArrays(shape) : null
                )
            );
        }

        return [.. joins];
    }

    private string[] RenderCollections(ReadOnlySpan<ChildSelection> collections, bool array)
    {
        var selects = new string[collections.Length];

        for (var index = 0; index < selects.Length; index++)
        {
            if (collections[index].Join is { } join)
            {
                selects[index] = _renderer.Render(
                    array ? join.SelectByOwnersIn() : join.SelectByOwner()
                );

                continue;
            }

            var child = new EntityStatementSyntax(collections[index].Shape);

            var key = collections[index].ForeignKey;

            if (array && _keyValueTypes is not null && key.Count != _keyValueTypes.Length)
            {
                throw new ArgumentException(
                    $"Collection foreign key has {key.Count} column(s), but the owner key has {_keyValueTypes.Length}.",
                    nameof(collections)
                );
            }

            var filter = collections[index].Filter;

            selects[index] = _renderer.Render(
                array
                    ? child.SelectByColumnsIn(key, _keyValueTypes, filter)
                    : child.SelectByColumns(key, filter)
            );
        }

        return selects;
    }

    private string[] RenderElementSelects(ElementTable[] tables, bool array)
    {
        if (tables.Length == 0)
        {
            return [];
        }

        var selects = new string[tables.Length];

        for (var index = 0; index < tables.Length; index++)
        {
            var table = tables[index];

            if (
                array
                && _keyValueTypes is not null
                && table.ForeignKey.Count != _keyValueTypes.Length
            )
            {
                throw new ArgumentException(
                    $"Element collection foreign key has {table.ForeignKey.Count} column(s), but the owner key has {_keyValueTypes.Length}.",
                    nameof(tables)
                );
            }

            selects[index] = _renderer.Render(
                array ? table.SelectByOwnersIn(_keyValueTypes) : table.SelectByOwner()
            );
        }

        return selects;
    }

    private string[] RenderElementDeletes(ElementTable[] tables)
    {
        if (tables.Length == 0)
        {
            return [];
        }

        var deletes = new string[tables.Length];

        for (var index = 0; index < tables.Length; index++)
        {
            deletes[index] = _renderer.Render(tables[index].DeleteByOwner());
        }

        return deletes;
    }

    private string[] RenderElementInserts(ElementTable[] tables)
    {
        if (tables.Length == 0)
        {
            return [];
        }

        var inserts = new string[tables.Length];

        for (var index = 0; index < tables.Length; index++)
        {
            inserts[index] = _renderer.Render(tables[index].Insert());
        }

        return inserts;
    }

    private static ColumnSet UpdatableColumnsOf(EntityShape shape)
    {
        var columns = default(ColumnSet);

        for (var ordinal = 0; ordinal < shape.ColumnCount; ordinal++)
        {
            if (
                ordinal != shape.VersionOrdinal
                && ordinal != shape.TenantOrdinal
                && ordinal != shape.DiscriminatorOrdinal
                && !shape.KeyOrdinals.Contains(ordinal)
            )
            {
                columns = columns.With(ordinal);
            }
        }

        return columns;
    }

    private TypeTagStatements[] BuildTypeTagSlots(
        EntityShape shape,
        int concreteTypeCount,
        Func<byte, ColumnSet>? updatableColumnsFor,
        Func<byte, ColumnSet>? insertColumnsFor
    )
    {
        if (concreteTypeCount is < 1 or > byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(concreteTypeCount),
                concreteTypeCount,
                "A TPH hierarchy must have between 1 and 255 concrete mapped types."
            );
        }

        ArgumentNullException.ThrowIfNull(updatableColumnsFor);
        ArgumentNullException.ThrowIfNull(insertColumnsFor);

        var hasSubtypeColumns = shape.DiscriminatorOrdinal < shape.ColumnCount - 1;
        var anySubtypeInsertColumn = false;
        var slots = new TypeTagStatements[concreteTypeCount];

        for (var tag = 0; tag < concreteTypeCount; tag++)
        {
            var updatable = updatableColumnsFor((byte)tag);
            var insertable = insertColumnsFor((byte)tag);

            foreach (var ordinal in updatable)
            {
                _syntax.ValidateUpdatableOrdinal(ordinal, nameof(updatableColumnsFor));

                if (ordinal > shape.DiscriminatorOrdinal && !insertable.Contains(ordinal))
                {
                    throw new ArgumentException(
                        $"Type tag {tag} of table '{shape.Table}' marks subtype column ordinal {ordinal} updatable, but InsertColumnsFor({tag}) omits it.",
                        nameof(insertColumnsFor)
                    );
                }
            }

            foreach (var ordinal in insertable)
            {
                if (ordinal >= shape.ColumnCount)
                {
                    throw new ArgumentException(
                        $"Insert column ordinal {ordinal} is out of range for table '{shape.Table}' ({shape.ColumnCount} columns).",
                        nameof(insertColumnsFor)
                    );
                }

                if (ordinal > shape.DiscriminatorOrdinal)
                {
                    anySubtypeInsertColumn = true;
                }
            }

            slots[tag] = new TypeTagStatements(
                updatable,
                _renderer.Render(_syntax.InsertFor(insertable)),
                OwnerKey is null
                    ? null
                    : _renderer.Render(_syntax.InsertFor(insertable, withOwnerKey: false))
            );
        }

        if (hasSubtypeColumns && !anySubtypeInsertColumn)
        {
            throw new ArgumentException(
                $"TPH table '{shape.Table}' declares subtype columns, but InsertColumnsFor returned no subtype column for any concrete type tag.",
                nameof(insertColumnsFor)
            );
        }

        return slots;
    }

    private TypeTagStatements SlotAt(byte typeTag)
    {
        ValidateTypeTag(typeTag);

        return _typeTagSlots![typeTag];
    }

    private void ValidateTypeTag(byte typeTag)
    {
        if (typeTag >= _typeTagSlots!.Length)
        {
            throw new ArgumentOutOfRangeException(
                nameof(typeTag),
                typeTag,
                $"Type tag {typeTag} is out of range for {_typeTagSlots.Length} concrete type(s)."
            );
        }
    }

    private string Cache(ColumnSet changes, VersionWrite version)
    {
        Interlocked.Increment(ref _cachedUpdates);

        return Render(changes, version);
    }

    private string Render(ColumnSet changes, VersionWrite version) =>
        _renderer.Render(_syntax.Update(changes, version));

    /// <summary>
    /// The texts of one locked statement, one per lock node and keyed by the node's reference (a
    /// lock node is one instance). The table is created on first use, so an entity that is never
    /// locked holds none; two threads may both create one, and one of them is kept.
    /// </summary>
    private static ConcurrentDictionary<SqlRowLock, string> TextsOf(
        ref ConcurrentDictionary<SqlRowLock, string>? texts
    ) =>
        Volatile.Read(ref texts)
        ?? Interlocked.CompareExchange(ref texts, new(ReferenceEqualityComparer.Instance), null)
        ?? texts;

    private static void ValidateFlatTypeTag(byte typeTag)
    {
        if (typeTag != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(typeTag),
                typeTag,
                "Flat entities only have type tag 0."
            );
        }
    }

    private static InvalidOperationException RequiresTypeTag(string methodName) =>
        new($"TPH entities have no {methodName} for the whole hierarchy: pass a type tag.");

    private sealed class TypeTagStatements(
        ColumnSet updatableColumns,
        string insert,
        string? unownedInsert
    )
    {
        public string? FullUpdate;
        public string? ColumnArrayFullUpdate;

        public ColumnSet UpdatableColumns { get; } = updatableColumns;

        public string Insert { get; } = insert;

        public string? UnownedInsert { get; } = unownedInsert;
    }

    private sealed class FallbackState
    {
        private int _disabled;
        private bool[]? _disabledByTypeTag;

        public bool Disabled => Volatile.Read(ref _disabled) != 0;

        public void Disable() => Volatile.Write(ref _disabled, 1);

        public bool IsDisabled(byte typeTag)
        {
            var flags = Volatile.Read(ref _disabledByTypeTag);

            return flags is not null && typeTag < flags.Length && Volatile.Read(ref flags[typeTag]);
        }

        public void Disable(byte typeTag, int count)
        {
            var flags = Volatile.Read(ref _disabledByTypeTag);

            if (flags is null)
            {
                var created = new bool[count];

                flags = Interlocked.CompareExchange(ref _disabledByTypeTag, created, null)
                    ?? created;
            }

            Volatile.Write(ref flags[typeTag], true);
        }
    }

    private static JoinTable[] JoinTablesOf(ReadOnlySpan<ChildSelection> collections)
    {
        var joinTables = new List<JoinTable>();

        foreach (var selection in collections)
        {
            if (selection.Join is { } join)
            {
                joinTables.Add(join);
            }
        }

        return [.. joinTables];
    }
}
