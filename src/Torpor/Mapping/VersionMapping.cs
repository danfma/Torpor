using Torpor.Conversion;

namespace Torpor.Mapping;

/// <summary>Fluent modifiers of a mapped version (ADR-0010, ADR-0016, ADR-0030).</summary>
/// <typeparam name="TVersion">Type of the mapped version member.</typeparam>
public sealed class VersionMapping<TVersion>
{
    private VersionMapping() { }

    /// <summary>Sets the column name; by default it is the member name in snake_case.</summary>
    /// <param name="name">Column name, as a literal or constant.</param>
    /// <returns>The same version, for further modifiers.</returns>
    public VersionMapping<TVersion> Column(string name) => throw MappingIsCompiled.Error();

    /// <summary>Stores the version through a converter instead of reading and writing it as is.</summary>
    /// <typeparam name="TConverter">The converter.</typeparam>
    /// <typeparam name="TProvider">The type the database provider reads and writes (<c>int</c> or <c>long</c> for a counter; <c>uint</c> for a generated version).</typeparam>
    /// <returns>The same version, for further modifiers.</returns>
    /// <remarks>
    /// For a nullable version use the lifted overload of <see cref="NullableColumnConversion"/>: the
    /// generator rejects this form on one (TORP0021), and the compiler raises CS8631 or CS8714.
    /// </remarks>
    // The DSL is never executed: the generator reads it at compile time. CS8714 is suppressed only so
    // that this declaration compiles for an unconstrained TVersion, which `notnull` would otherwise reject.
#pragma warning disable CS8714
    public VersionMapping<TVersion> ConvertedBy<TConverter, TProvider>()
        where TProvider : notnull
        where TConverter : IValueConverter<TVersion, TProvider> => throw MappingIsCompiled.Error();
#pragma warning restore CS8714

    /// <summary>
    /// Declares that the field belongs to a base class of the entity. Accessors must name the type
    /// that declares the field.
    /// </summary>
    /// <typeparam name="TDeclaring">The base class that declares the field.</typeparam>
    /// <returns>The same version, for further modifiers.</returns>
    public VersionMapping<TVersion> DeclaredOn<TDeclaring>()
        where TDeclaring : class => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares who sets the version. <see cref="VersionGeneration.Always"/> maps a version the
    /// database generates, such as PostgreSQL's <c>xmin</c>: a <c>uint</c>, <c>uint?</c>, or a struct
    /// converted to <c>uint</c> on the column <c>xmin</c>, which Torpor never inserts or updates.
    /// </summary>
    /// <param name="generation">A compile-time constant of <see cref="VersionGeneration"/>.</param>
    /// <returns>The same version, for further modifiers.</returns>
    public VersionMapping<TVersion> Generated(VersionGeneration generation) =>
        throw MappingIsCompiled.Error();
}
