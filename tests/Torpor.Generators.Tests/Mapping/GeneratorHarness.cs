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

    /// <summary>The infrastructure compilation, referencing the given domain assembly.</summary>
    public static CSharpCompilation CompilationAgainst(
        MetadataReference domain,
        params string[] sources
    ) => Create(sources, [.. Framework, TorporReference, domain]);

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

    /// <summary>The <c>Shop</c> domain as MSBuild hands it to the infrastructure: metadata only.</summary>
    public static MetadataReference CompileReferenceAssembly(
        string source,
        bool withLazyRef = true,
        params MetadataReference[] references
    ) =>
        MetadataReference.CreateFromImage(
            EmitDomain(
                source,
                new EmitOptions(metadataOnly: true, includePrivateMembers: false),
                withLazyRef,
                references
            )
        );

    /// <summary>The <c>Shop</c> domain as it runs: a full image, private members and IL included.</summary>
    public static byte[] CompileDomainAssembly(string source) =>
        EmitDomain(source, new EmitOptions());

    /// <summary>Emits a compilation to memory; throws with its diagnostics when it fails.</summary>
    public static byte[] Emit(Compilation compilation, EmitOptions? options = null)
    {
        using var image = new MemoryStream();

        var emitted = compilation.Emit(image, options: options);

        if (!emitted.Success)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, emitted.Diagnostics)
            );
        }

        return image.ToArray();
    }

    private static byte[] EmitDomain(
        string source,
        EmitOptions options,
        bool withLazyRef = true,
        MetadataReference[]? references = null
    )
    {
        var domain = CSharpCompilation.Create(
            "Shop",
            [CSharpSyntaxTree.ParseText(source, ParseOptions)],
            [.. Framework, .. references ?? []],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        if (!withLazyRef)
        {
            return Emit(domain, options);
        }

        // Torpor.Domain runs in the domain's own build, so the infrastructure sees its LazyRef.
        CSharpGeneratorDriver
            .Create(
                [new Torpor.Domain.LazyLoading.LazyRefGenerator().AsSourceGenerator()],
                parseOptions: ParseOptions
            )
            .RunGeneratorsAndUpdateCompilation(domain, out var generated, out _);

        return Emit(generated, options);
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
