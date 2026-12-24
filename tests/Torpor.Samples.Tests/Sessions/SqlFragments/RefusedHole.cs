namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>The ways a fragment can reach a hole that binds a value (ADR-0042, Decision 4).</summary>
public enum RefusedHole
{
    Nullable,
    NullNullable,
    Generic,
    GenericNullable,
    GenericNullNullable,
    BoxedAsObject,
    Array,
    NullArray,
    List,
    NullList,
}
