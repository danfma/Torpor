using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Reads the reference type an infrastructure assembly declares with
/// <c>[assembly: ReferenceType(typeof(Reference&lt;,&gt;))]</c> and checks it against the shape contract
/// of ADR-0022 (Decision 2), on metadata only: public members and struct members survive in
/// reference assemblies (ADR-0003, finding 2), method bodies do not, so what a body does is the
/// startup probe's to check. It never throws: a half-typed declaration is a refusal with a reason.
/// </summary>
internal static class ReferenceTypes
{
    private const string AttributeName = "Torpor.Mapping.ReferenceTypeAttribute";

    private const string UnionAttributeName = "System.Runtime.CompilerServices.UnionAttribute";

    private const string UnionMembersName = "IUnionMembers";

    private const string TryGetValueName = "TryGetValue";

    private const string HasValueName = "HasValue";

    private const int Arity = 2;

    private const int TargetOrdinal = 0;

    private const int KeyOrdinal = 1;

    /// <summary>The declaration of the compilation's assembly: none, refused with its reason, or accepted.</summary>
    public static ReferenceTypeModel Find(Compilation compilation)
    {
        var attribute = AttributeOf(compilation);

        if (attribute is null)
        {
            return ReferenceTypeModel.None;
        }

        if (
            attribute.ConstructorArguments.Length != 1
            || attribute.ConstructorArguments[0].Value is not INamedTypeSymbol named
        )
        {
            return Refused(
                attribute,
                "the declared type",
                "the attribute does not name a type that can be read: pass typeof(Reference<,>)"
            );
        }

        if (named is IErrorTypeSymbol error)
        {
            return Unresolved(attribute, error);
        }

        var display = TypeDisplay.Readable(named.OriginalDefinition);

        return NamedProblem(compilation, named, display) is { } problem
            ? Refused(attribute, display, problem)
            : Accept(attribute, named.OriginalDefinition, display);
    }

    /// <summary>
    /// The definition of the reference type the assembly declares, when <see cref="Find"/> accepts it:
    /// the field-use read compares the fields of references with it.
    /// </summary>
    public static INamedTypeSymbol? AcceptedDefinition(Compilation compilation) =>
        Find(compilation).Shape is not null
        && AttributeOf(compilation)?.ConstructorArguments[0].Value is INamedTypeSymbol named
            ? named.OriginalDefinition
            : null;

    private static AttributeData? AttributeOf(Compilation compilation) =>
        compilation
            .Assembly.GetAttributes()
            .FirstOrDefault(candidate =>
                candidate.AttributeClass?.ToDisplayString() == AttributeName
            );

    /// <summary>
    /// A type the compiler could not bind: rule 0 when it exists but is not accessible from this
    /// assembly (an internal type of the domain without <c>InternalsVisibleTo</c>), else a type that
    /// is not there.
    /// </summary>
    private static ReferenceTypeModel Unresolved(AttributeData attribute, IErrorTypeSymbol error)
    {
        var candidate = error.CandidateSymbols.OfType<INamedTypeSymbol>().FirstOrDefault();

        if (error.CandidateReason == CandidateReason.Inaccessible && candidate is not null)
        {
            var display = TypeDisplay.Readable(candidate.OriginalDefinition);

            return Refused(
                attribute,
                display,
                $"rule 0: '{display}' is not accessible from this assembly; make it public, or internal with InternalsVisibleTo"
            );
        }

        return Refused(
            attribute,
            "the declared type",
            $"the attribute names '{error.Name}', which cannot be found: pass typeof(Reference<,>) of a type the assembly can see"
        );
    }

    private static ReferenceTypeModel Refused(
        AttributeData attribute,
        string display,
        string problem
    ) => new(true, display, problem, null, DeclarationOf(attribute));

    /// <summary>Where the attribute is applied, for the diagnostics about the type itself.</summary>
    private static SourceSpan? DeclarationOf(AttributeData attribute) =>
        attribute.ApplicationSyntaxReference?.GetSyntax() is { } syntax
            ? SourceSpan.Of(syntax)
            : null;

    /// <summary>The first rule (0 to 3) the declared type fails, with what was found; <see langword="null"/> when it has the shape.</summary>
    private static string? NamedProblem(
        Compilation compilation,
        INamedTypeSymbol named,
        string display
    )
    {
        var definition = named.OriginalDefinition;

        return AccessProblem(compilation, definition, display)
            ?? KindProblem(named, definition, display);
    }

    private static ReferenceTypeModel Accept(
        AttributeData attribute,
        INamedTypeSymbol definition,
        string display
    )
    {
        if (ConstructorProblem(definition, display, out var states) is { } problem)
        {
            return Refused(attribute, display, problem);
        }

        if (MemberProblem(definition, display, states) is { } missing)
        {
            return Refused(attribute, display, missing);
        }

        var isUnion = definition
            .GetAttributes()
            .Any(applied => applied.AttributeClass?.ToDisplayString() == UnionAttributeName);

        var shape = new ReferenceTypeShapeModel(
            TypeDisplay.Open(definition),
            TypeDisplay.Open(states.Loaded.Definition),
            states.Loaded.Property,
            TypeDisplay.Open(states.Unloaded.Definition),
            states.Unloaded.Property,
            isUnion,
            states.Loaded.IsNullable && states.Unloaded.IsNullable,
            ConstraintsOf(definition.TypeParameters[TargetOrdinal]),
            ConstraintsOf(definition.TypeParameters[KeyOrdinal])
        );

        return new ReferenceTypeModel(true, display, null, shape, DeclarationOf(attribute));
    }

