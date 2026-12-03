using System;

namespace Torpor.Mapping;

/// <summary>Declares the columns of a value object flattened into its owner's table.</summary>
/// <typeparam name="TComponent">The value object, a struct.</typeparam>
public sealed class ComponentMapping<TComponent>
    where TComponent : struct
{
    private ComponentMapping() { }

    /// <summary>Declares a field of the value object.</summary>
    /// <typeparam name="TField">Declared type of the field.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <returns>Modifiers for the column.</returns>
    public ColumnMapping<TField> Field<TField>(string field) => throw MappingIsCompiled.Error();

    /// <summary>Declares an auto-property of the value object; its backing field is written.</summary>
    /// <typeparam name="TMember">Type of the property.</typeparam>
    /// <param name="property">Direct member access, such as <c>money =&gt; money.Amount</c>.</param>
    /// <returns>Modifiers for the column.</returns>
    public ColumnMapping<TMember> Property<TMember>(Func<TComponent, TMember> property) =>
        throw MappingIsCompiled.Error();
}
