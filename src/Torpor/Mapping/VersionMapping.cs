namespace Torpor.Mapping;

/// <summary>Fluent modifiers of a mapped version (ADR-0010, ADR-0016).</summary>
/// <typeparam name="TVersion">Type of the mapped version member.</typeparam>
public sealed class VersionMapping<TVersion>
    where TVersion : struct
{
    private VersionMapping() { }

    /// <summary>Sets the column name; by default it is the member name in snake_case.</summary>
    /// <param name="name">Column name, as a literal or constant.</param>
    /// <returns>The same version, for further modifiers.</returns>
    public VersionMapping<TVersion> Column(string name) => throw MappingIsCompiled.Error();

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
    /// database generates, such as PostgreSQL's <c>xmin</c>: a non-nullable <c>uint</c> on the column
    /// <c>xmin</c>, which Torpor never inserts or updates.
    /// </summary>
    /// <param name="generation">A compile-time constant of <see cref="VersionGeneration"/>.</param>
    /// <returns>The same version, for further modifiers.</returns>
    public VersionMapping<TVersion> Generated(VersionGeneration generation) =>
        throw MappingIsCompiled.Error();
}