    private static ParameterConstraints ConstraintsOf(ITypeParameterSymbol parameter) =>
        new(
            parameter.Name,
            parameter.HasReferenceTypeConstraint,
            // Roslyn reports 'unmanaged' as a value-type constraint too; the unmanaged one is the stricter.
            parameter.HasValueTypeConstraint && !parameter.HasUnmanagedTypeConstraint,
            parameter.HasUnmanagedTypeConstraint,
            parameter.HasConstructorConstraint,
            EquatableArray.From(parameter.ConstraintTypes.Select(ConstraintSpelling))
        );

    /// <summary>
    /// A constraint type as text, with the definition's own type parameters as <c>{0}</c> (the target)
    /// and <c>{1}</c> (the key), so a closure substitutes type-argument positions and nothing else.
    /// </summary>
    private static string ConstraintSpelling(ITypeSymbol type) =>
        type switch
        {
            ITypeParameterSymbol { TypeParameterKind: TypeParameterKind.Type } parameter => "{"
                + parameter.Ordinal
                + "}",
            INamedTypeSymbol { IsGenericType: true } generic => TypeDisplay.Open(generic)
                + "<"
                + string.Join(", ", generic.TypeArguments.Select(ConstraintSpelling))
                + ">",
            _ => TypeDisplay.Identity(type),
        };

    private static string? AccessProblem(
        Compilation compilation,
        INamedTypeSymbol definition,
        string display
    ) =>
        compilation.IsSymbolAccessibleWithin(definition, compilation.Assembly)
            ? null
            : $"rule 0: '{display}' is not accessible from this assembly; make it public, or internal with InternalsVisibleTo";

    private static string? KindProblem(
        INamedTypeSymbol named,
        INamedTypeSymbol definition,
        string display
    )
    {
        if (!named.IsGenericType)
        {
            return $"rule 1: '{display}' is not generic; it needs two type parameters, the target and its key";
        }

        if (!named.IsUnboundGenericType)
        {
            return $"rule 1: '{TypeDisplay.Readable(named)}' is a closed type; name the open definition, such as typeof(Reference<,>)";
        }

        if (definition.Arity != Arity)
        {
            return $"rule 1: '{display}' has {definition.Arity} type parameters, not {Arity} (the target and its key)";
        }

        return definition.IsValueType
            ? null
            : $"rule 1: '{display}' is a {(definition.TypeKind == TypeKind.Interface ? "interface" : "class")}, not a struct";
    }

    /// <summary>Rule 2: exactly two public one-parameter constructors, one per state type.</summary>
    private static string? ConstructorProblem(
        INamedTypeSymbol definition,
        string display,
        out States states
    )
    {
        states = default;

        var oneParameter = definition
            .InstanceConstructors.Where(constructor => constructor.Parameters.Length == 1)
            .ToList();

        var published = oneParameter
            .Where(constructor => constructor.DeclaredAccessibility == Accessibility.Public)
            .ToList();

        if (published.Count != 2)
        {
            return CountProblem(definition, display, oneParameter.Count, published.Count);
        }

        State? loaded = null;
        State? unloaded = null;

        foreach (var constructor in published)
        {
            var parameter = constructor.Parameters[0].Type;
            var inner = Unwrap(parameter, out var isNullable);

            if (StateOf(definition, inner, isNullable, display, out var state) is { } problem)
            {
                return problem;
            }

            if (state.Ordinal == TargetOrdinal && loaded is null)
            {
                loaded = state;
            }
            else if (state.Ordinal == KeyOrdinal && unloaded is null)
            {
                unloaded = state;
            }
            else
            {
                return $"rule 2: both constructors of '{display}' take the same state";
            }
        }

        if (loaded is null || unloaded is null)
        {
            return $"rule 2: '{display}' needs one constructor for the loaded state and one for the key-only state";
        }

        states = new States(loaded, unloaded);

        return null;
    }

    private static string CountProblem(
        INamedTypeSymbol definition,
        string display,
        int declared,
        int published
    )
    {
        if (published > 2)
        {
            return $"rule 2: '{display}' has {published} public one-parameter constructors; exactly two are allowed, one per state, because a third case could not be written";
        }

        if (declared > published)
        {
            return $"rule 2: '{display}' has a one-parameter constructor that is not public; both state constructors must be public";
        }

        var isProviderForm =
            definition.GetTypeMembers().Any(member => member.Name == UnionMembersName)
            || definition.AllInterfaces.Any(@interface => @interface.Name == UnionMembersName);

        return isProviderForm
            ? $"rule 2: '{display}' uses the {UnionMembersName} provider form; declare one public constructor per state instead"
            : $"rule 2: '{display}' has {published} public one-parameter constructors; it needs two, one for the loaded state and one for the key-only state";
    }

