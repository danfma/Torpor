namespace Ordering.Benchmarks;

/// <summary>
/// The change every load-modify-flush makes: the notes flip between two values, so each run writes
/// exactly one changed column whatever state the previous run left. Linked into each baseline
/// project, so every library makes the same change.
/// </summary>
/// <remarks>
/// Linked source with no project of its own: <c>Ordering.Benchmarks</c> names the benchmark suite of
/// the Ordering sample, and each assembly that links the file gets its own internal copy.
/// </remarks>
internal static class OrderNotes
{
    public const string First = "Leave at the front desk";
    public const string Second = "Ring the bell twice";

    /// <summary>What the native <c>UPDATE</c> benchmark stores: the same value every run.</summary>
    public const string Stamped = "Stamped by a native command";

    public static string Next(string? current) => current == First ? Second : First;
}
