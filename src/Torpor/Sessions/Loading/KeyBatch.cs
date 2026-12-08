using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>The collected keys of one provider type, before the type is known.</summary>
internal abstract class KeyBatch
{
    public abstract int Count { get; }

    public abstract void Bind(IParameterBinder binder, DbParameterCollection parameters);
}
