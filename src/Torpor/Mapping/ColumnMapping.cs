using Torpor.Conversion;

namespace Torpor.Mapping;

/// <summary>Fluent modifiers of a mapped column.</summary>
/// <typeparam name="TField">Type of the mapped field.</typeparam>
public sealed class ColumnMapping<TField>
{
    private ColumnMapping() { }

    /// <summary>Sets the column name; by default it is the member name in snake_case.</summary>
    /// <param name="name">Column name, as a literal or constant.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public ColumnMapping<TField> Column(string name) => throw MappingIsCompiled.Error();

    /// <summary>Stores the field through a converter instead of reading and writing it as is.</summary>
    /// <typeparam name="TConverter">The converter.</typeparam>
    /// <typeparam name="TProvider">The type the database provider reads and writes.</typeparam>
    /// <returns>The same column, for further modifiers.</returns>
    /// <remarks>
    /// For a nullable field use the lifted overloads of <see cref="NullableColumnConversion"/>: the
    /// generator rejects this form on one (TORP0021), and the compiler raises CS8631 or CS8714.
    /// </remarks>
    // The DSL is never executed: the generator reads it at compile time. CS8714 is suppressed only so
    // that this declaration compiles for an unconstrained TField, which `notnull` would otherwise reject.
#pragma warning disable CS8714
    public ColumnMapping<TField> ConvertedBy<TConverter, TProvider>()
        where TProvider : notnull
        where TConverter : IValueConverter<TField, TProvider> => throw MappingIsCompiled.Error();
#pragma warning restore CS8714

    /// <summary>
    /// Declares that the field belongs to a base class of the entity. Accessors must name the type
    /// that declares the field.
    /// </summary>
    /// <typeparam name="TDeclaring">The base class that declares the field.</typeparam>
    /// <returns>The same column, for further modifiers.</returns>
    public ColumnMapping<TField> DeclaredOn<TDeclaring>()
        where TDeclaring : class => throw MappingIsCompiled.Error();
}
