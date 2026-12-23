using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// A <c>ManyToMany</c> collection of a mapping (ADR-0035): only strings and value types, so the
/// incremental pipeline compares it by value. The reader fills what the mapping declares; for an
/// inverse side (<see cref="InverseField"/>) the <see cref="ManyToManyResolver"/> fills the table, the
/// swapped key columns and the tenant column from the owning field, and for an owning side of a
/// tenant entity the tenant column.
/// </summary>
/// <param name="Name">The generated member name.</param>
/// <param name="FieldName">The mapped field.</param>
/// <param name="TargetType">The target, as generated code names it.</param>
/// <param name="TargetIdentity">A key equal for targets that are one CLR type.</param>
/// <param name="TargetDisplay">The target, for messages.</param>
/// <param name="TargetIsPublic">Whether a public type may name the target.</param>
/// <param name="Cascade">The cascade flags.</param>
/// <param name="BatchSize">How many owners one load joins.</param>
/// <param name="OptimisticLock">Whether a membership change writes the owner's version.</param>
/// <param name="Call">Where the resolver's diagnostics go.</param>
/// <param name="Index">The position among the mapping's many-to-many collections, in declaration order.</param>
/// <param name="Table">The join table; <see langword="null"/> on an inverse side until it is resolved.</param>
/// <param name="OwnerKey">The join columns that hold this entity's key, in key leaf order.</param>
/// <param name="TargetKey">The join columns that hold the target's key, in key leaf order.</param>
/// <param name="TenantColumn">The tenant column of the join table, if it has one.</param>
/// <param name="InverseField">The owning field of the target; <see langword="null"/> on the owning side.</param>
internal sealed record ManyToManyMap(
    int Index,
    string Name,
    string FieldName,
    string TargetType,
    string TargetIdentity,
    string TargetDisplay,
    bool TargetIsPublic,
    MappedTable? Table,
    EquatableArray<string> OwnerKey,
    EquatableArray<string> TargetKey,
    string? TenantColumn,
    string? InverseField,
    int Cascade,
    int BatchSize,
    bool OptimisticLock,
    SourceSpan? Call
)
{
    public bool IsInverse => InverseField is not null;
}
