namespace Torpor.Sessions.Queries.Fragments;

/// <summary>
/// A value hole. It keeps <typeparamref name="T"/> because the value conversions are indexed by it,
/// and a boxed null would lose the type its NULL binds with.
/// </summary>
/// <typeparam name="T">The static type of the hole.</typeparam>
internal sealed class ValueHole<T>(T value) : FragmentHole
{
    public override void AppendTo(ref SqlQueryHandler query) => query.AppendFormatted(value);
}
