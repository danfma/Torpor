using System.Threading.Tasks;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Which trees are <c>MappingGenerator</c>'s output: the driver's
/// <c>&lt;base&gt;/&lt;generator assembly&gt;/&lt;generator type&gt;/&lt;hint name&gt;</c>, on either separator.
/// </summary>
public sealed class TorporOutputTests
{
    [Test]
    [Arguments("Torpor.Generators/Torpor.Generators.MappingGenerator/LedgerMapping.g.cs", true)]
    [Arguments(
        "/src/obj/generated/Torpor.Generators/Torpor.Generators.MappingGenerator/LedgerMapping.g.cs",
        true
    )]
    [Arguments(
        @"C:\src\obj\generated\Torpor.Generators\Torpor.Generators.MappingGenerator\LedgerMapping.g.cs",
        true
    )]
    [Arguments("Other/Torpor.Generators.MappingGenerator/LedgerMapping.g.cs", false)]
    [Arguments("Torpor.Generators/Other.Generator/LedgerMapping.g.cs", false)]
    [Arguments("Torpor.Generators.MappingGenerator/LedgerMapping.g.cs", false)]
    [Arguments("src/LedgerSnapshot.cs", false)]
    [Arguments("LedgerSnapshot.cs", false)]
    [Arguments("", false)]
    public async Task RecognisesTheGeneratorsOutputPath(string path, bool generated)
    {
        var tree = CSharpSyntaxTree.ParseText("class C { }", path: path);

        await Assert.That(TorporOutput.Contains(tree)).IsEqualTo(generated);
    }
}
