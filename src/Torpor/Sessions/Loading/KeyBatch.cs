using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>The collected keys of one provider type, before the type is known.</summary>
internal abstract class KeyBatch
{
    public abstract int Count { get; }

    /// <summary>Gets the slot of the key a row names in one column, read as the provider type the keys were bound with.</summary>
    public abstract int SlotOf(DbDataReader reader, int ordinal);

    public abstract void Bind(IParameterBinder binder, DbParameterCollection parameters);
}
