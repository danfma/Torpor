using System;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Thrown when a write with a database-generated version returned no version row (ADR-0016,
/// Decision 4). Derives from <see cref="InvalidOperationException"/> so callers see the
/// documented exception type while <see cref="AutocommitOutcome"/> can leave it unwrapped.
/// </summary>
internal sealed class NoReturnedVersionException(string message)
    : InvalidOperationException(message);
