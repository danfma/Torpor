using System;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;

namespace Ordering.EntityFrameworkCore.Orders;

// EF Core converts each property's sentinel, default(T), to its provider value and back: when it
// generates the compiled model and when that model starts. default(T) is invalid in the domain, so
// these converters map it to and from the provider's empty value instead of calling the validating
// factories, which would throw. No real row holds an empty value.

/// <summary>Stores an <see cref="OrderId"/> as its <see cref="Guid"/>.</summary>
public sealed class OrderIdConverter()
    : ValueConverter<OrderId, Guid>(
        id => id.Value,
        value => value == Guid.Empty ? default : OrderId.From(value)
    );

/// <summary>Stores an <see cref="OrderNumber"/> as its text.</summary>
public sealed class OrderNumberConverter()
    : ValueConverter<OrderNumber, string>(
        number => number.Value ?? string.Empty,
        value => value.Length == 0 ? default : OrderNumber.From(value)
    );

/// <summary>Stores an <see cref="OrderStatus"/> as the same lower-case text Torpor's sample writes.</summary>
public sealed class OrderStatusConverter()
    : ValueConverter<OrderStatus, string>(
        status => status == OrderStatus.Placed ? "placed" : "draft",
        value => value == "placed" ? OrderStatus.Placed : OrderStatus.Draft
    );

/// <summary>Stores a <see cref="CurrencyCode"/> as its ISO 4217 text.</summary>
public sealed class CurrencyCodeConverter()
    : ValueConverter<CurrencyCode, string>(
        currency => currency.Value ?? string.Empty,
        value => value.Length == 0 ? default : CurrencyCode.From(value)
    );
