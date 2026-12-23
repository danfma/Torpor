using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion.Arrays;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of a class value object, from <c>MappingCatalog.AddClassConversion</c>. A null value
/// binds the NULL of the provider type; the converter never sees NULL. Reading expects a non-NULL
/// column: the caller asks for NULL first, as it does for every reference type.
/// </summary>
internal sealed class ClassConversion<TDomain, TProvider, TConverter> : ValueConversion<TDomain>
    where TDomain : class
    where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>
{
    public override string Registration =>
        ConverterRegistration.Of<TDomain, TProvider, TConverter>();

    public override TDomain Read(DbDataReader reader, int ordinal) =>
        TConverter.FromProvider(ProviderColumns.Read<TProvider>(reader, ordinal));

    public override void Bind(ParameterSink sink, TDomain value)
    {
        if (value is null)
        {
            sink.AddNull<TProvider>();

            return;
        }

        sink.Add(TConverter.ToProvider(value));
    }

    public override void BindNull(ParameterSink sink) => sink.AddNull<TProvider>();

    public override IReadOnlyList<ValueConversion> Collections =>
        NullableProviderArray.Supports<TProvider>()
            ? CollectionConversions.Of<TDomain, TProvider>(
                new ClassElements<TDomain, TProvider, TConverter>(),
                Registration
            )
            : [];
}
