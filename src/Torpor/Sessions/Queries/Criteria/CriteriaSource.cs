using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// What the criteria of one mapped type read: the table and, for a table-per-hierarchy subclass, the
/// filter that keeps its rows (ADR-0034, Section 5). A session factory builds one per mapped type,
/// so a criteria and its cached text carry one reference, subclass or not.
/// </summary>
internal sealed record CriteriaSource(EntityShape Shape, DiscriminatorFilter? Discriminator = null)
{
    /// <summary>Gets whether a statement over the source adds a predicate the criteria did not ask for.</summary>
    internal bool IsRestricted => Discriminator is not null || Shape.IsTenantScoped;
}
