using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The keys of one batch load, collected as the provider values their generated <c>BindId</c> binds
/// (ADR-0017, Decision 7), and the strategy that binds them and finds the key of a returned row. A key
/// of one column is a <see cref="KeyBatch{T}"/>, typed by its first value; a composite key is a
/// <see cref="CompositeKeyBatch"/>, one typed array per leaf (ADR-0026, Decision 5). A batch serves one
/// command: its keys are collected, bound, then its result is read.
/// </summary>
internal abstract class KeyBatch
{
    /// <summary>Gets the number of keys collected.</summary>
    public abstract int Count { get; }

    /// <summary>Appends the next provider value of the key being collected.</summary>
    /// <typeparam name="T">The provider type; every key binds the same types in the same order.</typeparam>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The value does not fit the key; the key being collected is dropped.</exception>
    public abstract void Add<T>(T value)
        where T : notnull;

    /// <summary>Closes the key being collected.</summary>
    /// <exception cref="InvalidOperationException">The key bound fewer values than it has columns, or repeats a key of the batch; it is dropped.</exception>
    public abstract void EndKey();

    /// <summary>Drops the key being collected, whose binding failed outside the batch (a NULL, a database-typed value).</summary>
    public abstract void Abandon();

    /// <summary>Appends the keys as array parameters, one per key column, in key order.</summary>
    public abstract void Bind(IParameterBinder binder, DbParameterCollection parameters);

    /// <summary>Finds the reader ordinals of the key columns of a result, once, before its rows are read.</summary>
    /// <param name="reader">The reader of the result.</param>
    /// <param name="columns">The key columns, in key order.</param>
    public abstract void ReadKeysFrom(DbDataReader reader, KeyColumns columns);

    /// <summary>Gets the slot of the key the current row names in the key columns.</summary>
    /// <exception cref="InvalidOperationException">The row names a key that was not collected.</exception>
    public abstract int SlotOf(DbDataReader reader);

    /// <summary>The refusal of a row whose key was not asked for.</summary>
    protected static InvalidOperationException NotAskedFor() =>
        new(
            "A row names a key that was not asked for: the data source must bind the arrays with the keys it was given."
        );
}
