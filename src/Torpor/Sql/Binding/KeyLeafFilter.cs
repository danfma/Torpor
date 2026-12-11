using System;
using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// A binder that passes on only the parameters of the positions it keeps (ADR-0026, Decision 4): the
/// owner's generated <c>BindId</c> writes every leaf of a composite key, and a child that maps some of
/// them itself must not write those columns twice. One instance serves one key.
/// </summary>
internal sealed class KeyLeafFilter(IParameterBinder inner, bool[] keep) : IParameterBinder
{
    private int _position;

    /// <inheritdoc />
    public PlaceholderStyle Placeholders => inner.Placeholders;

    /// <inheritdoc />
    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull
    {
        if (Next())
        {
            inner.Add(parameters, value);
        }
    }

    /// <inheritdoc />
    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull
    {
        if (Next())
        {
            inner.AddNull<T>(parameters);
        }
    }

    /// <inheritdoc />
    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    )
    {
        if (Next())
        {
            inner.AddWithDatabaseType(parameters, value, databaseType);
        }
    }

    /// <inheritdoc />
    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)
    {
        if (Next())
        {
            inner.AddNullWithDatabaseType(parameters, databaseType);
        }
    }

    /// <inheritdoc />
    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => throw new NotSupportedException("A key leaf is never an array.");

    private bool Next() => keep[_position++];
}
