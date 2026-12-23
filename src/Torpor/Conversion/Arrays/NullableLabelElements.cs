using System;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>The elements of a nullable native database enum: a NULL stays NULL.</summary>
internal sealed class NullableLabelElements<TEnum, TConverter>(string databaseType)
    : ElementArray<TEnum?>
    where TEnum : struct, Enum
    where TConverter : IValueConverter<TEnum, string>
{
    public override void Bind(ParameterSink sink, ReadOnlySpan<TEnum?> elements)
    {
        var labels = new string?[elements.Length];

        for (var index = 0; index < elements.Length; index++)
        {
            if (elements[index] is { } present)
            {
                labels[index] = TConverter.ToProvider(present);
            }
        }

        sink.AddArrayWithDatabaseType(labels, databaseType);
    }

    public override void BindNull(ParameterSink sink) =>
        sink.AddNullWithDatabaseType(DatabaseArrayType.Of(databaseType));
}
