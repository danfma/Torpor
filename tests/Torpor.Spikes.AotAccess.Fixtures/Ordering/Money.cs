using System;

namespace Torpor.Spikes.Ordering;

public readonly record struct Money
{
    private Money(decimal amount, string currency)
    {
        Amount = amount;
        Currency = currency;
    }

    public decimal Amount { get; }

    public string Currency { get; }

    /// <summary>Validates and normalizes; hydration must bypass this (it bypasses business rules).</summary>
    public static Money From(decimal amount, string currency)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);

        return new Money(amount, currency.ToUpperInvariant());
    }
}
