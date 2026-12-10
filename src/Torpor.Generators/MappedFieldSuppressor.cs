using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators;

/// <summary>Suppresses field-use diagnostics for fields written by local Torpor mappings.</summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MappedFieldSuppressor : DiagnosticSuppressor
{
    /// <inheritdoc />
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions { get; } =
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
            "Torpor hydration writes this mapped field; readonly can break lazy state."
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
    ];

    /// <inheritdoc />
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        var fields = MappedFields(context);

        foreach (var diagnostic in context.ReportedDiagnostics)
        {
            context.CancellationToken.ThrowIfCancellationRequested();

            if (
                SupportedSuppressions.FirstOrDefault(descriptor =>
                    descriptor.SuppressedDiagnosticId == diagnostic.Id
                )
                    is not { } suppression
                || diagnostic.Location.SourceTree is not { } tree
            )
            {
                continue;
            }

            var node = tree.GetRoot(context.CancellationToken)
                .FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);

            var model = context.GetSemanticModel(tree);
            var variable = node.FirstAncestorOrSelf<VariableDeclaratorSyntax>();

            if (
                variable is not null
                && model.GetDeclaredSymbol(variable, context.CancellationToken)
                    is IFieldSymbol field
                && fields.Contains(field)
            )
            {
                context.ReportSuppression(Suppression.Create(suppression, diagnostic));
            }
            else if (
                node is FieldDeclarationSyntax declaration
                && declaration.Declaration.Variables.All(candidate =>
                    model.GetDeclaredSymbol(candidate, context.CancellationToken)
                        is IFieldSymbol declared
                    && fields.Contains(declared)
                )
            )
            {
                context.ReportSuppression(Suppression.Create(suppression, diagnostic));
            }
        }
    }

    private static HashSet<IFieldSymbol> MappedFields(SuppressionAnalysisContext context)
    {
        var fields = new HashSet<IFieldSymbol>(SymbolEqualityComparer.Default);

        foreach (var tree in context.Compilation.SyntaxTrees)
        {
            var model = context.GetSemanticModel(tree);

            foreach (
                var declaration in tree.GetRoot(context.CancellationToken)
                    .DescendantNodes()
                    .OfType<ClassDeclarationSyntax>()
            )
            {
                context.CancellationToken.ThrowIfCancellationRequested();

                if (
                    declaration.BaseList is null
                    || model.GetDeclaredSymbol(declaration, context.CancellationToken)
                        is not INamedTypeSymbol mapping
                    || mapping.BaseType is not { } baseType
                    || !TorporNames.IsClassMapping(baseType)
                    || baseType.TypeArguments[0] is not INamedTypeSymbol entity
                    || MappingReader.ReadFieldUse(
                        model,
                        declaration,
                        mapping,
                        entity,
                        context.CancellationToken
                    )
                        is not { } map
                )
                {
                    continue;
                }

                foreach (var member in map.Members)
                {
                    var owner = DeclaringType(entity, member.DeclaringType);

                    var field = owner
                        ?.GetMembers(member.FieldName)
                        .OfType<IFieldSymbol>()
                        .FirstOrDefault();

                    if (
                        field is null
                        || field.IsStatic
                        || TypeDisplay.Qualified(field.Type) != member.FieldType
                    )
                    {
                        continue;
                    }

                    fields.Add(field.OriginalDefinition);

                    if (member.IsComponent)
                    {
                        foreach (var column in member.Columns)
                        {
                            if (
                                field
                                    .Type.GetMembers(column.FieldName)
                                    .OfType<IFieldSymbol>()
                                    .FirstOrDefault()
                                    is { IsStatic: false } componentField
                                && TypeDisplay.Qualified(componentField.Type) == column.FieldType
                            )
                            {
                                fields.Add(componentField.OriginalDefinition);
                            }
                        }
                    }
                }

                foreach (var collection in map.Collections)
                {
                    if (
                        entity
                            .GetMembers(collection.FieldName)
                            .OfType<IFieldSymbol>()
                            .FirstOrDefault()
                            is { IsStatic: false } field
                        && TypeDisplay.Qualified(field.Type)
                            == $"global::System.Collections.Generic.IList<{collection.ChildType}>"
                    )
                    {
                        fields.Add(field.OriginalDefinition);
                    }
                }
            }
        }

        return fields;
    }

    private static INamedTypeSymbol? DeclaringType(INamedTypeSymbol entity, string name)
    {
        for (INamedTypeSymbol? type = entity; type is not null; type = type.BaseType)
        {
            if (TypeDisplay.Qualified(type) == name)
            {
                return type;
            }
        }

        return null;
    }
}
