namespace Torpor.Sessions.Writes;

/// <summary>
/// What <see cref="WriteExecutionFactory"/> needs to know about one flush to pick its
/// <see cref="WriteExecution{TWrites}"/>.
/// </summary>
/// <param name="Several">Whether the flush has two or more writes.</param>
/// <param name="InTransaction">
/// Whether a transaction already surrounds the flush: the user's, or the implicit one the caller
/// asked for.
/// </param>
/// <param name="HasCheckedWrite">
/// Whether a write is an update or a delete, whose affected rows are checked (ADR-0019,
/// Decision 6, which amends ADR-0010, Decision 3). Only meaningful, and only worth computing, with several writes outside
/// a transaction and a factory whose <see cref="WriteExecutionFactory.NeedsCheckedWriteLookahead"/>
/// holds.
/// </param>
/// <param name="ReadsVersions">
/// Whether the session has an entity type with a database-generated version (ADR-0016), so the
/// execution must read the versions its writes return.
/// </param>
/// <param name="HasGroupedDelete">
/// Whether one command deletes several links (ADR-0035, Slice 5), whose returned rows are checked,
/// so it must run in a transaction even as the flush's only write.
/// </param>
internal readonly record struct FlushProfile(
    bool Several,
    bool InTransaction,
    bool HasCheckedWrite,
    bool ReadsVersions,
    bool HasGroupedDelete = false
);
