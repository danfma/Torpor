using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>One column of a <see cref="ProjectionList{TEntity}"/> and the member it fills.</summary>
/// <param name="Shape">The shape the column belongs to.</param>
/// <param name="Column">The column.</param>
/// <param name="Alias">The member it fills.</param>
internal sealed record ProjectionListItem(EntityShape Shape, ProjectedColumn Column, string Alias);
