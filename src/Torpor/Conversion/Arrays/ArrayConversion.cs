using System.Data.Common;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The entry of an array of a registered type: it binds as one array of the provider type. Reading
/// is left to the driver, as for an unregistered type.
/// </summary>
internal sealed class ArrayConversion<TElement>(ElementArray<TElement> array, string registration)
    : ValueConversion<TElement[]>
{
    public override string Registration => registration;

    public override TElement[] Read(DbDataReader reader, int ordinal) =>
        ProviderColumns.Read<TElement[]>(reader, ordinal);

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
