using System;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>The collected keys of one provider type, before the type is known.</summary>
internal abstract class KeyBatch
{
    public abstract int Count { get; }

    /// <summary>Gets the slot of the key a row names in one column, read as the provider type the keys were bound with.</summary>
    public abstract int SlotOf(DbDataReader reader, int ordinal);

    /// <summary>
    /// Gets the slot of the key a row names in several columns, one ordinal per key column in key order
    /// (ADR-0026); a single-column batch reads the first.
    /// </summary>
    public virtual int SlotOf(DbDataReader reader, ReadOnlySpan<int> ordinals) =>
        SlotOf(reader, ordinals[0]);

    public abstract void Bind(IParameterBinder binder, DbParameterCollection parameters);
}
