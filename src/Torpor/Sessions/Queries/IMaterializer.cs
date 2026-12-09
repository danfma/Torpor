using System.Data.Common;

namespace Torpor.Sessions.Queries;

/// <summary>
/// What a <see cref="QueryCommand"/> builds from the rows it reads: one materializer per result
/// cardinality (ADR-0006, Decision 12). It works on rows already read, so its failures are
/// client-side: they never trigger the statement's failure reaction.
/// </summary>
/// <remarks>
/// Implementations are mutable structs passed by value to <see cref="QueryCommand"/>, which keeps
/// its own copy for the whole execution, so taking a row allocates nothing.
/// </remarks>
/// <typeparam name="TResult">The result of the execution.</typeparam>
internal interface IMaterializer<out TResult>
{
    /// <summary>Gets the result, once the command stopped reading.</summary>
    /// <remarks>
    /// The command reads it once, after the reader closed, and it may throw: a materializer that
    /// finishes its work there (a locked read throws the <see cref="StaleObjectStateException"/> it
    /// recorded while taking rows, ADR-0020, Decision 5) reports it from here, so no statement runs
    /// on a reader still open. Such a failure is client-side, like <see cref="Take"/>'s.
    /// </remarks>
    TResult Result { get; }

    /// <summary>
    /// Prepares the execution once the command executed, before the first row is read, so it runs
    /// even for an empty result: a materializer resolves or validates its column map here
    /// (ADR-0006, Decisions 8 and 12). Its failures are client-side, like <see cref="Take"/>'s.
    /// </summary>
    /// <param name="reader">The reader, not positioned on a row yet.</param>
    void Begin(DbDataReader reader);

    /// <summary>Takes the row the reader is positioned on.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <returns>Whether the command reads another row.</returns>
    bool Take(DbDataReader reader);
}
