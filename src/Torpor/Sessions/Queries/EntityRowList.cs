using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of the rows a collection's children are read by: every row's entity, in order,
/// in a <see cref="List{T}"/> the caller then owns (see <see cref="Result"/>). Two rows of one
/// entity give the same instance twice.
/// </summary>
/// <remarks>
/// It is <see cref="EntityList{TEntity, TRows}"/> with another static result type, kept apart on
/// purpose: that one is the result of the public <c>List</c> and <c>ListAsync</c>, whose
/// <c>ValueTask&lt;IList&lt;T&gt;&gt;</c> cannot be made from a <c>ValueTask&lt;List&lt;T&gt;&gt;</c>
/// (a <c>ValueTask</c> is not covariant), so the pipeline would have to await and convert every
/// asynchronous listing; here the loaders need the concrete list to hand its ownership on.
/// </remarks>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TRows">The execution's row source.</typeparam>
internal struct EntityRowList<TEntity, TRows> : IEntityMaterializer<List<TEntity>>
    where TEntity : class
    where TRows : struct, IEntityRows<TEntity>
{
    private readonly List<TEntity> _entities;

    // Begin mutates the constrained row source; readonly would prepare a discarded copy.
#pragma warning disable IDE0044
    private TRows _rows;
#pragma warning restore IDE0044

    public EntityRowList(TRows rows)
    {
        _rows = rows;
        _entities = [];
    }

    /// <summary>
    /// Gets the list the rows filled, once the row source ended its reading: a new one for every
    /// read, which nothing else keeps.
    /// </summary>
    public List<TEntity> Result
    {
        get
        {
            _rows.End();

            return _entities;
        }
    }

    public readonly IEntityStaging Staging => _rows.Staging;

    public void Begin(DbDataReader reader) => _rows.Begin(reader);

    public bool Take(DbDataReader reader)
    {
        _entities.Add(_rows.Read(reader));

        return true;
    }
}
