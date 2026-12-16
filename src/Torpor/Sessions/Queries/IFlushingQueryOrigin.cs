using Torpor.Sessions.Flushing;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A query origin that flushes pending unit-of-work changes before running a statement (ADR-0006,
/// Decisions 9 and 12; ADR-0033): only <see cref="Session"/> implements it. Origins without pending
/// writes (a stateless session or <see cref="UnflushedOrigin"/>) run statements directly without
/// flush hooks.
/// </summary>
internal interface IFlushingQueryOrigin : IQueryOrigin
{
    /// <summary>Gets the session as its flush policy sees it.</summary>
    IFlushTarget Flushing { get; }

    /// <summary>Picks how a statement of <paramref name="kind"/> is flushed, by the current mode and transaction.</summary>
    /// <param name="kind">How the statement returns its result.</param>
    /// <returns>The execution.</returns>
    QueryExecution ExecutionFor(StatementKind kind);
}
