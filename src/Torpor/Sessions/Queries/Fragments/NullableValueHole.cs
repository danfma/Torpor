namespace Torpor.Sessions.Queries.Fragments;

/// <summary>A hole of a nullable value type, which takes the <c>struct</c> overload of the query.</summary>
/// <typeparam name="T">The underlying value type.</typeparam>
internal sealed class NullableValueHole<T>(T? value) : FragmentHole
    where T : struct
{
    public override void AppendTo(ref SqlQueryHandler query) => query.AppendFormatted(value);
}
