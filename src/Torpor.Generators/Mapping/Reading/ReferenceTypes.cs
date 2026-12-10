using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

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
    public static ReferenceTypeDeclaration Find(Compilation compilation)
    {
        var attribute = compilation
            .Assembly.GetAttributes()
            .FirstOrDefault(candidate =>
                candidate.AttributeClass?.ToDisplayString() == AttributeName
            );

        if (attribute is null)
        {
            return ReferenceTypeDeclaration.None;
        }

        if (
            attribute.ConstructorArguments.Length != 1
            || attribute.ConstructorArguments[0].Value is not INamedTypeSymbol named
        )
        {
            return ReferenceTypeDeclaration.Refused(
                "the declared type",
                "the attribute does not name a type that can be read: pass typeof(Reference<,>)"
            );
        }

        if (named is IErrorTypeSymbol error)
        {
            return Unresolved(error);
        }

        var display = TypeDisplay.Readable(named.OriginalDefinition);

        return NamedProblem(compilation, named, display) is { } problem
            ? ReferenceTypeDeclaration.Refused(display, problem)
            : Accept(named.OriginalDefinition, display);
    }

    /// <summary>
    /// A type the compiler could not bind: rule 0 when it exists but is not accessible from this
    /// assembly (an internal type of the domain without <c>InternalsVisibleTo</c>), else a type that
    /// is not there.
    /// </summary>
    private static ReferenceTypeDeclaration Unresolved(IErrorTypeSymbol error)
    {
        var candidate = error.CandidateSymbols.OfType<INamedTypeSymbol>().FirstOrDefault();

        if (error.CandidateReason == CandidateReason.Inaccessible && candidate is not null)
        {
            var display = TypeDisplay.Readable(candidate.OriginalDefinition);

            return ReferenceTypeDeclaration.Refused(
                display,
                $"rule 0: '{display}' is not accessible from this assembly; make it public, or internal with InternalsVisibleTo"
            );
        }

        return ReferenceTypeDeclaration.Refused(
            "the declared type",
            $"the attribute names '{error.Name}', which cannot be found: pass typeof(Reference<,>) of a type the assembly can see"
        );
    }

    /// <summary>
    /// Rule 4 (ADR-0022): the definition closed over <paramref name="target"/> and
    /// <paramref name="key"/> satisfies its constraints; the first one it breaks, or <see langword="null"/>.
    /// </summary>
    public static string? ConstraintProblem(
        INamedTypeSymbol definition,
        ITypeSymbol target,
        ITypeSymbol key
    )
    {
        var arguments = new[] { target, key };

        for (var ordinal = 0; ordinal < Arity; ordinal++)
        {
            var parameter = definition.TypeParameters[ordinal];
            var argument = arguments[ordinal];

            if (BrokenConstraint(parameter, argument, arguments) is { } broken)
            {
                return $"'{TypeDisplay.Readable(argument)}' {broken}";
            }
        }

        return null;
    }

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

    private static ReferenceTypeDeclaration Accept(INamedTypeSymbol definition, string display)
    {
        if (ConstructorProblem(definition, display, out var states) is { } problem)
        {
            return ReferenceTypeDeclaration.Refused(display, problem);
        }

        if (MemberProblem(definition, display, states) is { } missing)
        {
            return ReferenceTypeDeclaration.Refused(display, missing);
        }

        var isUnion = definition
            .GetAttributes()
            .Any(attribute => attribute.AttributeClass?.ToDisplayString() == UnionAttributeName);

        return ReferenceTypeDeclaration.Accepted(
            display,
            new ReferenceTypeShape(
                definition,
                states.Loaded.Definition,
                states.Loaded.Property,
                states.Unloaded.Definition,
                states.Unloaded.Property,
                isUnion,
                states.Loaded.IsNullable && states.Unloaded.IsNullable
            )
        );
    }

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

    private static string? BrokenConstraint(
        ITypeParameterSymbol parameter,
        ITypeSymbol argument,
        IReadOnlyList<ITypeSymbol> arguments
    )
    {
        if (parameter.HasReferenceTypeConstraint && !argument.IsReferenceType)
        {
            return $"is not a reference type, which the constraint 'where {parameter.Name} : class' requires";
        }

        if (
            (parameter.HasValueTypeConstraint || parameter.HasUnmanagedTypeConstraint)
            && !argument.IsValueType
        )
        {
            return $"is not a value type, which the constraint 'where {parameter.Name} : struct' requires";
        }

        foreach (var constraint in parameter.ConstraintTypes)
        {
            var required = Substitute(constraint, arguments);

            if (!Satisfies(argument, required))
            {
                return $"does not satisfy the constraint 'where {parameter.Name} : {TypeDisplay.Readable(required)}'";
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the argument is the required type or implements, or derives from, it: what a constraint
    /// type asks. Metadata only, so it needs no conversion classifier.
    /// </summary>
    private static bool Satisfies(ITypeSymbol argument, ITypeSymbol required)
    {
        if (SymbolEqualityComparer.Default.Equals(argument, required))
        {
            return true;
        }

        if (required.TypeKind == TypeKind.Interface)
        {
            return argument.AllInterfaces.Any(@interface =>
                SymbolEqualityComparer.Default.Equals(@interface, required)
            );
        }

        for (var current = argument.BaseType; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, required))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The constraint type with the definition's type parameters replaced by the arguments of the closure.</summary>
    private static ITypeSymbol Substitute(ITypeSymbol type, IReadOnlyList<ITypeSymbol> arguments) =>
        type switch
        {
            ITypeParameterSymbol { Ordinal: var ordinal, TypeParameterKind: TypeParameterKind.Type }
                when ordinal < arguments.Count => arguments[ordinal],
            INamedTypeSymbol { IsGenericType: true } generic =>
                generic.OriginalDefinition.Construct([
                    .. generic.TypeArguments.Select(argument => Substitute(argument, arguments)),
                ]),
            _ => type,
        };

    private sealed record State(
        int Ordinal,
        INamedTypeSymbol Definition,
        string Property,
        bool IsNullable
    );

    private readonly record struct States(State Loaded, State Unloaded);
}
