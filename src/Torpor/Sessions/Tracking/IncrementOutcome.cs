namespace Torpor.Sessions.Tracking;

/// <summary>
/// What the statement of <see cref="LockMode.Force"/> reported, in the terms its kind of version
/// reports it: the rows a counter's update affected, or the version a generated one returned, none
/// when no row matched, or that the statement returned no version column at all. The tracker reads
/// the one that fits its version and owns the stale rule and the contract violations.
/// </summary>
internal readonly struct IncrementOutcome
{
    private IncrementOutcome(int affected, uint? returned, bool hasVersionColumn)
    {
        Affected = affected;
        Returned = returned;
        HasVersionColumn = hasVersionColumn;
    }

    /// <summary>Gets the rows a counter's update affected, as the driver reports them.</summary>
    public int Affected { get; }

    /// <summary>Gets the version a generated version's update returned; <see langword="null"/> when no row matched.</summary>
    public uint? Returned { get; }

    /// <summary>Gets whether a generated version's statement returned its version column; <see langword="false"/> is a defect of the dialect.</summary>
    public bool HasVersionColumn { get; }

    /// <summary>Reports a counter's update.</summary>
    /// <param name="affected">The rows it affected.</param>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome ByRows(int affected) => new(affected, null, true);

    /// <summary>Reports a generated version's update.</summary>
    /// <param name="returned">The version it returned, or <see langword="null"/> when no row matched.</param>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome ByVersion(uint? returned) => new(0, returned, true);

    /// <summary>Reports a generated version's update that returned no version column.</summary>
    /// <returns>The outcome.</returns>
    public static IncrementOutcome WithoutVersionColumn() => new(0, null, false);
}
