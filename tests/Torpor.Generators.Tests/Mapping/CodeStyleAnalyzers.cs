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
        var failures = new System.Collections.Generic.List<string>();

        ImmutableArray<DiagnosticAnalyzer> analyzers =
        [
            .. Files.SelectMany(file =>
            {
                var reference = new AnalyzerFileReference(Path.Combine(directory, file), loader);

                // A load failure is only reported through this event, never thrown.
                reference.AnalyzerLoadFailed += (_, failure) =>
                    failures.Add($"{file}: {failure.ErrorCode} {failure.Message}");

                return reference.GetAnalyzers(LanguageNames.CSharp);
            }),
        ];

        var fieldUse = analyzers
            .Where(analyzer =>
                analyzer.SupportedDiagnostics.Any(descriptor => FieldUseIds.Contains(descriptor.Id))
            )
            .ToImmutableArray();

        var missing = FieldUseIds
            .Where(id =>
                !fieldUse.Any(analyzer =>
                    analyzer.SupportedDiagnostics.Any(descriptor => descriptor.Id == id)
                )
            )
            .ToList();

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"The code-style analyzers in '{directory}' report none of {string.Join(", ", missing)}. "
                    + string.Join("; ", failures)
            );
        }

        return fieldUse;
    }

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath) { }

        public Assembly LoadFromPath(string fullPath) =>
            System.Reflection.Assembly.LoadFrom(fullPath);
    }
}
