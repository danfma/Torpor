using System;
using System.Collections.Generic;
using System.Text.Json.Serialization.Metadata;
using Torpor.Conversion;
using Torpor.Sql.Enums;

namespace Torpor.Sessions;

/// <summary>
/// The set of entity persistences and value conversions a session factory is built from.
/// Registration is explicit and belongs to configuration time: no method is thread-safe, and the
/// catalog must not change once sessions read it.
/// </summary>
/// <remarks>
/// Models are stored by <see cref="EntitySlot{TEntity}"/> index. Slot indices are process-global,
/// assigned to every entity type any catalog has seen, so a catalog's array is sized to the highest
/// index it holds, not to its own number of entities; unused entries stay null.
/// <para>
/// Value conversions (ADR-0006, Decision 5) let parameters, scalar results and projection members
/// use the value objects of the mapping assemblies, whose converters a query in another project
/// cannot name. The generated <c>TorporMappings.AddTo</c> registers them; the catalog forwards them
/// to the builder of <see cref="ValueConversions"/>.
/// </para>
/// <para>
/// <b>Binary contract with generated code.</b> The generated <c>TorporMappings.AddTo</c>, compiled
/// into user assemblies, calls <see cref="Add{TPersistence, TEntity, TId, TSnapshot}"/>,
/// <see cref="AddStructConversion{TDomain, TProvider, TConverter}"/>,
/// <see cref="AddClassConversion{TDomain, TProvider, TConverter}"/> and
/// <see cref="AddJsonbClassConversion{TDocument}"/>,
/// <see cref="AddJsonbStructConversion{TDocument}"/> and
/// <see cref="AddComponent{TComponent}"/> (ADR-0006, Decision 7). Before 1.0 any release may break
/// them, recorded as <c>feat!:</c> or <c>refactor!:</c>, and user assemblies are rebuilt; from 1.0
/// they change only additively, and a break needs a major release.
/// </para>
/// </remarks>
public sealed class MappingCatalog
{
    private readonly ValueConversionsBuilder _conversions = new();
    private readonly List<EnumColumnDefinition> _enumColumns = [];
    private EntityModel?[] _models;
    private SubclassEntry?[] _subclasses = [];

    /// <summary>Initializes an empty catalog.</summary>
    public MappingCatalog()
        : this([]) { }

    private MappingCatalog(EntityModel?[] models) => _models = models;

    /// <summary>Gets the registered models by slot index; unused slots are null.</summary>
    internal ReadOnlySpan<EntityModel?> Models => _models;

    /// <summary>Gets the registered TPH subclasses by slot index; unused slots are null.</summary>
    internal ReadOnlySpan<SubclassEntry?> Subclasses => _subclasses;

    /// <summary>
    /// Registers a struct value object and its <see cref="Nullable{T}"/> together, so a parameter, a
    /// scalar or a projection member of either type goes through <typeparamref name="TConverter"/>.
    /// Registering the same converter again is a no-op; a second, different registration of
    /// <typeparamref name="TDomain"/> makes both types ambiguous.
    /// </summary>
    /// <typeparam name="TDomain">The value object.</typeparam>
    /// <typeparam name="TProvider">The type the driver reads and writes.</typeparam>
    /// <typeparam name="TConverter">The converter.</typeparam>
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TDomain"/> is a provider type, whose converter applies to its mapped
    /// column only, or <typeparamref name="TProvider"/> is a <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddStructConversion<TDomain, TProvider, TConverter>()
        where TDomain : struct
        where TProvider : notnull
        where TConverter : IValueConverter<TDomain, TProvider> =>
        _conversions.AddStruct<TDomain, TProvider, TConverter>();

