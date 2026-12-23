using System;
using Torpor.Conversion;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The transformer of one projection (ADR-0006, Decision 7): one cached, stateless instance per
/// result type and projection. Everything an execution needs (the column map, the factory's caches
/// and conversions) lives in the reader it creates, never here.
/// </summary>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
/// <typeparam name="TProjection">The projection that reads it.</typeparam>
internal sealed class ProjectionTransformer<TResult, TProjection> : ResultTransformer<TResult>
    where TResult : class
    where TProjection : IProjection<TResult>
{
    public static readonly ProjectionTransformer<TResult, TProjection> Instance = new();

    private ProjectionTransformer() { }

    internal override RowReader<TResult> CreateReader(
        CompiledCatalog catalog,
        string commandText
    ) =>
        new ProjectionRowReader<TResult, TProjection>(
            catalog.ProjectionColumnMaps.Of(
                ProjectionCacheSlot<TResult, TProjection>.Index,
                TProjection.Shape
            ),
            catalog.Conversions,
            commandText
        );

    internal override IRowSource<TResult> CreateProjected(
        ValueConversions conversions,
        ProjectedColumn[] columns,
        string[] aliases
    )
    {
        if (!TProjection.UsesColumnReaders)
        {
            throw new InvalidOperationException(
                $"The projection of {TypeNames.Of<TResult>()} does not declare UsesColumnReaders, so it may read values as the database stores them. "
                    + "Use Transformers.AliasToBean<T>(), or read through ProjectionColumnReaders and declare it."
            );
        }

        var shape = TProjection.Shape;
        var map = ProjectionColumnResolver.Resolve(shape, aliases);
        var members = new ProjectionColumnReaders.Member[shape.MemberCount];

        for (var member = 0; member < members.Length; member++)
        {
            if (map.Has(member))
            {
                var column = columns[map[member]];
                members[member] = new(aliases[map[member]], column.ValueType, column.Read);
            }
        }

        var readers = new ProjectionColumnReaders(shape, members);
        TProjection.Validate(conversions, readers);

        return new ProjectedObjectRowSource<TResult, TProjection>(map, readers, conversions);
    }
}
