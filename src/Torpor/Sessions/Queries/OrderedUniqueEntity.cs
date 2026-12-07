using System;
using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

internal struct OrderedUniqueEntity<TEntity>(EntityRows<TEntity, OrderedColumns> rows)
    : IEntityMaterializer<TEntity?>
    where TEntity : class
{
    private TEntity? _entity;
    public readonly TEntity? Result => _entity;
    public readonly IEntityStaging Staging => rows.Staging;

    public readonly void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        var entity = rows.Read(reader);

        if (_entity is not null && !ReferenceEquals(_entity, entity))
        {
            throw new NonUniqueResultException(
                "UniqueResult() returned distinct entity instances."
            );
        }

        _entity = entity;
        return true;
    }
}
