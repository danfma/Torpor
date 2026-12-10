using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <see cref="ClrIdentity"/> over types the compiler could not bind: the type argument an unbound
/// generic leaves out has no namespace, a name that does not exist is in the global one, and
/// both still get a key.
/// </summary>
public sealed class ClrIdentityTests
{
    [Test]
    [Arguments("System.Collections.Generic.List<>", "System.Collections.Generic.List`1<T>")]
    [Arguments(
        "System.Collections.Generic.Dictionary<,>",
        "System.Collections.Generic.Dictionary`2<TKey,TValue>"
    )]
    [Arguments(
        "System.Collections.Generic.List<Missing>",
        "System.Collections.Generic.List`1<<global namespace>.Missing>"
    )]
    [Arguments("Missing", "<global namespace>.Missing")]
    [Arguments("Missing<int>", "<global namespace>.Missing`1<System.Int32>")]
    [Arguments(
        "System.Collections.Generic.List<string?>",
        "System.Collections.Generic.List`1<System.String>"
    )]
    public async Task ATypeGetsAKeyWhetherOrNotItBinds(string written, string key)
    {
        await Assert.That(ClrIdentity.KeyOf(TypeOf(written))).IsEqualTo(key);
    }

    /// <summary>The type a <c>typeof</c> of the written text names, bound or not.</summary>
    private static ITypeSymbol TypeOf(string written)
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(
            $"public static class Probe {{ public static System.Type Type = typeof({written}); }}"
        );

        var tree = compilation.SyntaxTrees.Single();

        var type = tree.GetRoot().DescendantNodes().OfType<TypeOfExpressionSyntax>().Single().Type;

        return compilation.GetSemanticModel(tree).GetTypeInfo(type).Type!;
    }
}
