namespace Torpor.Sessions.Collections;

/// <summary>
/// The loaders of the element collections of one entity type in a session, by declaration index
/// (ADR-0036), keeping <c>Torpor.Sessions.Collections</c> free of <c>Torpor.Sessions.Loading</c>.
/// </summary>
internal interface IElementCollectionLoaders
{
    ElementCollectionLoader<TElement> ElementCollection<TElement>(int index);

    bool HoldsElement(int index, object loader);
}