    /// <summary>
    /// Registers an enum stored as an integer or as text, and its <see cref="Nullable{T}"/> together,
    /// so a parameter, a scalar or a projection member of either type goes through
    /// <typeparamref name="TConverter"/> (ADR-0021). The claim is the enum and <paramref name="storageKey"/>,
    /// not the converter: two mapping assemblies that store the enum the same way register it once
    /// each, though each has its own generated converter. A different key, or a converter of
    /// <typeparamref name="TEnum"/>, makes both types ambiguous.
    /// </summary>
    /// <typeparam name="TEnum">The enum.</typeparam>
    /// <typeparam name="TProvider">The type the driver reads and writes: an integer or <see cref="string"/>.</typeparam>
    /// <typeparam name="TConverter">The generated converter.</typeparam>
    /// <param name="storageKey">What identifies the storage: its kind and, for text, every stored name.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="storageKey"/> is blank, or <typeparamref name="TProvider"/> is a <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddEnumConversion<TEnum, TProvider, TConverter>(string storageKey)
        where TEnum : struct, Enum
        where TProvider : notnull
        where TConverter : IValueConverter<TEnum, TProvider> =>
        _conversions.AddEnum<TEnum, TProvider, TConverter>(storageKey);

    /// <summary>
    /// Registers an enum stored as a native database enum, and its <see cref="Nullable{T}"/>: reads
    /// take the label as text, and binds name <paramref name="databaseType"/> (ADR-0021).
    /// </summary>
    /// <typeparam name="TEnum">The enum.</typeparam>
    /// <typeparam name="TConverter">The generated converter, to and from the label.</typeparam>
    /// <param name="storageKey">What identifies the storage: its kind, the type and every label.</param>
    /// <param name="databaseType">The unquoted database type name, optionally schema-qualified.</param>
    /// <exception cref="ArgumentException"><paramref name="storageKey"/> or <paramref name="databaseType"/> is blank.</exception>
    public void AddNativeEnumConversion<TEnum, TConverter>(string storageKey, string databaseType)
        where TEnum : struct, Enum
        where TConverter : IValueConverter<TEnum, string> =>
        _conversions.AddNativeEnum<TEnum, TConverter>(storageKey, databaseType);

    /// <summary>
    /// Registers an enum column, so <see cref="EnumColumns"/> lists it and
    /// <c>EnumDdlScript.For</c> can give the DDL that keeps it to the values its mapping accepts
    /// (ADR-0021, Decision 9). The generated <c>AddTo</c> calls it once per enum column.
    /// </summary>
    /// <param name="column">The column.</param>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> is null.</exception>
    public void AddEnumColumn(EnumColumnDefinition column)
    {
        ArgumentNullException.ThrowIfNull(column);

        _enumColumns.Add(column);
    }

    /// <summary>
    /// Gets the enum columns registered so far: what an application's migrations read, with
    /// <c>EnumDdlScript.For(catalog.EnumColumns, dialect)</c>, to constrain them. It needs no
    /// database and no session factory.
    /// </summary>
    public IReadOnlyList<EnumColumnDefinition> EnumColumns => [.. _enumColumns];

    /// <summary>
    /// Registers a class value object, so a parameter, a scalar or a projection member of that type
    /// goes through <typeparamref name="TConverter"/>. Registering the same converter again is a
    /// no-op; a second, different registration of <typeparamref name="TDomain"/> makes it ambiguous.
    /// </summary>
    /// <typeparam name="TDomain">The value object.</typeparam>
    /// <typeparam name="TProvider">The type the driver reads and writes.</typeparam>
    /// <typeparam name="TConverter">The converter.</typeparam>
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TDomain"/> is a provider type, whose converter applies to its mapped
    /// column only, or <typeparamref name="TProvider"/> is a <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddClassConversion<TDomain, TProvider, TConverter>()
        where TDomain : class
        where TProvider : notnull
        where TConverter : IValueConverter<TDomain, TProvider> =>
        _conversions.AddClass<TDomain, TProvider, TConverter>();

