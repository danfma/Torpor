using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// One result shape of the measurement: its native query through the public API, and, read from the
/// factory's internals, the column map cache that query uses.
/// </summary>
internal abstract class MeasuredShape
{
    public static readonly IReadOnlyList<MeasuredShape> All =
    [
        new NarrowShape(),
        new WideShape(),
        new ProjectionShapeOfFive(),
    ];

    public abstract string Name { get; }

    /// <summary>Gets the select list, which is also the header of every result.</summary>
    public abstract string SelectList { get; }

    public abstract string Table { get; }

    /// <summary>Runs one query in a session of its own and returns the number of rows read.</summary>
    public abstract Task<int> RunAsync(SessionFactory factory, FilterCombination filters, int rows);

    /// <summary>Gets the number of texts in the cache this shape's query uses.</summary>
    public abstract int CachedTexts(SessionFactory factory);

    /// <summary>
    /// Gets a call that takes the column map of a result from that cache, as the query does. The
    /// cache exists from the shape's first query on.
    /// </summary>
    public abstract Action<string, DbDataReader> ColumnMapsIn(SessionFactory factory);

    public static MeasuredShape Named(string name) =>
        All.SingleOrDefault(shape => shape.Name == name)
        ?? throw new ArgumentException($"Unknown shape '{name}'.", nameof(name));

    private sealed class NarrowShape : EntityShapeOf<NarrowItem>
    {
        public override string Name => "narrow";

        public override string SelectList => "id, name, quantity, unit_price, created_at";

        public override string Table => "cmc_narrow_items";

        public override async Task<int> RunAsync(
            SessionFactory factory,
            FilterCombination filters,
            int rows
        )
        {
            await using var session = factory.OpenSession();
            var where = OptionalFilters.Where(filters);

            var items = await session
                .CreateSQLQuery(
                    $"SELECT id, name, quantity, unit_price, created_at FROM cmc_narrow_items {where} ORDER BY id LIMIT {rows}"
                )
                .AddEntity<NarrowItem>()
                .ListAsync();

            return items.Count;
        }
    }

    private sealed class WideShape : EntityShapeOf<WideItem>
    {
        public override string Name => "wide";

        public override string SelectList =>
            "id, name, code, description, category, status, quantity, reserved_quantity, "
            + "reorder_level, revision, priority, unit_price, unit_cost, discount_rate, tax_rate, "
            + "weight, created_at, updated_at, published_at, expires_at, reviewed_at, is_active, "
            + "is_taxable, is_archived, is_featured";

        public override string Table => "cmc_wide_items";

        public override async Task<int> RunAsync(
            SessionFactory factory,
            FilterCombination filters,
            int rows
        )
        {
            await using var session = factory.OpenSession();
            var where = OptionalFilters.Where(filters);

            var items = await session
                .CreateSQLQuery(
                    $"SELECT id, name, code, description, category, status, quantity, reserved_quantity, reorder_level, revision, priority, unit_price, unit_cost, discount_rate, tax_rate, weight, created_at, updated_at, published_at, expires_at, reviewed_at, is_active, is_taxable, is_archived, is_featured FROM cmc_wide_items {where} ORDER BY id LIMIT {rows}"
                )
                .AddEntity<WideItem>()
                .ListAsync();

            return items.Count;
        }
    }

    private sealed class ProjectionShapeOfFive : MeasuredShape
    {
        private static readonly ResultTransformer<ItemSummary> Summaries =
            Transformers.AliasToBean<ItemSummary>();

        public override string Name => "projection";

        public override string SelectList => "id, name, quantity, unit_price, created_at";

        public override string Table => "cmc_wide_items";

        public override async Task<int> RunAsync(
            SessionFactory factory,
            FilterCombination filters,
            int rows
        )
        {
            await using var session = factory.OpenSession();
            var where = OptionalFilters.Where(filters);

            var items = await session
                .CreateSQLQuery(
                    $"SELECT id, name, quantity, unit_price, created_at FROM cmc_wide_items {where} ORDER BY id LIMIT {rows}"
                )
                .SetResultTransformer(Summaries)
                .ListAsync();

            return items.Count;
        }

        public override int CachedTexts(SessionFactory factory) => Cache(factory).Count;

        public override Action<string, DbDataReader> ColumnMapsIn(SessionFactory factory)
        {
            var cache = Cache(factory);

            return (text, reader) => cache.For(text, reader);
        }

        /// <summary>The one projection cache of the factory: this run uses one projection.</summary>
        private static ColumnMapCache<ProjectionColumnMap> Cache(SessionFactory factory) =>
            FactoryInternals
                .CachesOf(FactoryInternals.CatalogOf(factory).ProjectionColumnMaps)
                .OfType<ColumnMapCache<ProjectionColumnMap>>()
                .Single();
    }

    private abstract class EntityShapeOf<TEntity> : MeasuredShape
        where TEntity : class
    {
        public override int CachedTexts(SessionFactory factory) => Cache(factory).Count;

        public override Action<string, DbDataReader> ColumnMapsIn(SessionFactory factory)
        {
            var cache = Cache(factory);

            return (text, reader) => cache.For(text, reader);
        }

        private static EntityColumnMapCache Cache(SessionFactory factory) =>
            FactoryInternals.CatalogOf(factory).ColumnMapsOf<TEntity>();
    }
}
