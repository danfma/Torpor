namespace Torpor.Generators.Contexts;

/// <summary>The element of a parameter that is an array or a collection, as generated code names it.</summary>
internal sealed record QueryElement(string Type, bool IsNullable, CollectionKind Collection);

/// <summary>What the collection itself is, which says how it may hold nothing at all.</summary>
internal enum CollectionKind
{
    Array,

    /// <summary>A collection of a reference type, which may be null.</summary>
    Reference,

    /// <summary><c>ImmutableArray&lt;T&gt;</c>, whose default spreads as an empty one.</summary>
    ImmutableArray,

    /// <summary>Any other collection that is a value.</summary>
    Value,

    /// <summary>A value whose own <c>GetEnumerator</c> does not give the element.</summary>
    ValueByInterface,
}
