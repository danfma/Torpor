using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Torpor.Sessions.Associations;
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
    private readonly ConcurrentDictionary<ColumnSet, string> _updates = new();
    private readonly ConcurrentDictionary<ColumnSet, string> _updatesAfterVersionWrite = new();

    private int _cachedUpdates;
    private string? _selectByKeys;
    private ConcurrentDictionary<SqlRowLock, string>? _lockedSelects;
    private ConcurrentDictionary<SqlRowLock, string>? _lockVerifications;

    public EntityStatements(
        EntityShape shape,
        ISqlDialect dialect,
        PlaceholderStyle placeholders,
        ReadOnlySpan<ChildSelection> collections = default,
        OwnerKeyEdge? ownerKey = null
    )
    {
        OwnerKey = ownerKey;
        _syntax = new EntityStatementSyntax(shape);
        _renderer = new SqlRenderer(dialect, placeholders);
        SelectById = _renderer.Render(_syntax.SelectById());
        Insert = _renderer.Render(_syntax.Insert());
        Delete = _renderer.Render(_syntax.Delete());
        CollectionSelects = RenderCollections(collections, array: false);
        CollectionArraySelects = RenderCollections(collections, array: true);
        CollectionOwnedKeys = OwnedKeysOf(collections);
    }

    /// <summary>
    /// Gets the key-owning collection the entity is the child of (ADR-0019), whose key its
    /// <c>INSERT</c> carries; <see langword="null"/> for any other entity.
    /// </summary>
    public OwnerKeyEdge? OwnerKey { get; }

    /// <summary>Gets the statement that loads one row by its key.</summary>
    public string SelectById { get; }

    /// <summary>
    /// Gets the statement that loads the rows of several keys with one array parameter, the tenant (if
    /// any) the second (ADR-0022, Decision 4): rendered on first use, because only a single-column key
    /// has one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The key has more than one column.</exception>
    public string SelectByKeys => _selectByKeys ??= _renderer.Render(_syntax.SelectByKeys());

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

    /// <summary>
    /// Gets, for each collection edge in declaration order, which leaves of the owner's key the edge
    /// writes in its children's <c>INSERT</c>, or <see langword="null"/> when it writes every leaf
    /// (ADR-0026, Decision 4: the child maps the others itself).
    /// </summary>
    public bool[]?[] CollectionOwnedKeys { get; }

    /// <summary>Gets the <c>UPDATE</c> that sets exactly the changed columns, cached while the cache has room.</summary>
    /// <param name="changes">The changed columns; never empty for an unversioned shape and never a key column.</param>
    /// <returns>The SQL text; its parameters are the changed columns in ascending order, then the key.</returns>
    public string Update(ColumnSet changes) => Update(changes, VersionWrite.Checked);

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

    private string[] RenderCollections(ReadOnlySpan<ChildSelection> collections, bool array)
    {
        var selects = new string[collections.Length];

        for (var index = 0; index < selects.Length; index++)
        {
            var child = new EntityStatementSyntax(collections[index].Shape);

            var key = collections[index].ForeignKey;

            selects[index] = _renderer.Render(
                array ? child.SelectByColumnsIn(key) : child.SelectByColumns(key)
            );
        }

        return selects;
    }

    private static bool[]?[] OwnedKeysOf(ReadOnlySpan<ChildSelection> collections)
    {
        var masks = new bool[collections.Length][];

        for (var index = 0; index < masks.Length; index++)
        {
            var key = collections[index].ForeignKey;

            if (
                collections[index].Shape.OwnerKeyColumns is not { } owned
                || owned.Length == key.Count
            )
            {
                continue;
            }

            masks[index] = new bool[key.Count];

            for (var leaf = 0; leaf < key.Count; leaf++)
            {
                masks[index][leaf] = Array.IndexOf(owned, key[leaf]) >= 0;
            }
        }

        return masks;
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
}
