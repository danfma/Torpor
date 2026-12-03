namespace Torpor.Mapping.Conversion;

/// <summary>
/// Converts a domain value to and from the value stored by the database provider, using static
/// abstract members so the conversion is resolved at compile time and inlined by the AOT compiler
/// without boxing or allocations.
/// </summary>
/// <remarks>
/// Implementations live in the infrastructure project, never in the domain model, so the domain
/// stays free of any Torpor reference.
/// </remarks>
/// <typeparam name="TDomain">The type used by the domain model, usually a value object.</typeparam>
/// <typeparam name="TProvider">The type understood by the database provider.</typeparam>
public interface IValueConverter<TDomain, TProvider>
{
    /// <summary>Converts a domain value into the value written to the database.</summary>
    /// <param name="value">The domain value.</param>
    /// <returns>The provider value.</returns>
    static abstract TProvider ToProvider(TDomain value);

    /// <summary>Converts a value read from the database into the domain value.</summary>
    /// <param name="value">The provider value.</param>
    /// <returns>The domain value.</returns>
    static abstract TDomain FromProvider(TProvider value);
}
