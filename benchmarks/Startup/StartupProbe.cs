using System;

namespace Startup;

/// <summary>
/// What every startup variant shares, linked into each app: where the database is, which order to
/// read, and the line that reports when the first query completed. measure-startup.sh subtracts the
/// time it launched the process from that timestamp, so runtime start-up is included.
/// </summary>
internal static class StartupProbe
{
    public const string ConnectionStringVariable = "TORPOR_STARTUP_PG";

    /// <summary>The one row measure-startup.sh inserts.</summary>
    public static readonly Guid OrderId = Guid.Parse("00000000-0000-4000-8000-000000000001");

    public static string ConnectionString =>
        Environment.GetEnvironmentVariable(ConnectionStringVariable)
        ?? throw new InvalidOperationException($"Set {ConnectionStringVariable}.");

    /// <summary>Prints the wall-clock time, in Unix microseconds, at which the first query completed.</summary>
    public static int Report(bool found)
    {
        var completedAt =
            (DateTime.UtcNow - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond;

        Console.WriteLine($"first-query-completed-unix-us={completedAt}");

        return found ? 0 : 1;
    }
}
