using System;
using System.Data.Common;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The command a native query owns until one result method takes it (ADR-0006, Decision 3): it is
/// disposed exactly once, when a usage check fails or the query is abandoned, or by whoever takes
/// it. Once taken or disposed, every later use throws "already used".
/// </summary>
/// <remarks>
/// A mutable struct held in a query's field, so owning the command allocates nothing; it is never
/// copied out of that field.
/// </remarks>
internal struct OwnedCommand
{
    private DbCommand? _command;

    /// <summary>Owns a prepared command.</summary>
    /// <param name="command">The command, created and not executed.</param>
    public OwnedCommand(DbCommand command) => _command = command;

    /// <summary>Gets the command, still owned, to set or read its text.</summary>
    /// <exception cref="InvalidOperationException">The command was taken or disposed.</exception>
    public readonly DbCommand Current => _command ?? throw AlreadyUsed();

    /// <summary>
    /// Checks, before any I/O and without taking the command, that it can run: still owned, and its
    /// session usable. A failed usability check disposes the command.
    /// </summary>
    /// <param name="origin">The session that prepared the command.</param>
    public void EnsureRunnable(IQueryOrigin origin)
    {
        if (_command is null)
        {
            throw AlreadyUsed();
        }

        try
        {
            origin.ThrowIfUnusable();
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// <see cref="EnsureRunnable"/> for a result method, then refuses to execute while another
    /// statement of the session executes (ADR-0006, Decision 11). A usage check like the others,
    /// so it comes before the token check and spends the query: the command is disposed.
    /// </summary>
    /// <param name="origin">The session that prepared the command.</param>
    public void EnsureExecutable(IQueryOrigin origin)
    {
        EnsureRunnable(origin);

        try
        {
            origin.Connection.Guard.ThrowIfReading();
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// Takes the command, which the caller checked is still owned; a concurrent misuse that took it
    /// in between gets the same error as a second execution.
    /// </summary>
    /// <returns>The command; the caller now disposes it.</returns>
    public DbCommand Take()
    {
        var command = _command ?? throw AlreadyUsed();

        _command = null;

        return command;
    }

    /// <summary>Disposes the command, if still owned, of a query that will never run.</summary>
    public void Abandon()
    {
        var command = _command;

        _command = null;
        command?.Dispose();
    }

    /// <summary>The error of a query already executed, or consumed by <c>AddEntity</c>.</summary>
    private static InvalidOperationException AlreadyUsed() =>
        new(
            "This query was already used: a query executes once, and AddEntity or SetResultTransformer hands it over to the query it returns. Build a new one with CreateSQLQuery."
        );
}
