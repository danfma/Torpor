using System;
using System.Data.Common;
using Torpor.Sessions.Queries;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// A materializer whose result is the number of rows it took. It stops after
/// <paramref name="stopAfter"/> rows, and throws on the row numbered <paramref name="failsAt"/>
/// (counting from 1), as a converter that rejects a value would.
/// </summary>
internal readonly struct CountingMaterializer(
    ReactionLog log,
    int stopAfter = int.MaxValue,
    int failsAt = 0
) : IMaterializer<int>
{
    public int Result => log.RowsTaken;

    public bool Take(DbDataReader reader)
    {
        if (log.RowsTaken + 1 == failsAt)
        {
            throw new FormatException("Injected materializer failure.");
        }

        log.RowsTaken++;

        return log.RowsTaken < stopAfter;
    }
}
