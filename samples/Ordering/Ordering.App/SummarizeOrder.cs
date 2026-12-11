using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence;

namespace Ordering.App;

/// <summary>
/// Reads the annotated order as a DTO with native SQL written in a repository's <c>[Sql]</c> method
/// (ADR-0023): the table and the columns are the mapping's names, the columns are matched to the
/// record's constructor parameters by name (<c>total_amount</c> fills <c>TotalAmount</c>), and
/// nothing is tracked.
/// </summary>
public sealed class SummarizeOrder(OrderingSession ordering, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var summary = Expect.Found(
            await ordering.Orders.SummaryOf(state.OrderId, cancellationToken),
            "The order summary was not found."
        );

        Expect.That(summary.Number.Value == "2026-0001", "The summary's number was not read.");
        Expect.That(summary.Status == OrderStatus.Draft, "The summary's status was not read.");

        Expect.That(
            summary.Notes == "Leave at the front desk",
            $"Expected the summary's notes 'Leave at the front desk' but found '{summary.Notes}'."
        );

        Expect.That(summary.TotalAmount == 99.90m, "The summary's total was not read.");

        Report.Write(
            $"Projected it into a DTO with a [Sql] method: {summary.Number.Value}, {summary.Status}, {summary.TotalAmount}"
        );
    }
}
