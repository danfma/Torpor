using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// What a fetch of a reference works out and then writes (ADR-0022, Decision 4): the owners that hold
/// only a key, each with the tracked target that answers it when there is one, and the distinct keys
/// no tracked target answers, which one statement reads. The statement's rows complete it; it is
/// mutated by <see cref="Complete"/>, so it belongs to one call.
/// </summary>
/// <typeparam name="TEntity">The owner.</typeparam>
/// <typeparam name="TTarget">The target.</typeparam>
/// <typeparam name="TId">The identifier of the target.</typeparam>
internal sealed class ReferenceResolution<TEntity, TTarget, TId>
    where TEntity : class
    where TTarget : class
    where TId : notnull, IEquatable<TId>
{
    private readonly List<Holder> _holders;

    private HashSet<TId>? _asked;
    private List<TId>? _missing;
    private Dictionary<TId, TTarget>? _read;

    public ReferenceResolution(int owners) => _holders = new List<Holder>(owners);

    /// <summary>Gets the distinct keys left to read, in the owners' order; empty when every key is answered.</summary>
    public IReadOnlyList<TId> Missing => _missing ?? (IReadOnlyList<TId>)Array.Empty<TId>();

    /// <summary>Adds an owner whose reference holds the key, with the tracked target that answers it, if any.</summary>
    public void Add(TEntity owner, TId key, TTarget? tracked)
    {
        _holders.Add(new Holder(owner, key, tracked));

        if (tracked is null && (_asked ??= []).Add(key))
        {
            (_missing ??= []).Add(key);
        }
    }

    /// <summary>Matches the rows to the keys asked for.</summary>
    /// <param name="rows">The statement's rows, as entities.</param>
    /// <param name="tracker">The target's tracker, which reads a row's identifier.</param>
    /// <param name="unanswered">The first key no row answers.</param>
    /// <returns><see langword="true"/> when every key resolved.</returns>
    public bool Complete(
        List<TTarget> rows,
        EntityTracker<TTarget, TId> tracker,
        [MaybeNullWhen(true)] out TId unanswered
    )
    {
        _read = new Dictionary<TId, TTarget>(rows.Count);

        foreach (var row in rows)
        {
            _read[tracker.IdOf(row)] = row;
        }

        foreach (var key in Missing)
        {
            if (!_read.ContainsKey(key))
            {
                unanswered = key;

                return false;
            }
        }

        unanswered = default;

        return true;
    }

    /// <summary>
    /// Writes each owner's loaded target into its reference, once every key resolved, but only where
    /// the reference still holds the key read when the resolution was made: an owner whose reference
    /// was assigned meanwhile (an <c>InitializeAsync</c> that was awaited) keeps what it was given.
    /// </summary>
    /// <param name="field">The reference's field.</param>
    public void Write(ReferenceField<TEntity, TTarget, TId> field)
    {
        foreach (var holder in _holders)
        {
            if (field.TryReadKey(holder.Owner, out var current) && current.Equals(holder.Key))
            {
                field.Write(holder.Owner, holder.Target ?? _read![holder.Key]);
            }
        }
    }

    private readonly record struct Holder(TEntity Owner, TId Key, TTarget? Target);
}
