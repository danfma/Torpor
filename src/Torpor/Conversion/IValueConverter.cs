namespace Torpor.Conversion;

/// <summary>
/// Converts a domain value to and from the value stored by the database provider, using static
/// abstract members so the conversion is resolved at compile time and inlined by the AOT compiler
/// without boxing or allocations.
/// </summary>
/// <remarks>
/// <para>
/// Implementations live in the infrastructure project, never in the domain model, so the domain
/// stays free of any Torpor reference.
/// </para>
/// <para>
/// Converters never receive NULL. Whether a column is NULL is decided by the nullability of the
/// field it maps, not by the converter (ADR-0004, Decision 2). A nullable field therefore uses the
/// same converter as a non-nullable one: <c>string?</c> uses <c>IValueConverter&lt;string, …&gt;</c>.
/// </para>
/// <para>
/// Both <see cref="ToProvider"/> and <see cref="FromProvider"/> must be deterministic and free of
/// side effects: Torpor may call them more than once for the same value (for example, to validate a
/// converted version before a write commits and again when assigning it after acceptance).
/// </para>
/// </remarks>
/// <typeparam name="TDomain">The type used by the domain model, usually a value object.</typeparam>
/// <typeparam name="TProvider">The type understood by the database provider.</typeparam>
public interface IValueConverter<TDomain, TProvider>
    where TDomain : notnull
    where TProvider : notnull
{
    /// <summary>Converts a domain value into the value written to the database.</summary>
    /// <param name="value">The domain value, never NULL.</param>
    /// <returns>The provider value.</returns>
    static abstract TProvider ToProvider(TDomain value);

    /// <summary>Converts a value read from the database into the domain value.</summary>
    /// <param name="value">The provider value, never NULL.</param>
    /// <returns>The domain value.</returns>
    static abstract TDomain FromProvider(TProvider value);
}
