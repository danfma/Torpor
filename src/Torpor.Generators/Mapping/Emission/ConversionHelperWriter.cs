using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>Writes the helpers through which a persistence calls its value converters.</summary>
internal static class ConversionHelperWriter
{
    private const string ToProviderSignature =
        $"private static TProvider {ToProvider}<TConverter, TDomain, TProvider>(TDomain value)";

    /// <summary>
    /// Writes both helpers, the read one under <paramref name="fromProvider"/> for a class that may
    /// declare a member of its usual name.
    /// </summary>
    public static void Write(CodeWriter code, string fromProvider = FromProvider)
    {
        // Converters may implement their static members explicitly, so they are called through
        // the interface constraint rather than by name.
        code.Line(
            $"private static TDomain {fromProvider}<TConverter, TDomain, TProvider>(TProvider value)"
        );

        WriteConstraints(code);
        code.Line("    TConverter.FromProvider(value);");
        code.Line();
        code.Line(ToProviderSignature);
        WriteConstraints(code);
        code.Line("    TConverter.ToProvider(value);");
    }

    private static void WriteConstraints(CodeWriter code)
    {
        code.Line("    where TDomain : notnull");
        code.Line("    where TProvider : notnull");
        code.Line($"    where TConverter : {TorporRuntime.ValueConverter}<TDomain, TProvider> =>");
    }
}
