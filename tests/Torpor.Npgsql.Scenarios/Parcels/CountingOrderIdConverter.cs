using System;
using System.Threading;
using Ordering.Domain.Orders;
using Torpor.Conversion;

namespace Torpor.Npgsql.Scenarios.Parcels;

/// <summary>
/// Counts its calls, to prove a NULL read from or written to PostgreSQL never reaches it. Only
/// <see cref="ParcelMapping"/> uses it, and only one scenario, not run in parallel, reads the counters.
/// </summary>
public sealed class CountingOrderIdConverter : IValueConverter<OrderId, Guid>
{
    private static int _toProviderCalls;
    private static int _fromProviderCalls;

    public static int ToProviderCalls => Volatile.Read(ref _toProviderCalls);

    public static int FromProviderCalls => Volatile.Read(ref _fromProviderCalls);

    public static Guid ToProvider(OrderId value)
    {
        Interlocked.Increment(ref _toProviderCalls);

        return value.Value;
    }

    public static OrderId FromProvider(Guid value)
    {
        Interlocked.Increment(ref _fromProviderCalls);

        return OrderId.From(value);
    }
}
