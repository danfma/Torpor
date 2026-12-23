using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion.Arrays;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of the nullable of a native enum, registered with
/// <see cref="NativeEnumConversion{TEnum, TConverter}"/>: NULL stays NULL and binds as the typed NULL
/// of the database type.
/// </summary>
internal sealed class NullableNativeEnumConversion<TEnum, TConverter> : ValueConversion<TEnum?>
    where TEnum : struct, Enum
    where TConverter : IValueConverter<TEnum, string>
{
    private readonly string _storageKey;
    private readonly string _databaseType;

    public NullableNativeEnumConversion(string storageKey, string databaseType)
    {
        _storageKey = storageKey;
        _databaseType = databaseType;
    }

    public override string? ClaimKey => _storageKey;

    public override string Registration =>
        $"generated enum storage '{_storageKey}' ({TypeNames.Of<TEnum>()} to native enum {_databaseType})";

    public override IReadOnlyList<ValueConversion> Collections =>
        CollectionConversions.Of<TEnum?, string>(
            new NullableLabelElements<TEnum, TConverter>(_databaseType),
            Registration
        );

    public override TEnum? Read(DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? default(TEnum?)
            : TConverter.FromProvider(reader.GetString(ordinal));

    public override void Bind(ParameterSink sink, TEnum? value)
    {
        if (value is { } present)
        {
            sink.AddWithDatabaseType(TConverter.ToProvider(present), _databaseType);

            return;
        }

        sink.AddNullWithDatabaseType(_databaseType);
    }

    public override void BindNull(ParameterSink sink) =>
        sink.AddNullWithDatabaseType(_databaseType);
}
