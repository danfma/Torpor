using System.Collections.Generic;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the startup verification of one persistence class: <c>Verify()</c>, which checks that the
/// constructor and every mapped member exist with the declared types, and the probes it calls.
/// </summary>
/// <param name="code">Where the code is written, inside the persistence class.</param>
/// <param name="map">The mapping being verified.</param>
/// <param name="contract">The closed runtime contract, the prefix of the explicit implementation.</param>
/// <param name="members">The writer of each member, which probes the member's own accessors.</param>
/// <param name="collections">The writer of each collection, which probes its own accessors.</param>
internal sealed class MappingVerificationWriter(
    CodeWriter code,
    EntityMap map,
    string contract,
    IReadOnlyList<IMemberWriter> members,
    IReadOnlyList<ICollectionWriter> collections
)
{
    private const string ProblemsParameter = $"{GeneratedSyntax.StringList} problems";

    private const string ReportFailure =
        "problems.Add(member + \" failed: \" + exception.GetType().Name + \": \" + exception.Message);";

    private const string ReportMissing = "problems.Add(member + \" not found\");";

    private const string ProbeFieldSignature =
        $"private static void {ProbeField}({ProblemsParameter}, string member, {GeneratedSyntax.Action} probe)";

    private static readonly string[] VerifySummary =
    [
        "/// <summary>",
        "/// Checks at startup that the constructor and every field named by the mapping exist with the",
        "/// declared types; the build cannot, because private members are not in reference assemblies.",
        "/// </summary>",
        $"/// <exception cref=\"{TorporRuntime.MappingMismatchException}\">A member does not match.</exception>",
    ];

    public void WriteVerify()
    {
        var constructor = "parameterless constructor of " + map.EntityName;
        var entity = GeneratedSyntax.Literal(map.EntityDisplayName);
        var mismatch = TorporRuntime.MappingMismatchException;

        code.Lines(VerifySummary);
        code.Open($"static void {contract}.Verify()");
        code.Line($"var problems = new {GeneratedSyntax.StringList}();");
        code.Line();
        code.Line($"{ProbeConstructor}(problems, {GeneratedSyntax.Literal(constructor)});");

        foreach (var member in members)
        {
            member.WriteVerification(code);
        }

        foreach (var collection in collections)
        {
            collection.WriteVerification(code);
        }

        code.Line();
        code.Open("if (problems.Count > 0)");
        code.Line($"throw new {mismatch}({entity}, problems);");
        code.Close();
        code.Close();
    }

    public void WriteProbes()
    {
        // The constructor really runs: any exception is a problem, including NullReferenceException.
        code.Open($"private static void {ProbeConstructor}({ProblemsParameter}, string member)");
        code.Open("try");
        code.Line($"_ = {AccessorsClass}.{Instantiate}();");
        code.Close();
        code.Open($"catch ({GeneratedSyntax.MissingMemberException})");
        code.Line(ReportMissing);
        code.Close();
        code.Open($"catch ({GeneratedSyntax.Exception} exception)");
        code.Line(ReportFailure);
        code.Close();
        code.Close();
        code.Line();

        // Field probes pass a null instance: NullReferenceException means the accessor resolved.
        code.Open(ProbeFieldSignature);
        code.Open("try");
        code.Line("probe();");
        code.Close();
        code.Open($"catch ({GeneratedSyntax.NullReferenceException})");
        code.Line("// The accessor resolved; only the null probe instance failed.");
        code.Close();
        code.Open($"catch ({GeneratedSyntax.MissingMemberException})");
        code.Line(ReportMissing);
        code.Close();
        code.Open($"catch ({GeneratedSyntax.Exception} exception)");
        code.Line(ReportFailure);
        code.Close();
        code.Close();
    }
}
