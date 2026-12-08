using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Projections;

/// <summary>
/// A class a result is projected into, as the emitter needs it: no Roslyn symbol, so it compares
/// by value in the cached pipeline. Its identity is <see cref="QualifiedName"/>, which carries the
/// nullable annotations of its type arguments, together with how its members read NULL (ADR-0006, Decision 7).
/// </summary>
/// <param name="QualifiedName">The name in generated code: <c>global::Shop.PageItem&lt;string?&gt;</c>.</param>
/// <param name="ReadableName">The name in messages: <c>Shop.PageItem&lt;string?&gt;</c>.</param>
/// <param name="SimpleName">The identifier the generated type names start with: <c>PageItem</c>.</param>
/// <param name="Members">The members a result fills, in shape order.</param>
internal sealed record ProjectedType(
    string QualifiedName,
    string ReadableName,
    string SimpleName,
    EquatableArray<ProjectedMember> Members
);

/// <summary>One member of a projected type and how a row fills it.</summary>
/// <param name="Name">The property's name, or the parameter's when no property matches it.</param>
/// <param name="AcceptedNames">The column names that fill it.</param>
/// <param name="ValueType">The type read from a non-NULL column: the member's, without its nullable form.</param>
/// <param name="IsNullable">Whether NULL becomes null; otherwise NULL throws.</param>
/// <param name="IsValueType">Whether <see cref="ValueType"/> is a value type, so null is spelt <c>default(T?)</c>.</param>
/// <param name="Getter">The typed getter of <see cref="ValueType"/>, if any.</param>
/// <param name="IsProviderType">Whether the driver returns <see cref="ValueType"/> itself; otherwise the value conversions read it.</param>
/// <param name="Role">Where the value goes.</param>
internal sealed record ProjectedMember(
    string Name,
    EquatableArray<string> AcceptedNames,
    string ValueType,
    bool IsNullable,
    bool IsValueType,
    TypedGetter Getter,
    bool IsProviderType,
    MemberRole Role
)
{
    /// <summary>Whether a result without a column for the member is an error.</summary>
    public bool IsNeeded =>
        Role.IsParameter ? Role.DefaultValue is null : Role.InitializedProperty is not null;

    /// <summary>Whether the member is read through the factory's value conversions, and so validated.</summary>
    public bool ReadsThroughConversions => Getter == TypedGetter.None && !IsProviderType;
}

/// <summary>
/// Where a member's value goes: a constructor argument, the object initializer, an assignment
/// after construction, or an argument and the initializer together (a <c>required</c> property
/// matched by a parameter of a constructor without <c>[SetsRequiredMembers]</c>).
/// </summary>
/// <param name="IsParameter">Whether the value is a constructor argument; members that are come first, in parameter order.</param>
/// <param name="DefaultValue">The C# expression of an optional parameter's default, used when the result has no column; null for a parameter without one.</param>
/// <param name="InitializedProperty">The property or field set in the object initializer, if any.</param>
/// <param name="AssignedProperty">The property assigned after construction when the result has its column, if any.</param>
internal sealed record MemberRole(
    bool IsParameter,
    string? DefaultValue,
    string? InitializedProperty,
    string? AssignedProperty
)
{
    public static MemberRole Parameter(string? defaultValue, string? alsoInitialized) =>
        new(true, defaultValue, alsoInitialized, null);

    public static MemberRole Initialized(string property) => new(false, null, property, null);

    public static MemberRole Assigned(string property) => new(false, null, null, property);
}
