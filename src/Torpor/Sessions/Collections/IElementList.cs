namespace Torpor.Sessions.Collections;

/// <summary>
/// Indexed read surface over an already-loaded element collection bag so
/// <c>Torpor.Sessions.Associations</c> avoids referencing concrete <see cref="PersistentElementBag{TElement}"/>.
/// </summary>
/// <typeparam name="TElement">The element type.</typeparam>
internal interface IElementList<out TElement>
{
    TElement ItemAt(int index);
}
