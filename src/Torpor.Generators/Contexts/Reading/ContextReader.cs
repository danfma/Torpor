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
/// wherever they are declared. It applies no rule but the shape of the class; the binder applies
/// the rest against the mappings.
/// </summary>
internal static class ContextReader
{
    private static readonly SymbolDisplayFormat SignatureFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters
            | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
        memberOptions: SymbolDisplayMemberOptions.IncludeParameters
            | SymbolDisplayMemberOptions.IncludeType
            | SymbolDisplayMemberOptions.IncludeRef,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType
            | SymbolDisplayParameterOptions.IncludeName
            | SymbolDisplayParameterOptions.IncludeParamsRefOut,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
    );

    private static readonly SymbolDisplayFormat ShortFormat =
        SymbolDisplayFormat.MinimallyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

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
            || context.TargetNode is not ClassDeclarationSyntax declaration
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
            EquatableArray.From(ContainersOf(symbol).Select(HeaderOf)),
            symbol.Name,
            HintNameOf(symbol),
            ProblemOf(symbol, declaration),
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

    /// <summary>The aggregate an attribute lists, or <see langword="null"/> when its type does not bind: the compiler reports that.</summary>
    private static AggregateDeclaration? AggregateOf(AttributeData attribute, SyntaxNode syntax)
    {
        var listsAType =
            attribute.ConstructorArguments.Length == 1
            && attribute.ConstructorArguments[0].Value
                is ITypeSymbol { TypeKind: not TypeKind.Error };

        if (!listsAType)
        {
            return null;
        }

        var entity = (ITypeSymbol)attribute.ConstructorArguments[0].Value!;

        return new AggregateDeclaration(
            ClrIdentity.KeyOf(entity),
            entity.Name,
            entity.ToDisplayString(ShortFormat),
            NamedArgumentOf(attribute, ContextNames.PropertyArgument),
            NamedArgumentOf(attribute, ContextNames.RepositoryArgument),
            SourceAnchor.Of(syntax)
        );
    }

    private static string? NamedArgumentOf(AttributeData attribute, string name) =>
        attribute
            .NamedArguments.Where(argument => argument.Key == name)
            .Select(argument => argument.Value.Value as string)
            .FirstOrDefault();

    /// <summary>
    /// Why the class cannot be a context (TORP0072), the first rule it breaks, or
    /// <see langword="null"/>.
    /// </summary>
    private static string? ProblemOf(INamedTypeSymbol symbol, ClassDeclarationSyntax declaration) =>
        !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) ? "it is not partial"
        : symbol.IsStatic ? "it is static"
        : symbol.TypeParameters.Length > 0 ? "it is generic"
        : ContainersOf(symbol).Any(container => !IsPartial(container))
            ? "it is nested in a type that is not partial"
        : AnotherBaseOf(symbol) is { } other
            ? $"it has the base class '{other.ToDisplayString(ShortFormat)}'"
        : TakesASession(symbol) ? "it declares a constructor taking ISession"
        : null;

    /// <summary>The base class the user gave the class, unless it is the one the generator adds.</summary>
    private static INamedTypeSymbol? AnotherBaseOf(INamedTypeSymbol symbol) =>
        symbol.BaseType
            is { SpecialType: not SpecialType.System_Object, TypeKind: not TypeKind.Error } declared
        && TypeDisplay.Qualified(declared) != ContextNames.SessionContext
            ? declared
            : null;

    /// <summary>Whether a constructor the user wrote has a parameter of the session's type.</summary>
    private static bool TakesASession(INamedTypeSymbol symbol) =>
        symbol.InstanceConstructors.Any(constructor =>
            !constructor.IsImplicitlyDeclared
            && constructor.Parameters.Any(parameter =>
                TypeDisplay.Qualified(parameter.Type) == ContextNames.Session
            )
        );

    /// <summary>The types the class is nested in, outermost first.</summary>
    private static List<INamedTypeSymbol> ContainersOf(INamedTypeSymbol symbol)
    {
        var containers = new List<INamedTypeSymbol>();

        for (
            var current = symbol.ContainingType;
            current is not null;
            current = current.ContainingType
        )
        {
            containers.Insert(0, current);
        }

        return containers;
    }

    private static bool IsPartial(INamedTypeSymbol type) =>
        type.DeclaringSyntaxReferences.All(reference =>
            reference.GetSyntax() is TypeDeclarationSyntax syntax
            && syntax.Modifiers.Any(SyntaxKind.PartialKeyword)
        );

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

    /// <summary>A file name unique per context: its metadata name, with what a hint name cannot hold replaced.</summary>
    private static string HintNameOf(INamedTypeSymbol symbol)
    {
        var name = ClrIdentity
            .MetadataNameOf(symbol)
            .Select(character =>
                char.IsLetterOrDigit(character) || character == '.' ? character : '_'
            );

        return string.Concat(name) + ".Context.g.cs";
    }

    /// <summary>
    /// The nested classes that are the repository of an aggregate, or that are named as one and
    /// declare queries; any other nested class is none of the context's business.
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
                .Where(type => type.TypeKind == TypeKind.Class)
                .OrderBy(type => type.Name, StringComparer.Ordinal)
        )
        {
            var methods = QueriesOf(nested, cancellation);

            var looksLikeARepository =
                methods.Count > 0
                && nested.Name.EndsWith(
                    AggregateDeclaration.RepositorySuffix,
                    StringComparison.Ordinal
                );

            if (!repositories.Contains(nested.Name) && !looksLikeARepository)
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
                EquatableArray.From(methods)
            );
        }
    }

    /// <summary>
    /// The partial methods of a class that state their accessibility and have no implementation,
    /// in source order. A partial method without accessibility needs no implementation, so it is
    /// not a query.
    /// </summary>
    private static List<QueryMethod> QueriesOf(
        INamedTypeSymbol type,
        CancellationToken cancellation
    ) =>
        [
            .. type.GetMembers()
                .OfType<IMethodSymbol>()
                .Where(method =>
                    method is { IsPartialDefinition: true, PartialImplementationPart: null }
                )
                .Select(method =>
                    (
                        Method: method,
                        Syntax: DeclarationsOf(method, cancellation)
                            .OfType<MethodDeclarationSyntax>()
                            .FirstOrDefault()
                    )
                )
                .Where(query => query.Syntax is not null && StatesAccessibility(query.Syntax))
                .OrderBy(query => query.Syntax!.SyntaxTree.FilePath, StringComparer.Ordinal)
                .ThenBy(query => query.Syntax!.SpanStart)
                .Select(query => QueryOf(query.Method, query.Syntax!)),
        ];

    private static bool StatesAccessibility(MethodDeclarationSyntax syntax) =>
        syntax.Modifiers.Any(modifier => SyntaxFacts.IsAccessibilityModifier(modifier.Kind()));

    private static QueryMethod QueryOf(IMethodSymbol method, MethodDeclarationSyntax syntax)
    {
        var modifiers = syntax
            .Modifiers.Where(modifier => !modifier.IsKind(SyntaxKind.PartialKeyword))
            .Select(modifier => modifier.Text);

        var parameters = method.Parameters.Select(
            (parameter, index) => ParameterOf(parameter, syntax.ParameterList.Parameters[index])
        );

        return new QueryMethod(
            method.Name,
            string.Join(" ", modifiers),
            method.ToDisplayString(SignatureFormat),
            method.IsStatic,
            method.IsGenericMethod,
            ReturnOf(method.ReturnType, syntax.ReturnType),
            EquatableArray.From(parameters),
            SourceAnchor.Of(syntax.Identifier)
        );
    }

    private static QueryParameter ParameterOf(IParameterSymbol parameter, ParameterSyntax syntax) =>
        new(
            parameter.Name,
            TypeDisplay.Qualified(parameter.Type),
            TypeDisplay.Readable(parameter.Type),
            TypeDisplay.Qualified(parameter.Type) == ContextNames.CancellationToken,
            parameter.RefKind != RefKind.None,
            parameter.Type.NullableAnnotation == NullableAnnotation.Annotated,
            SourceAnchor.Of(syntax)
        );

    private static QueryReturn ReturnOf(ITypeSymbol type, TypeSyntax syntax)
    {
        var display = type.ToDisplayString(ShortFormat);
        var span = SourceAnchor.Of(syntax);

        if (
            !IsGeneric(type, ContextNames.TaskNamespace, ContextNames.ValueTask)
            || ((INamedTypeSymbol)type).TypeArguments[0] is not { } result
        )
        {
            return new QueryReturn(ReturnShape.Unsupported, null, null, display, span);
        }

        if (result.SpecialType == SpecialType.System_Int64)
        {
            return new QueryReturn(ReturnShape.Count, null, null, display, span);
        }

        if (result.SpecialType == SpecialType.System_Boolean)
        {
            return new QueryReturn(ReturnShape.Exists, null, null, display, span);
        }

        if (IsGeneric(result, ContextNames.CollectionNamespace, ContextNames.List))
        {
            var element = ((INamedTypeSymbol)result).TypeArguments[0];

            var shape =
                element.NullableAnnotation == NullableAnnotation.Annotated
                    ? ReturnShape.Unsupported
                    : ReturnShape.List;

            return new QueryReturn(shape, ClrIdentity.KeyOf(element), element.Name, display, span);
        }

        var single = result.NullableAnnotation switch
        {
            NullableAnnotation.Annotated => ReturnShape.Optional,
            NullableAnnotation.NotAnnotated => ReturnShape.Single,
            _ => ReturnShape.Oblivious,
        };

        return new QueryReturn(single, ClrIdentity.KeyOf(result), result.Name, display, span);
    }

    private static bool IsGeneric(ITypeSymbol type, string @namespace, string name) =>
        type is INamedTypeSymbol { Arity: 1 } named
        && named.Name == name
        && named.ContainingNamespace.ToDisplayString() == @namespace;

    private static IEnumerable<SyntaxNode> DeclarationsOf(
        ISymbol symbol,
        CancellationToken cancellation
    ) =>
        symbol
            .DeclaringSyntaxReferences.Select(reference => reference.GetSyntax(cancellation))
            .OrderBy(syntax => syntax.SyntaxTree.FilePath, StringComparer.Ordinal)
            .ThenBy(syntax => syntax.SpanStart);
}
