using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>A member with its writer and the shape ordinal of its first column.</summary>
internal sealed class MemberEmission(MemberMap map, IMemberWriter writer, int firstOrdinal)
{
    public MemberMap Map { get; } = map;

    public IMemberWriter Writer { get; } = writer;

    public int FirstOrdinal { get; } = firstOrdinal;

    public IEnumerable<BoundColumn> Columns =>
        Map
            .Columns.Zip(Writer.ColumnValues(), (column, value) => (column, value))
            .Select(
                (pair, index) => new BoundColumn(pair.column, pair.value, FirstOrdinal + index)
            );
}

/// <summary>A column, the expression of its current value and its ordinal.</summary>
internal sealed record BoundColumn(MappedColumn Map, string Value, int Ordinal)
{
    /// <summary>Whether this is a version the database generates (ADR-0016), which no statement writes.</summary>
    public bool IsGenerated { get; init; }

    public BoundColumn WithGeneration(bool generated) => this with { IsGenerated = generated };
}
