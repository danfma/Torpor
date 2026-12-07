using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

internal readonly struct OrderedEntityList<TEntity>(EntityRows<TEntity, OrderedColumns> rows)
    : IEntityMaterializer<IList<TEntity>>
    where TEntity : class
{
    private readonly List<TEntity> _entities = [];
    public IList<TEntity> Result => _entities;
    public IEntityStaging Staging => rows.Staging;

    public void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        _entities.Add(rows.Read(reader));
        return true;
    }
}
