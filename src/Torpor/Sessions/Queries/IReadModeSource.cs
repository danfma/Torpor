using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Resolves how tracked reads track their rows (ADR-0032, Decision 3): only a tracked session
/// reads entities into an identity map or promotes read-only entries.
/// </summary>
internal interface IReadModeSource
{
    /// <summary>
    /// Gets the mode of an implicit read, the one resolver of it (ADR-0032, Decision 3): a lazy or
    /// batched collection load, <c>Initialize</c>, or an association a <c>Get</c> initializes, in the
    /// session's <c>DefaultReadOnly</c> mode as it stands when the read runs, promoting nothing
    /// (Decisions 1 and 5).
    /// </summary>
    ReadMode ImplicitReadMode { get; }

    /// <summary>
    /// Resolves the mode of an explicit read, the one resolver of it (ADR-0032, Decision 3): a
    /// <c>Get</c>, or a query the application runs with its fetches, in the query's own mode when it
    /// gives one and in the session's <c>DefaultReadOnly</c> mode as it stands when the read runs
    /// otherwise (Decision 1); a writable one promotes the read-only instances it meets (Decision 5).
    /// </summary>
    /// <param name="readOnly">The query's own mode, or <see langword="null"/> when it gives none.</param>
    /// <returns>The read's mode.</returns>
    ReadMode ExplicitReadMode(bool? readOnly);
}
