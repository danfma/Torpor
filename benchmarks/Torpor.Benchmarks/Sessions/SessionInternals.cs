using System;
using System.Runtime.CompilerServices;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;

namespace Torpor.Benchmarks.Sessions;

/// <summary>
/// Reaches the trackers of an open session, so a benchmark can time one CPU-only step of a flush
/// (the cascade pass, the checked-write lookahead) apart from the rest. White-box, like the
/// hydration benchmarks: Torpor exposes its internals to this assembly for measuring only.
/// </summary>
internal static class SessionInternals
{
    /// <summary>Gets the session's trackers; every copy of the struct shares the same trackers.</summary>
    /// <param name="session">A session opened by a <see cref="SessionFactory"/>.</param>
    /// <returns>The trackers the session's flush walks.</returns>
    public static EntityTrackers TrackersOf(ISession session) =>
        Trackers(
            session as Session
                ?? throw new ArgumentException(
                    "The benchmark needs the session SessionFactory opens.",
                    nameof(session)
                )
        );

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_trackers")]
    private static extern ref EntityTrackers Trackers(Session session);
}
