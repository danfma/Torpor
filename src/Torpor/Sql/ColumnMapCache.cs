using System;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Threading;

namespace Torpor.Sql;

/// <summary>
/// The column maps of one result shape (an entity's or a projection's), cached by command text
/// (ADR-0006, Decision 8). Holes are always parameters, so the entries grow with the distinct texts,
/// not with values: one text per call site, or one per combination of parts when the query is
/// composed from <c>SqlFragment</c> (ADR-0042, Decision 6). Thread-safe, because every session of the
/// factory shares it.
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
/// <typeparam name="TMap">The map a header resolves to.</typeparam>
internal sealed class ColumnMapCache<TMap>
    where TMap : struct
{
    /// <summary>The number of command texts cached per shape.</summary>
    public const int MaxEntries = 64;

    private readonly Func<string[], TMap> _resolve;

    private readonly ConcurrentDictionary<string, ResolvedHeader> _entries = new(
        StringComparer.Ordinal
    );

    private int _count;

    /// <summary>Creates an empty cache.</summary>
    /// <param name="resolve">
    /// Resolves the map of a header (the result's column names, in reader order), or throws when
    /// the header does not fit the shape. It runs only for a new text or a changed header.
    /// </param>
    public ColumnMapCache(Func<string[], TMap> resolve) => _resolve = resolve;

    /// <summary>Gets the number of cached command texts.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>Gets the column map of a result, resolving it when its text or header is new.</summary>
    /// <param name="commandText">The text of the executed command.</param>
    /// <param name="reader">The reader, not positioned on a row yet.</param>
    /// <returns>The map of the reader's header.</returns>
    /// <exception cref="InvalidOperationException">The header does not fit the shape.</exception>
    public TMap For(string commandText, DbDataReader reader)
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

        return new ResolvedHeader(header, _resolve(header));
    }

    /// <summary>A header and the map resolved for it.</summary>
    private sealed class ResolvedHeader(string[] header, TMap columns)
    {
        public TMap Columns { get; } = columns;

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
