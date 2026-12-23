using System;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>The elements of a struct value object or of an enum, none of which can be NULL.</summary>
internal sealed class ConvertedElements<TDomain, TProvider, TConverter> : ElementArray<TDomain>
    where TDomain : struct
    where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>
{
    public override void Bind(ParameterSink sink, ReadOnlySpan<TDomain> elements)
    {
        var values = new TProvider[elements.Length];

        for (var index = 0; index < elements.Length; index++)
        {
            values[index] = TConverter.ToProvider(elements[index]);
        }

        sink.Add(values);
    }

    public override void BindNull(ParameterSink sink) => sink.AddNull<TProvider[]>();
}
