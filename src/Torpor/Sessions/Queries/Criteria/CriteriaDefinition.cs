using System;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The session-free query snapshot; caches only text, never execution bindings.</summary>
internal sealed class CriteriaDefinition<TEntity>
    where TEntity : class
{
    private readonly Criterion<TEntity>? _predicate;
    private readonly Order<TEntity>[] _orders;
    private readonly int _skip;
    private readonly int? _take;

    internal CriteriaDefinition(CriteriaSource source)
        : this(source, null, [], 0, null, [], null, null) { }

    private CriteriaDefinition(
        CriteriaSource source,
        Criterion<TEntity>? predicate,
        Order<TEntity>[] orders,
        int skip,
        int? take,
        Association<TEntity>[] fetches,
        SqlRowLock? rowLock,
        bool? readOnly
    )
    {
        Source = source;
        _predicate = predicate;
        _orders = orders;
        _skip = skip;
        _take = take;
        Fetches = fetches;
        RowLock = rowLock;
        ReadOnly = readOnly;
        Select = new SelectShape<TEntity>(source.Shape, orders, skip, take, rowLock);
        Count = new CountShape(source.Shape);
    }

    internal EntityShape Shape => Source.Shape;

    internal CriteriaSource Source { get; }

    internal CriteriaCommandShape Select { get; }

    internal CriteriaCommandShape Count { get; }

    /// <summary>
    /// Gets the lock the select takes on its rows (ADR-0020, Decision 5), which every modifier
    /// carries to the definition it returns; <see langword="null"/> for an unlocked criteria.
    /// </summary>
    internal SqlRowLock? RowLock { get; }

    /// <summary>Gets the fetched associations, in call order, each once (ADR-0017, Decision 5).</summary>
    internal Association<TEntity>[] Fetches { get; }

    /// <summary>
    /// Gets the mode the criteria reads its entities in, its fetches included (ADR-0032, Decisions 1
    /// and 4), which every modifier carries to the definition it returns; <see langword="null"/>
    /// reads in the session's <c>DefaultReadOnly</c> mode, resolved when the criteria runs.
    /// </summary>
    internal bool? ReadOnly { get; }

    /// <summary>
    /// The statements that read <paramref name="columns"/> with this filter, order and paging
    /// (ADR-0041, Decisions 4 and 5).
    /// </summary>
    /// <param name="columns">The selected columns: the shape each belongs to and its ordinal.</param>
    /// <param name="distinct">Whether each row is read once.</param>
    /// <exception cref="InvalidOperationException">
    /// The criteria has a lock or a fetch, or a column is of another mapping of the entity.
    /// </exception>
    internal ProjectedStatements Project(
        ReadOnlySpan<(EntityShape Shape, int Ordinal)> columns,
        bool distinct
    )
    {
        var ordinals = new int[columns.Length];

        for (var i = 0; i < ordinals.Length; i++)
        {
            Criterion<TEntity>.ValidateShape(columns[i].Shape, Shape);
            ordinals[i] = columns[i].Ordinal;
        }

        if (RowLock is not null)
        {
            throw new InvalidOperationException(
                "SetProjection cannot follow SetLockMode: a projected row has no identity to check. "
                    + "Read the entities, or write the statement with [Sql]."
            );
        }

        if (Fetches.Length > 0)
        {
            throw new InvalidOperationException(
                "SetProjection cannot follow Fetch: a projected row has no entity to fill."
            );
        }

        return distinct
            ? new(
                new DistinctSelectShape<TEntity>(Shape, ordinals, _orders, _skip, _take),
                new DistinctCountShape(Shape, ordinals),
                UnselectedOrder(ordinals)
            )
            : new(
                new ColumnSelectShape<TEntity>(Shape, ordinals, _orders, _skip, _take),
                Count,
                null
            );
    }

    internal CriteriaDefinition<TEntity> Where(Criterion<TEntity> criterion)
    {
        ArgumentNullException.ThrowIfNull(criterion);
        criterion.Validate(Shape);

        return new(
            Source,
            _predicate is null ? criterion : Restrictions.And(_predicate, criterion),
            _orders,
            _skip,
            _take,
            Fetches,
            RowLock,
            ReadOnly
        );
    }

    internal CriteriaDefinition<TEntity> OrderBy(Order<TEntity> order)
    {
        ArgumentNullException.ThrowIfNull(order);
        order.Validate(Shape);

        return new(
            Source,
            _predicate,
            [.. _orders, order],
            _skip,
            _take,
            Fetches,
            RowLock,
            ReadOnly
        );
    }

    internal CriteriaDefinition<TEntity> Skip(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new(Source, _predicate, _orders, count, _take, Fetches, RowLock, ReadOnly);
    }

    internal CriteriaDefinition<TEntity> Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new(Source, _predicate, _orders, _skip, count, Fetches, RowLock, ReadOnly);
    }

    /// <summary>Adds a validated fetch; an association fetched already is one fetch.</summary>
    internal CriteriaDefinition<TEntity> Fetch(Association<TEntity> association)
    {
        foreach (var fetched in Fetches)
        {
            if (fetched.SameEdge(association))
            {
                return this;
            }
        }

        return new(
            Source,
            _predicate,
            _orders,
            _skip,
            _take,
            [.. Fetches, association],
            RowLock,
            ReadOnly
        );
    }

    /// <summary>Replaces the lock of the select; <see langword="null"/> takes it away. The count never locks.</summary>
    internal CriteriaDefinition<TEntity> Lock(SqlRowLock? rowLock) =>
        new(Source, _predicate, _orders, _skip, _take, Fetches, rowLock, ReadOnly);

    /// <summary>Replaces the mode the criteria reads its entities in. The count reads no entity.</summary>
    internal CriteriaDefinition<TEntity> SetReadOnly(bool readOnly) =>
        new(Source, _predicate, _orders, _skip, _take, Fetches, RowLock, readOnly);

    /// <summary>PostgreSQL requires every sort key of a distinct select among its columns.</summary>
    private string? UnselectedOrder(int[] ordinals)
    {
        foreach (var order in _orders)
        {
            if (!order.SortsByOneOf(ordinals))
            {
                return $"A distinct projection cannot be sorted by {order.Description}: "
                    + "a distinct select sorts only by the columns it selects.";
            }
        }

        return null;
    }

    internal string Render(CriteriaRenderContext context, CriteriaCommandShape shape) =>
        shape.Render(context, _predicate);

    internal void BindPredicate(ParameterSink sink) => _predicate?.Bind(sink);
}
