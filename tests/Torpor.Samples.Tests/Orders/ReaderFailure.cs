namespace Torpor.Samples.Tests.Orders;

/// <summary>Where a <see cref="RowReader"/> fails, as a driver that loses the connection would.</summary>
internal enum ReaderFailure
{
    None,
    Read,
    Dispose,
}
