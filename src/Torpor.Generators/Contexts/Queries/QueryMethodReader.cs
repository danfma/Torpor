using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// Reads a partial method that is a repository query into a <see cref="QueryMethod"/>, whichever
/// its kind: how its implementation must repeat it, what its return type asks for and what its
/// parameters are. The kind adds its own <see cref="QuerySource"/>. Its types are bound: the
/// context reader leaves a method with a type the compiler refused unread.
/// </summary>
internal static class QueryMethodReader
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

    public static QueryMethod Read(
        IMethodSymbol method,
        MethodDeclarationSyntax syntax,
        string kind,
        QuerySource source
    )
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
            method.IsGenericMethod,
            method.RefKind != RefKind.None,
            ReturnOf(method.ReturnType, syntax.ReturnType),
            EquatableArray.From(parameters),
            SourceAnchor.Of(syntax.Identifier),
            kind,
            SyntaxFacts.GetText(method.DeclaredAccessibility),
            source
        );
    }

    private static QueryParameter ParameterOf(IParameterSymbol parameter, ParameterSyntax syntax)
    {
        var type = TypeDisplay.Qualified(parameter.Type);

        return new QueryParameter(
            parameter.Name,
            type,
            OverloadIdentity.ParameterOf(parameter.Type, parameter.RefKind != RefKind.None),
            TypeDisplay.Readable(parameter.Type),
            type == ContextNames.CancellationToken,
            parameter.RefKind != RefKind.None,
            parameter.Type.NullableAnnotation == NullableAnnotation.Annotated,
            SourceAnchor.Of(syntax),
            ElementOf(parameter.Type),
            FetchedBy(parameter.Type),
            TypeDisplay.Qualified(Unwrapped(parameter.Type).Row.WithNullableAnnotation(default))
                == ContextNames.Page,
            parameter.IsOptional
        );
    }

    /// <summary>
    /// What an array or a collection holds; nothing for a <c>string</c>, which is one value, or for a
    /// <c>ref struct</c>, which an <c>async</c> method cannot read.
    /// </summary>
    private static QueryElement? ElementOf(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_String || type.IsRefLikeType)
        {
            return null;
        }

        var element = type is IArrayTypeSymbol { IsSZArray: true } array
            ? array.ElementType
            : ElementsOf(type).FirstOrDefault();

        return element is null
            ? null
            : new QueryElement(
                TypeDisplay.Qualified(element),
                element.NullableAnnotation == NullableAnnotation.Annotated
                    || element.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T,
                CollectionKindOf(type, element)
            );
    }

    /// <summary>The element of every <c>IEnumerable&lt;T&gt;</c> the type is, its own first.</summary>
    private static IEnumerable<ITypeSymbol> ElementsOf(ITypeSymbol type) =>
        type
            .AllInterfaces.Prepend(type as INamedTypeSymbol)
            .Where(candidate =>
                candidate?.OriginalDefinition.SpecialType
                == SpecialType.System_Collections_Generic_IEnumerable_T
            )
            .Select(candidate => candidate!.TypeArguments[0]);

    private static CollectionKind CollectionKindOf(ITypeSymbol type, ITypeSymbol element)
    {
        if (type is IArrayTypeSymbol)
        {
            return CollectionKind.Array;
        }

        if (type.IsReferenceType)
        {
            return CollectionKind.Reference;
        }

        if (IsGeneric(type, "System.Collections.Immutable", "ImmutableArray"))
        {
            return CollectionKind.ImmutableArray;
        }

        return EnumeratesOtherThan(type, element)
            ? CollectionKind.ValueByInterface
            : CollectionKind.Value;
    }

    /// <summary>Whether a spread of the type, which takes its public <c>GetEnumerator</c>, would not give the element.</summary>
    private static bool EnumeratesOtherThan(ITypeSymbol type, ITypeSymbol element)
    {
        var enumerator = type.GetMembers("GetEnumerator")
            .OfType<IMethodSymbol>()
            .FirstOrDefault(method =>
                method
                    is {
                        DeclaredAccessibility: Accessibility.Public,
                        IsStatic: false,
                        IsGenericMethod: false,
                        Parameters.IsEmpty: true,
                    }
            )
            ?.ReturnType;

        // Without one, a spread takes the interface, and does not compile when there are two (CS1640).
        if (enumerator is null)
        {
            return ElementsOf(type).Skip(1).Any();
        }

        var current = BasesOf(enumerator)
            .Concat(enumerator.AllInterfaces)
            .SelectMany(candidate => candidate.GetMembers("Current"))
            .OfType<IPropertySymbol>()
            .FirstOrDefault();

        return !SymbolEqualityComparer.Default.Equals(current?.Type, element);
    }

    private static IEnumerable<ITypeSymbol> BasesOf(ITypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            yield return current;
        }
    }

    /// <summary>The entity of an <c>Association&lt;TEntity&gt;</c>, or of a type derived from it.</summary>
    private static MappedEntityName? FetchedBy(ITypeSymbol type)
    {
        for (
            var current = type as INamedTypeSymbol;
            current is not null;
            current = current.BaseType
        )
        {
            if (current.TypeArguments.Length != 1)
            {
                continue;
            }

            var entity = current.TypeArguments[0];
            var identity = ClrIdentity.KeyOf(entity);

            if (ClrIdentity.KeyOf(current) == $"{ContextNames.AssociationIdentity}<{identity}>")
            {
                return new MappedEntityName(entity.Name, identity);
            }
        }

        return null;
    }

    private static QueryReturn ReturnOf(ITypeSymbol type, TypeSyntax syntax)
    {
        var display = type.ToDisplayString(DisplayFormats.Short);
        var anchor = SourceAnchor.Of(syntax);

        if (IsPlain(type, ContextNames.ValueTaskNamespace, ContextNames.ValueTaskTypeName))
        {
            return new QueryReturn(ReturnShape.None, null, null, display, anchor);
        }

        if (!IsGeneric(type, ContextNames.ValueTaskNamespace, ContextNames.ValueTaskTypeName))
        {
            return new QueryReturn(ReturnShape.Unsupported, null, null, display, anchor);
        }

        var result = ((INamedTypeSymbol)type).TypeArguments[0];

        if (result.SpecialType == SpecialType.System_Int64)
        {
            return new QueryReturn(
                ReturnShape.Count,
                null,
                null,
                display,
                anchor,
                "long",
                RowIsProvider: true,
                RowIsValueType: true
            );
        }

        if (result.SpecialType == SpecialType.System_Boolean)
        {
            return new QueryReturn(
                ReturnShape.Exists,
                null,
                null,
                display,
                anchor,
                "bool",
                RowIsProvider: true,
                RowIsValueType: true
            );
        }

        return IsGeneric(result, ContextNames.ListNamespace, ContextNames.ListTypeName)
            ? ListOf((INamedTypeSymbol)result, display, anchor)
            : SingleOf(result, display, anchor);
    }

    /// <summary>
    /// A list of rows. A nullable list (<c>IList&lt;T&gt;?</c>) or a list of nullable rows
    /// (<c>IList&lt;T?&gt;</c>) is another type than the one the session returns: it is still a
    /// list here, with the two annotations recorded, and each kind decides what it accepts.
    /// </summary>
    private static QueryReturn ListOf(INamedTypeSymbol list, string display, SourceAnchor anchor)
    {
        var (row, rowIsNullable) = Unwrapped(list.TypeArguments[0]);

        return new QueryReturn(
            ReturnShape.List,
            ClrIdentity.KeyOf(row),
            row.Name,
            display,
            anchor,
            RowTypeOf(row),
            list.NullableAnnotation == NullableAnnotation.Annotated,
            rowIsNullable
                || list.TypeArguments[0].NullableAnnotation == NullableAnnotation.Annotated,
            ProviderTypes.Contains(row),
            row.IsValueType
        );
    }

    /// <summary>One row: zero or one when annotated, exactly one when not, and neither where annotations are off.</summary>
    private static QueryReturn SingleOf(ITypeSymbol declared, string display, SourceAnchor anchor)
    {
        var (row, _) = Unwrapped(declared);

        var shape = declared.NullableAnnotation switch
        {
            NullableAnnotation.Annotated => ReturnShape.Optional,
            NullableAnnotation.NotAnnotated => ReturnShape.Single,
            _ => ReturnShape.Oblivious,
        };

        return new QueryReturn(
            shape,
            ClrIdentity.KeyOf(row),
            row.Name,
            display,
            anchor,
            RowTypeOf(row),
            RowIsProvider: ProviderTypes.Contains(row),
            RowIsValueType: row.IsValueType
        );
    }

    /// <summary>The type of a row without its nullable value type wrapper (<c>long?</c> gives <c>long</c>) and whether it had one.</summary>
    private static (ITypeSymbol Row, bool IsNullable) Unwrapped(ITypeSymbol row) =>
        row
            is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
            } nullable
            ? (nullable.TypeArguments[0], true)
            : (row, false);

    /// <summary>The name of a row type in generated code, without a nullable annotation.</summary>
    private static string RowTypeOf(ITypeSymbol row) =>
        TypeDisplay.Qualified(row.WithNullableAnnotation(NullableAnnotation.NotAnnotated));

    private static bool IsPlain(ITypeSymbol type, string @namespace, string name) =>
        type is INamedTypeSymbol { Arity: 0 } named
        && named.Name == name
        && named.ContainingNamespace.ToDisplayString() == @namespace;

    private static bool IsGeneric(ITypeSymbol type, string @namespace, string name) =>
        type is INamedTypeSymbol { Arity: 1 } named
        && named.Name == name
        && named.ContainingNamespace.ToDisplayString() == @namespace;
}
