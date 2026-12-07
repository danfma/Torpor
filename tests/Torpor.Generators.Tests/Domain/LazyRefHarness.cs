using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Torpor.Domain.LazyLoading;

namespace Torpor.Generators.Tests.Domain;

/// <summary>Runs the <c>Torpor.Domain</c> analyzers over a domain compilation, the way MSBuild does.</summary>
internal static class LazyRefHarness
{
    private static readonly ImmutableArray<MetadataReference> Framework =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)),
    ];

    /// <summary>The domain compilation after generation, with the build properties given.</summary>
    public static (Compilation Output, ImmutableArray<Diagnostic> Generation) Generate(
        string assemblyName,
        string? rootNamespace,
        params string[] sources
    )
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            Framework,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        var options = new TestOptions(rootNamespace);

        var driver = CSharpGeneratorDriver.Create(
            [new LazyRefGenerator().AsSourceGenerator()],
            optionsProvider: options
        );

        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        return (output, diagnostics);
    }

    /// <summary>The ids reported by every Torpor.Domain analyzer over the compilation, sorted.</summary>
    public static async System.Threading.Tasks.Task<string[]> AnalyzerIds(Compilation compilation)
    {
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new LazyRefFieldAnalyzer());
        var diagnostics = await compilation.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();

        return [.. diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];
    }

    /// <summary>Loads the compilation as an assembly, so the generated struct really runs.</summary>
    public static Assembly Load(Compilation compilation)
    {
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);

        if (!emitted.Success)
        {
            throw new InvalidOperationException(
                string.Join(Environment.NewLine, emitted.Diagnostics)
            );
        }

        image.Position = 0;

        return new AssemblyLoadContext(null).LoadFromStream(image);
    }

    private sealed class TestOptions(string? rootNamespace) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(rootNamespace);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private sealed class Options(string? rootNamespace) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = rootNamespace ?? "";

            return rootNamespace is not null && key == "build_property.RootNamespace";
        }
    }
}
