using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion.Arrays;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of an enum stored as an integer or as text, from <c>MappingCatalog.AddEnumConversion</c>
/// (ADR-0021, Decision 2). It is claimed by the enum and its storage key, not by its converter, so
/// two mapping assemblies that store one enum the same way make one claim.
/// </summary>
internal sealed class EnumConversion<TEnum, TProvider, TConverter> : ValueConversion<TEnum>
    where TEnum : struct, Enum
    where TProvider : notnull
    where TConverter : IValueConverter<TEnum, TProvider>
{
    private readonly string _storageKey;

    public EnumConversion(string storageKey) => _storageKey = storageKey;

    public override string? ClaimKey => _storageKey;

    public override string Registration =>
        $"generated enum storage '{_storageKey}' ({TypeNames.Of<TEnum>()} to {TypeNames.Of<TProvider>()})";

    public override IReadOnlyList<ValueConversion> Collections =>
        CollectionConversions.Of<TEnum, TProvider>(
            new ConvertedElements<TEnum, TProvider, TConverter>(),
            Registration
        );

    public override TEnum Read(DbDataReader reader, int ordinal) =>
        TConverter.FromProvider(ProviderColumns.Read<TProvider>(reader, ordinal));

    public override void Bind(ParameterSink sink, TEnum value) =>
        sink.Add(TConverter.ToProvider(value));

    public override void BindNull(ParameterSink sink) => sink.AddNull<TProvider>();
}
