using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sql.Providers;

/// <summary>A binder that binds nothing, for a provider whose binder is never called.</summary>
internal sealed class NoopBinder : IParameterBinder
{
    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull { }

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull { }

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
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
}
