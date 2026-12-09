using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Reading;

/// <summary>
/// Reads a class that carries <c>[Aggregate]</c> into a <see cref="ContextDeclaration"/>: the facts
/// of its symbol across all its parts, so a repository part and its partial methods are read
/// wherever they are declared. It records facts, the rule the class breaks among them
/// (<see cref="ContextClassRules"/>); the binder applies the rest against the mappings. It reads
/// source that may be half typed, so nothing here assumes a type binds or an argument has the type
/// its parameter asks for.
/// </summary>
internal static class ContextReader
{
    private const string AttributeSuffix = "Attribute";

    private static readonly SymbolDisplayFormat ContainerFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
    );

    /// <summary>
    /// The declaration of the class, or <see langword="null"/> for a declaration that does not
    /// speak for it: the transform runs once per part that carries the attribute, and only the
    /// part with the first <c>[Aggregate]</c> produces the model.
    /// </summary>
    public static ContextDeclaration? Read(
        GeneratorAttributeSyntaxContext context,
        CancellationToken cancellation
    )
    {
        if (
            context.TargetSymbol is not INamedTypeSymbol symbol
            || context.TargetNode is not TypeDeclarationSyntax declaration
        )
        {
            return null;
        }

        var applications = ApplicationsOf(symbol, cancellation);

        if (applications.Count == 0 || !applications[0].Syntax.Ancestors().Contains(declaration))
        {
            return null;
        }

        var aggregates = applications
            .Select(application => AggregateOf(application.Attribute, application.Syntax))
            .OfType<AggregateDeclaration>()
            .ToList();

        return new ContextDeclaration(
            symbol.ContainingNamespace.IsGlobalNamespace
                ? null
                : symbol.ContainingNamespace.ToDisplayString(),
            EquatableArray.From(ContextClassRules.ContainersOf(symbol).Select(HeaderOf)),
            symbol.Name,
            ContextHintName.Of(symbol),
            ContextClassRules.ContainersOf(symbol).Append(symbol).All(IsVisibleOutsideItsAssembly),
            ContextClassRules.ProblemOf(symbol, cancellation),
            SourceAnchor.Of(declaration.Identifier),
            EquatableArray.From(aggregates),
            EquatableArray.From(PartsOf(symbol, aggregates, cancellation))
        );
    }

    /// <summary>Every <c>[Aggregate]</c> of the class, on any of its parts, in source order.</summary>
    private static List<(AttributeData Attribute, SyntaxNode Syntax)> ApplicationsOf(
        INamedTypeSymbol symbol,
        CancellationToken cancellation
    ) =>
        [
            .. symbol
                .GetAttributes()
                .Where(attribute =>
                    attribute.AttributeClass is { } type
                    && ClrIdentity.MetadataNameOf(type) == ContextNames.AggregateAttribute
                )
                .Select(attribute =>
                    (
                        Attribute: attribute,
                        Syntax: attribute.ApplicationSyntaxReference?.GetSyntax(cancellation)
                    )
                )
                .Where(application => application.Syntax is not null)
                .Select(application => (application.Attribute, Syntax: application.Syntax!))
                .OrderBy(
                    application => application.Syntax.SyntaxTree.FilePath,
                    StringComparer.Ordinal
                )
                .ThenBy(application => application.Syntax.SpanStart),
        ];

    /// <summary>
    /// The aggregate an attribute lists, or <see langword="null"/> when its argument is not a type
    /// that binds: the compiler reports that. An unbound generic (<c>typeof(List&lt;&gt;)</c>) is
    /// a type, and one no mapping maps.
    /// </summary>
    private static AggregateDeclaration? AggregateOf(AttributeData attribute, SyntaxNode syntax)
    {
        var listsAType =
            attribute.ConstructorArguments.Length == 1
            && attribute.ConstructorArguments[0]
                is {
                    Kind: TypedConstantKind.Type,
                    Value: ITypeSymbol { TypeKind: not TypeKind.Error }
                };

        if (!listsAType)
        {
            return null;
        }

        var entity = (ITypeSymbol)attribute.ConstructorArguments[0].Value!;

        return new AggregateDeclaration(
            ClrIdentity.KeyOf(entity),
            entity.Name,
            entity.ToDisplayString(DisplayFormats.Short),
            NamedArgumentOf(attribute, ContextNames.PropertyArgument),
            NamedArgumentOf(attribute, ContextNames.RepositoryArgument),
            SourceAnchor.Of(syntax)
        );
    }

    /// <summary>The text a named argument gives, or <see langword="null"/> when it is absent or is not a text.</summary>
    private static string? NamedArgumentOf(AttributeData attribute, string name) =>
        attribute
            .NamedArguments.Where(argument =>
                argument.Key == name && argument.Value.Kind == TypedConstantKind.Primitive
            )
            .Select(argument => argument.Value.Value as string)
            .FirstOrDefault();

    /// <summary>How another part of a containing type is declared: <c>partial class Module&lt;T&gt;</c>.</summary>
    private static string HeaderOf(INamedTypeSymbol container)
    {
        var keyword = container switch
        {
            { IsRecord: true, TypeKind: TypeKind.Struct } => "record struct",
            { IsRecord: true } => "record",
            { TypeKind: TypeKind.Struct } => "struct",
            { TypeKind: TypeKind.Interface } => "interface",
            _ => "class",
        };

        return $"partial {keyword} {container.ToDisplayString(ContainerFormat)}";
    }

    /// <summary>
    /// The nested classes that are the repository of an aggregate, or that are named as one and
    /// declare queries; any other nested class is none of the context's business, and so is a
    /// generic one, which is never the class the generator declares.
    /// </summary>
    private static IEnumerable<RepositoryPart> PartsOf(
        INamedTypeSymbol symbol,
        List<AggregateDeclaration> aggregates,
        CancellationToken cancellation
    )
    {
        var repositories = new HashSet<string>(
            aggregates.Select(aggregate => aggregate.RepositoryName)
        );

        foreach (
            var nested in symbol
                .GetTypeMembers()
                .Where(type => type is { TypeKind: TypeKind.Class, Arity: 0 })
                .OrderBy(type => type.Name, StringComparer.Ordinal)
        )
        {
            var isARepository = repositories.Contains(nested.Name);

            if (!isARepository && !AggregateDeclaration.IsNamedAsARepository(nested.Name))
            {
                continue;
            }

            var methods = QueriesOf(nested, cancellation);

            if (!isARepository && methods.Count == 0)
            {
                continue;
            }

            var first = DeclarationsOf(nested, cancellation)
                .OfType<BaseTypeDeclarationSyntax>()
                .First();

            yield return new RepositoryPart(
                nested.Name,
                SyntaxFacts.GetText(nested.DeclaredAccessibility),
                SourceAnchor.Of(first.Identifier),
                EquatableArray.From(methods),
                EquatableArray.From(SetAsideOf(nested, cancellation)),
                EquatableArray.From(
                    nested.MemberNames.OrderBy(name => name, StringComparer.Ordinal)
                )
            );
        }
    }

    /// <summary>The partial methods of a class that are signature queries, in source order.</summary>
    private static List<QueryMethod> QueriesOf(
        INamedTypeSymbol type,
        CancellationToken cancellation
    ) =>
        [
            .. CandidatesOf(type, cancellation)
                .Where(candidate => candidate.Method.GetAttributes().All(IsInert))
                .Select(candidate => QueryMethodReader.Read(candidate.Method, candidate.Syntax)),
        ];

    /// <summary>
    /// The partial methods of a class that would be signature queries but for an attribute that
    /// is not inert and that the compiler found: each with the first such attribute. A method
    /// whose only other attributes are names the compiler could not find is left to the compiler.
    /// </summary>
    private static List<SetAsideMethod> SetAsideOf(
        INamedTypeSymbol type,
        CancellationToken cancellation
    ) =>
        [
            .. CandidatesOf(type, cancellation)
                .Select(candidate =>
                    (
                        candidate.Method,
                        Attribute: candidate
                            .Method.GetAttributes()
                            .FirstOrDefault(attribute =>
                                !IsInert(attribute)
                                && attribute.AttributeClass is { TypeKind: not TypeKind.Error }
                                && attribute.ApplicationSyntaxReference is not null
                            )
                    )
                )
                .Where(candidate => candidate.Attribute is not null)
                .Select(candidate => new SetAsideMethod(
                    candidate.Method.Name,
                    NameOf(candidate.Attribute!.AttributeClass!),
                    SourceAnchor.Of(
                        candidate.Attribute.ApplicationSyntaxReference!.GetSyntax(cancellation)
                    )
                )),
        ];

    /// <summary>
    /// The partial methods without an implementation that the generator could implement
    /// (ADR-0023, Decision 4), in source order: instance methods that state their accessibility
    /// and whose signature the compiler binds. A method without accessibility needs no
    /// implementation, a static one is never a query, and a signature that does not bind is the
    /// compiler's to report. Whether one is a query is then a matter of its attributes: with none
    /// but inert ones it is; any other hands it to another generator or to a later slice
    /// (<c>[GeneratedRegex]</c>, <c>[LibraryImport]</c>, <c>[LoggerMessage]</c>).
    /// </summary>
    private static IEnumerable<(IMethodSymbol Method, MethodDeclarationSyntax Syntax)> CandidatesOf(
        INamedTypeSymbol type,
        CancellationToken cancellation
    ) =>
        type.GetMembers()
            .OfType<IMethodSymbol>()
            .Where(method =>
                method
                    is {
                        IsPartialDefinition: true,
                        PartialImplementationPart: null,
                        IsStatic: false
                    }
            )
            .SelectMany(method =>
                DeclarationsOf(method, cancellation)
                    .OfType<MethodDeclarationSyntax>()
                    .Take(1)
                    .Select(syntax => (Method: method, Syntax: syntax))
            )
            .Where(candidate =>
                candidate.Syntax.Modifiers.Any(modifier =>
                    SyntaxFacts.IsAccessibilityModifier(modifier.Kind())
                )
                && Binds(candidate.Method.ReturnType)
                && candidate.Method.Parameters.All(parameter =>
                    parameter.Name.Length > 0 && Binds(parameter.Type)
                )
            )
            .OrderBy(candidate => candidate.Syntax.SyntaxTree.FilePath, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Syntax.SpanStart);

    /// <summary>An attribute as it is usually written: its class name without the <c>Attribute</c> suffix.</summary>
    private static string NameOf(INamedTypeSymbol attribute) =>
        attribute.Name.EndsWith(AttributeSuffix, StringComparison.Ordinal)
        && attribute.Name.Length > AttributeSuffix.Length
            ? attribute.Name.Substring(0, attribute.Name.Length - AttributeSuffix.Length)
            : attribute.Name;

    /// <summary>Whether a type can be named from another assembly, as far as its own declaration says.</summary>
    private static bool IsVisibleOutsideItsAssembly(INamedTypeSymbol type) =>
        type.DeclaredAccessibility
            is Accessibility.Public
                or Accessibility.Protected
                or Accessibility.ProtectedOrInternal;

    /// <summary>Whether an attribute says nothing of who implements the method it is on.</summary>
    private static bool IsInert(AttributeData attribute)
    {
        if (attribute.AttributeClass is not { TypeKind: not TypeKind.Error } type)
        {
            return false;
        }

        var declaredIn = type.ContainingNamespace.ToDisplayString();

        return ContextNames.InertAttributes.Contains(ClrIdentity.MetadataNameOf(type))
            || ContextNames.InertNamespaces.Any(inert =>
                declaredIn == inert || declaredIn.StartsWith(inert + ".", StringComparison.Ordinal)
            );
    }

    /// <summary>
    /// Whether a type is one the compiler bound, at every level: no name it could not resolve and
    /// no generic left unbound (<c>ValueTask&lt;&gt;</c>).
    /// </summary>
    private static bool Binds(ITypeSymbol type) =>
        type switch
        {
            { TypeKind: TypeKind.Error } => false,
            IArrayTypeSymbol array => Binds(array.ElementType),
            IPointerTypeSymbol pointer => Binds(pointer.PointedAtType),
            INamedTypeSymbol named => !named.IsUnboundGenericType
                && named.TypeArguments.All(Binds)
                && (named.ContainingType is null || Binds(named.ContainingType)),
            _ => true,
        };

    private static IEnumerable<SyntaxNode> DeclarationsOf(
        ISymbol symbol,
        CancellationToken cancellation
    ) =>
        symbol
            .DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(cancellation))
            .OrderBy(syntax => syntax.SyntaxTree.FilePath, StringComparer.Ordinal)
            .ThenBy(syntax => syntax.SpanStart);
}
