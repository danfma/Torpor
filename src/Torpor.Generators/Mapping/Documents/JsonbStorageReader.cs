using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>
/// Reads the metadata of one <c>AsJsonb</c> call (ADR-0027, Decision 2) from syntax and never
/// executes it: the member of a generated <c>JsonSerializerContext</c> does not exist when the
/// generator runs, because source generators do not see each other's output. It accepts
/// <c>Context.Default.Member</c> of a context that derives from <c>JsonSerializerContext</c>, and an
/// accessible static field or property of type <c>JsonTypeInfo&lt;T&gt;</c>. What it can check it
/// checks against the document type, from the symbol when the member binds and from the context's
/// <c>JsonSerializable</c> attributes when it does not; the compiler checks the rest. It reports
/// what it refuses (TORP0121) and returns null for it, so the mapping still reads on and the rest
/// of the generated code compiles. It also says why a member cannot be a document at all
/// (TORP0120).
/// </summary>
internal sealed class JsonbStorageReader
{
    public const string AsJsonb = "AsJsonb";

    private const string DefaultMember = "Default";
    private const string JsonSerializableAttribute = "JsonSerializableAttribute";
    private const string TypeInfoPropertyName = "TypeInfoPropertyName";
    private const string SerializationNamespace = "System.Text.Json.Serialization";
    private const string MetadataNamespace = "System.Text.Json.Serialization.Metadata";

    private readonly SemanticModel _model;
    private readonly CancellationToken _cancellation;
    private readonly Action<DiagnosticDescriptor, SyntaxNode, string[]> _report;

    public JsonbStorageReader(
        SemanticModel model,
        Action<DiagnosticDescriptor, SyntaxNode, string[]> report,
        CancellationToken cancellation
    )
    {
        _model = model;
        _report = report;
        _cancellation = cancellation;
    }

    /// <summary>The reason TORP0120 gives for <c>ConvertedBy</c> and <c>AsJsonb</c> on one member, in either order.</summary>
    public const string WithConverter =
        "ConvertedBy cannot be combined with AsJsonb, whose metadata is the document's only conversion";

    /// <summary>
    /// Why a member cannot be stored as <c>jsonb</c> (TORP0120), or null when it can: it is not a
    /// <c>Field</c> or <c>Property</c> member, it already has a storage or a converter, or its
    /// document type is a provider type.
    /// </summary>
    /// <param name="document">The document type, without its nullability.</param>
    /// <param name="allowed">Whether the member kind can hold a document.</param>
    /// <param name="storage">The storage method an earlier call of the chain declared, if any.</param>
    /// <param name="hasConverter">Whether an earlier <c>ConvertedBy</c> declared a converter.</param>
    public static string? RefusalOf(
        ITypeSymbol document,
        bool allowed,
        string? storage,
        bool hasConverter
    )
    {
        if (!allowed)
        {
            return "only a Field or a Property member can be a document, not an identifier, a tenant, a component field or a reference";
        }

        if (storage is not null)
        {
            return $"it is already stored by {storage}";
        }

        if (hasConverter)
        {
            return WithConverter;
        }

        return BoundAsAValue(document);
    }

    /// <summary>
    /// Why a document type is one the driver or Torpor already binds as a value, so registering it
    /// by type would take over every parameter, scalar and projection member of that type: a
    /// provider type, <c>object</c>, an enum (ADR-0021 stores those), or a collection of a provider
    /// type or of its nullable (an array, or a type that implements <c>IEnumerable&lt;T&gt;</c> of
    /// one), which the driver binds as an array. Null for any other type.
    /// </summary>
    private static string? BoundAsAValue(ITypeSymbol document)
    {
        var name = TypeDisplay.Readable(document);

        if (ProviderTypes.Contains(document))
        {
            return $"{name} is a provider type, which a registration by type would take over for every parameter";
        }

        if (document.SpecialType == SpecialType.System_Object)
        {
            return "object names no document type, and a registration of it would take over every parameter typed object";
        }

        if (document.TypeKind == TypeKind.Enum)
        {
            return $"{name} is an enum, stored by AsInteger, AsString or AsNativeEnum";
        }

        return ElementsOf(document).Select(WithoutNullable).Any(ProviderTypes.Contains)
            ? $"{name} is a collection of a provider type, which the driver binds as an array and a registration by type would take over"
            : null;
    }

