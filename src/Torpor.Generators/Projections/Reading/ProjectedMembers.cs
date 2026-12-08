using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Projections.Reading;

/// <summary>A member as read, with what only the reader needs to report about it.</summary>
/// <param name="Member">The member the emitter writes.</param>
/// <param name="IsOblivious">Whether its reference type was declared without nullable annotations.</param>
internal sealed record ReadMember(ProjectedMember Member, bool IsOblivious);

/// <summary>
/// The members a row fills in a projected class (ADR-0006, Decision 7): the constructor's
/// parameters first, each taking the columns of the property whose name equals its own ignoring
/// case; then the public <c>set</c> and <c>init</c> properties no parameter matched, the type's own
/// before its base types'. A <c>required</c> member is initialized even when a parameter matched
/// it, unless the constructor has <c>[SetsRequiredMembers]</c>, as C# demands (<c>CS9035</c>).
/// </summary>
internal static class ProjectedMembers
{
    private const string SetsRequiredMembers =
        "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";

    public static IReadOnlyList<ReadMember> Of(INamedTypeSymbol type, IMethodSymbol constructor)
    {
        var properties = PublicPropertiesOf(type);
        var forcesRequired = !SetsRequired(constructor);
        var matched = new HashSet<IPropertySymbol>(SymbolEqualityComparer.Default);
        var members = new List<ReadMember>();

        foreach (var parameter in constructor.Parameters)
        {
            var property = PropertyMatching(parameter, properties);

            if (property is not null)
            {
                matched.Add(property);
            }

            var alsoInitialized =
                property is { IsRequired: true } && forcesRequired && IsSettable(property)
                    ? property.Name
                    : null;

            members.Add(
                Member(
                    property?.Name ?? parameter.Name,
                    parameter.Type,
                    MemberRole.Parameter(DefaultValueExpression.Of(parameter), alsoInitialized)
                )
            );
        }

        foreach (var property in properties.Where(IsSettable).Where(p => !matched.Contains(p)))
        {
            var initialized =
                property.SetMethod!.IsInitOnly || (property.IsRequired && forcesRequired);

            members.Add(
                Member(
                    property.Name,
                    property.Type,
                    initialized
                        ? MemberRole.Initialized(property.Name)
                        : MemberRole.Assigned(property.Name)
                )
            );
        }

        if (forcesRequired)
        {
            members.AddRange(
                RequiredFieldsOf(type)
                    .Select(field =>
                        Member(field.Name, field.Type, MemberRole.Initialized(field.Name))
                    )
            );
        }

        return members;
    }

    /// <summary>
    /// The <c>required</c> members C# wants in the object initializer that the projection cannot
    /// set, because it fills public members only: possible in an <c>internal</c> class, whose
    /// required members may be internal. Without this, the generated code would not compile
    /// (<c>CS9035</c>).
    /// </summary>
    public static IReadOnlyList<string> HiddenRequiredOf(
        INamedTypeSymbol type,
        IMethodSymbol constructor
    )
    {
        var hidden = new List<string>();

        if (SetsRequired(constructor))
        {
            return hidden;
        }

        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                var isHidden = member switch
                {
                    IPropertySymbol { IsRequired: true } property => property.DeclaredAccessibility
                        != Accessibility.Public
                        || !IsSettable(property),
                    IFieldSymbol { IsRequired: true } field => field.DeclaredAccessibility
                        != Accessibility.Public,
                    _ => false,
                };

                if (isHidden)
                {
                    hidden.Add(member.Name);
                }
            }
        }

        return hidden;
    }

    private static ReadMember Member(string name, ITypeSymbol type, MemberRole role)
    {
        var lifted = type
            is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T,
            } nullable
            ? nullable.TypeArguments[0]
            : null;

        var value = lifted ?? type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        var isOblivious =
            type is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.None };

        var isNullable =
            lifted is not null
            || type
                is {
                    IsReferenceType: true,
                    NullableAnnotation: not NullableAnnotation.NotAnnotated
                };

        return new ReadMember(
            new ProjectedMember(
                name,
                EquatableArray.From(AcceptedNamesOf(name)),
                TypeDisplay.Qualified(value),
                isNullable,
                value.IsValueType,
                TypedGetters.Of(value),
                ProviderTypes.Contains(value),
                role
            ),
            isOblivious
        );
    }

    /// <summary>
    /// The member's name and its snake_case form (ADR-0002's convention: <c>PlacedAt</c> accepts
    /// <c>PlacedAt</c> and <c>placed_at</c>); one name when both are equal ignoring case.
    /// </summary>
    private static IEnumerable<string> AcceptedNamesOf(string name)
    {
        var column = ColumnNaming.ColumnName(name);

        return string.Equals(name, column, StringComparison.OrdinalIgnoreCase)
            ? [name]
            : [name, column];
    }

    /// <summary>The public instance properties, the type's own first; a hidden or overridden one once.</summary>
    private static List<IPropertySymbol> PublicPropertiesOf(INamedTypeSymbol type)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var properties = new List<IPropertySymbol>();

        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>())
            {
                var isCandidate =
                    property
                        is {
                            IsStatic: false,
                            IsIndexer: false,
                            DeclaredAccessibility: Accessibility.Public
                        }
                    && seen.Add(property.Name);

                if (isCandidate)
                {
                    properties.Add(property);
                }
            }
        }

        return properties;
    }

    private static IEnumerable<IFieldSymbol> RequiredFieldsOf(INamedTypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var field in current.GetMembers().OfType<IFieldSymbol>())
            {
                if (field is { IsRequired: true, DeclaredAccessibility: Accessibility.Public })
                {
                    yield return field;
                }
            }
        }
    }

    /// <summary>The property of the parameter's name: the exact one, else the first that differs only in case.</summary>
    private static IPropertySymbol? PropertyMatching(
        IParameterSymbol parameter,
        IReadOnlyList<IPropertySymbol> properties
    ) =>
        properties.FirstOrDefault(property =>
            property.Name == parameter.Name && SameType(property, parameter)
        )
        ?? properties.FirstOrDefault(property =>
            string.Equals(property.Name, parameter.Name, StringComparison.OrdinalIgnoreCase)
            && SameType(property, parameter)
        );

    /// <summary>A property of another type than the parameter is another member: one value cannot fill both.</summary>
    private static bool SameType(IPropertySymbol property, IParameterSymbol parameter) =>
        SymbolEqualityComparer.Default.Equals(property.Type, parameter.Type);

    private static bool IsSettable(IPropertySymbol property) =>
        property.SetMethod is { DeclaredAccessibility: Accessibility.Public };

    private static bool SetsRequired(IMethodSymbol constructor) =>
        constructor
            .GetAttributes()
            .Any(attribute => attribute.AttributeClass?.ToDisplayString() == SetsRequiredMembers);
}
