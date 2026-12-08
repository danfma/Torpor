using System;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections.Emission;
using Torpor.Generators.Projections.Reading;

namespace Torpor.Generators.Projections;

/// <summary>
/// Replaces every <c>Transformers.AliasToBean&lt;T&gt;()</c> call of the compilation that names a
/// concrete class with a projection written at build time (ADR-0006, Decision 7). An interceptor
/// must be emitted in the compilation that contains the call, so this generator runs in every
/// project that calls the API, whether or not it holds a mapping.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ProjectionGenerator : IIncrementalGenerator
{
    /// <summary>Tracking name of the transform that reads the calls; used by caching tests.</summary>
    public const string ReadStep = "ReadAliasToBeanCalls";

    /// <summary>Tracking name of the per-type input of the emitter; used by caching tests.</summary>
    public const string ProjectionStep = "Projections";

    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var uses = context
            .SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => AliasToBeanReader.IsCandidate(node),
                AliasToBeanReader.Read
            )
            .WithTrackingName(ReadStep)
            .Where(static use => use is not null)
            .Select(static (use, _) => use!);

        // One file per projected type, whatever the number of its call sites: a type's file
        // changes only when that type or one of its call sites does.
        var projections = uses.Where(static use => use.Call is not null)
            .Select(static (use, _) => use.Call!)
            .Collect()
            .SelectMany(static (calls, _) => ProjectionsOf(calls))
            .WithTrackingName(ProjectionStep);

        context.RegisterSourceOutput(projections, static (production, projection) =>
            production.AddSource(HintName(projection.Type), ProjectionEmitter.Emit(projection))
        );

        // Diagnostics need the compilation to find their syntax tree, so only the uses that have
        // some are combined with it.
        var diagnosed = uses.Where(static use => use.Diagnostics.Count > 0);

        context.RegisterSourceOutput(diagnosed.Combine(context.CompilationProvider), Report);
    }

    private static void Report(
        SourceProductionContext production,
        (AliasToBeanUse Use, Compilation Compilation) input
    )
    {
        var locator = new SourceLocator(input.Compilation);

        foreach (var diagnostic in input.Use.Diagnostics)
        {
            production.ReportDiagnostic(diagnostic.ToDiagnostic(locator));
        }
    }

    /// <summary>
    /// Groups the calls by projected type, whose name carries the nullable annotations of its type
    /// arguments, so <c>PageItem&lt;string&gt;</c> and <c>PageItem&lt;string?&gt;</c> are two
    /// projections. Types and locations are ordered, so the output never depends on the order the
    /// compiler visited the calls in.
    /// </summary>
    private static ImmutableArray<Projection> ProjectionsOf(
        ImmutableArray<InterceptedCall> calls
    ) =>
        [
            .. calls
                .GroupBy(call => call.Type.QualifiedName, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new Projection(
                    group.First().Type,
                    EquatableArray.From(
                        group
                            .Select(call => new CallLocation(call.Version, call.Data))
                            .Distinct()
                            .OrderBy(location => location.Data, StringComparer.Ordinal)
                    )
                )),
        ];

    /// <summary>
    /// A file name unique per projected type: its simple name for the reader, and a hash of its
    /// full name, which tells apart types of one simple name and annotations of one type.
    /// </summary>
    private static string HintName(ProjectedType type) =>
        $"Torpor.Projections.{type.SimpleName}.{StableHash(type.QualifiedName):x8}.g.cs";

    /// <summary>FNV-1a over UTF-8: the same on every machine and run, unlike <c>string.GetHashCode</c>.</summary>
    private static uint StableHash(string text)
    {
        var hash = 2166136261;

        foreach (var octet in Encoding.UTF8.GetBytes(text))
        {
            hash = (hash ^ octet) * 16777619;
        }

        return hash;
    }
}
