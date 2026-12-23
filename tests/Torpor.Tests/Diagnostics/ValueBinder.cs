using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Diagnostics;

/// <summary>A binder that adds each value as a <see cref="ValueParameter"/>, with the placeholder style a test picks.</summary>
internal sealed class ValueBinder(PlaceholderStyle placeholders = PlaceholderStyle.Positional)
    : IParameterBinder
{
    public PlaceholderStyle Placeholders => placeholders;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull => parameters.Add(new ValueParameter(value));

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => parameters.Add(new ValueParameter(DBNull.Value));

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => parameters.Add(new ValueParameter(values));

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => parameters.Add(new ValueParameter(value));

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        parameters.Add(new ValueParameter(DBNull.Value));

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) => parameters.Add(new ValueParameter(values));
}
