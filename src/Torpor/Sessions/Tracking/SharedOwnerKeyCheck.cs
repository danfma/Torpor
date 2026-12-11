using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The binder of the <c>INSERT</c> of a key-owning collection's child whose owner key shares columns
/// with the child (ADR-0026, Decision 4). The child writes a shared column, so the owner's key must
/// hold the same value in it: otherwise the row would belong to the owner of the same local key in
/// another tenant. It passes every parameter on; while the child's columns are bound it keeps the
/// values of the shared ones, and while the owner's key is bound it compares each shared leaf with the
/// kept value and drops it, so the column is written once.
/// </summary>
/// <remarks>
/// One instance serves one <c>INSERT</c> at a time (<see cref="Start"/> begins it); the tracker makes
/// one per insert, so the trackers of every other entity carry nothing for it. Values stay typed by
/// the provider type the generated persistence binds; nothing boxes unless a mismatch is reported.
/// </remarks>
internal sealed class SharedOwnerKeyCheck : IParameterBinder
{
    private readonly OwnerKeyEdge _edge;
    private readonly int[] _sharedOrdinals;
    private readonly int[] _positions;
    private readonly KeptValue?[] _kept;

    private IParameterBinder _inner = null!;
    private int _position;
    private int _leaf = -1;
    private int _mismatch = -1;

    /// <summary>Creates the check of an edge whose owner key shares columns with the child.</summary>
    /// <param name="edge">The edge; its <see cref="OwnerKeyEdge.SharedOrdinals"/> are not <see langword="null"/>.</param>
    public SharedOwnerKeyCheck(OwnerKeyEdge edge)
    {
        _edge = edge;
        _sharedOrdinals = edge.SharedOrdinals
            ?? throw new ArgumentException("The edge shares no column.", nameof(edge));
        _positions = new int[_sharedOrdinals.Length];
        _kept = new KeptValue?[_sharedOrdinals.Length];

        for (var leaf = 0; leaf < _positions.Length; leaf++)
        {
            _positions[leaf] = InsertPosition(edge.Shape, _sharedOrdinals[leaf]);
        }
    }

    /// <inheritdoc />
    public PlaceholderStyle Placeholders => _inner.Placeholders;

    /// <summary>Begins an <c>INSERT</c>: the child's columns are bound next, through this binder.</summary>
    /// <param name="inner">The binder of the command.</param>
    /// <returns>This binder.</returns>
    public SharedOwnerKeyCheck Start(IParameterBinder inner)
    {
        _inner = inner;
        _position = 0;
        _leaf = -1;
        _mismatch = -1;

        return this;
    }

    /// <summary>Marks the end of the child's columns: the owner's key is bound next, leaf by leaf.</summary>
    public void BeginOwnerKey() => _leaf = 0;

    /// <summary>Refuses the child when a shared leaf of the owner's key differs from the child's column.</summary>
    /// <param name="child">The child's description, for the message.</param>
    /// <exception cref="InvalidOperationException">A shared leaf differs.</exception>
    public void Verify(string child)
    {
        if (_mismatch < 0)
        {
            return;
        }

        throw new InvalidOperationException(
            $"{child} is in the collection {_edge.Owner}.{_edge.Collection}, whose key is written in the columns {_edge.Columns}, but the child holds {_kept[_mismatch]?.Describe() ?? "NULL"} in its column '{_edge.Columns[_mismatch]}' and its owner's key holds another value there. A column the child shares with its owner's key holds one value (ADR-0026): add the child to an owner of its own key."
        );
    }

    /// <inheritdoc />
    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull
    {
        if (_leaf < 0)
        {
            Keep(value, isNull: false);
            _inner.Add(parameters, value);

            return;
        }

        if (OwnedLeaf())
        {
            _inner.Add(parameters, value);

            return;
        }

        if (_kept[_leaf - 1] is not KeptValue<T> { IsNull: false } kept || !kept.Holds(value))
        {
            Mismatch(_leaf - 1);
        }
    }

    /// <inheritdoc />
    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull
    {
        if (_leaf < 0)
        {
            Keep<T>(default!, isNull: true);
            _inner.AddNull<T>(parameters);

            return;
        }

        if (OwnedLeaf())
        {
            _inner.AddNull<T>(parameters);

            return;
        }

        Mismatch(_leaf - 1);
    }

    /// <inheritdoc />
    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    )
    {
        if (_leaf < 0)
        {
            Keep(value, isNull: false);
            _inner.AddWithDatabaseType(parameters, value, databaseType);

            return;
        }

        if (OwnedLeaf())
        {
            _inner.AddWithDatabaseType(parameters, value, databaseType);

            return;
        }

        if (_kept[_leaf - 1] is not KeptValue<string> { IsNull: false } kept || !kept.Holds(value))
        {
            Mismatch(_leaf - 1);
        }
    }

    /// <inheritdoc />
    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)
    {
        if (_leaf < 0)
        {
            Keep<string>("", isNull: true);
            _inner.AddNullWithDatabaseType(parameters, databaseType);

            return;
        }

        if (OwnedLeaf())
        {
            _inner.AddNullWithDatabaseType(parameters, databaseType);

            return;
        }

        Mismatch(_leaf - 1);
    }

    /// <inheritdoc />
    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => throw new InvalidOperationException("An INSERT binds no array.");

    /// <summary>The parameter position of a column in the child's <c>INSERT</c>: every mapped column but a generated version, in ordinal order.</summary>
    private static int InsertPosition(EntityShape shape, int ordinal) =>
        ordinal < 0 ? -1
        : shape.IsVersionGenerated && shape.VersionOrdinal < ordinal ? ordinal - 1
        : ordinal;

    /// <summary>Moves to the next leaf of the owner's key; whether the collection writes it.</summary>
    private bool OwnedLeaf() => _sharedOrdinals[_leaf++] < 0;

    private void Keep<T>(T value, bool isNull)
        where T : notnull
    {
        for (var leaf = 0; leaf < _positions.Length; leaf++)
        {
            if (_positions[leaf] == _position)
            {
                var kept = _kept[leaf] as KeptValue<T> ?? new KeptValue<T>();

                kept.Set(value, isNull);
                _kept[leaf] = kept;
            }
        }

        _position++;
    }

    private void Mismatch(int leaf)
    {
        if (_mismatch < 0)
        {
            _mismatch = leaf;
        }
    }

    private abstract class KeptValue
    {
        public bool IsNull { get; protected set; }

        public abstract string Describe();
    }

    private sealed class KeptValue<T> : KeptValue
        where T : notnull
    {
        private T _value = default!;

        public void Set(T value, bool isNull)
        {
            _value = value;
            IsNull = isNull;
        }

        public bool Holds(T value) => EqualityComparer<T>.Default.Equals(_value, value);

        public override string Describe() => IsNull ? "NULL" : $"'{_value}'";
    }
}
