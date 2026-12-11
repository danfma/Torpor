using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// What reading the return type of a <c>[Sql]</c> method as a class to project rows into found
/// (ADR-0023, Decision 6): the projection, or <see langword="null"/> after a blocking finding, and
/// every finding, already located on the return type. Whether the type is a DTO at all is decided
/// when the query is bound, against the mapped entities.
/// </summary>
internal sealed record DtoReading(
    ProjectedType? Type,
    EquatableArray<PipelineDiagnostic> Diagnostics
)
{
    /// <summary>The method returns no class to read.</summary>
    public static DtoReading None { get; } = new(null, default);
}
