using System;

namespace Torpor.Mapping;

/// <summary>
/// Declares how <typeparamref name="TEntity"/> maps to a table. The Torpor generator reads the
/// constructor body at build time and emits the hydration, snapshot and dirty-checking code; the
/// mapping is never instantiated at run time.
/// </summary>
/// <remarks>
/// The constructor body may contain only calls to the methods of this class and their fluent
/// modifiers. Names must be string literals or constants, and property selectors must be a direct
/// member access such as <c>order =&gt; order.Number</c>. Anything else is reported as a build
/// error.
/// <para>
/// Private fields are declared by name and type (<see cref="Field{TField}(string)"/>) because the
/// infrastructure compiles against the domain's reference assembly, where private members of classes
/// do not exist. The generated <c>Verify()</c> method checks them at startup.
/// </para>
/// <para>
/// Constructing a mapping throws <see cref="NotSupportedException"/>, because every DSL method
/// throws when it runs. Dependency-injection registration or assembly scanning must therefore never
/// create instances of mapping classes; exclude them from any convention that does.
/// </para>
/// </remarks>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public abstract class ClassMapping<TEntity>
    where TEntity : class
{
    /// <summary>
    /// Sets the schema of the entity's table (NHibernate's mapping-by-code <c>Schema</c>). Optional:
    /// without it the table name is not qualified and the connection's <c>search_path</c> finds it.
    /// </summary>
    /// <remarks>
    /// The schema and the table are quoted separately (<c>"academic"."enrollments"</c>), so two
    /// entities may map tables of the same name in two schemas. Called at most once.
    /// </remarks>
    /// <param name="name">Schema name, as a literal or constant.</param>
    protected void Schema(string name) => throw MappingIsCompiled.Error();

    /// <summary>Sets the table the entity is stored in.</summary>
    /// <remarks>
    /// The name is one identifier and is never parsed: <c>Table("a.b")</c> is a table whose name
    /// holds a dot. A schema is declared with <see cref="Schema"/>.
    /// </remarks>
    /// <param name="name">Table name, as a literal or constant.</param>
    protected void Table(string name) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares the persistence-only discriminator column for a table-per-hierarchy inheritance
    /// hierarchy rooted at <typeparamref name="TEntity"/> (ADR-0034). Called at most once.
    /// </summary>
    /// <typeparam name="TDisc">Type of the discriminator (<c>string</c>, <c>int</c>, <c>char</c>, or an enum).</typeparam>
    /// <param name="column">Explicit column name, as a literal or constant.</param>
    /// <returns>Modifiers for enum discriminator storage.</returns>
    protected DiscriminatorMapping<TDisc> Discriminator<TDisc>(string column) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Sets the compile-time constant discriminator value stored for rows of concrete root entity
    /// <typeparamref name="TEntity"/> (ADR-0034). Required when a concrete root declares
    /// <see cref="Discriminator{TDisc}"/>, even with zero subclasses; forbidden on abstract roots.
    /// </summary>
    /// <typeparam name="TDisc">Type of the discriminator value; must match <see cref="Discriminator{TDisc}"/>.</typeparam>
    /// <param name="value">A non-null compile-time constant matching the discriminator type.</param>
    protected void DiscriminatorValue<TDisc>(TDisc value) => throw MappingIsCompiled.Error();

    /// <summary>
    /// Says whether the session ever updates the entity (NHibernate's mapping-by-code
    /// <c>Mutable</c>, <c>mutable="false"</c>; ADR-0032, Decision 7). By default
    /// <see langword="true"/>. <see langword="false"/> maps reference data, a table fed by another
    /// system or a view: every instance is read-only, loaded or added, whatever the session's
    /// <c>DefaultReadOnly</c> or a query says, so it keeps no snapshot, is never dirty-checked, and a
    /// change made to it in memory is never written.
    /// </summary>
    /// <remarks>
    /// An immutable entity is still inserted by <c>Add</c> and deleted by <c>Delete</c>, as an
    /// append-only table such as an audit log needs. <c>SetReadOnly(entity, false)</c> and
    /// <c>Lock(entity, LockMode.Force)</c> throw for it, and a loaded instance's collections cannot
    /// change: the flush refuses a changed one. Called at most once.
    /// </remarks>
    /// <param name="mutable">Whether the session updates the entity; a compile-time constant.</param>
    protected void Mutable(bool mutable) => throw MappingIsCompiled.Error();

    /// <summary>Declares the private field that holds the identifier.</summary>
    /// <typeparam name="TField">Declared type of the field.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <returns>Modifiers for the column.</returns>
    protected ColumnMapping<TField> Id<TField>(string field) => throw MappingIsCompiled.Error();

    /// <summary>Declares a client-assigned identifier flattened into ordered key columns.</summary>
    /// <typeparam name="TKey">A readonly equatable value-object struct.</typeparam>
    /// <param name="field">The private identifier field.</param>
    /// <param name="map">The key's columns, in key order.</param>
    protected void ComponentAsId<TKey>(string field, Action<ComponentMapping<TKey>> map)
        where TKey : struct => throw MappingIsCompiled.Error();

    /// <summary>Declares an auto-property as a client-assigned component identifier.</summary>
    /// <typeparam name="TKey">A readonly equatable value-object struct.</typeparam>
    /// <param name="property">A direct identifier property selector.</param>
    /// <param name="map">The key's columns, in key order.</param>
    protected void ComponentAsId<TKey>(
        Func<TEntity, TKey> property,
        Action<ComponentMapping<TKey>> map
    )
        where TKey : struct => throw MappingIsCompiled.Error();

    /// <summary>Declares a mapped private field.</summary>
    /// <typeparam name="TField">Declared type of the field.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <returns>Modifiers for the column.</returns>
    protected ColumnMapping<TField> Field<TField>(string field) => throw MappingIsCompiled.Error();

    /// <summary>Declares a mapped auto-property; its compiler-generated backing field is written.</summary>
    /// <remarks>
    /// The property must be declared by the entity itself. An auto-property inherited from a base
    /// class is mapped through its backing field:
    /// <c>Field&lt;T&gt;("&lt;P&gt;k__BackingField").DeclaredOn&lt;TBase&gt;()</c>.
    /// </remarks>
    /// <typeparam name="TMember">Type of the property.</typeparam>
    /// <param name="property">Direct member access, such as <c>order =&gt; order.Number</c>.</param>
    /// <returns>Modifiers for the column.</returns>
    protected ColumnMapping<TMember> Property<TMember>(Func<TEntity, TMember> property) =>
        throw MappingIsCompiled.Error();

    /// <summary>Declares immutable tenant ownership, defaulting to the physical column tenant_id.</summary>
    /// <typeparam name="TTenant">Guid, or an equatable value object explicitly converted to Guid.</typeparam>
    /// <param name="field">The private field name.</param>
    /// <returns>Column-local modifiers.</returns>
    protected ColumnMapping<TTenant> TenantId<TTenant>(string field) =>
        throw MappingIsCompiled.Error();

    /// <summary>Declares an auto-property as immutable tenant ownership.</summary>
    /// <typeparam name="TTenant">Guid, or an equatable value object explicitly converted to Guid.</typeparam>
    /// <param name="property">A direct property selector.</param>
    /// <returns>Column-local modifiers.</returns>
    protected ColumnMapping<TTenant> TenantId<TTenant>(Func<TEntity, TTenant> property) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares the private field that holds the optimistic-concurrency version (ADR-0010, ADR-0016,
    /// ADR-0030): an <c>int</c> or <c>long</c> counter the persistence layer maintains (nullable or
    /// not, or a struct converted to one with <c>ConvertedBy</c>), or a <c>uint</c> / <c>uint?</c> /
    /// converted struct for a version the database generates (<c>Generated(VersionGeneration.Always)</c>
    /// on <c>xmin</c>). An update and a delete of the entity check it, and an update increments a
    /// counter.
    /// </summary>
    /// <remarks>
    /// An entity has at most one version. On insert, a counter writes the field's current value (or
    /// seed <c>1</c> when the member is <see langword="null"/>). A write that finds the row with
    /// another version throws <c>StaleObjectStateException</c>.
    /// </remarks>
    /// <typeparam name="TVersion">
    /// Declared type of the field: <c>int</c>, <c>long</c>, <c>int?</c>, <c>long?</c>, or a struct
    /// (nullable or not) converted to <c>int</c> or <c>long</c> for a counter; <c>uint</c>,
    /// <c>uint?</c>, or a struct (nullable or not) converted to <c>uint</c> for a generated version
    /// on <c>xmin</c>.
    /// </typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <returns>Modifiers for the column.</returns>
    protected VersionMapping<TVersion> Version<TVersion>(string field) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares the auto-property that holds the optimistic-concurrency version; its compiler-generated
    /// backing field is written. See <see cref="Version{TVersion}(string)"/>.
    /// </summary>
    /// <typeparam name="TVersion">
    /// Type of the property: <c>int</c>, <c>long</c>, <c>int?</c>, <c>long?</c>, or a struct
    /// (nullable or not) converted to <c>int</c> or <c>long</c> for a counter; <c>uint</c>,
    /// <c>uint?</c>, or a struct (nullable or not) converted to <c>uint</c> for a generated version
    /// on <c>xmin</c>.
    /// </typeparam>
    /// <param name="property">Direct member access, such as <c>order =&gt; order.Revision</c>.</param>
    /// <returns>Modifiers for the column.</returns>
    protected VersionMapping<TVersion> Version<TVersion>(Func<TEntity, TVersion> property) =>
        throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares a many-to-one association (ADR-0008, ADR-0022): a private field of the domain's own
    /// reference type, whose key is stored in one foreign key column. The target is never loaded
    /// implicitly: load it with <c>ISession.InitializeAsync</c> or a query's <c>Fetch</c>.
    /// </summary>
    /// <remarks>
    /// <see cref="ReferenceMapping{TTarget, TId}.KeyOnly"/> maps the key alone instead, with no reference type.
    /// The assembly names the reference type once with
    /// <c>[assembly: ReferenceType(typeof(Reference&lt;,&gt;))]</c> (<see cref="ReferenceTypeAttribute"/>).
    /// The nullability of <typeparamref name="TTarget"/> decides whether the column is nullable:
    /// <c>Customer</c> is NOT NULL, <c>Customer?</c> allows an empty reference. <typeparamref name="TId"/>
    /// must be the identifier type of the target, which converts the key.
    /// </remarks>
    /// <typeparam name="TTarget">The target entity, mapped in the same compilation.</typeparam>
    /// <typeparam name="TId">The identifier type of the target.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <returns>Modifiers for the foreign key column.</returns>
    protected ReferenceMapping<TTarget, TId> ManyToOne<TTarget, TId>(string field)
        where TTarget : class?
        where TId : notnull => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares a one-to-many collection (ADR-0009): a private <c>IList&lt;TChild&gt;</c> field that
    /// Torpor replaces with a lazy <c>PersistentBag&lt;TChild&gt;</c>. The children hold the key
    /// (<see cref="OneToManyMapping{TChild}.Inverse"/>), so the collection writes no column.
    /// </summary>
    /// <remarks>
    /// Adding, removing or clearing members of a loaded owner that has a version increments and
    /// checks that version, in a version-only <c>UPDATE</c> sent first and alone (ADR-0024), whichever
    /// side owns the key. A new owner, a removed one, an unversioned one and a child's own change do not
    /// trigger it; <see cref="OneToManyMapping{TChild}.OptimisticLock"/> opts a collection out.
    /// </remarks>
    /// <typeparam name="TChild">The member entity, mapped in the same compilation.</typeparam>
    /// <param name="field">Field name, as a literal or constant; declared <c>IList&lt;TChild&gt;</c>.</param>
    /// <returns>Modifiers for the collection.</returns>
    protected OneToManyMapping<TChild> OneToMany<TChild>(string field)
        where TChild : class => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares a many-to-many collection through a join table (ADR-0035): a private
    /// <c>IList&lt;TTarget&gt;</c> field. One side names the table and both key column lists; the
    /// other, if the association is bidirectional, is <see cref="ManyToManyMapping{TTarget}.Inverse"/>.
    /// </summary>
    /// <remarks>
    /// A flush writes the join rows of the owning side: one insert or delete for each link that
    /// changed, and all of an owner's links when it is deleted. Replacing the list of a loaded owner
    /// deletes every link and inserts the current ones, so a value the database itself keeps in a
    /// join row is lost. The inverse side writes nothing. <c>IStatelessSession</c> writes ignore
    /// collections (ADR-0033), so a stateless insert writes no join row and a stateless delete
    /// removes none. <c>ValidateSchemaAsync</c> compares the columns of the join table, not its keys or index.
    /// </remarks>
    /// <typeparam name="TTarget">The member entity, mapped in the same compilation.</typeparam>
    /// <param name="field">Field name, as a literal or constant; declared <c>IList&lt;TTarget&gt;</c>.</param>
    /// <returns>Modifiers for the collection.</returns>
    protected ManyToManyMapping<TTarget> ManyToMany<TTarget>(string field)
        where TTarget : class => throw MappingIsCompiled.Error();

    /// <summary>
    /// Declares an unordered element collection bag of non-nullable scalar, enum, converted, or
    /// component value-object elements stored in a dedicated child table with no primary key
    /// (ADR-0036). Torpor replaces the field with a lazy <c>PersistentElementBag&lt;TElement&gt;</c>.
    /// </summary>
    /// <typeparam name="TElement">The element type; must be non-nullable and shallowly immutable.</typeparam>
    /// <param name="field">Field name, as a literal or constant; declared <c>IList&lt;TElement&gt;</c>.</param>
    /// <returns>Modifiers for the element collection bag.</returns>
    protected BagMapping<TElement> Bag<TElement>(string field) => throw MappingIsCompiled.Error();

    /// <summary>Declares a private value-object field flattened into several columns.</summary>
    /// <typeparam name="TComponent">The value object, a struct.</typeparam>
    /// <param name="field">Field name, as a literal or constant.</param>
    /// <param name="map">Declares the columns of the value object.</param>
    protected void Component<TComponent>(string field, Action<ComponentMapping<TComponent>> map)
        where TComponent : struct => throw MappingIsCompiled.Error();
}
