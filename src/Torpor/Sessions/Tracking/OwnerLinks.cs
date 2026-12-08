using System;
using Torpor.Sessions.Collections;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The owner each entry of a key-owning collection's child type belongs to (ADR-0019, Decision 3),
/// indexed in parallel with the tracker's entry table. Other types hold none and pay nothing: the array
/// is allocated by the first link.
/// </summary>
/// <remarks>A mutable struct held in a field of its tracker; <c>default</c> is empty.</remarks>
internal struct OwnerLinks
{
    private const int InitialCapacity = 4;

    private object?[]? _owners;
    private ICollectionOwnerKey? _key;

    /// <summary>Gets how many times the array grew, for tests that pin its growth.</summary>
    public int Growths { get; private set; }

    /// <summary>Gets the owner an entry is linked to.</summary>
    /// <param name="index">The entry's index.</param>
    /// <returns>The owner, or <see langword="null"/>.</returns>
    public readonly object? OwnerOf(int index) =>
        _owners is { } owners && index < owners.Length ? owners[index] : null;

    /// <summary>Links an entry to an owner unless it belongs to another one.</summary>
    /// <param name="index">The entry's index.</param>
    /// <param name="owner">The owner.</param>
    /// <param name="key">Binds the owner's key.</param>
    /// <param name="linked">The other owner the entry belongs to, when it does.</param>
    /// <returns><see langword="false"/> when the entry belongs to another owner; nothing changed.</returns>
    public bool TryLink(int index, object owner, ICollectionOwnerKey key, out object? linked)
    {
        linked = OwnerOf(index);

        if (linked is not null && !ReferenceEquals(linked, owner))
        {
            return false;
        }

        linked = null;
        EnsureCapacity(index);
        _owners![index] = owner;
        _key = key;

        return true;
    }

    /// <summary>Forgets the owner of an entry, so a forgotten entry does not keep its owner's graph alive.</summary>
    /// <param name="index">The entry's index.</param>
    public readonly void Clear(int index)
    {
        if (_owners is { } owners && index < owners.Length)
        {
            owners[index] = null;
        }
    }

    /// <summary>Binds the key of an entry's owner as the next parameter of its <c>INSERT</c>.</summary>
    /// <param name="index">The entry's index.</param>
    /// <param name="sink">Where to add the parameter.</param>
    /// <returns><see langword="false"/> when the entry has no owner, and nothing was bound.</returns>
    public readonly bool TryBind(int index, ParameterSink sink)
    {
        if (OwnerOf(index) is not { } owner || _key is not { } key)
        {
            return false;
        }

        key.BindForInsert(owner, sink);

        return true;
    }

    /// <summary>The refusal of a child that would change its owner (ADR-0019, Decision 5): one wording for every guard.</summary>
    /// <param name="childType">The child's type name.</param>
    /// <param name="childId">The child's identifier.</param>
    /// <param name="childIsNew">Whether the child has no row yet.</param>
    /// <param name="ownerType">The owner's type name.</param>
    /// <param name="collection">The collection the child was added to.</param>
    /// <param name="linked">The owner the child belongs to, or <see langword="null"/> when it is known to belong to another one only.</param>
    /// <param name="owner">The owner of the collection the child was added to.</param>
    /// <param name="key">Reads the owners' identifiers.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException CannotChangeOwner(
        string childType,
        object childId,
        bool childIsNew,
        string ownerType,
        string collection,
        object? linked,
        object owner,
        ICollectionOwnerKey key
    )
    {
        var target = $"{ownerType} '{key.Identify(owner)}' (the collection '{collection}')";

        var text = linked switch
        {
            null =>
                $"'{childType}' with identifier '{childId}' belongs to another {ownerType} (the key of its row) and cannot move to {target}: a key-owning collection never updates its key. Delete it and add a new child.",
            _ when childIsNew =>
                $"'{childType}' with identifier '{childId}' is already in the collection of {ownerType} '{key.Identify(linked)}' and cannot also be in {target}: a child has one owner. Remove it from the first collection.",
            _ =>
                $"'{childType}' with identifier '{childId}' belongs to {ownerType} '{key.Identify(linked)}' (the key of its row) and cannot move to {target}: a key-owning collection never updates its key. Delete it and add a new child.",
        };

        return new InvalidOperationException(text);
    }

    private void EnsureCapacity(int index)
    {
        if (_owners is { } owners && index < owners.Length)
        {
            return;
        }

        // Doubling, in a long so a large table cannot overflow, as the entry table grows.
        var doubled = Math.Min((long)(_owners?.Length ?? 0) * 2, Array.MaxLength);

        Array.Resize(ref _owners, (int)Math.Max(Math.Max(InitialCapacity, doubled), index + 1L));
        Growths++;
    }
}
