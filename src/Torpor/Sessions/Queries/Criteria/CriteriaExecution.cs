using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// One execution of a criteria, resolved when it runs (ADR-0032, Decision 3): the mode its rows are
/// read in and its fetches, which read in the same mode (Decision 4).
/// </summary>
/// <param name="Mode">How the execution tracks the entities it reads, and whether it promotes.</param>
/// <param name="Fetches">The fetches, in call order; empty when the criteria fetches nothing.</param>
internal readonly record struct CriteriaExecution(ReadMode Mode, FetchedAssociation[] Fetches);
