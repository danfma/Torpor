using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>A binder that rejects every value, as a binder or a converter that fails would.</summary>
internal sealed class FailingBinder : IParameterBinder
{
    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull => throw new InvalidOperationException("Injected bind failure.");

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => throw new InvalidOperationException("Injected bind failure.");

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => throw new InvalidOperationException("Injected bind failure.");

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => throw new InvalidOperationException("Injected bind failure.");

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        throw new InvalidOperationException("Injected bind failure.");

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) => throw new InvalidOperationException("Injected bind failure.");
}
