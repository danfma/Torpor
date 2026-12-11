using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Torpor.Mapping;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Runs <see cref="MappingGenerator"/> the way MSBuild does: the infrastructure compilation
/// references the domain through its reference assembly, where private members of classes are gone.
/// </summary>
internal static class GeneratorHarness
{
    /// <summary>The file that names the shop's reference type, after the files the test gave.</summary>
    public const string DeclarationFile = "ReferenceType.cs";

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

    /// <summary>The infrastructure compilation, referencing the given domain assembly and naming the shop's reference type.</summary>
    public static CSharpCompilation CompilationAgainst(
        MetadataReference domain,
        params string[] sources
    ) => Create(sources, [.. Framework, TorporReference, domain]);

    /// <summary>The infrastructure compilation against the domain, naming the reference type only when <paramref name="declaration"/> is given.</summary>
    public static CSharpCompilation CompilationDeclaring(
        MetadataReference domain,
        string? declaration,
        params string[] sources
    ) => Create(sources, [.. Framework, TorporReference, domain], declaration);

    /// <summary>A compilation whose domain comes from <paramref name="sources"/> too; it names no reference type.</summary>
    public static CSharpCompilation CompilationWithDomainSources(params string[] sources) =>
        Create(sources, [.. Framework, TorporReference], declaration: null);

    /// <summary>The files the test gave, without the one the harness adds to name the reference type.</summary>
    public static IEnumerable<SyntaxTree> SourceTrees(Compilation compilation) =>
        compilation.SyntaxTrees.Where(tree => tree.FilePath != DeclarationFile);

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

    /// <summary>
    /// The <c>Shop</c> domain as MSBuild hands it to the infrastructure: metadata only, with the shop's
    /// reference type (<see cref="ShopKernel.Source"/>) unless <paramref name="kernel"/> says another.
    /// </summary>
    public static MetadataReference CompileReferenceAssembly(
        string source,
        string? kernel = ShopKernel.Source,
        params MetadataReference[] references
    ) =>
        MetadataReference.CreateFromImage(
            EmitDomain(
                source,
                new EmitOptions(metadataOnly: true, includePrivateMembers: false),
                kernel,
                references
            )
        );

    /// <summary>The <c>Shop</c> domain as a compilation, for a reference by project.</summary>
    public static CSharpCompilation DomainCompilation(
        string source,
        string? kernel = ShopKernel.Source,
        MetadataReference[]? references = null,
        string assemblyName = "Shop"
    ) =>
        CSharpCompilation.Create(
            assemblyName,
            [
                CSharpSyntaxTree.ParseText(source, ParseOptions),
                .. kernel is null ? [] : new[] { CSharpSyntaxTree.ParseText(kernel, ParseOptions) },
            ],
            [.. Framework, .. references ?? []],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

    /// <summary>The <c>Shop</c> domain as it runs: a full image, private members and IL included.</summary>
    public static byte[] CompileDomainAssembly(string source, string? kernel = ShopKernel.Source) =>
        EmitDomain(source, new EmitOptions(), kernel);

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
        string? kernel = ShopKernel.Source,
        MetadataReference[]? references = null
    ) => Emit(DomainCompilation(source, kernel, references), options);

    private static CSharpCompilation Create(
        string[] sources,
        ImmutableArray<MetadataReference> references,
        string? declaration = ShopKernel.Declaration
    ) =>
        CSharpCompilation.Create(
            "Shop.Persistence",
            [
                .. sources.Select(
                    (source, index) =>
                        CSharpSyntaxTree.ParseText(source, ParseOptions, $"Source{index}.cs")
                ),
                .. declaration is null
                    ? []
                    : new[]
                    {
                        CSharpSyntaxTree.ParseText(declaration, ParseOptions, DeclarationFile),
                    },
            ],
            references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );
}
