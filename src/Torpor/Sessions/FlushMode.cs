namespace Torpor.Sessions;

/// <summary>
/// When a session writes its pending changes on its own, besides an explicit
/// <see cref="ISession.Flush"/> (ADR-0006, Decision 9). NHibernate's names; <c>Always</c> is not
/// offered, because Torpor's <see cref="Auto"/> already flushes before every native statement.
/// </summary>
public enum FlushMode
{
    /// <summary>
    /// The default. Flushes before every native query or command, and before a commit. Inside the
    /// user's transaction the flush joins it. Without one, a query or command that has changes to
    /// write runs the flush and the statement in one implicit transaction, committed when the call
    /// succeeds and rolled back, with every change pending again, when it fails.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Flushes before a commit only: native queries and commands do not see the pending changes.
    /// </summary>
    Commit = 1,

    /// <summary>
    /// Never flushes on its own, not even at commit: the changes stay pending until an explicit
    /// <see cref="ISession.Flush"/>.
    /// </summary>
    Manual = 2,
}
