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
    private readonly Source _source;
    private readonly Criterion<TEntity>? _predicate;
    private readonly Order<TEntity>[] _orders;
    private readonly int _skip;
    private readonly int? _take;

    internal CriteriaDefinition(EntityShape shape, DiscriminatorFilter? discriminator = null)
        : this(new Source(shape, discriminator), null, [], 0, null, [], null, null) { }

    private CriteriaDefinition(
        Source source,
        Criterion<TEntity>? predicate,
        Order<TEntity>[] orders,
        int skip,
        int? take,
        Association<TEntity>[] fetches,
        SqlRowLock? rowLock,
        bool? readOnly
    )
    {
        _source = source;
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

    internal EntityShape Shape => _source.Shape;

    /// <summary>
    /// Gets the filter that keeps the rows of a table-per-hierarchy subclass (ADR-0034, Section 5);
    /// <see langword="null"/> for a criteria that reads every row of its table.
    /// </summary>
    internal DiscriminatorFilter? Discriminator => _source.Discriminator;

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

    internal CriteriaDefinition<TEntity> Where(Criterion<TEntity> criterion)
    {
        ArgumentNullException.ThrowIfNull(criterion);
        criterion.Validate(Shape);

        return new(
            _source,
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
            _source,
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
        return new(_source, _predicate, _orders, count, _take, Fetches, RowLock, ReadOnly);
    }

    internal CriteriaDefinition<TEntity> Take(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return new(_source, _predicate, _orders, _skip, count, Fetches, RowLock, ReadOnly);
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
            _source,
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
        new(_source, _predicate, _orders, _skip, _take, Fetches, rowLock, ReadOnly);

    /// <summary>Replaces the mode the criteria reads its entities in. The count reads no entity.</summary>
    internal CriteriaDefinition<TEntity> SetReadOnly(bool readOnly) =>
        new(_source, _predicate, _orders, _skip, _take, Fetches, RowLock, readOnly);

    internal string Render(CriteriaRenderContext context, CriteriaCommandShape shape) =>
        shape.Render(context, _predicate);

    internal void BindPredicate(ParameterSink sink) => _predicate?.Bind(sink);

    /// <summary>What every definition of one criteria reads: the table and, for a subclass, its rows.</summary>
    private readonly record struct Source(EntityShape Shape, DiscriminatorFilter? Discriminator);
}
