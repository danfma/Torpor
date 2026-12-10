namespace Torpor.Sessions.Tracking;

/// <summary>
/// What the statement of <see cref="LockMode.Force"/> reported, in the terms its kind of version
/// reports it: the rows a counter's update affected, or the version a generated one returned (none
/// when no row matched), or that the statement's result could not be read as a version. The tracker
/// reads the one that fits its version and owns the stale rule and the contract violations.
/// </summary>
internal readonly struct IncrementOutcome
{
    private IncrementOutcome(IncrementOutcomeKind kind, int affected, uint? returned)
    {
        Kind = kind;
        Affected = affected;
        Returned = returned;
    }

    /// <summary>Gets which of the three reports this is.</summary>
    public IncrementOutcomeKind Kind { get; }

    /// <summary>Gets the rows a counter's update affected, as the driver reports them.</summary>
    public int Affected { get; }

    /// <summary>Gets the version a generated version's update returned; <see langword="null"/> when no row matched.</summary>
    public uint? Returned { get; }

    /// <summary>Reports a counter's update.</summary>
    /// <param name="affected">The rows it affected.</param>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome ByRows(int affected) =>
        new(IncrementOutcomeKind.Rows, affected, null);

    /// <summary>Reports a generated version's update.</summary>
    /// <param name="returned">The version it returned, or <see langword="null"/> when no row matched (or its value was a database null).</param>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome ByVersion(uint? returned) =>
        new(IncrementOutcomeKind.Version, 0, returned);

    /// <summary>Reports a generated version's update whose result is not one column of the version's type.</summary>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome Unreadable() =>
        new(IncrementOutcomeKind.UnreadableVersion, 0, null);
}
