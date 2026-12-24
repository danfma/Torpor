namespace Torpor.Sessions.Queries.Fragments;

/// <summary>A hole a fragment keeps until it is spliced, with its static type.</summary>
internal abstract class FragmentHole
{
    /// <summary>Appends the hole to a query as the direct hole of its type.</summary>
    /// <param name="query">The handler of the query.</param>
    public abstract void AppendTo(ref SqlQueryHandler query);
}
