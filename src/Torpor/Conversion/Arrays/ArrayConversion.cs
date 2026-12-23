using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>The entry of an array of a registered type: it binds as one array of the provider type.</summary>
internal sealed class ArrayConversion<TElement>(ElementArray<TElement> array, string registration)
    : CollectionConversion<TElement[]>(registration)
{
    public override void Bind(ParameterSink sink, TElement[] value)
    {
        if (value is null)
        {
            array.BindNull(sink);

            return;
        }

        array.Bind(sink, value);
    }

    public override void BindNull(ParameterSink sink) => array.BindNull(sink);
}
