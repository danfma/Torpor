using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion.Arrays;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The entry of a struct value object's nullable, registered with it by
/// <c>MappingCatalog.AddStructConversion</c>: NULL stays NULL, any other value goes through the
/// converter, which never sees NULL.
/// </summary>
internal sealed class NullableStructConversion<TDomain, TProvider, TConverter>
    : ValueConversion<TDomain?>
    where TDomain : struct
    where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>
{
    public override string Registration =>
        ConverterRegistration.Of<TDomain, TProvider, TConverter>();

    public override TDomain? Read(DbDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? default(TDomain?)
            : TConverter.FromProvider(ProviderColumns.Read<TProvider>(reader, ordinal));

    public override void Bind(ParameterSink sink, TDomain? value)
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
            ? CollectionConversions.Of<TDomain?, TProvider>(
                new NullableStructElements<TDomain, TProvider, TConverter>(),
                Registration
            )
            : [];
}
