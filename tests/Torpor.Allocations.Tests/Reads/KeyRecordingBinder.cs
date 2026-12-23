using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// A binder that binds nothing and remembers the last <see cref="Guid"/> key and the last array of
/// keys it was given, so the scripted database can answer a statement with the rows of the owners
/// that statement named. It allocates nothing.
/// </summary>
internal sealed class KeyRecordingBinder : IParameterBinder
{
    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    /// <summary>Gets the last single key bound, the one a scalar select names.</summary>
    public Guid LastKey { get; private set; }

    /// <summary>Gets the last array of keys bound, the owners an array select names.</summary>
    public Guid[] LastKeys { get; private set; } = [];

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull
    {
        if (typeof(T) == typeof(Guid))
        {
            LastKey = Unsafe.As<T, Guid>(ref value);
        }
    }

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull { }

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) { }

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) { }

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) { }

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull
    {
        if (values is Guid[] keys)
        {
            LastKeys = keys;
        }
    }
}
