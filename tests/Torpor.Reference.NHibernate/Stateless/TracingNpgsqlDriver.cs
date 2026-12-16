using System.Data;
using System.Data.Common;
using System.Threading;
using NHibernate.Driver;
using NHibernate.SqlCommand;
using NHibernate.SqlTypes;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// NHibernate's Npgsql driver, reporting every command it generates to the <see cref="StatementTrace"/>
/// of the test that is running. The trace travels with the test's asynchronous flow, so tests that run
/// in parallel do not see each other's statements. It exists because a stateless session takes no
/// interceptor (<c>IStatelessSessionBuilder</c> has none) and the factory's interceptor is not consulted.
/// </summary>
public sealed class TracingNpgsqlDriver : NpgsqlDriver
{
    private static readonly AsyncLocal<StatementTrace?> Current = new();

    /// <summary>Makes a trace receive the statements of the current test.</summary>
    /// <param name="trace">The trace.</param>
    /// <returns>The trace.</returns>
    public static StatementTrace Observe(StatementTrace trace)
    {
        Current.Value = trace;

        return trace;
    }

    /// <inheritdoc />
    public override DbCommand GenerateCommand(
        CommandType type,
        SqlString sqlString,
        SqlType[] parameterTypes
    )
    {
        var command = base.GenerateCommand(type, sqlString, parameterTypes);

        Current.Value?.Record(command.CommandText);

        return command;
    }
}