    /// <summary>
    /// Registers a class JSON document stored as <c>jsonb</c> (ADR-0027), so a parameter, a scalar or a
    /// projection member of that type is read and written through <paramref name="typeInfo"/>. The
    /// claim is the document type and the metadata instance: registering the same instance again is a
    /// no-op; different metadata, or a converter, for <typeparamref name="TDocument"/> makes it ambiguous.
    /// </summary>
    /// <typeparam name="TDocument">The document type.</typeparam>
    /// <param name="typeInfo">The System.Text.Json source-generated metadata of the document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="typeInfo"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TDocument"/> is a type the driver or Torpor already binds as a value (a provider
    /// type, <see cref="object"/>, an enum, or a collection of a provider type), which a registration
    /// would take over for every parameter.
    /// </exception>
    public void AddJsonbClassConversion<TDocument>(JsonTypeInfo<TDocument> typeInfo)
        where TDocument : class => _conversions.AddJsonbClass(typeInfo);

    /// <summary>
    /// Registers a struct JSON document stored as <c>jsonb</c> and its <see cref="Nullable{T}"/>
    /// together (ADR-0027), claimed by the document type and the metadata instance, as
    /// <see cref="AddJsonbClassConversion{TDocument}"/> does for a class.
    /// </summary>
    /// <typeparam name="TDocument">The document type.</typeparam>
    /// <param name="typeInfo">The System.Text.Json source-generated metadata of the document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="typeInfo"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TDocument"/> is a type the driver or Torpor already binds as a value.
    /// </exception>
    public void AddJsonbStructConversion<TDocument>(JsonTypeInfo<TDocument> typeInfo)
        where TDocument : struct => _conversions.AddJsonbStruct(typeInfo);

    /// <summary>
    /// Marks a component type and its <see cref="Nullable{T}"/> as multi-column value objects: used
    /// as a parameter, a scalar or a projection member, either throws, naming the type. Marking it
    /// again is a no-op; a converter of the same type makes both types ambiguous.
    /// </summary>
    /// <typeparam name="TComponent">The component type.</typeparam>
    /// <exception cref="ArgumentException"><typeparamref name="TComponent"/> is a provider type.</exception>
    public void AddComponent<TComponent>()
        where TComponent : struct => _conversions.AddComponent<TComponent>();

    /// <summary>Builds the value conversions registered so far; later registrations do not reach them.</summary>
    /// <returns>The registry of the session factory.</returns>
    internal ValueConversions BuildConversions() => _conversions.Build();

    /// <summary>Registers the persistence of one entity.</summary>
    /// <typeparam name="TPersistence">The generated persistence type.</typeparam>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type.</typeparam>
    /// <typeparam name="TSnapshot">The snapshot type.</typeparam>
    /// <exception cref="InvalidOperationException">
    /// The entity is already registered, or the persistence's column definitions do not name the
    /// columns of its shape in order (ADR-0029).
    /// </exception>
    public void Add<TPersistence, TEntity, TId, TSnapshot>()
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
    {
        var index = EntitySlot<TEntity>.Index;

        if (index < _models.Length && _models[index] is { } existing)
        {
            throw new InvalidOperationException(
                $"Entity '{existing.EntityName}' is already registered in this catalog (as {existing.PersistenceName}); "
                    + $"it cannot also be registered with {typeof(TPersistence).FullName ?? typeof(TPersistence).Name}."
            );
        }

        if (index < _subclasses.Length && _subclasses[index] is { } existingSub)
        {
            throw new InvalidOperationException(
                $"Entity '{existingSub.SubName}' is already registered in this catalog as a subclass of '{existingSub.RootName}'; "
                    + $"it cannot also be registered with {typeof(TPersistence).FullName ?? typeof(TPersistence).Name}."
            );
        }

        var model = new EntityModel<TEntity, TId, TSnapshot, TPersistence>();

        if (index >= _models.Length)
        {
            Array.Resize(ref _models, Math.Max(index + 1, _models.Length * 2));
        }

        _models[index] = model;
        _conversions.AddEntity<TEntity>();
    }

