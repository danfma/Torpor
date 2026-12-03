namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The only place that names runtime types of the <c>Torpor</c> package used by generated code.
/// Generator and runtime ship in the same package (ADR-0003), so a rename there must be mirrored here.
/// </summary>
internal static class TorporRuntime
{
    public const string MappingMismatchException =
        "global::Torpor.Mapping.MappingMismatchException";

    public const string ValueConverter = "global::Torpor.Mapping.Conversion.IValueConverter";
}
