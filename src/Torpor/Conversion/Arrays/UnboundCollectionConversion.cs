using System;
using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The entry of an array or a list of a registered type that cannot be bound: binding it throws the
/// reason before any I/O, instead of the driver's error. Reading is left to the driver, as for an
/// unregistered type.
/// </summary>
internal sealed class UnboundCollectionConversion<TCollection>(string registration, string reason)
    : ValueConversion<TCollection>
{
    public override string Registration => registration;

    public override TCollection Read(DbDataReader reader, int ordinal) =>
        ProviderColumns.Read<TCollection>(reader, ordinal);

    public override void Bind(ParameterSink sink, TCollection value) =>
        throw new InvalidOperationException(reason);

    public override void BindNull(ParameterSink sink) =>
        throw new InvalidOperationException(reason);
}
