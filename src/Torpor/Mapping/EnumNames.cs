using System;

namespace Torpor.Mapping;

/// <summary>
/// Declares the database name of each member of an enum, inside the lambda of
/// <c>AsString(names =&gt; names.Name(Status.Draft, "draft")…)</c>. Like the rest of the mapping DSL it
/// is read by the generator at compile time and never runs.
/// </summary>
/// <typeparam name="TEnum">The enum.</typeparam>
public sealed class EnumNames<TEnum>
    where TEnum : struct, Enum
{
    private EnumNames() { }

    /// <summary>Names one member. Every member must be named once, and the names must be unique.</summary>
    /// <param name="member">The member, as an enum constant such as <c>Status.Draft</c>.</param>
    /// <param name="name">The name stored for it, as a literal or constant.</param>
    /// <returns>The same declaration, for the next member.</returns>
    public EnumNames<TEnum> Name(TEnum member, string name) => throw MappingIsCompiled.Error();
}
