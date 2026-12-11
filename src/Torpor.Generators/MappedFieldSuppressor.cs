using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Torpor.Generators.Mapping;

namespace Torpor.Generators;

/// <summary>
/// Suppresses the field-use diagnostics of instance fields that a mapping of the same compilation
/// maps: the generated accessors read and write them, which the compiler and the IDE analyzers do not
/// see (ADR-0002, "Diagnostics on mapped fields"). Every other field keeps its diagnostics.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MappedFieldSuppressor : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor[] Descriptors =
    [
        new(
            "TORPS0001",
            "CS0649",
            "Torpor hydration assigns this mapped field through a generated accessor."
        ),
        new(
            "TORPS0002",
            "CS0169",
            "Torpor persistence uses this mapped field through a generated accessor."
        ),
        new(
            "TORPS0003",
            "IDE0044",
            "Torpor hydration writes this mapped field after construction through a generated accessor."
        ),
        new(
            "TORPS0004",
            "IDE0051",
            "Torpor persistence uses this mapped field through a generated accessor."
        ),
        new(
            "TORPS0005",
            "IDE0052",
            "Torpor persistence reads this mapped field through a generated accessor."
        ),
        new(
            "TORPS0006",
            "CS0414",
            "Torpor persistence reads this mapped field through a generated accessor."
        ),
    ];

    private static readonly Dictionary<string, SuppressionDescriptor> BySuppressedId =
        Descriptors.ToDictionary(descriptor => descriptor.SuppressedDiagnosticId);

    // The IDE asks once per document, on the same compilation: its mappings are read once. A read
    // that is cancelled stores nothing. RS1008 guards against fields that keep a compilation alive;
    // a ConditionalWeakTable holds its key weakly, and its value only as long as that key lives.
#pragma warning disable RS1008
    private static readonly ConditionalWeakTable<
        Compilation,
        ImmutableHashSet<IFieldSymbol>
    > Cache = new();
#pragma warning restore RS1008

    /// <inheritdoc />
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } =
    [.. Descriptors];

    /// <inheritdoc />
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        // Mappings are read only once a supported diagnostic sits on an instance field.
        var mapped = default(ImmutableHashSet<IFieldSymbol>);

        foreach (var diagnostic in context.ReportedDiagnostics)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (
                !BySuppressedId.TryGetValue(diagnostic.Id, out var suppression)
                || FieldAt(diagnostic, context) is not { } field
            )
            {
                continue;
            }

            mapped ??= MappedFieldsOf(context);

            if (mapped.Contains(field.OriginalDefinition))
            {
                context.ReportSuppression(Suppression.Create(suppression, diagnostic));
            }
        }
    }

    /// <summary>
    /// The instance field whose name the diagnostic is on, where the compiler and the IDE analyzers
    /// report every supported diagnostic; none for any other location, such as a field initializer.
    /// </summary>
    private static IFieldSymbol? FieldAt(Diagnostic diagnostic, SuppressionAnalysisContext context)
    {
        if (diagnostic.Location is not { IsInSource: true, SourceTree: { } tree })
        {
            return null;
        }

        var node = tree.GetRoot(context.CancellationToken)
            .FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);

        return
            node.FirstAncestorOrSelf<VariableDeclaratorSyntax>()
                is { Parent.Parent: FieldDeclarationSyntax } variable
            && variable.Identifier.Span.Contains(diagnostic.Location.SourceSpan)
            && context.GetSemanticModel(tree).GetDeclaredSymbol(variable, context.CancellationToken)
                is IFieldSymbol { IsStatic: false } field
            ? field
            : null;
    }

    private static ImmutableHashSet<IFieldSymbol> MappedFieldsOf(SuppressionAnalysisContext context)
    {
        if (Cache.TryGetValue(context.Compilation, out var cached))
        {
            return cached;
        }

        var read = MappedFields.Of(
            context.Compilation,
            context.GetSemanticModel,
            context.CancellationToken
        );

        return Cache.GetValue(context.Compilation, _ => read);
    }
}
