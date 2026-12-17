namespace Torpor.Sessions.Tracking;

/// <summary>
/// The mode of one read call, resolved once per call (the query's flag, else the session's
/// <c>DefaultReadOnly</c>) and passed as a value, so a row costs one comparison (ADR-0032,
/// Decision 3): how the call tracks the rows it adds, and whether a hit on a read-only instance
/// makes that instance writable (Decision 5).
/// </summary>
/// <remarks>
/// A mode is made by a factory, never by <c>default</c>: <see cref="Explicit"/> and
/// <see cref="Implicit"/> for the reads that load rows, and <see cref="NoPromotion"/> for a call
/// that tracks writable and promotes nothing: an explicit lock of an instance, explicit version
/// increments, and the initial placeholder of deferred native SQL rows (<c>EntityRows</c>) before
/// <c>Prepare</c> resolves the call's mode.
/// </remarks>
internal readonly record struct ReadMode
{
    // Private, so only the factories build a mode: a read-only one never promotes.
    private ReadMode(EntityTracking tracking, bool promotes)
    {
        Tracking = tracking;
        Promotes = promotes;
    }

    /// <summary>Gets how the rows the call adds are tracked.</summary>
    public EntityTracking Tracking { get; }

    /// <summary>
    /// Gets whether an identity-map hit on a read-only loaded instance promotes it: only a writable
    /// read the application asked for (<c>Get</c>, a query it runs, that query's fetches) does.
    /// </summary>
    public bool Promotes { get; }

    /// <summary>
    /// The mode of a call that tracks writable and promotes nothing: <c>Lock(entity, …)</c> and
    /// <c>IncrementVersion</c>, which are given an instance and refuse a read-only one when a write
    /// is needed (Decision 6), and the initial placeholder of deferred <c>EntityRows</c> until
    /// <c>Prepare</c> resolves the call's mode. The same mode as <c>Implicit(false)</c>.
    /// </summary>
    /// <returns>The mode.</returns>
    public static ReadMode NoPromotion => new(EntityTracking.Writable, false);

    /// <summary>
    /// The mode of a read the application asked for: <c>Get</c>, a query it runs, and that query's
    /// fetches. A writable one promotes the read-only instances it meets.
    /// </summary>
    /// <param name="readOnly">Whether the call reads read-only.</param>
    /// <returns>The mode.</returns>
    public static ReadMode Explicit(bool readOnly) =>
        readOnly ? new(EntityTracking.ReadOnly, false) : new(EntityTracking.Writable, true);

    /// <summary>
    /// The mode of a load the application did not ask for by instance: a lazy or batched collection
    /// load, <c>Initialize</c>, and the association <c>Get(id, association)</c> initializes. It
    /// never promotes (ADR-0032, Decision 5).
    /// </summary>
    /// <param name="readOnly">Whether the call reads read-only: the session's default.</param>
    /// <returns>The mode.</returns>
    public static ReadMode Implicit(bool readOnly) =>
        new(readOnly ? EntityTracking.ReadOnly : EntityTracking.Writable, false);
}
