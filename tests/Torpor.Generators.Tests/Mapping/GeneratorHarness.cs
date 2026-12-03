using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Torpor.Generators.Mapping;
using Torpor.Mapping;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Runs <see cref="MappingGenerator"/> the way MSBuild does: the infrastructure compilation
/// references the domain through its reference assembly, where private members of classes are gone.
/// </summary>
internal static class GeneratorHarness
{
    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    private static readonly ImmutableArray<MetadataReference> Framework =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)),
    ];

    private static readonly Lazy<MetadataReference> DomainReference = new(() =>
        CompileReferenceAssembly(ShopSources.Domain)
    );

    private static readonly MetadataReference TorporReference = MetadataReference.CreateFromFile(
        typeof(ClassMapping<>).Assembly.Location
    );

    /// <summary>The infrastructure compilation, referencing the shop domain's reference assembly.</summary>
    public static CSharpCompilation Compilation(params string[] sources) =>
        Create(sources, [.. Framework, TorporReference, DomainReference.Value]);

    /// <summary>A compilation whose domain comes from <paramref name="sources"/> too.</summary>
    public static CSharpCompilation CompilationWithDomainSources(params string[] sources) =>
        Create(sources, [.. Framework, TorporReference]);

    public static GeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create(
            [new MappingGenerator().AsSourceGenerator()],
            parseOptions: ParseOptions,
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true
            )
        );

    public static (GeneratorDriverRunResult Run, Compilation Output) Run(params string[] sources)
    {
        var driver = Driver()
            .RunGeneratorsAndUpdateCompilation(Compilation(sources), out var output, out _);

        return (driver.GetRunResult(), output);
    }

    public static MetadataReference CompileReferenceAssembly(string source)
    {
        var domain = CSharpCompilation.Create(
            "Shop",
            [CSharpSyntaxTree.ParseText(source, ParseOptions)],
            Framework,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        using var image = new MemoryStream();

        var emitted = domain.Emit(
            image,
            options: new EmitOptions(metadataOnly: true, includePrivateMembers: false)
        );

        if (!emitted.Success)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, emitted.Diagnostics)
            );
        }

        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static CSharpCompilation Create(
        string[] sources,
        ImmutableArray<MetadataReference> references
    ) =>
        CSharpCompilation.Create(
            "Shop.Persistence",
            sources.Select(
                (source, index) =>
                    CSharpSyntaxTree.ParseText(source, ParseOptions, $"Source{index}.cs")
            ),
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );
}
