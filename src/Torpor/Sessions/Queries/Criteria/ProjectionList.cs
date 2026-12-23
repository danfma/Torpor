using System;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The columns a criteria reads into the members of a result, NHibernate's <c>ProjectionList</c>;
/// made by <see cref="Projections.ProjectionList{TEntity}"/>. It is immutable: <c>Add</c> returns a
/// new list.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
[SuppressMessage(
    "Naming",
    "CA1711:Identifiers should not have incorrect suffix",
    Justification = "ADR-0041 Decision 1 keeps NHibernate's name."
)]
public sealed class ProjectionList<TEntity>
    where TEntity : class
{
    private readonly ProjectionListItem[] _items;

    internal ProjectionList(ProjectionListItem[] items, bool isDistinct)
    {
        _items = items;
        IsDistinct = isDistinct;
    }

    internal ReadOnlySpan<ProjectionListItem> Items => _items;

    internal bool IsDistinct { get; }

    /// <summary>
    /// Adds a column that fills the member named after the column's generated member, such as
    /// <c>TotalAmount</c>.
    /// </summary>
    /// <typeparam name="TValue">The value of the projection.</typeparam>
    /// <param name="projection">
    /// A projection of a column. <c>OrNull</c> has no effect here: the member of the result decides
    /// whether a NULL is allowed.
    /// </param>
    /// <returns>A new list.</returns>
    /// <exception cref="ArgumentException">
    /// The list has the alias already, ignoring case, or the projection is distinct.
    /// </exception>
    public ProjectionList<TEntity> Add<TValue>(Projection<TEntity, TValue> projection)
    {
        ArgumentNullException.ThrowIfNull(projection);

        return Add(projection, projection.MemberName);
    }

    /// <summary>Adds a column that fills the member <paramref name="alias"/> names.</summary>
    /// <typeparam name="TValue">The value of the projection.</typeparam>
    /// <param name="projection">
    /// A projection of a column. <c>OrNull</c> has no effect here: the member of the result decides
    /// whether a NULL is allowed.
    /// </param>
    /// <param name="alias">The member's name, or its snake_case form. It never reaches the SQL.</param>
    /// <returns>A new list.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="alias"/> is blank, the list has it already, ignoring case, or the projection
    /// is distinct.
    /// </exception>
    public ProjectionList<TEntity> Add<TValue>(Projection<TEntity, TValue> projection, string alias)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);

        if (projection.IsDistinct)
        {
            throw new ArgumentException(
                "Distinct applies to the whole select: write Projections.Distinct over the list.",
                nameof(projection)
            );
        }

        foreach (var item in _items)
        {
            if (string.Equals(item.Column.Alias, alias, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"The list has the alias '{alias}' already.",
                    nameof(alias)
                );
            }
        }

        // A value column after OrNull keeps its own type and reader: the member says what NULL is.
        var column = projection.Underlying is { } underlying
            ? underlying with
            {
                Alias = alias,
            }
            : new ProjectedColumn(projection.Ordinal, typeof(TValue), projection.Read, alias);

        return new([.. _items, new ProjectionListItem(projection.Shape, column)], IsDistinct);
    }

    internal ProjectionList<TEntity> AsDistinct() => new(_items, isDistinct: true);
}
