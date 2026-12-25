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

    // The connection opens outside what a refusal covers: a failure to open says nothing about
    // arrays, so it reaches the caller and nothing is remembered.
    public static bool Ask(SessionConnection connection, IParameterBinder binder)
    {
        using var array = ProbeOf(connection, binder, unwritable: false);
        using var control = array is null ? null : ProbeOf(connection, binder, unwritable: true);

        if (array is null || control is null)
        {
            return Remember(connection, supported: false);
        }

        connection.OpenFor(array);
        connection.OpenFor(control);

        return Remember(connection, Verdict(Run(array), Run(control)));
    }

    public static async ValueTask<bool> AskAsync(
        SessionConnection connection,
        IParameterBinder binder,
        CancellationToken cancellationToken
    )
    {
        var array = ProbeOf(connection, binder, unwritable: false);

        if (array is null)
        {
            return Remember(connection, supported: false);
        }

        await using (array.ConfigureAwait(false))
        {
            var control = ProbeOf(connection, binder, unwritable: true);

            if (control is null)
            {
                return Remember(connection, supported: false);
            }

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

    // Only the two refusals in this order prove it. A command the driver accepted and sent is not
    // the refusal the question relies on, so it counts as no arrays.
    private static bool Verdict(Exception? array, Exception? control) =>
        array is NotSupportedException && control is InvalidCastException;

    // Null when the binder refuses the parameter as it is added: it writes no array Torpor can rely
    // on.
    private static DbCommand? ProbeOf(
        SessionConnection connection,
        IParameterBinder binder,
        bool unwritable
    )
    {
        var command = connection.CreateCommand();
        var prepared = false;

        try
        {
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
            prepared = true;

            return command;
        }
        catch (Exception failure) when (IsRefusal(failure))
        {
            return null;
        }
        finally
        {
            if (!prepared)
            {
                command.Dispose();
            }
        }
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
