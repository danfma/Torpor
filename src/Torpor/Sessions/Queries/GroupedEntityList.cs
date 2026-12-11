using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of a batched collection load (ADR-0017, Decision 3): every row's entity goes to
/// the list of the owner its row's foreign key names, read from the row as the provider type the keys
/// were bound with, never from the entity's own back-reference.
/// </summary>
/// <typeparam name="TEntity">The child entity type.</typeparam>
/// <typeparam name="TRows">The execution's row source.</typeparam>
internal struct GroupedEntityList<TEntity, TRows> : IEntityMaterializer<List<TEntity>[]>
    where TEntity : class
    where TRows : struct, IEntityRows<TEntity>
{
    private readonly List<TEntity>[] _groups;
    private readonly KeyBatch _keys;
    private readonly KeyColumns _foreignKey;
    private readonly ExecutionProgress _progress;

    // Begin mutates the constrained row source; readonly would prepare a discarded copy.
#pragma warning disable IDE0044
    private TRows _rows;
#pragma warning restore IDE0044

    private int[] _foreignKeyOrdinals = [];
    private int _foreignKeyOrdinal;

    public GroupedEntityList(
        TRows rows,
        KeyBatch keys,
        KeyColumns foreignKey,
        ExecutionProgress progress
    )
    {
        _rows = rows;
        _keys = keys;
        _foreignKey = foreignKey;
        _progress = progress;
        _groups = new List<TEntity>[keys.Count];

        for (var i = 0; i < _groups.Length; i++)
        {
            _groups[i] = [];
        }
    }

    /// <summary>Gets the groups, once the row source ended its reading.</summary>
    public List<TEntity>[] Result
    {
        get
        {
            _rows.End();

            return _groups;
        }
    }

    public readonly IEntityStaging Staging => _rows.Staging;

    public void Begin(DbDataReader reader)
    {
        _progress.Reading = true;
        _rows.Begin(reader);
        _foreignKeyOrdinal = reader.GetOrdinal(_foreignKey[0]);

        if (!_foreignKey.IsComposite)
        {
            return;
        }

        _foreignKeyOrdinals = new int[_foreignKey.Count];

        for (var leaf = 0; leaf < _foreignKeyOrdinals.Length; leaf++)
        {
            _foreignKeyOrdinals[leaf] = reader.GetOrdinal(_foreignKey[leaf]);
        }
    }

    public bool Take(DbDataReader reader)
    {
        var slot = _foreignKey.IsComposite
            ? _keys.SlotOf(reader, _foreignKeyOrdinals)
            : _keys.SlotOf(reader, _foreignKeyOrdinal);

        _groups[slot].Add(_rows.Read(reader));

        return true;
    }
}

/// <summary>Whether the result of a command started to be read, so a failure before it is the driver binding the parameters.</summary>
internal sealed class ExecutionProgress
{
    public bool Reading { get; set; }
}