    /// <summary><c>int?</c> → <c>int</c>: the driver binds <c>int?[]</c> as an array too.</summary>
    private static ITypeSymbol WithoutNullable(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)type).TypeArguments[0]
            : type;

    /// <summary>The element type of an array, and the <c>T</c> of each <c>IEnumerable&lt;T&gt;</c> the type is or implements.</summary>
    private static IEnumerable<ITypeSymbol> ElementsOf(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol array)
        {
            yield return array.ElementType;
        }

        var enumerables = type
            .AllInterfaces.Prepend(type as INamedTypeSymbol)
            .OfType<INamedTypeSymbol>()
            .Where(named =>
                named.OriginalDefinition.SpecialType
                == SpecialType.System_Collections_Generic_IEnumerable_T
            );

        foreach (var enumerable in enumerables)
        {
            yield return enumerable.TypeArguments[0];
        }
    }

    /// <summary>The document type of a field type: <c>Pin?</c> and <c>Preferences?</c> are documents of <c>Pin</c> and <c>Preferences</c>.</summary>
    public static ITypeSymbol DocumentOf(ITypeSymbol fieldType) =>
        fieldType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)fieldType).TypeArguments[0]
            : fieldType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

    /// <summary>The storage a call declares.</summary>
    /// <returns>The conversion, or null (reported) when the metadata cannot be read.</returns>
    public JsonbConversion? Read(
        InvocationExpressionSyntax call,
        ITypeSymbol document,
        string description,
        string criteriaName
    )
    {
        var arguments = call.ArgumentList.Arguments;

        if (arguments.Count != 1)
        {
            return Unreadable(call, description, document, "the call needs exactly one argument");
        }

        var expression = arguments[0].Expression;

        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        var (member, reason) = MetadataOf(expression, document);

        if (member is null)
        {
            return Unreadable(call, description, document, reason);
        }

        var schema = JsonbSchemaReader.Read(
            document,
            member.Context,
            member.Expression,
            call,
            description,
            criteriaName,
            _report
        );

        return new JsonbConversion(
            member.Expression,
            TypeDisplay.Qualified(document),
            document.IsValueType,
            schema,
            schema.AllExposedTypesArePublic
        );
    }

    private (ContextMember? Member, string Reason) MetadataOf(
        ExpressionSyntax expression,
        ITypeSymbol document
    )
    {
        if (ContextMemberOf(expression) is { } member)
        {
            var (metadata, reason) = CheckedAgainst(member, expression, document);

            return (metadata is null ? null : member, reason);
        }

        if (StaticMemberOf(expression) is { } owner)
        {
            var (metadata, reason) = CheckedAgainst(owner, expression, document);

            return (metadata is null ? null : owner, reason);
        }

        if (HiddenContextOf(expression) is { } hidden)
        {
            return (
                null,
                $"the context {TypeDisplay.Readable(hidden)} is not visible to generated code; declare it internal or public, outside private, protected and file types"
            );
        }

        return (
            null,
            $"'{expression}' is neither Context.Default.Member nor an accessible static JsonTypeInfo member"
        );
    }

    /// <summary>
    /// <c>Context.Default.Member</c>: the metadata as generated code names it, the context it came
    /// from and the member's name; null for any other shape.
    /// </summary>
    private ContextMember? ContextMemberOf(ExpressionSyntax expression)
    {
        if (
            expression
            is not MemberAccessExpressionSyntax
            {
                Name: IdentifierNameSyntax member,
                Expression: MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: DefaultMember,
                    Expression: { } contextExpression,
                },
            }
        )
        {
            return null;
        }

        var symbol = _model.GetSymbolInfo(contextExpression, _cancellation).Symbol;

        if (
            symbol is not INamedTypeSymbol context
            || !IsJsonSerializerContext(context)
            || !TypeAccessibility.IsVisibleToGeneratedCode(context)
        )
        {
            return null;
        }

        return new ContextMember(
            $"{TypeDisplay.Qualified(context)}.{DefaultMember}.{member.Identifier.ValueText}",
            context,
            member.Identifier.ValueText
        );
    }

    /// <summary>The context of <c>Context.Default.Member</c> when generated code cannot see it; null otherwise.</summary>
    private INamedTypeSymbol? HiddenContextOf(ExpressionSyntax expression) =>
        expression
            is MemberAccessExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: DefaultMember,
                    Expression: { } contextExpression,
                },
            }
        && _model.GetSymbolInfo(contextExpression, _cancellation).Symbol is INamedTypeSymbol context
        && IsJsonSerializerContext(context)
        && !TypeAccessibility.IsVisibleToGeneratedCode(context)
            ? context
            : null;

    /// <summary>A static field or property of type <c>JsonTypeInfo&lt;T&gt;</c> that generated code can see.</summary>
    private ContextMember? StaticMemberOf(ExpressionSyntax expression)
    {
        var symbol = _model.GetSymbolInfo(expression, _cancellation).Symbol;

        var (type, owner) = symbol switch
        {
            IPropertySymbol { IsStatic: true } property => (property.Type, property.ContainingType),
            IFieldSymbol { IsStatic: true } field => (field.Type, field.ContainingType),
            _ => (null, null),
        };

        var isAccessible =
            symbol is { DeclaredAccessibility: Accessibility.Public or Accessibility.Internal }
            && owner is not null
            && TypeAccessibility.IsVisibleToGeneratedCode(owner)
            && type is not null
            && IsJsonTypeInfo(type);

        return isAccessible
            ? new ContextMember(
                $"{TypeDisplay.Qualified(owner!)}.{symbol!.Name}",
                null,
                symbol.Name
            )
            : null;
    }

    /// <summary>
    /// Refuses metadata of another type than the document's: a bound member by the type argument of
    /// its <c>JsonTypeInfo&lt;T&gt;</c>, an unbound one by the <c>JsonSerializable</c> attribute of
    /// its context that names it (a <c>Pin?</c> is no <c>Pin</c> document).
    /// </summary>
    private (string? Metadata, string Reason) CheckedAgainst(
        ContextMember member,
        ExpressionSyntax expression,
        ITypeSymbol document
    )
    {
        var declared = BoundTypeOf(expression) ?? AttributedTypeOf(member);

        if (declared is not null && !IsDocument(declared, document))
        {
            return (
                null,
                $"'{expression}' is the metadata of {TypeDisplay.Readable(declared)}, not of {TypeDisplay.Readable(document)}"
            );
        }

        return (member.Expression, "");
    }

    /// <summary>The <c>T</c> of the <c>JsonTypeInfo&lt;T&gt;</c> the expression binds to, or null when it does not bind.</summary>
    private ITypeSymbol? BoundTypeOf(ExpressionSyntax expression)
    {
        var type = _model.GetSymbolInfo(expression, _cancellation).Symbol switch
        {
            IPropertySymbol property => property.Type,
            IFieldSymbol field => field.Type,
            _ => null,
        };

        return type is not null && IsJsonTypeInfo(type)
            ? ((INamedTypeSymbol)type).TypeArguments[0]
            : null;
    }

    /// <summary>
    /// The type a context declares for a member name with <c>[JsonSerializable(typeof(T))]</c>: by
    /// its <c>TypeInfoPropertyName</c>, or, without one, by the name System.Text.Json derives from a
    /// plain type (<c>Pin</c>) or from <c>Nullable&lt;T&gt;</c> (<c>NullablePin</c>). Null when no
    /// attribute names it or the name cannot be derived.
    /// </summary>
    private static ITypeSymbol? AttributedTypeOf(ContextMember member)
    {
        if (member.Context is null)
        {
            return null;
        }

        foreach (var attribute in member.Context.GetAttributes())
        {
            if (SerializableTypeOf(attribute) is not { } type)
            {
                continue;
            }

            var name = ExplicitNameOf(attribute) ?? DefaultNameOf(type);

            if (name == member.Name)
            {
                return type;
            }
        }

        return null;
    }

    /// <summary>The <c>T</c> of a <c>[JsonSerializable(typeof(T))]</c>; null for any other attribute.</summary>
    private static ITypeSymbol? SerializableTypeOf(AttributeData attribute)
    {
        var isSerializable =
            attribute.AttributeClass is { } attributeClass
            && attributeClass.Name == JsonSerializableAttribute
            && attributeClass.ContainingNamespace?.ToDisplayString() == SerializationNamespace;

        return isSerializable && attribute.ConstructorArguments.Length > 0
            ? attribute.ConstructorArguments[0].Value as ITypeSymbol
            : null;
    }

    private static string? ExplicitNameOf(AttributeData attribute) =>
        attribute
            .NamedArguments.Where(argument => argument.Key == TypeInfoPropertyName)
            .Select(argument => argument.Value.Value as string)
            .FirstOrDefault();

    private static string? DefaultNameOf(ITypeSymbol? type) =>
        type switch
        {
            INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
            } nullable => DefaultNameOf(nullable.TypeArguments[0]) is { } inner
                ? "Nullable" + inner
                : null,
            INamedTypeSymbol { IsGenericType: false } named => named.Name,
            _ => null,
        };

    private static bool IsDocument(ITypeSymbol declared, ITypeSymbol document) =>
        SymbolEqualityComparer.Default.Equals(
            declared.WithNullableAnnotation(NullableAnnotation.NotAnnotated),
            document
        );

    private static bool IsJsonSerializerContext(ITypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var isContext =
                current.Name == "JsonSerializerContext"
                && current.ContainingNamespace?.ToDisplayString() == SerializationNamespace;

            if (isContext)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsJsonTypeInfo(ITypeSymbol type) =>
        type is INamedTypeSymbol { Arity: 1 } named
        && named.OriginalDefinition.Name == "JsonTypeInfo"
        && named.ContainingNamespace?.ToDisplayString() == MetadataNamespace;

    private JsonbConversion? Unreadable(
        InvocationExpressionSyntax call,
        string description,
        ITypeSymbol document,
        string reason
    )
    {
        _report(
            MappingDiagnostics.UnreadableJsonbMetadata,
            call,
            [description, TypeDisplay.Readable(document), reason]
        );

        return null;
    }

    /// <summary>The metadata as generated code names it, the context that holds it (null for a static member) and its name.</summary>
    private sealed record ContextMember(string Expression, INamedTypeSymbol? Context, string Name);
}
