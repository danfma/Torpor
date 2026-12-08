using System;

namespace Torpor.Contexts;

/// <summary>
/// Lists an aggregate root of a session context, as <c>JsonSerializable</c> lists the types of a
/// <c>JsonSerializerContext</c> (design spike, docs/design/session-context-spike.md). The generator
/// gives the context one typed repository per listed root. Spike: not a supported API.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class AggregateAttribute : Attribute
{
    /// <summary>Initializes a new instance of the <see cref="AggregateAttribute"/> class.</summary>
    /// <param name="entity">The mapped entity type of the aggregate root.</param>
    public AggregateAttribute(Type entity) => Entity = entity;

    /// <summary>Gets the mapped entity type of the aggregate root.</summary>
    public Type Entity { get; }
}
