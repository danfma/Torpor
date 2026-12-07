using System.Reflection;
using System.Threading.Tasks;
using Torpor.Domain.LazyLoading;
using Torpor.Generators.Mapping;

namespace Torpor.Generators.Tests.Domain;

/// <summary>
/// The layout contract shared by the domain and infrastructure generators (ADR-0008, Decision 2).
/// It is linked into both assemblies as a file, so each is read through reflection.
/// </summary>
public sealed class LazyRefLayoutTests
{
    [Test]
    [Arguments(typeof(MappingGenerator))]
    [Arguments(typeof(LazyRefGenerator))]
    public async Task TheArityAndTheSuffixOfTheMetadataNameAgree(System.Type generator)
    {
        var layout = generator.Assembly.GetType("Torpor.Layout.LazyRefLayout")!;

        var typeName = Constant(layout, "TypeName");
        var arity = Constant(layout, "Arity");
        var metadataName = Constant(layout, "MetadataName");

        await Assert.That(metadataName).IsEqualTo($"{typeName}`{arity}");
    }

    private static object? Constant(System.Type layout, string name) =>
        layout.GetField(name, BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue();
}
