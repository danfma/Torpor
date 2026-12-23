using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion.Arrays;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of an enum stored as a native database enum, from
/// <c>MappingCatalog.AddNativeEnumConversion</c> (ADR-0021, Decision 2): it reads the label as text
/// and binds it with the database type, so a native SQL hole of this enum writes it as that type.
/// </summary>
internal sealed class NativeEnumConversion<TEnum, TConverter> : ValueConversion<TEnum>
    where TEnum : struct, Enum
    where TConverter : IValueConverter<TEnum, string>
{
    private readonly string _storageKey;
    private readonly string _databaseType;

    public NativeEnumConversion(string storageKey, string databaseType)
    {
        _storageKey = storageKey;
        _databaseType = databaseType;
    }

    public override string? ClaimKey => _storageKey;

    public override string Registration =>
        $"generated enum storage '{_storageKey}' ({TypeNames.Of<TEnum>()} to native enum {_databaseType})";

    public override IReadOnlyList<ValueConversion> Collections =>
        CollectionConversions.Of<TEnum, string>(
            new LabelElements<TEnum, TConverter>(_databaseType),
            Registration
        );

    public override TEnum Read(DbDataReader reader, int ordinal) =>
        TConverter.FromProvider(reader.GetString(ordinal));

    public override void Bind(ParameterSink sink, TEnum value) =>
        sink.AddWithDatabaseType(TConverter.ToProvider(value), _databaseType);

    public override void BindNull(ParameterSink sink) =>
        sink.AddNullWithDatabaseType(_databaseType);
}
