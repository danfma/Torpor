using System;

namespace Ordering.Domain.Pricing;

/// <summary>ISO 4217 code, always upper case.</summary>
public readonly record struct CurrencyCode
{
    private CurrencyCode(string value) => Value = value;

    public string Value { get; }

    public static CurrencyCode From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var code = value.Trim();

        if (code.Length != 3)
        {
            throw new ArgumentException("A currency code has three letters.", nameof(value));
        }

        return new CurrencyCode(code.ToUpperInvariant());
    }

    public static implicit operator string(CurrencyCode self) => self.Value;
}
