using System;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Threading;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The column maps of one entity's query results, cached by command text (ADR-0006, Decision 8).
/// Holes are always parameters, so a call site produces the same text on every execution, and the
/// entries grow with call sites, not with values. Thread-safe, because every session of the
/// factory shares it through <see cref="CompiledEntity"/>.
/// </summary>
/// <remarks>
/// <para>
/// An entry keeps the full header it was resolved for. Each execution compares the reader's header
/// with it, ordinally, in one pass with no allocation; a different header (<c>SELECT *</c> after a
/// migration) is resolved again and replaces the entry, so a schema change is resolved once, not on
/// every execution. A header that fails to resolve throws and leaves the entry in place.
/// </para>
/// <para>
/// The cache is bounded by <see cref="MaxEntries"/>, like the <c>UPDATE</c> cache: once full, a text
/// not in it is resolved on every execution and not cached, while a cached text still replaces its
/// stale entry. The bound is approximate under concurrent first use: two threads may both add
/// before either is counted, so it may exceed <see cref="MaxEntries"/> by fewer than the number of
/// threads adding at once.
/// </para>
/// <para>
/// One text with two live headers (two schemas behind one connection string, or a migration
/// rolling out) is last-writer-wins: each execution validates the entry against its own reader, so
/// it never uses a map of the other header, but the entry flips between them and each flip resolves
/// again.
/// </para>
/// </remarks>
internal sealed class EntityColumnMapCache
{
    /// <summary>The number of command texts cached per entity.</summary>
    public const int MaxEntries = 64;

    private readonly EntityShape _shape;
    private readonly string _entityName;
    private readonly ConcurrentDictionary<string, ResolvedHeader> _entries = new(
        StringComparer.Ordinal
    );

    private int _count;

    public EntityColumnMapCache(EntityShape shape, string entityName)
    {
        _shape = shape;
        _entityName = entityName;
    }

    /// <summary>Gets the number of cached command texts.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>Gets the column map of a result, resolving it when its text or header is new.</summary>
    /// <param name="commandText">The text of the executed command.</param>
    /// <param name="reader">The reader, not positioned on a row yet.</param>
    /// <returns>A map with one reader ordinal per shape column.</returns>
    /// <exception cref="InvalidOperationException">A shape column matches several result columns, or none.</exception>
    public ColumnMap For(string commandText, DbDataReader reader)
    {
        var cached = _entries.TryGetValue(commandText, out var entry);

        if (cached && entry!.Matches(reader))
        {
            return entry.Columns;
        }

        var resolved = Resolve(reader);

        if (cached)
        {
            _entries[commandText] = resolved;
        }
        else if (Count < MaxEntries && _entries.TryAdd(commandText, resolved))
        {
            Interlocked.Increment(ref _count);
        }

        return resolved.Columns;
    }

    private ResolvedHeader Resolve(DbDataReader reader)
    {
        var header = new string[reader.FieldCount];

        for (var ordinal = 0; ordinal < header.Length; ordinal++)
        {
            header[ordinal] = reader.GetName(ordinal);
        }

        return new ResolvedHeader(
            header,
            EntityColumnResolver.Resolve(_shape, _entityName, header)
        );
    }

    /// <summary>A header and the map resolved for it.</summary>
    private sealed class ResolvedHeader(string[] header, ColumnMap columns)
    {
        public ColumnMap Columns { get; } = columns;

        /// <summary>Tells whether a reader returns exactly this header: the same names, in the same order.</summary>
        public bool Matches(DbDataReader reader)
        {
            if (reader.FieldCount != header.Length)
            {
                return false;
            }

            for (var ordinal = 0; ordinal < header.Length; ordinal++)
            {
                if (
                    !string.Equals(
                        header[ordinal],
                        reader.GetName(ordinal),
                        StringComparison.Ordinal
                    )
                )
                {
                    return false;
                }
            }

            return true;
        }
    }
}
