using System;

namespace Torpor.Contexts;

/// <summary>
/// Lists one aggregate root of a session context (ADR-0023, Decision 2). Repeated on a partial
/// class, once per root, it makes the generator add a typed repository of that entity to the
/// class: a nested <c>&lt;Entity&gt;Repository</c> and a property named after the entity followed
/// by <c>s</c>.
/// </summary>
/// <param name="entity">The root entity, which must have a <c>ClassMapping</c> in the assembly of the context.</param>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class AggregateAttribute(Type entity) : Attribute
{
    /// <summary>Gets the root entity.</summary>
    public Type Entity { get; } = entity;

    /// <summary>
    /// Gets or sets the name of the repository property, when the entity's name followed by
    /// <c>s</c> is not the one wanted (<c>Property = "People"</c>).
    /// </summary>
    public string? Property { get; set; }

    /// <summary>
    /// Gets or sets the name of the nested repository class, when <c>&lt;Entity&gt;Repository</c>
    /// is not the one wanted, as two listed entities of the same simple name need.
    /// </summary>
    public string? Repository { get; set; }
}
