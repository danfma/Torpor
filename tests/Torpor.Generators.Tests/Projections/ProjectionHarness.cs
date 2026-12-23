using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Projections;
using Torpor.Mapping;

namespace Torpor.Generators.Tests.Projections;

/// <summary>
/// Runs <see cref="ProjectionGenerator"/> the way MSBuild does for a project that calls
/// <c>Transformers.AliasToBean&lt;T&gt;()</c>: interceptors enabled for <c>Torpor.Generated</c>,
/// nullable reference types on. A compilation that built can be loaded, to run what was generated.
/// </summary>
internal static class ProjectionHarness
{
    /// <summary>What <c>build/Torpor.targets</c> appends to <c>InterceptorsNamespaces</c>.</summary>
    internal static readonly CSharpParseOptions ParseOptions = new CSharpParseOptions(
        LanguageVersion.Latest
    ).WithFeatures([
        new KeyValuePair<string, string>("InterceptorsNamespaces", "Torpor.Generated"),
    ]);

    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)),
        MetadataReference.CreateFromFile(typeof(ClassMapping<>).Assembly.Location),
    ];

    public static CSharpCompilation Compilation(params string[] sources) =>
        Compilation("Shop.App", [], sources);

    public static CSharpCompilation Compilation(
        string assemblyName,
        MetadataReference[] references,
        params string[] sources
    ) =>
        CSharpCompilation.Create(
            assemblyName,
            sources.Select(
                (source, index) =>
                    CSharpSyntaxTree.ParseText(
                        source,
                        ParseOptions,
                        $"/src/{assemblyName}/Source{index}.cs",
                        System.Text.Encoding.UTF8
                    )
            ),
            [.. References, .. references],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

    public static GeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create(
            [new ProjectionGenerator().AsSourceGenerator()],
            parseOptions: ParseOptions,
            driverOptions: new GeneratorDriverOptions(
                IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true
            )
        );

    public static (GeneratorDriverRunResult Run, Compilation Output) Run(params string[] sources) =>
        Run(Compilation(sources));

    public static (GeneratorDriverRunResult Run, Compilation Output) Run(
        CSharpCompilation compilation
    )
    {
        var driver = Driver().RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (driver.GetRunResult(), output);
    }

    /// <summary>The generator's diagnostic ids, sorted and joined: <c>TORP0045, TORP0045</c>.</summary>
    public static string ReportedIds(GeneratorDriverRunResult run) =>
        string.Join(", ", run.Diagnostics.Select(diagnostic => diagnostic.Id).Order());

    /// <summary>Every warning and error of the compilation with its generated code.</summary>
    public static string Problems(Compilation output) =>
        string.Join(
            Environment.NewLine,
            output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
        );

    /// <summary>All the generated code, for the tests that read its text.</summary>
    public static string GeneratedText(GeneratorDriverRunResult run) =>
        string.Join(Environment.NewLine, run.GeneratedTrees.Select(tree => tree.ToString()));

    /// <summary>Builds the sources with the generator and loads the result, to run it.</summary>
    /// <exception cref="InvalidOperationException">The generator or the compiler reported a problem.</exception>
    public static Assembly Load(params string[] sources)
    {
        var (run, output) = Run(sources);

        if (run.Diagnostics.Length > 0 || Problems(output).Length > 0)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, run.Diagnostics) + Problems(output)
            );
        }

        return LoadCompiled(output);
    }

    /// <summary>Emits a compilation and loads it in a context of its own.</summary>
    public static Assembly LoadCompiled(Compilation compilation)
    {
        using var image = new MemoryStream(Mapping.GeneratorHarness.Emit(compilation));

        return new AssemblyLoadContext(
            compilation.AssemblyName,
            isCollectible: true
        ).LoadFromStream(image);
    }
}
