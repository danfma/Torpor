namespace Torpor.Mapping;

/// <summary>Fluent modifiers of a TPH discriminator column (ADR-0034).</summary>
/// <typeparam name="TDisc">Type of the discriminator (<c>string</c>, <c>int</c>, <c>char</c>, or an enum).</typeparam>
public sealed class DiscriminatorMapping<TDisc>
{
    private DiscriminatorMapping() { }
}
