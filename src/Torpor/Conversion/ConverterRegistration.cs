using Torpor.Sql;

namespace Torpor.Conversion;

/// <summary>How a converter registration is named in messages.</summary>
internal static class ConverterRegistration
{
    public static string Of<TDomain, TProvider, TConverter>() =>
        $"converter {TypeNames.Of<TConverter>()} ({TypeNames.Of<TDomain>()} to {TypeNames.Of<TProvider>()})";
}
