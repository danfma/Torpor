using System.Threading.Tasks;
using Torpor.Mapping.Conversion;

namespace Torpor.Tests.Mapping.Conversion;

public sealed class ValueConverterTests
{
    [Test]
    public async Task ConvertsDomainValueToProviderValue()
    {
        var price = Price.From(12.34m);

        var cents = ConverterInvocation<PriceInCentsConverter, Price, long>.ToProvider(price);

        await Assert.That(cents).IsEqualTo(1234L);
    }

    [Test]
    public async Task ConvertsProviderValueToDomainValue()
    {
        var price = ConverterInvocation<PriceInCentsConverter, Price, long>.FromProvider(1234L);

        await Assert.That(price).IsEqualTo(Price.From(12.34m));
    }

    private readonly record struct Price
    {
        private Price(decimal amount) => Amount = amount;

        public decimal Amount { get; }

        public static Price From(decimal amount) => new(amount);
    }

    private sealed class PriceInCentsConverter : IValueConverter<Price, long>
    {
        public static long ToProvider(Price value) => (long)(value.Amount * 100m);

        public static Price FromProvider(long value) => Price.From(value / 100m);
    }

    // Mirrors how generated code calls converters: statically, through a type parameter.
    private static class ConverterInvocation<TConverter, TDomain, TProvider>
        where TConverter : IValueConverter<TDomain, TProvider>
    {
        public static TProvider ToProvider(TDomain value) => TConverter.ToProvider(value);

        public static TDomain FromProvider(TProvider value) => TConverter.FromProvider(value);
    }
}
