using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The IDE's own code-style analyzers (Microsoft.CodeAnalysis.CSharp.CodeStyle, at the Roslyn version
/// the tests compile with), loaded from the copies the test project places in <c>CodeStyle/</c>, so
/// the suppressor is tested against the diagnostics and locations the IDE and
/// <c>EnforceCodeStyleInBuild</c> really report.
/// </summary>
internal static class CodeStyleAnalyzers
{
    /// <summary>The field-use diagnostics <see cref="MappedFieldSuppressor"/> suppresses.</summary>
    public static readonly ImmutableArray<string> FieldUseIds = ["IDE0044", "IDE0051", "IDE0052"];

    private static readonly string[] Files =
    [
        "Microsoft.CodeAnalysis.CodeStyle.dll",
        "Microsoft.CodeAnalysis.CSharp.CodeStyle.dll",
    ];

    private static readonly Lazy<ImmutableArray<DiagnosticAnalyzer>> Loaded = new(Load);

    /// <summary>The analyzers that report <see cref="FieldUseIds"/>.</summary>
    public static ImmutableArray<DiagnosticAnalyzer> FieldUse => Loaded.Value;

    private static ImmutableArray<DiagnosticAnalyzer> Load()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "CodeStyle");
        var loader = new Loader();

        return
        [
            .. Files
                .SelectMany(file =>
                    new AnalyzerFileReference(Path.Combine(directory, file), loader).GetAnalyzers(
                        LanguageNames.CSharp
                    )
                )
                .Where(analyzer =>
                    analyzer.SupportedDiagnostics.Any(descriptor =>
                        FieldUseIds.Contains(descriptor.Id)
                    )
                ),
        ];
    }

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath) { }

        public Assembly LoadFromPath(string fullPath) =>
            System.Reflection.Assembly.LoadFrom(fullPath);
    }
}
