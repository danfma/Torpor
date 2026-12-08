using Ordering.Domain.Orders;

namespace Torpor.Samples.Tests.Projections;

/// <summary>
/// A DTO read by a hand-written projection: a value object and a nullable member through its
/// constructor, and a settable member that a result may leave out.
/// </summary>
public sealed record OrderDigest(OrderId Id, string Number, string? Notes)
{
    /// <summary>The value a result without a <c>lines</c> column leaves in place.</summary>
    public const int UnknownLines = -1;

    public int Lines { get; set; } = UnknownLines;
}