    /// <summary>
    /// Registers a subclass belonging to a table-per-hierarchy root entity (ADR-0034). The root
    /// entity may be registered before or after its subclasses; <see cref="CompiledCatalog.Compile"/>
    /// verifies the root exists, uses a discriminator, and is not itself a subclass.
    /// <para>
    /// <b>Temporary</b> (Refs #93): this overload stays only while the generator emits it, and is
    /// removed before the release, once the generator emits the discriminator filter. A subclass
    /// registered with it cannot be the member type of a collection: the session factory refuses a
    /// collection of <typeparamref name="TSub"/>, whose rows it could not tell from its siblings'.
    /// Use <see cref="AddSubclass{TRoot, TSub}(DiscriminatorFilter)"/> in a hand-written catalog.
    /// </para>
    /// </summary>
    /// <typeparam name="TRoot">The mapped root entity type.</typeparam>
    /// <typeparam name="TSub">The subclass entity type.</typeparam>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TSub"/> equals <typeparamref name="TRoot"/> or is already registered in
    /// this catalog.
    /// </exception>
    public void AddSubclass<TRoot, TSub>()
        where TRoot : class
        where TSub : class, TRoot => RegisterSubclass<TRoot, TSub>(discriminator: null);

    /// <summary>
    /// Registers <typeparamref name="TSub"/> as a table-per-hierarchy subclass of
    /// <typeparamref name="TRoot"/> with the discriminator values of every concrete type in its
    /// subtree (ADR-0034, §3.3), which a collection of <typeparamref name="TSub"/> needs.
    /// </summary>
    /// <typeparam name="TRoot">The mapped root entity type.</typeparam>
    /// <typeparam name="TSub">The subclass entity type.</typeparam>
    /// <param name="discriminator">The values that select the rows of <typeparamref name="TSub"/>.</param>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TSub"/> equals <typeparamref name="TRoot"/> or is already registered in
    /// this catalog.
    /// </exception>
    public void AddSubclass<TRoot, TSub>(DiscriminatorFilter discriminator)
        where TRoot : class
        where TSub : class, TRoot
    {
        ArgumentNullException.ThrowIfNull(discriminator);

        RegisterSubclass<TRoot, TSub>(discriminator);
    }

    private void RegisterSubclass<TRoot, TSub>(DiscriminatorFilter? discriminator)
        where TRoot : class
        where TSub : class, TRoot
    {
        if (typeof(TRoot) == typeof(TSub))
        {
            throw new InvalidOperationException(
                $"Entity '{typeof(TSub).FullName ?? typeof(TSub).Name}' cannot be registered as a subclass of itself."
            );
        }

        var index = EntitySlot<TSub>.Index;

        if (index < _models.Length && _models[index] is { } existing)
        {
            throw new InvalidOperationException(
                $"Entity '{existing.EntityName}' is already registered in this catalog (as {existing.PersistenceName}); "
                    + $"it cannot also be registered as a subclass of '{typeof(TRoot).FullName ?? typeof(TRoot).Name}'."
            );
        }

        if (index < _subclasses.Length && _subclasses[index] is { } existingSub)
        {
            throw new InvalidOperationException(
                $"Entity '{existingSub.SubName}' is already registered in this catalog as a subclass of '{existingSub.RootName}'; "
                    + $"it cannot also be registered as a subclass of '{typeof(TRoot).FullName ?? typeof(TRoot).Name}'."
            );
        }

        if (index >= _subclasses.Length)
        {
            Array.Resize(ref _subclasses, Math.Max(index + 1, _subclasses.Length * 2));
        }

        _subclasses[index] = new SubclassEntry(
            EntitySlot<TRoot>.Index,
            typeof(TRoot),
            typeof(TSub),
            discriminator,
            static (rootSlot, root, filter) =>
                new SubclassModel<TRoot, TSub>(rootSlot, root, filter)
        );

        _conversions.AddEntity<TSub>();
    }
}
