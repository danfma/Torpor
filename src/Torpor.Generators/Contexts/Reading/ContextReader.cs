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
/// the rest against the mappings. It reads source that may be half typed, so nothing here assumes
/// a type binds or an argument has the type its parameter asks for.
/// </summary>
internal static class ContextReader
{
    private static readonly SymbolDisplayFormat ShortFormat =
        SymbolDisplayFormat.MinimallyQualifiedFormat.AddMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
        );

    private static readonly SymbolDisplayFormat ContainerFormat = new(
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
    );

    /// <summary>
    /// Why a class cannot be a context (TORP0072), in the order the message lists the rules: the
    /// first that gives a reason speaks.
    /// </summary>
    private static readonly Func<INamedTypeSymbol, CancellationToken, string?>[] ClassRules =
    [
        static (symbol, cancellation) =>
            IsPartial(symbol, cancellation) ? null : "it is not partial",
        static (symbol, _) => symbol.IsFileLocal ? "it is a file-local type" : null,
        static (symbol, _) => symbol.IsStatic ? "it is static" : null,
        static (symbol, _) => symbol.TypeParameters.Length > 0 ? "it is generic" : null,
        static (symbol, cancellation) =>
            ContainersOf(symbol).All(container => IsPartial(container, cancellation))
                ? null
                : "it is nested in a type that is not partial",
        static (symbol, _) =>
            AnotherBaseOf(symbol) is { } other
                ? $"it has the base class '{other.ToDisplayString(ShortFormat)}'"
                : null,
        static (symbol, cancellation) =>
            HasAPrimaryConstructor(symbol, cancellation)
                ? "it declares a primary constructor"
                : null,
        static (symbol, _) =>
            TakesASession(symbol) ? "it declares a constructor taking ISession" : null,
    ];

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

        var problem = ClassRules
            .Select(rule => rule(symbol, cancellation))
            .FirstOrDefault(reason => reason is not null);

        return new ContextDeclaration(
            symbol.ContainingNamespace.IsGlobalNamespace
                ? null
                : symbol.ContainingNamespace.ToDisplayString(),
            EquatableArray.From(ContainersOf(symbol).Select(HeaderOf)),
            symbol.Name,
            HintNameOf(symbol),
            problem,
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
            entity.ToDisplayString(ShortFormat),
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

    /// <summary>The base class the user gave the class, unless it is the one the generator adds.</summary>
    private static INamedTypeSymbol? AnotherBaseOf(INamedTypeSymbol symbol) =>
        symbol.BaseType
            is { SpecialType: not SpecialType.System_Object, TypeKind: not TypeKind.Error } declared
        && TypeDisplay.Qualified(declared) != ContextNames.SessionContext
            ? declared
            : null;

    /// <summary>Whether a part of the class declares its parameters in its header: the generated constructor could not coexist with them.</summary>
    private static bool HasAPrimaryConstructor(
        INamedTypeSymbol symbol,
        CancellationToken cancellation
    ) =>
        DeclarationsOf(symbol, cancellation)
            .OfType<TypeDeclarationSyntax>()
            .Any(syntax => syntax.ParameterList is not null);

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

    private static bool IsPartial(INamedTypeSymbol type, CancellationToken cancellation) =>
        DeclarationsOf(type, cancellation)
            .All(syntax =>
                syntax is TypeDeclarationSyntax declaration
                && declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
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

    /// <summary>
    /// A file name unique per context: its namespace, then the CLR names of the types it is nested
    /// in and its own, joined by <c>+</c>. A CLR name carries the arity (<c>Modules`1</c>), so a
    /// type and its generic namesake give two names, and <c>+</c> tells a containing type from a
    /// namespace. A character a hint name cannot hold is replaced, and the name then ends with a
    /// hash of the original.
    /// </summary>
    private static string HintNameOf(INamedTypeSymbol symbol)
    {
        var nesting = string.Join(
            "+",
            ContainersOf(symbol).Append(symbol).Select(type => type.MetadataName)
        );

        var qualified = symbol.ContainingNamespace.IsGlobalNamespace
            ? nesting
            : $"{symbol.ContainingNamespace.ToDisplayString()}.{nesting}";

        var held = string.Concat(
            qualified.Select(character =>
                char.IsLetterOrDigit(character) || character is '.' or '+' or '`' or '_'
                    ? character
                    : '_'
            )
        );

        // Two names that differ only by a replaced character would be one file name.
        var name = held == qualified ? held : $"{held}-{StableHash.Of(qualified):x8}";

        return name + ".Context.g.cs";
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
                EquatableArray.From(methods)
            );
        }
    }

    /// <summary>The partial methods of a class that are signature queries, in source order.</summary>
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
                .Where(query => query.Syntax is not null && IsAQuery(query.Method, query.Syntax))
                .OrderBy(query => query.Syntax!.SyntaxTree.FilePath, StringComparer.Ordinal)
                .ThenBy(query => query.Syntax!.SpanStart)
                .Select(query => QueryMethodReader.Read(query.Method, query.Syntax!)),
        ];

    /// <summary>
    /// Whether a partial method without an implementation is the generator's to implement
    /// (ADR-0023, Decision 4): an instance method that states its accessibility, carries no
    /// attribute that hands it to another generator or to a later slice, and has a signature the
    /// compiler binds. Anything else gets no diagnostic and no body from here: a method without
    /// accessibility needs no implementation, a static or attributed one is another generator's
    /// (<c>[GeneratedRegex]</c>, <c>[LibraryImport]</c>, <c>[LoggerMessage]</c>), and a signature
    /// that does not bind is the compiler's to report.
    /// </summary>
    private static bool IsAQuery(IMethodSymbol method, MethodDeclarationSyntax syntax) =>
        !method.IsStatic
        && syntax.Modifiers.Any(modifier => SyntaxFacts.IsAccessibilityModifier(modifier.Kind()))
        && method.GetAttributes().All(IsInert)
        && Binds(method.ReturnType)
        && method.Parameters.All(parameter => parameter.Name.Length > 0 && Binds(parameter.Type));

    /// <summary>Whether an attribute says nothing of who implements the method it is on.</summary>
    private static bool IsInert(AttributeData attribute) =>
        attribute.AttributeClass is { TypeKind: not TypeKind.Error } type
        && (
            type.ContainingNamespace.ToDisplayString() == ContextNames.CodeAnalysisNamespace
            || ContextNames.InertAttributes.Contains(ClrIdentity.MetadataNameOf(type))
        );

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
