using System;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The elements of a nullable struct value object or enum: a NULL stays NULL and the converter
/// never sees it.
/// </summary>
internal sealed class NullableStructElements<TDomain, TProvider, TConverter>
    : ElementArray<TDomain?>
    where TDomain : struct
    where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>
{
    public override void Bind(ParameterSink sink, ReadOnlySpan<TDomain?> elements)
    {
        var values = NullableProviderArray.Of<TProvider>(elements.Length);

        for (var index = 0; index < elements.Length; index++)
        {
            if (elements[index] is { } present)
            {
                values.Set(index, TConverter.ToProvider(present));
            }
        }

        values.AddTo(sink);
    }

    public override void BindNull(ParameterSink sink) => sink.AddNull<TProvider[]>();
}
