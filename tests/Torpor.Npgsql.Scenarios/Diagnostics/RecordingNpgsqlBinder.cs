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
    private readonly List<NpgsqlParameter> _parameters = [];

    public IReadOnlyList<NpgsqlParameter> Parameters => _parameters;

    public PlaceholderStyle Placeholders => NpgsqlParameterBinder.Instance.Placeholders;

    public void Add<T>(DbCommand command, T value)
        where T : notnull
    {
        NpgsqlParameterBinder.Instance.Add(command, value);
        Record(command);
    }

    public void AddNull<T>(DbCommand command)
        where T : notnull
    {
        NpgsqlParameterBinder.Instance.AddNull<T>(command);
        Record(command);
    }

    private void Record(DbCommand command) =>
        _parameters.Add((NpgsqlParameter)command.Parameters[command.Parameters.Count - 1]);
}
