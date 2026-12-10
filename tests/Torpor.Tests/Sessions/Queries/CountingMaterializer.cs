using System;
using System.Data.Common;
using System.Threading;
using Torpor.Sessions.Queries;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// A materializer whose result is the number of rows it took. It stops after
/// <paramref name="stopAfter"/> rows; it throws when it begins if <paramref name="failsToBegin"/>,
/// when it gives its result if <paramref name="failsInResult"/>, and on the row numbered <paramref name="failsAt"/> (counting from 1), as a column check or a
/// converter that rejects a value would; and it cancels <paramref name="cancelsOnTake"/> once it
/// took a row, as a caller that gives up while rows arrive would.
/// </summary>
internal readonly struct CountingMaterializer(
    ReactionLog log,
    int stopAfter = int.MaxValue,
    int failsAt = 0,
    bool failsToBegin = false,
    bool failsInResult = false,
    CancellationTokenSource? cancelsOnTake = null
) : IMaterializer<int>
{
    public int Result =>
        failsInResult ? throw new FormatException("Injected result failure.") : log.RowsTaken;

    public void Begin(DbDataReader reader)
    {
        log.Begun++;

        if (failsToBegin)
        {
            throw new FormatException("Injected begin failure.");
        }
    }

    public bool Take(DbDataReader reader)
    {
        if (log.RowsTaken + 1 == failsAt)
        {
            throw new FormatException("Injected materializer failure.");
        }

        log.RowsTaken++;
        cancelsOnTake?.Cancel();

        return log.RowsTaken < stopAfter;
    }
}
