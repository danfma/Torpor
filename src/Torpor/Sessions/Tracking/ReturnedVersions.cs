using System;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The generated versions the writes of a flush returned (ADR-0016), by entry index, kept until the
/// flush is accepted or rejected. Empty, and without an array, for a type that reads none.
/// </summary>
/// <remarks>A field of its tracker: it must stay a mutable field, never a copy.</remarks>
internal struct ReturnedVersions
{
    private uint?[]? _versions;

    /// <summary>Keeps the version the write of an entry returned.</summary>
    /// <param name="index">The entry.</param>
    /// <param name="version">The version.</param>
    /// <param name="entryCount">How many entries the table holds, the least the array grows to.</param>
    public void Record(int index, uint version, int entryCount)
    {
        var versions = _versions;

        if (versions is null || index >= versions.Length)
        {
            Array.Resize(ref versions, Math.Max(index + 1, entryCount));
            _versions = versions;
        }

        versions[index] = version;
    }

    public readonly bool Has(int index) =>
        _versions is { } versions && index < versions.Length && versions[index] is not null;

    /// <summary>Gets the version of an entry that <see cref="Has"/> answers for.</summary>
    public readonly uint Of(int index) => _versions![index]!.Value;

    /// <summary>Empties the slot of an entry, so a later flush can never take its value for its own.</summary>
    public readonly void Forget(int index)
    {
        if (_versions is { } versions && index < versions.Length)
        {
            versions[index] = null;
        }
    }

    public readonly void Clear()
    {
        if (_versions is { } versions)
        {
            Array.Clear(versions);
        }
    }

    /// <summary>Moves each returned version with its entry; outside a flush every slot is empty, so this only keeps the arrays parallel.</summary>
    public readonly void Remap(int[] map)
    {
        if (_versions is not { } versions)
        {
            return;
        }

        var bound = Math.Min(map.Length, versions.Length);

        for (var index = 0; index < bound; index++)
        {
            var version = versions[index];

            versions[index] = null;

            if (map[index] is var moved and >= 0)
            {
                versions[moved] = version;
            }
        }
    }
}
