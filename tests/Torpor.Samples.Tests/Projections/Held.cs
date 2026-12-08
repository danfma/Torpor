namespace Torpor.Samples.Tests.Projections;

/// <summary>A DTO of one member of any type, to project a type the factory cannot read.</summary>
/// <typeparam name="T">The member's type.</typeparam>
public sealed class Held<T>
{
    public T? Value { get; set; }
}
