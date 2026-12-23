using System;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The entry of an array or a list that cannot be bound: binding it throws the reason before any
/// I/O, instead of the driver's error.
/// </summary>
internal sealed class UnboundCollectionConversion<TCollection>(string registration, string reason)
    : CollectionConversion<TCollection>(registration)
{
    public override void Bind(ParameterSink sink, TCollection value) =>
        throw new InvalidOperationException(reason);

    public override void BindNull(ParameterSink sink) =>
        throw new InvalidOperationException(reason);
}
