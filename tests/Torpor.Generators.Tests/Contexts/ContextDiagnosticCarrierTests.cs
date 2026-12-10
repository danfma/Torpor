using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections.Reading;
using Torpor.Generators.Tests.Mapping;

namespace Torpor.Generators.Tests.Contexts;

public sealed class ContextDiagnosticCarrierTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ANullSpanProducesALocationlessDiagnostic(bool withLocator)
    {
        var descriptor = new DiagnosticDescriptor(
            "TORPTEST",
            "Missing source span",
            "Missing span for {0}",
            "Torpor",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        var carried = PipelineDiagnostic.OfSpan(descriptor, null, EquatableArray.From(["Dto"]));

        var diagnostic = withLocator
            ? carried.ToDiagnostic(new SourceLocator(ContextHarness.Compilation()))
            : carried.ToDiagnostic();

        await Assert.That(diagnostic.Location).IsSameReferenceAs(Location.None);
        await Assert.That(diagnostic.Id).IsEqualTo("TORPTEST");

        await Assert
            .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo("Missing span for Dto");

        await Assert.That(carried.IsBlocking).IsTrue();
    }

    [Test]
    [Arguments("private sealed class Dto;", "TORP0048")]
    [Arguments("public abstract class Dto;", "TORP0049")]
    [Arguments("public sealed class Dto { private Dto() { } }", "TORP0050")]
    [Arguments("public struct Dto;", "TORP0051")]
    [Arguments(
        "public sealed class Dto { public Dto(int x) { } public Dto(string x) { } }",
        "TORP0052"
    )]
    [Arguments(
        "public sealed class Dto { public int X { get; set; } public int x { get; set; } }",
        "TORP0053"
    )]
    [Arguments(
        "#nullable disable\npublic sealed class Dto { public string Name { get; set; } }",
        "TORP0054"
    )]
    [Arguments(
        "public sealed class Dto { protected required string Name { get; set; } }",
        "TORP0055"
    )]
    public async Task AProjectionFindingUsesTheSameCarrierAtTheContextReturnType(
        string dto,
        string id
    )
    {
        var source = ContextSources.PersistenceFile(
            $$"""
            public partial class ReportRepository
            {
                {{dto}}
                public partial ValueTask<Dto?> Read();
            }
            """
        );

        var compilation = ContextHarness.Compilation(source);
        var tree = GeneratorHarness.SourceTrees(compilation).Last();

        var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var anchor = SourceAnchor.Of(method.ReturnType);
        var reader = new ProjectedTypeReader(compilation, SourceSpan.Of(method.ReturnType)!);

        _ = reader.Read(
            compilation.GetTypeByMetadataName("Shop.Persistence.ReportRepository+Dto")!
        );

        var original = reader.Diagnostics.Single(diagnostic => diagnostic.Descriptor.Id == id);

        await Assert.That(() => original.ToDiagnostic()).Throws<System.InvalidOperationException>();

        var carried = original.At(anchor);
        var located = carried.ToDiagnostic();

        await Assert.That(located.Id).IsEqualTo(id);
        await Assert.That(located.Location.SourceTree).IsSameReferenceAs(tree);
        await Assert.That(located.Location.SourceSpan).IsEqualTo(method.ReturnType.Span);

        await Assert
            .That(located.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                original
                    .ToDiagnostic(new SourceLocator(compilation))
                    .GetMessage(CultureInfo.InvariantCulture)
            );

        await Assert.That(carried.Span is null).IsTrue();

        await Assert.That(carried.Equals(original.At(SourceAnchor.Of(method.ReturnType)))).IsTrue();

        var replaced = CSharpSyntaxTree.ParseText(tree.GetText());

        await Assert
            .That(carried.Equals(original.At(new SourceAnchor(replaced, method.ReturnType.Span))))
            .IsFalse();
    }
}
