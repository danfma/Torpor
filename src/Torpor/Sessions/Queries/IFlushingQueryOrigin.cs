using Torpor.Sessions.Flushing;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A query origin that flushes pending unit-of-work changes when
/// <see cref="IQueryOrigin.ExecutionFor"/> selects a flushing execution (ADR-0006, Decisions 9 and
/// 12; ADR-0033): only <see cref="Session"/> implements it. Origins without pending writes (a
/// stateless session or <see cref="UnflushedOrigin"/>) answer <see cref="ExecuteOnly.Instance"/>
/// from <see cref="IQueryOrigin.ExecutionFor"/>.
/// </summary>
internal interface IFlushingQueryOrigin : IQueryOrigin
{
    /// <summary>Gets the session as its flush policy sees it.</summary>
    IFlushTarget Flushing { get; }
}
