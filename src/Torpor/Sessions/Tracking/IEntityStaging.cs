using System;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The staging protocol of one entity type's tracker (ADR-0006, Decision 9), as the entity
/// statement that owns a call's set sees it: open it before the first row, drop it when the call
/// fails, publish it when the call succeeded.
/// </summary>
internal interface IEntityStaging
{
    /// <summary>Opens the staging set of one query call.</summary>
    /// <exception cref="InvalidOperationException">
    /// A set is already open: a query of this entity type is still reading its rows. The open set
    /// is left as it is.
    /// </exception>
    void OpenStaging();

    /// <summary>Drops the open staging set, if any: its entities are never tracked.</summary>
    void DropStaged();

    /// <summary>
    /// Tracks every staged entity as loaded, all or nothing; the set is closed whatever happens.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// No set is open, or a staged key is tracked already; then nothing is published.
    /// </exception>
    void PublishStaged();
}
