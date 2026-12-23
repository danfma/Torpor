using System.Collections.Generic;
using System.Linq;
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
/// <param name="elementCollections">The writer of each element collection, which probes its own accessors.</param>
/// <param name="constructors">
/// The constructors to probe when the class builds instances of several types, as a hierarchy does
/// (ADR-0034); <see langword="null"/> when it builds the mapped entity alone.
/// </param>
internal sealed class MappingVerificationWriter(
    CodeWriter code,
    EntityMap map,
    string contract,
    IReadOnlyList<IMemberWriter> members,
    IReadOnlyList<ICollectionWriter> collections,
    IReadOnlyList<ElementCollectionMemberWriter>? elementCollections = null,
    IReadOnlyList<ConstructorProbe>? constructors = null
)
{
    private const string ProblemsParameter = $"{GeneratedSyntax.StringList} problems";

    private const string ReportFailure =
        "problems.Add(member + \" failed: \" + exception.GetType().Name + \": \" + exception.Message);";

    private const string ReportMissing = "problems.Add(member + \" not found\");";

    private const string ProbeFieldSignature =
        $"private static void {ProbeField}({ProblemsParameter}, string member, {GeneratedSyntax.Action} probe)";

    private const string ProbeReferenceSignature =
        $"private static void {ProbeReference}({ProblemsParameter}, string member, {GeneratedSyntax.Func}<string?> probe)";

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
        var entity = GeneratedSyntax.Literal(map.EntityDisplayName);
        var mismatch = TorporRuntime.MappingMismatchException;

        code.Lines(VerifySummary);
        code.Open($"static void {contract}.Verify()");
        code.Line($"var problems = new {GeneratedSyntax.StringList}();");
        code.Line();
        WriteConstructorProbes();

        foreach (var member in members)
        {
            member.WriteVerification(code);
        }

        foreach (var collection in collections)
        {
            collection.WriteVerification(code);
        }

        if (elementCollections is not null)
        {
            foreach (var element in elementCollections)
            {
                element.WriteVerification(code);
            }
        }

        code.Line();
        code.Open("if (problems.Count > 0)");
        code.Line($"throw new {mismatch}({entity}, problems);");
        code.Close();
        code.Close();
    }

    private void WriteConstructorProbes()
    {
        if (constructors is null)
        {
            code.Line($"{ProbeConstructor}(problems, {ConstructorOf(map.EntityName)});");

            return;
        }

        foreach (var constructor in constructors)
        {
            var probe = $"static () => _ = {AccessorsClass}.{constructor.Accessor}()";

            code.Line(
                $"{ProbeConstructor}(problems, {ConstructorOf(constructor.EntityName)}, {probe});"
            );
        }
    }

    private static string ConstructorOf(string entityName) =>
        GeneratedSyntax.Literal("parameterless constructor of " + entityName);

    public void WriteProbes()
    {
        // The constructor really runs: any exception is a problem, including NullReferenceException.
        var parameters = $"{ProblemsParameter}, string member";
        var construct = $"_ = {AccessorsClass}.{Instantiate}();";

        if (constructors is not null)
        {
            parameters += $", {GeneratedSyntax.Action} construct";
            construct = "construct();";
        }

        code.Open($"private static void {ProbeConstructor}({parameters})");
        code.Open("try");
        code.Line(construct);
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

        if (members.OfType<ReferenceMemberWriter>().Any())
        {
            WriteReferenceProbe();
        }
    }

    /// <summary>
    /// The helper of the reference type probes (ADR-0022): a probe answers the problem it found, or
    /// nothing; an accessor that does not resolve is reported like any other.
    /// </summary>
    private void WriteReferenceProbe()
    {
        code.Line();
        code.Open(ProbeReferenceSignature);
        code.Open("try");
        code.Open("if (probe() is { } problem)");
        code.Line("problems.Add(problem);");
        code.Close();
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

/// <summary>A constructor a startup probe runs: the accessor that calls it and the class it builds.</summary>
internal sealed record ConstructorProbe(string EntityName, string Accessor);
