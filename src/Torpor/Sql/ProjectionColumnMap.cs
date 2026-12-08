using System;

namespace Torpor.Sql;

/// <summary>
/// The map of a result matched by name to a projection's members: the reader ordinal of each member
/// that has a column, and which members have none (ADR-0015). Only Torpor creates one.
/// </summary>
/// <remarks>
/// <para>
/// Unlike an entity's <see cref="ColumnMap"/>, a member may be absent: an optional constructor
/// parameter or a settable property the result leaves out. A projection asks <see cref="Has"/>
/// before reading such a member; a needed member always has a column, because resolving the map
/// fails otherwise, before the first row.
/// </para>
/// <para>
/// <c>default(ProjectionColumnMap)</c> is invalid: it holds no members, and reading through it
/// throws. Torpor never passes it, and generated code never creates one.
/// </para>
/// <para>
/// <b>Binary contract with generated code.</b> Generated projection code compiled into user
/// assemblies calls the indexer and <see cref="Has"/>. Before 1.0 any release may break them,
/// recorded as <c>feat!:</c> or <c>refactor!:</c>, and user assemblies are rebuilt; from 1.0 they
/// change only additively.
/// </para>
/// </remarks>
public readonly struct ProjectionColumnMap
{
    /// <summary>What <see cref="_readerOrdinals"/> holds for a member without a column.</summary>
    internal const int Absent = -1;

    private readonly int[] _readerOrdinals;

    /// <summary>
    /// Creates a map that takes ownership of <paramref name="readerOrdinals"/>: the map does not
    /// copy it, so the caller must neither keep nor change the array afterwards.
    /// </summary>
    /// <param name="readerOrdinals">
    /// The reader ordinal of each member, indexed by member, or <see cref="Absent"/>; no two members
    /// share a reader ordinal.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="readerOrdinals"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An ordinal is below <see cref="Absent"/>.</exception>
    /// <exception cref="ArgumentException">Two members share a reader ordinal.</exception>
    internal ProjectionColumnMap(int[] readerOrdinals)
    {
        ArgumentNullException.ThrowIfNull(readerOrdinals);

        for (var member = 0; member < readerOrdinals.Length; member++)
        {
            var readerOrdinal = readerOrdinals[member];

            ArgumentOutOfRangeException.ThrowIfLessThan(
                readerOrdinal,
                Absent,
                nameof(readerOrdinals)
            );

            if (readerOrdinal != Absent && readerOrdinals.AsSpan(0, member).Contains(readerOrdinal))
            {
                throw new ArgumentException(
                    $"Reader ordinal {readerOrdinal} is mapped to more than one member.",
                    nameof(readerOrdinals)
                );
            }
        }

        _readerOrdinals = readerOrdinals;
    }

    /// <summary>Gets the reader ordinal of a member that has a column.</summary>
    /// <param name="member">The member's position in the projection's shape.</param>
    /// <returns>The reader ordinal; negative when the member has no column (see <see cref="Has"/>).</returns>
    public int this[int member] => _readerOrdinals[member];

    /// <summary>Tells whether the result has a column for a member.</summary>
    /// <param name="member">The member's position in the projection's shape.</param>
    /// <returns>False for an optional member the result left out.</returns>
    public bool Has(int member) => _readerOrdinals[member] != Absent;
}
