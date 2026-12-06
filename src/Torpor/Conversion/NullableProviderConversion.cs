using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// An entry of the core's nullable set (<see cref="CoreNullableConversions"/>): it reads NULL
/// first, then the typed getter of <typeparamref name="TValue"/>, and binds the value or
/// <c>AddNull&lt;TValue&gt;</c>, so the binder never receives a <see cref="System.Nullable{T}"/>.
/// </summary>
/// <typeparam name="TValue">The provider type under the nullable.</typeparam>
internal sealed class NullableProviderConversion<TValue> : ValueConversion<TValue?>
    where TValue : struct
{
    public override string Registration => "the core's nullable set";

    public override TValue? Read(DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? default(TValue?) : ProviderColumns.Read<TValue>(reader, ordinal);

    public override void Bind(ParameterSink sink, TValue? value)
    {
        if (value is { } present)
        {
            sink.Add(present);

            return;
        }

        sink.AddNull<TValue>();
    }

    public override void BindNull(ParameterSink sink) => sink.AddNull<TValue>();
}
