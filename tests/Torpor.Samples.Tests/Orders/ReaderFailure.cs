using System;

namespace Torpor.Samples.Tests.Orders;

/// <summary>Where a <see cref="RowReader"/> fails, as a driver that loses the connection would.</summary>
[Flags]
internal enum ReaderFailure
{
    None = 0,
    Read = 1,
    Dispose = 2,
    ReadAndDispose = Read | Dispose,
}
