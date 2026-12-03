using System;

namespace Ordering.Domain.Pricing;

public readonly record struct Money
{
    private Money(decimal amount, CurrencyCode currency)
    {
        Amount = amount;
        Currency = currency;
    }

    public decimal Amount { get; }

    public CurrencyCode Currency { get; }

    public static Money From(decimal amount, CurrencyCode currency)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        if (currency == default)
        {
            throw new ArgumentException("A currency is required.", nameof(currency));
        }

        return new Money(amount, currency);
    }
}
