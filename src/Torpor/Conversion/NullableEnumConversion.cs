using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion.Arrays;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of the nullable of an enum stored as an integer or as text, registered with
/// <see cref="EnumConversion{TEnum, TProvider, TConverter}"/>: NULL stays NULL, any other value goes
/// through the converter, which never sees NULL.
/// </summary>
internal sealed class NullableEnumConversion<TEnum, TProvider, TConverter> : ValueConversion<TEnum?>
    where TEnum : struct, Enum
    where TProvider : notnull
    where TConverter : IValueConverter<TEnum, TProvider>
{
    private readonly string _storageKey;

    public NullableEnumConversion(string storageKey) => _storageKey = storageKey;

    public override string? ClaimKey => _storageKey;

    public override string Registration =>
        $"generated enum storage '{_storageKey}' ({TypeNames.Of<TEnum>()} to {TypeNames.Of<TProvider>()})";

    public override TEnum? Read(DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? default(TEnum?)
            : TConverter.FromProvider(ProviderColumns.Read<TProvider>(reader, ordinal));

    public override void Bind(ParameterSink sink, TEnum? value)
    {
        if (value is { } present)
        {
            sink.Add(TConverter.ToProvider(present));

            return;
        }

        sink.AddNull<TProvider>();
    }

    public override void BindNull(ParameterSink sink) => sink.AddNull<TProvider>();

    public override IReadOnlyList<ValueConversion> Collections =>
        NullableProviderArray.Supports<TProvider>()
            ? CollectionConversions.Of<TEnum?, TProvider>(
                new NullableStructElements<TEnum, TProvider, TConverter>(),
                Registration
            )
            : [];
}
