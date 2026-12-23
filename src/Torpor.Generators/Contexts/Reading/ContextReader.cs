using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries;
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
        QueryKinds kinds,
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

        var containers = ContextClassRules.ContainersOf(symbol).ToList();

        var (functions, functionRefusals, refusedFunctions) = SqlFunctionReader.Read(
            symbol,
            cancellation
        );

        return new ContextDeclaration(
            symbol.ContainingNamespace.IsGlobalNamespace
                ? null
                : symbol.ContainingNamespace.ToDisplayString(),
            EquatableArray.From(containers.Select(HeaderOf)),
            symbol.Name,
            ContextHintName.Of(symbol),
            containers
                .Append(symbol)
                .All(type => DeclarationVisibility.IsVisibleOutside(type.DeclaredAccessibility)),
            ContextClassRules.ProblemOf(symbol, cancellation),
            SourceAnchor.Of(declaration.Identifier),
            EquatableArray.From(aggregates),
            EquatableArray.From(
                PartsOf(symbol, aggregates, context.SemanticModel.Compilation, kinds, cancellation)
            ),
            EquatableArray.From(functions),
            EquatableArray.From(functionRefusals),
            EquatableArray.From(refusedFunctions)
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

        if (!Binds(entity, allowUnboundGeneric: true))
        {
            return null;
        }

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
        Compilation compilation,
        QueryKinds kinds,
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

            var candidates = CandidatesOf(nested, cancellation)
                .Select(candidate =>
                    (
                        candidate.Method,
                        candidate.Syntax,
                        Eligibility: kinds.EligibilityOf(
                            candidate.Method,
                            candidate.Syntax,
                            cancellation
                        )
                    )
                )
                .ToList();

            var methods = candidates
                .Where(candidate => candidate.Eligibility.Kind is not null)
                .Select(candidate =>
                    kinds
                        .Of(candidate.Eligibility.Kind!)
                        .Read(candidate.Method, candidate.Syntax, compilation, cancellation)
                )
                .ToList();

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
                EquatableArray.From(
                    candidates
                        .Select(candidate => candidate.Eligibility.Diagnostic)
                        .OfType<PipelineDiagnostic>()
                ),
                EquatableArray.From(MembersOf(nested, compilation)),
                RepositoryShape.ProblemOf(nested, cancellation),
                DeclarationVisibility.IsVisibleOutside(nested.DeclaredAccessibility),
                ContextClassRules.IsPartial(nested, cancellation) && !nested.IsStatic,
                nested.IsRecord
            );
        }
    }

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

    /// <summary>
    /// Whether a type is one the compiler bound, at every level: no name it could not resolve and
    /// no generic left unbound (<c>ValueTask&lt;&gt;</c>).
    /// </summary>
    private static bool Binds(ITypeSymbol type, bool allowUnboundGeneric = false) =>
        type switch
        {
            { TypeKind: TypeKind.Error } => false,
            IArrayTypeSymbol array => Binds(array.ElementType, allowUnboundGeneric),
            IPointerTypeSymbol pointer => Binds(pointer.PointedAtType, allowUnboundGeneric),
            INamedTypeSymbol { IsUnboundGenericType: true } when allowUnboundGeneric => true,
            INamedTypeSymbol named => !named.IsUnboundGenericType
                && named.TypeArguments.All(argument => Binds(argument, allowUnboundGeneric))
                && (
                    named.ContainingType is null || Binds(named.ContainingType, allowUnboundGeneric)
                ),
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

    /// <summary>Own members, including nested types, and the members inherited from every base.</summary>
    private static IEnumerable<RepositoryMember> MembersOf(
        INamedTypeSymbol type,
        Compilation compilation
    ) =>
        DeclaredAndInheritedMembersOf(type)
            .Where(member => compilation.IsSymbolAccessibleWithin(member, type))
            .OrderBy(member => member.Name, StringComparer.Ordinal)
            .Select(member =>
                member is IMethodSymbol method
                    ? new RepositoryMember(
                        method.Name,
                        EquatableArray.From(
                            method.Parameters.Select(parameter =>
                                OverloadIdentity.ParameterOf(
                                    parameter.Type,
                                    parameter.RefKind != RefKind.None
                                )
                            )
                        ),
                        method.IsGenericMethod,
                        method.IsStatic,
                        SyntaxFacts.GetText(member.DeclaredAccessibility),
                        SymbolEqualityComparer.Default.Equals(member.ContainingType, type)
                            ? IdentifierOf(member)
                            : null
                    )
                    : new RepositoryMember(
                        member.Name,
                        null,
                        false,
                        member.IsStatic,
                        SyntaxFacts.GetText(member.DeclaredAccessibility),
                        SymbolEqualityComparer.Default.Equals(member.ContainingType, type)
                            ? IdentifierOf(member)
                            : null
                    )
            );

    private static SourceAnchor? IdentifierOf(ISymbol member) =>
        member.Locations.FirstOrDefault(location => location.IsInSource)
            is { SourceTree: { } tree } location
            ? new SourceAnchor(tree, location.SourceSpan)
            : null;

    private static IEnumerable<ISymbol> DeclaredAndInheritedMembersOf(INamedTypeSymbol type) =>
        type.GetMembers()
            .Concat(type.BaseType is { } parent ? DeclaredAndInheritedMembersOf(parent) : []);
}
