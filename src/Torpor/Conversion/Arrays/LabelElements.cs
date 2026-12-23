using System;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>The elements of a native database enum: their labels, typed as the database's enum.</summary>
internal sealed class LabelElements<TEnum, TConverter>(string databaseType) : ElementArray<TEnum>
    where TEnum : struct, Enum
    where TConverter : IValueConverter<TEnum, string>
{
    public override void Bind(ParameterSink sink, ReadOnlySpan<TEnum> elements)
    {
        var labels = new string?[elements.Length];

        for (var index = 0; index < elements.Length; index++)
        {
            labels[index] = TConverter.ToProvider(elements[index]);
        }

        sink.AddArrayWithDatabaseType(labels, databaseType);
    }

    public override void BindNull(ParameterSink sink) =>
        sink.AddNullWithDatabaseType(DatabaseArrayType.Of(databaseType));
}
