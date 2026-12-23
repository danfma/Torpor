using Torpor.Sessions.Collections;

namespace Torpor.Sessions;

/// <summary>
/// Asks about the lazy collections Torpor puts in mapped fields (ADR-0009, Decision 3), as NHibernate's
/// <c>NHibernateUtil.IsInitialized</c> does. Loading one is a session call:
/// <see cref="ISession.Initialize{TElement}(System.Collections.Generic.IEnumerable{TElement})"/> and <see cref="ISession.InitializeAsync{TElement}(System.Collections.Generic.IEnumerable{TElement}, System.Threading.CancellationToken)"/>.
/// </summary>
public static class LazyCollections
{
    /// <summary>Tells whether reading a collection would be a memory read.</summary>
    /// <param name="collection">The collection of an entity, such as the one a domain property returns.</param>
    /// <returns>
    /// <see langword="false"/> for a lazy collection whose members are not loaded yet;
    /// <see langword="true"/> for one that is, for the collection of an added entity, and for any
    /// collection Torpor does not manage, which holds its members already. The exception is the
    /// many-to-many list of an added entity, which answers <see langword="false"/> and cannot be read
    /// in the session that added it.
    /// </returns>
    public static bool IsInitialized(object? collection) =>
        collection is not IPersistentCollection persistent || persistent.IsInitialized;
}
