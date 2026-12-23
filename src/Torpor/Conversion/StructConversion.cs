using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion.Arrays;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>The entry of a struct value object, from <c>MappingCatalog.AddStructConversion</c>.</summary>
internal sealed class StructConversion<TDomain, TProvider, TConverter> : ValueConversion<TDomain>
    where TDomain : struct
    where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>
{
    public override string Registration =>
        ConverterRegistration.Of<TDomain, TProvider, TConverter>();

    public override IReadOnlyList<ValueConversion> Collections =>
        CollectionConversions.Of<TDomain, TProvider>(
            new ConvertedElements<TDomain, TProvider, TConverter>(),
            Registration
        );

    public override TDomain Read(DbDataReader reader, int ordinal) =>
        TConverter.FromProvider(ProviderColumns.Read<TProvider>(reader, ordinal));

    public override void Bind(ParameterSink sink, TDomain value) =>
        sink.Add(TConverter.ToProvider(value));

    public override void BindNull(ParameterSink sink) => sink.AddNull<TProvider>();
}
