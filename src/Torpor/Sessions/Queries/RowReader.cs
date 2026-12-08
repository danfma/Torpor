using System.Data.Common;

namespace Torpor.Sessions.Queries;

/// <summary>
/// How one execution of a transformed query turns its rows into <typeparamref name="TResult"/>
/// (ADR-0006, Decisions 7 and 12): created per execution by
/// <see cref="ResultTransformer{TResult}.CreateReader"/>, so it may hold that execution's column
/// map. Not thread-safe; never shared.
/// </summary>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
internal abstract class RowReader<TResult>
    where TResult : class
{
    /// <summary>
    /// Checks, before any I/O, that the session's factory can read every member; a failure is a
    /// usage error of the call.
    /// </summary>
    public abstract void Validate();

    /// <summary>Takes the column map of the result's header, before the first row.</summary>
    /// <param name="reader">The reader, not positioned on a row yet.</param>
    /// <exception cref="System.InvalidOperationException">The header does not fit the result type.</exception>
    public abstract void Begin(DbDataReader reader);

    /// <summary>Reads the current row.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <returns>A new instance.</returns>
    public abstract TResult Read(DbDataReader reader);
}
