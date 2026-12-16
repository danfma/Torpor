using Torpor.Conversion;

namespace Torpor.Mapping;

/// <summary>
/// Converters for nullable fields. Converters never receive NULL (ADR-0004, Decision 2), so a
/// <c>Guid?</c> or <c>string?</c> field names the converter of its non-nullable type and the
/// generated code lifts it: NULL stays NULL, and any other value goes through the converter. Using the
/// instance <c>ConvertedBy</c> on a nullable field is rejected (TORP0021). The lifted form is also
/// accepted on a non-nullable reference field (<c>ColumnMapping&lt;string&gt;</c>), where it behaves as
/// the instance form.
/// </summary>
public static class NullableColumnConversion
{
    /// <summary>Stores a nullable value-type field through the converter of its underlying type.</summary>
    /// <typeparam name="TConverter">The converter.</typeparam>
    /// <typeparam name="TDomain">The underlying value type of the field.</typeparam>
    /// <typeparam name="TProvider">The type the database provider reads and writes.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TDomain?> ConvertedBy<TConverter, TDomain, TProvider>(
        this ColumnMapping<TDomain?> column
    )
        where TDomain : struct
        where TProvider : notnull
        where TConverter : IValueConverter<TDomain, TProvider> => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable reference-type field through the converter of its non-nullable type.</summary>
    /// <typeparam name="TConverter">The converter.</typeparam>
    /// <typeparam name="TDomain">The reference type of the field, without its nullability.</typeparam>
    /// <typeparam name="TProvider">The type the database provider reads and writes.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TDomain?> ConvertedBy<TConverter, TDomain, TProvider>(
        this ColumnMapping<TDomain?> column
    )
        where TDomain : class
        where TProvider : notnull
        where TConverter : IValueConverter<TDomain, TProvider> => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable value-type version through the converter of its underlying type.</summary>
    /// <typeparam name="TConverter">The converter.</typeparam>
    /// <typeparam name="TDomain">The underlying value type of the version.</typeparam>
    /// <typeparam name="TProvider">The type the database provider reads and writes (<c>int</c> or <c>long</c> for a counter; <c>uint</c> for a generated version).</typeparam>
    /// <param name="version">The mapped version.</param>
    /// <returns>The same version, for further modifiers.</returns>
    public static VersionMapping<TDomain?> ConvertedBy<TConverter, TDomain, TProvider>(
        this VersionMapping<TDomain?> version
    )
        where TDomain : struct
        where TProvider : notnull
        where TConverter : IValueConverter<TDomain, TProvider> => throw MappingIsCompiled.Error();
}