    /// <summary>One constructor parameter as a state type: a struct over the target or the key, with its content property.</summary>
    private static string? StateOf(
        INamedTypeSymbol definition,
        ITypeSymbol type,
        bool isNullable,
        string display,
        out State state
    )
    {
        state = null!;

        if (type is ITypeParameterSymbol raw)
        {
            return $"rule 2: a constructor of '{display}' takes the raw type parameter '{raw.Name}'; take a state type that wraps it (such as Loaded<{raw.Name}>), raw case types are not accepted";
        }

        if (
            type is not INamedTypeSymbol { IsValueType: true, TypeArguments.Length: 1 } stateType
            || stateType.TypeArguments[0] is not ITypeParameterSymbol wrapped
            || !SymbolEqualityComparer.Default.Equals(wrapped.ContainingSymbol, definition)
        )
        {
            return $"rule 2: a constructor of '{display}' takes '{TypeDisplay.Readable(type)}', which is not a state type; a state type is a struct over the target or the key type parameter";
        }

        var stateDefinition = stateType.OriginalDefinition;
        var content = stateDefinition.TypeParameters[0];

        var takesContent = stateDefinition.InstanceConstructors.Any(constructor =>
            constructor.DeclaredAccessibility == Accessibility.Public
            && constructor.Parameters.Length == 1
            && SymbolEqualityComparer.Default.Equals(constructor.Parameters[0].Type, content)
        );

        if (!takesContent)
        {
            return $"rule 2: the state type '{TypeDisplay.Readable(stateDefinition)}' has no public constructor taking {content.Name}";
        }

        var properties = stateDefinition
            .GetMembers()
            .OfType<IPropertySymbol>()
            .Where(property =>
                property is { DeclaredAccessibility: Accessibility.Public, IsStatic: false }
                && SymbolEqualityComparer.Default.Equals(property.Type, content)
            )
            .ToList();

        if (properties.Count != 1)
        {
            return $"rule 2: the state type '{TypeDisplay.Readable(stateDefinition)}' has {properties.Count} public instance properties of type {content.Name}; it needs exactly one, which the generator reads";
        }

        state = new State(wrapped.Ordinal, stateDefinition, properties[0].Name, isNullable);

        return null;
    }

    /// <summary>Rule 3: public <c>HasValue</c> and one public <c>TryGetValue</c> per state.</summary>
    private static string? MemberProblem(INamedTypeSymbol definition, string display, States states)
    {
        var hasValue = definition
            .GetMembers(HasValueName)
            .OfType<IPropertySymbol>()
            .Any(property =>
                property
                    is {
                        DeclaredAccessibility: Accessibility.Public,
                        IsStatic: false,
                        GetMethod: not null,
                        Type.SpecialType: SpecialType.System_Boolean,
                    }
            );

        if (!hasValue)
        {
            return $"rule 3: '{display}' has no public instance bool property {HasValueName}";
        }

        foreach (var state in new[] { states.Loaded, states.Unloaded })
        {
            if (!HasTryGetValue(definition, state))
            {
                return $"rule 3: '{display}' has no public instance bool {TryGetValueName}(out {TypeDisplay.Readable(state.Definition)}) for its {(state.Ordinal == TargetOrdinal ? "loaded" : "key-only")} state";
            }
        }

        return null;
    }

    private static bool HasTryGetValue(INamedTypeSymbol definition, State state) =>
        definition
            .GetMembers(TryGetValueName)
            .OfType<IMethodSymbol>()
            .Any(method => TakesState(definition, method, state));

    private static bool TakesState(INamedTypeSymbol definition, IMethodSymbol method, State state)
    {
        var isCandidate =
            method
                is {
                    DeclaredAccessibility: Accessibility.Public,
                    IsStatic: false,
                    ReturnType.SpecialType: SpecialType.System_Boolean,
                }
            && method.Parameters.Length == 1
            && method.Parameters[0].RefKind == RefKind.Out;

        return isCandidate
            && method.Parameters[0].Type is INamedTypeSymbol { TypeArguments.Length: 1 } type
            && SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, state.Definition)
            && SymbolEqualityComparer.Default.Equals(
                type.TypeArguments[0],
                definition.TypeParameters[state.Ordinal]
            );
    }

    private static ITypeSymbol Unwrap(ITypeSymbol type, out bool isNullable)
    {
        if (
            type is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T,
                TypeArguments.Length: 1,
            } nullable
        )
        {
            isNullable = true;

            return nullable.TypeArguments[0];
        }

        isNullable = false;

        return type;
    }

    private sealed record State(
        int Ordinal,
        INamedTypeSymbol Definition,
        string Property,
        bool IsNullable
    );

    private readonly record struct States(State Loaded, State Unloaded);
}
