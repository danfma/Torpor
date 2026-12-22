using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// A generator exception removes every generated file of the assembly, so a hierarchy a developer
/// is half way through typing must end in diagnostics, never in one, nor in code that does not compile.
/// </summary>
public sealed class TphHalfTypedSourceTests
{
    [Test]
    [Arguments("DiscriminatorValue(\"credit\");", "")]
    [Arguments("DiscriminatorValue(\"credit\");", "DiscriminatorValue();")]
    [Arguments("DiscriminatorValue(\"credit\");", "DiscriminatorValue(\"credit\"")]
    [Arguments("DiscriminatorValue(\"debit\");", "DiscriminatorValue(\"credit\");")]
    [Arguments("DiscriminatorValue(\"debit\");", "DiscriminatorValue(3);")]
    [Arguments("Discriminator<string>(\"kind\");", "")]
    [Arguments("Discriminator<string>(\"kind\");", "Discriminator<string>();")]
    [Arguments("Discriminator<string>(\"kind\");", "Discriminator<>(\"kind\");")]
    [Arguments("Discriminator<string>(\"kind\");", "Discriminator<Nope>(\"kind\");")]
    [Arguments("Id<Guid>(\"_id\").Column(\"id\");", "")]
    [Arguments("Field<string>(\"_code\").Column(\"credit_code\");", "Field<string>(\"_nope\");")]
    [Arguments("Field<string>(\"_code\").Column(\"credit_code\");", "Field<string>(")]
    [Arguments("Column(\"debit_code\")", "Column(\"credit_code\")")]
    [Arguments("Column(\"debit_code\")", "Column(\"id\")")]
    [Arguments("Field<int>(\"_installments\")", "Version<int>(\"_installments\")")]
    [Arguments("Field<int>(\"_installments\")", "Id<int>(\"_installments\")")]
    [Arguments("AsInteger()", "AsNativeEnum(\"\")")]
    [Arguments("SubclassMapping<Debit>", "SubclassMapping<Nope>")]
    [Arguments("SubclassMapping<Debit>", "SubclassMapping<Credit>")]
    [Arguments("SubclassMapping<Debit>", "SubclassMapping<Entry>")]
    [Arguments("SubclassMapping<Movement>", "SubclassMapping<Channel>")]
    public async Task ABrokenMappingEndsInDiagnostics(string written, string typed)
    {
        await AssertHandled(
            TphEmissionSources.LedgerDomain,
            Replaced(TphEmissionSources.LedgerMappings, written, typed)
        );
    }

    [Test]
    [Arguments("private string _code = \"\";", "")]
    [Arguments("public sealed class Debit : Movement", "public sealed class Debit")]
    [Arguments("public sealed class Marker : Entry { }", "public sealed class Marker { }")]
    [Arguments(
        "public sealed class Marker : Entry { }",
        "public sealed class Marker : Entry { public Marker(int value) { } }"
    )]
    [Arguments("public sealed class Marker : Entry { }", "public class Marker<T> : Entry { }")]
    public async Task AnUnfinishedDomainEndsInDiagnostics(string written, string typed)
    {
        await AssertHandled(
            Replaced(TphEmissionSources.LedgerDomain, written, typed),
            TphEmissionSources.LedgerMappings
        );
    }

    private static string Replaced(string source, string written, string typed)
    {
        if (!source.Contains(written, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The source has no '{written}'.");
        }

        return source.Replace(written, typed, StringComparison.Ordinal);
    }

    private static async Task AssertHandled(string domain, string mappings)
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(domain),
            mappings
        );

        var run = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _)
            .GetRunResult();

        await Assert.That(run.Results.Single().Exception).IsNull();

        await Assert
            .That(
                string.Join(
                    Environment.NewLine,
                    output
                        .GetDiagnostics()
                        .Where(diagnostic =>
                            diagnostic.Severity == DiagnosticSeverity.Error
                            && diagnostic.Location.SourceTree is { } tree
                            && run.GeneratedTrees.Contains(tree)
                        )
                )
            )
            .IsEmpty();
    }
}
