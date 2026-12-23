using System;
using System.Data.Common;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Reads the single column of a projected select, deciding NULL before the column reads.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TValue">The value of one row.</typeparam>
internal sealed class ColumnRowSource<TEntity, TValue>(Projection<TEntity, TValue> projection)
    : IRowSource<TValue>
    where TEntity : class
{
    public TValue Read(DbDataReader reader)
    {
        if (!reader.IsDBNull(0))
        {
            return projection.Read(reader, 0);
        }

        return projection.AllowsNull ? default! : throw UnreadableNull();
    }

    private InvalidOperationException UnreadableNull()
    {
        var shape = projection.Shape;

        return new InvalidOperationException(
            $"A projection read a NULL in column '{shape.ColumnAt(projection.Ordinal)}' of '{shape.Table}', "
                + "which its value cannot hold. Project the column with OrNull(), or filter the NULLs with IsNotNull()."
        );
    }
}
