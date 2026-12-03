using Ordering.Domain.Pricing;
using Torpor.Mapping.Conversion;

namespace Ordering.Persistence.Pricing;

public sealed class CurrencyCodeConverter : IValueConverter<CurrencyCode, string>
{
    public static string ToProvider(CurrencyCode value) => value.Value;

    public static CurrencyCode FromProvider(string value) => CurrencyCode.From(value);
}
