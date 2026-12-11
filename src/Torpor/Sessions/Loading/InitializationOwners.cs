using System;
using System.Collections.Generic;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The owners of an <c>Initialize</c> call, checked before any statement (ADR-0022, Decision 4):
/// none is <see langword="null"/>, each is tracked by the session, whatever its standing (an owner
/// marked for deletion is accepted), and owned by its tenant; the same instance twice counts once.
/// </summary>
internal static class InitializationOwners
{
    /// <summary>Checks and de-duplicates the owners, in their order.</summary>
    /// <typeparam name="TEntity">The owner entity.</typeparam>
    /// <param name="owners">The owners the caller gave.</param>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <returns>The distinct owners.</returns>
    /// <exception cref="ArgumentException">An owner is <see langword="null"/> or not tracked by the session.</exception>
    /// <exception cref="TenantMismatchException">An owner belongs to another tenant.</exception>
    public static List<TEntity> Distinct<TEntity>(
        IEnumerable<TEntity> owners,
        EntityTracker<TEntity> tracker
    )
        where TEntity : class
    {
        var distinct = new List<TEntity>();
        HashSet<object>? seen = null;
        var position = 0;

        foreach (var owner in owners)
        {
            if (owner is null)
            {
                throw new ArgumentException(
                    $"The owner at position {position} is null.",
                    nameof(owners)
                );
            }

            if (tracker.StandingOf(owner) == EntityStanding.Untracked)
            {
                throw NotTracked<TEntity>(position, nameof(owners));
            }

            position++;

            if (IsRepeated(distinct, owner, ref seen))
            {
                continue;
            }

            tracker.EnsureMembership(owner, "initialize");
            distinct.Add(owner);
        }

        return distinct;
    }

    /// <summary>Checks one owner; the same rules as <see cref="Distinct{TEntity}"/>, with no enumeration and no set.</summary>
    public static List<TEntity> Only<TEntity>(TEntity owner, EntityTracker<TEntity> tracker)
        where TEntity : class
    {
        if (tracker.StandingOf(owner) == EntityStanding.Untracked)
        {
            throw NotTracked<TEntity>(0, nameof(owner));
        }

        tracker.EnsureMembership(owner, "initialize");

        return new List<TEntity>(1) { owner };
    }

    private static ArgumentException NotTracked<TEntity>(int position, string parameter) =>
        new(
            $"The {typeof(TEntity).Name} at position {position} is not tracked by this session: only an entity this session loaded or added can have its association initialized.",
            parameter
        );

    /// <summary>
    /// Whether the owner is already in the list. A single owner needs no set: it is built only when
    /// a second one arrives.
    /// </summary>
    private static bool IsRepeated<TEntity>(
        List<TEntity> distinct,
        TEntity owner,
        ref HashSet<object>? seen
    )
        where TEntity : class
    {
        if (distinct.Count == 0)
        {
            return false;
        }

        if (seen is null)
        {
            seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            seen.Add(distinct[0]);
        }

        if (!seen.Add(owner))
        {
            return true;
        }

        return false;
    }
}
