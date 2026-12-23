using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.InteropServices;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>The entry of a list of a registered type, bound as <see cref="ArrayConversion{TElement}"/> binds an array.</summary>
internal sealed class ListConversion<TElement>(ElementArray<TElement> array, string registration)
    : ValueConversion<List<TElement>>
{
    public override string Registration => registration;

    public override List<TElement> Read(DbDataReader reader, int ordinal) =>
        ProviderColumns.Read<List<TElement>>(reader, ordinal);

    public override void Bind(ParameterSink sink, List<TElement> value)
    {
        if (value is null)
        {
            array.BindNull(sink);

            return;
        }

        array.Bind(sink, CollectionsMarshal.AsSpan(value));
    }

    public override void BindNull(ParameterSink sink) => array.BindNull(sink);
}
