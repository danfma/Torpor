using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// The binder of the links of one command: what generated code binds for each link, one scalar per
/// column, is kept as one array per column (ADR-0035, Slice 5).
/// </summary>
internal sealed class KeyColumnCollector(int columns, int rows, PlaceholderStyle placeholders)
    : IParameterBinder
{
    private readonly KeyColumnBuffer?[] _columns = new KeyColumnBuffer?[columns];
    private int _next;

    public PlaceholderStyle Placeholders { get; } = placeholders;

    /// <summary>Begins a link: the next value bound is its first column.</summary>
    public void BeginRow() => _next = 0;

    /// <summary>Adds the array parameter of each column, in column order.</summary>
    public void BindColumns(DbParameterCollection parameters, IColumnArrayBinder binder)
    {
        foreach (var column in _columns)
        {
            column!.Bind(parameters, binder);
        }
    }

    public void Release()
    {
        foreach (var column in _columns)
        {
            column?.Release();
        }
    }

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull => Append(value);

    // The statement casts the array of labels to the column's type, so the name is not needed here.
    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => Append(value);

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => throw NullKey();

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        throw NullKey();

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => throw new InvalidOperationException("A link binds no array.");

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) => throw new InvalidOperationException("A link binds no array.");

    private static InvalidOperationException NullKey() =>
        new("A key of a link converted to NULL, and a join column of a key holds none.");

    private void Append<T>(T value)
        where T : notnull
    {
        var column = _columns[_next] ??= new KeyColumnBuffer<T>(rows);

        ((KeyColumnBuffer<T>)column).Append(value);
        _next++;
    }
}
