using System.Threading;
using System.Threading.Tasks;

namespace Ordering.Domain.Orders;

/// <summary>
/// A port the domain defines and the persistence adapter implements; in the session context spike
/// the generated order repository implements it with a query method.
/// </summary>
public interface IOrderReports
{
    /// <summary>Counts the orders whose total amount is at least <paramref name="minimum"/>.</summary>
    ValueTask<long> CountAtLeast(decimal minimum, CancellationToken cancellationToken = default);
}
