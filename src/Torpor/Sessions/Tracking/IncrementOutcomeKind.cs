namespace Torpor.Sessions.Tracking;

/// <summary>Which report an <see cref="IncrementOutcome"/> is.</summary>
internal enum IncrementOutcomeKind : byte
{
    /// <summary>The rows a counter's update affected.</summary>
    Rows = 0,

    /// <summary>The version a generated version's update returned, or none.</summary>
    Version = 1,

    /// <summary>The result was not one non-null column of the version's type, so no version could be read: a defect of the dialect or the driver.</summary>
    UnreadableVersion = 2,
}
