using System;
using Torpor.Sql.Binding;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// How the elements of one registered type become one array parameter: its converter applied to
/// each, into an array of its provider type.
/// </summary>
/// <typeparam name="TElement">The type of an element, as the collection declares it.</typeparam>
internal abstract class ElementArray<TElement>
{
    /// <summary>Binds the converted elements as one parameter.</summary>
    /// <param name="sink">The parameters receiving it.</param>
    /// <param name="elements">The elements; possibly none.</param>
    public abstract void Bind(ParameterSink sink, ReadOnlySpan<TElement> elements);

    /// <summary>Binds the NULL of the array, for a collection that is null.</summary>
    /// <param name="sink">The parameters receiving it.</param>
    public abstract void BindNull(ParameterSink sink);
}
