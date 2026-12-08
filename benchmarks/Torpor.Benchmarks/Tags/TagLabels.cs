namespace Torpor.Benchmarks.Tags;

/// <summary>
/// The change every unversioned write makes: the label flips between two values, so each run writes
/// exactly one changed column whatever state the previous run left (the counterpart of the notes of
/// the orders).
/// </summary>
public static class TagLabels
{
    public const string First = "Fragile";
    public const string Second = "Keep upright";

    public static string Next(string current) => current == First ? Second : First;
}
