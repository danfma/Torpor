namespace Torpor.Sessions.Tracking;

/// <summary>
/// What the statement of <see cref="LockMode.Force"/> reported, in the terms its kind of version
/// reports it: the rows a counter's update affected, or the version a generated one returned, none
/// when no row matched. The tracker reads the one that fits its version and owns the stale rule.
/// </summary>
internal readonly struct IncrementOutcome
{
    private IncrementOutcome(int affected, uint? returned)
    {
        Affected = affected;
        Returned = returned;
    }

    /// <summary>Gets the rows a counter's update affected, as the driver reports them.</summary>
    public int Affected { get; }

    /// <summary>Gets the version a generated version's update returned; <see langword="null"/> when no row matched.</summary>
    public uint? Returned { get; }

    /// <summary>Reports a counter's update.</summary>
    /// <param name="affected">The rows it affected.</param>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome ByRows(int affected) => new(affected, null);

    /// <summary>Reports a generated version's update.</summary>
    /// <param name="returned">The version it returned, or <see langword="null"/> when no row matched.</param>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome ByVersion(uint? returned) => new(0, returned);
}
