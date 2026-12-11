using Torpor.Sessions.Collections;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The owner key of a key-owning collection whose child maps some of the key's columns itself
/// (ADR-0026, Decision 4): selects still bind the whole key, but the child's <c>INSERT</c> carries
/// only the columns the collection owns, so no column is written twice.
/// </summary>
/// <param name="whole">The owner's key, as its persistence binds it.</param>
/// <param name="owned">One flag per leaf of the key, in key order: whether the collection writes that column.</param>
internal sealed class PartialOwnerKey(ICollectionOwnerKey whole, bool[] owned) : ICollectionOwnerKey
{
    /// <inheritdoc />
    public void Bind(object owner, ParameterSink sink) => whole.Bind(owner, sink);

    /// <inheritdoc />
    public void BindForInsert(object owner, ParameterSink sink) =>
        whole.BindForInsert(owner, sink.Keeping(owned));

    /// <inheritdoc />
    public object Identify(object owner) => whole.Identify(owner);
}
