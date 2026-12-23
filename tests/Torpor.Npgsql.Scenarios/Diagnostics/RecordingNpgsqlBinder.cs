using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data.Common;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Npgsql.Scenarios.Diagnostics;

/// <summary>
/// Delegates to <see cref="NpgsqlParameterBinder"/> and keeps every parameter it created, so a
/// scenario can inspect what reached the driver through the session.
/// </summary>
internal sealed class RecordingNpgsqlBinder : IParameterBinder
{
    private readonly ConcurrentQueue<NpgsqlParameter> _parameters = new();

    public IReadOnlyList<NpgsqlParameter> Parameters => [.. _parameters];

    public PlaceholderStyle Placeholders => NpgsqlParameterBinder.Instance.Placeholders;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull
    {
        NpgsqlParameterBinder.Instance.Add(parameters, value);
        Record(parameters);
    }

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull
    {
        NpgsqlParameterBinder.Instance.AddNull<T>(parameters);
        Record(parameters);
    }

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull
    {
        NpgsqlParameterBinder.Instance.AddArray(parameters, values);
        Record(parameters);
    }

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    )
    {
        NpgsqlParameterBinder.Instance.AddWithDatabaseType(parameters, value, databaseType);
        Record(parameters);
    }

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)
    {
        NpgsqlParameterBinder.Instance.AddNullWithDatabaseType(parameters, databaseType);
        Record(parameters);
    }

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    )
    {
        NpgsqlParameterBinder.Instance.AddArrayWithDatabaseType(parameters, values, databaseType);
        Record(parameters);
    }

    private void Record(DbParameterCollection parameters) =>
        _parameters.Enqueue((NpgsqlParameter)parameters[parameters.Count - 1]);
}
