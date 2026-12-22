using System;

namespace Torpor.Mapping;

/// <summary>
/// Declares the table-per-hierarchy mapping of subtype <typeparamref name="TSub"/> (ADR-0034).
/// The Torpor generator reads the constructor body at build time and attaches it to its nearest
/// mapped ancestor and root <see cref="ClassMapping{TEntity}"/> in the same assembly; the mapping
/// is never instantiated at run time.
/// </summary>
/// <remarks>
/// Table, schema, identity, version, tenant, mutability, and discriminator belong solely to the
/// root <see cref="ClassMapping{TEntity}"/>. Calling them on a subclass mapping is rejected
/// (<c>TORP0157</c>).
/// </remarks>
/// <typeparam name="TSub">The mapped subtype.</typeparam>
public abstract class SubclassMapping<TSub>
    where TSub : class
{
    /// <summary>
    /// Sets the compile-time constant discriminator value stored for rows of concrete subtype
    /// <typeparamref name="TSub"/>. Required for concrete subtypes and forbidden on abstract ones.
    /// </summary>
    /// <typeparam name="TDisc">Type of the discriminator value; must match the root's discriminator type.</typeparam>
    /// <param name="value">A non-null compile-time constant matching the root discriminator type.</param>
    protected void DiscriminatorValue<TDisc>(TDisc value) => throw MappingIsCompiled.Error();

    /// <summary>Declares a mapped private field declared on <typeparamref name="TSub"/> (or a base class via <c>DeclaredOn</c>).</summary>
    /// <typeparam name="TField">Declared type of the field.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <returns>Modifiers for the column.</returns>
    protected ColumnMapping<TField> Field<TField>(string field) => throw MappingIsCompiled.Error();

    /// <summary>Declares a mapped auto-property declared on <typeparamref name="TSub"/>; its compiler-generated backing field is written.</summary>
    /// <typeparam name="TMember">Type of the property.</typeparam>
    /// <param name="property">Direct member access, such as <c>card =&gt; card.LastFour</c>.</param>
    /// <returns>Modifiers for the column.</returns>
    protected ColumnMapping<TMember> Property<TMember>(Func<TSub, TMember> property) =>
        throw MappingIsCompiled.Error();

    /// <summary>Declares a private value-object field flattened into several columns.</summary>
    /// <typeparam name="TComponent">The value object, a struct.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <param name="map">Declares the columns of the value object.</param>
    protected void Component<TComponent>(string field, Action<ComponentMapping<TComponent>> map)
        where TComponent : struct => throw MappingIsCompiled.Error();

    /// <summary>Declares a many-to-one association declared on <typeparamref name="TSub"/>.</summary>
    /// <typeparam name="TTarget">The target entity, mapped in the same compilation.</typeparam>
    /// <typeparam name="TId">The identifier type of the target.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <returns>Modifiers for the foreign key column.</returns>
    protected ReferenceMapping<TTarget, TId> ManyToOne<TTarget, TId>(string field)
        where TTarget : class?
        where TId : notnull => throw MappingIsCompiled.Error();

    /// <summary>Declares a one-to-many collection declared on <typeparamref name="TSub"/>.</summary>
    /// <typeparam name="TChild">The member entity, mapped in the same compilation.</typeparam>
    /// <param name="field">Field name, as a literal or constant; declared <c>IList&lt;TChild&gt;</c>.</param>
    /// <returns>Modifiers for the collection.</returns>
    protected OneToManyMapping<TChild> OneToMany<TChild>(string field)
        where TChild : class => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares an element collection bag (ADR-0036) declared on <typeparamref name="TSub"/>. The
    /// rows of its table are keyed by the identifier of the hierarchy and, when the root maps a
    /// tenant, carry it.
    /// </summary>
    /// <typeparam name="TElement">The element type; must be non-nullable and shallowly immutable.</typeparam>
    /// <param name="field">Field name, as a literal or constant; declared <c>IList&lt;TElement&gt;</c>.</param>
    /// <returns>Modifiers for the element collection bag.</returns>
    protected BagMapping<TElement> Bag<TElement>(string field) => throw MappingIsCompiled.Error();
}
