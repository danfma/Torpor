using System;

namespace Torpor.Mapping;

/// <summary>Fluent modifiers of an element collection bag (ADR-0036).</summary>
/// <typeparam name="TElement">The non-nullable scalar, enum, converted, or component element type.</typeparam>
public sealed class BagMapping<TElement>
{
    private BagMapping() { }

    /// <summary>
    /// Sets the optional schema of the element collection's child table. If omitted, the table name
    /// is unqualified and resolved through the connection's search path. Called at most once.
    /// </summary>
    /// <param name="name">Schema name, as a non-empty compile-time constant.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public BagMapping<TElement> Schema(string name) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Sets the required child table that stores the elements of this bag. Must not collide with
    /// any mapped entity table or another element collection's table.
    /// </summary>
    /// <param name="name">Table name, as a non-empty compile-time constant.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public BagMapping<TElement> Table(string name) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Names the foreign key column(s) on the child table referencing the owner's key, in owner key
    /// leaf order. Foreign key columns are always <c>NOT NULL</c> and never updated.
    /// </summary>
    /// <param name="columns">One column per owner key leaf, as distinct non-empty constants.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public BagMapping<TElement> Key(params string[] columns) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Overrides the tenant discriminator column name on the child table when the owner uses
    /// <c>TenantIsolation.Column</c> (ADR-0013). Defaults to the owner's <c>TenantId</c> column.
    /// Refused when the owner has no <c>TenantId</c> mapping or when it collides with another column.
    /// </summary>
    /// <param name="name">Tenant column name, as a non-empty compile-time constant.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public BagMapping<TElement> TenantColumn(string name) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares a single-column scalar, enum, or converted element. Requires an explicit
    /// <see cref="ColumnMapping{TColumn}.Column"/> call. Mutually exclusive with
    /// <see cref="BagMappingExtensions.Component{TElement}"/>.
    /// </summary>
    /// <param name="map">Declares the element column and optional enum storage or converter.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public BagMapping<TElement> Element(Action<ColumnMapping<TElement>> map) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Loads the lazy element bags of up to <paramref name="size"/> tracked owners in one statement
    /// when one of them is read (ADR-0017). Defaults to <c>1</c> (no batching).
    /// </summary>
    /// <param name="size">The batch size, a compile-time constant of at least <c>1</c>.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public BagMapping<TElement> BatchSize(int size) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Says whether changing this bag's elements increments and checks the owner's version
    /// (ADR-0024). Defaults to <see langword="true"/>.
    /// </summary>
    /// <param name="enabled">Whether a membership change writes the owner's version; a compile-time constant.</param>
    /// <returns>The same bag, for further modifiers.</returns>
    public BagMapping<TElement> OptimisticLock(bool enabled) => throw MappingIsCompiled.Error();
}
