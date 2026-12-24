using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Connections;

/// <summary>
/// Tells whether a data source writes array parameters, before anything is sent. A driver does not
/// say, so a command that cannot be sent asks it: an array parameter followed by an output
/// parameter, which Npgsql refuses in a positional statement. A data source without arrays fails on
/// the first and one with them on the second, both while the parameters are prepared. A second
/// command, with a type no data source writes, proves the driver still checks in that order: if it
/// does not, the answer is that there are no arrays.
/// </summary>
internal static class ArrayBindingSupport
{
    private const string Probe = "SELECT 1";

    // A data source for a session that owns its connection, and the connection itself for one the
    // application supplied, whose data source is not known.
    private static readonly ConditionalWeakTable<object, StrongBox<bool>> Known = new();

    public static bool TryKnown(SessionConnection connection, out bool supported)
    {
        var known = Known.TryGetValue(connection.ArraySupportKey, out var box);

        supported = known && box!.Value;

        return known;
    }

    public static bool Ask(SessionConnection connection, IParameterBinder binder)
    {
        try
        {
            return Probing(connection, binder);
        }
        catch (Exception failure) when (IsRefusal(failure))
        {
            // The binder refused a probe when it was added: it writes no array Torpor can rely on.
            return Remember(connection, supported: false);
        }
    }

    public static async ValueTask<bool> AskAsync(
        SessionConnection connection,
        IParameterBinder binder,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await ProbingAsync(connection, binder, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure) when (IsRefusal(failure))
        {
            return Remember(connection, supported: false);
        }
    }

    private static bool Probing(SessionConnection connection, IParameterBinder binder)
    {
        using var array = ProbeOf(connection, binder, unwritable: false);
        using var control = ProbeOf(connection, binder, unwritable: true);

        connection.OpenFor(array);
        connection.OpenFor(control);

        return Remember(connection, Verdict(Run(array), Run(control)));
    }

    private static async ValueTask<bool> ProbingAsync(
        SessionConnection connection,
        IParameterBinder binder,
        CancellationToken cancellationToken
    )
    {
        var array = ProbeOf(connection, binder, unwritable: false);

        await using (array.ConfigureAwait(false))
        {
            var control = ProbeOf(connection, binder, unwritable: true);

            await using (control.ConfigureAwait(false))
            {
                await connection.OpenForAsync(array, cancellationToken).ConfigureAwait(false);
                await connection.OpenForAsync(control, cancellationToken).ConfigureAwait(false);

                var asked = await RunAsync(array, cancellationToken).ConfigureAwait(false);
                var proof = await RunAsync(control, cancellationToken).ConfigureAwait(false);

                return Remember(connection, Verdict(asked, proof));
            }
        }
    }

    private static bool Remember(SessionConnection connection, bool supported)
    {
        Known.AddOrUpdate(connection.ArraySupportKey, new StrongBox<bool>(supported));

        return supported;
    }

    // No failure means the driver ran the statement, so it wrote the array.
    private static bool Verdict(Exception? array, Exception? control) =>
        array is null || (array is NotSupportedException && control is InvalidCastException);

    private static DbCommand ProbeOf(
        SessionConnection connection,
        IParameterBinder binder,
        bool unwritable
    )
    {
        var command = connection.CreateCommand();

        command.CommandText = Probe;

        if (unwritable)
        {
            binder.Add(command.Parameters, default(Unwritable));
        }
        else
        {
            binder.AddArray(command.Parameters, Array.Empty<long>());
        }

        var refused = command.CreateParameter();

        refused.Direction = ParameterDirection.Output;
        refused.Value = 0;
        command.Parameters.Add(refused);

        return command;
    }

    private static Exception? Run(DbCommand command)
    {
        try
        {
            command.ExecuteNonQuery();

            return null;
        }
        catch (Exception failure) when (IsRefusal(failure))
        {
            return failure;
        }
    }

    private static async ValueTask<Exception?> RunAsync(
        DbCommand command,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

            return null;
        }
        catch (Exception failure) when (IsRefusal(failure))
        {
            return failure;
        }
    }

    private static bool IsRefusal(Exception failure) =>
        failure is InvalidCastException or NotSupportedException;

    private readonly record struct Unwritable;
}
