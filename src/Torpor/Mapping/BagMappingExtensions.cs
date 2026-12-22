using System;

namespace Torpor.Mapping;

/// <summary>
/// Extension modifiers for <see cref="BagMapping{TElement}"/> that require extra type constraints
/// (ADR-0036).
/// </summary>
public static class BagMappingExtensions
{
    /// <summary>
    /// Declares a value-object element flattened into multiple columns of the bag's child table.
    /// <typeparamref name="TElement"/> must be a <c>readonly struct</c> implementing
    /// <see cref="IEquatable{T}"/>, with all instance fields mapped and at least one non-nullable
    /// leaf. Mutually exclusive with <see cref="BagMapping{TElement}.Element"/>.
    /// </summary>
    /// <typeparam name="TElement">The component element value type.</typeparam>
    /// <param name="bag">The element collection bag.</param>
    /// <param name="map">Declares the columns of the component element.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public static BagMapping<TElement> Component<TElement>(
        this BagMapping<TElement> bag,
        Action<ComponentMapping<TElement>> map
    )
        where TElement : struct => throw MappingIsCompiled.Error();
}
