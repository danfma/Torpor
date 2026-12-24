using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The binder of a statement that binds a column two keys share: the values of the first key are
/// kept, and each shared leaf of the second is compared with the kept value and dropped, so the
/// column is written once and both keys must hold the same value in it. The <c>INSERT</c> of a
/// key-owning collection's child binds the child's columns first and the owner's key second
/// (ADR-0026, Decision 4); a statement on a join table binds the owner's key first and the target's
/// second (ADR-0035).
/// </summary>
/// <remarks>
/// One instance serves one statement at a time (<see cref="Start"/> begins it). Values stay typed
/// by the provider type the generated persistence binds; nothing boxes unless a mismatch is
/// reported.
/// </remarks>
internal sealed class SharedOwnerKeyCheck : IParameterBinder
{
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
        _positions = edge.SharedInsertParameters
            ?? throw new ArgumentException("The edge shares no column.", nameof(edge));
        _kept = new KeptValue?[_positions.Length];
    }

    /// <summary>
    /// Creates the check of a join row (ADR-0035): the owner's key is bound first and kept, then the
    /// target's, whose shared leaves are compared and dropped.
    /// </summary>
    /// <param name="positions">For each leaf of the target's key, the owner's parameter that writes the same column, or <c>-1</c>.</param>
    public SharedOwnerKeyCheck(int[] positions)
    {
        _positions = positions;
        _kept = new KeptValue?[positions.Length];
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

    /// <summary>Marks the end of the kept columns: the key compared with them is bound next, leaf by leaf.</summary>
    public void BeginCompared() => _leaf = 0;

    /// <summary>Gets whether every shared leaf of the owner's key held the child's value.</summary>
    public bool Matches => _mismatch < 0;

    /// <summary>The refusal of a child whose shared column holds another value than its owner's key; built only on a mismatch.</summary>
    /// <param name="edge">The edge the check was created for.</param>
    /// <param name="child">The child's description, for the message.</param>
    /// <returns>The exception to throw.</returns>
    public InvalidOperationException Refusal(OwnerKeyEdge edge, string child) =>
        new(
            $"{child} is in the collection {edge.Owner}.{edge.Collection}, whose key is written in the columns {edge.Columns}, but the child holds {_kept[_mismatch]?.Describe() ?? "NULL"} in its column '{edge.Columns[_mismatch]}' and its owner's key holds another value there. A column the child shares with its owner's key holds one value (ADR-0026): add the child to an owner of its own key."
        );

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
        where T : notnull =>
        throw new InvalidOperationException("A statement with a shared key column binds no array.");

    /// <inheritdoc />
    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) => throw new InvalidOperationException("An INSERT binds no array.");

    /// <summary>Moves to the next leaf of the owner's key; whether the collection writes it.</summary>
    private bool OwnedLeaf() => _positions[_leaf++] < 0;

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
