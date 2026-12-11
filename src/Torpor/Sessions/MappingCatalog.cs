using System;
using System.Text.Json.Serialization.Metadata;
using Torpor.Conversion;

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
/// <see cref="AddClassConversion{TDomain, TProvider, TConverter}"/>,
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
    private EntityModel?[] _models;

    /// <summary>Initializes an empty catalog.</summary>
    public MappingCatalog()
        : this([]) { }

    private MappingCatalog(EntityModel?[] models) => _models = models;

    /// <summary>Gets the registered models by slot index; unused slots are null.</summary>
    internal ReadOnlySpan<EntityModel?> Models => _models;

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
    /// <typeparamref name="TDocument"/> is a provider type, which a registration would take over for every parameter.
    /// </exception>
    public void AddJsonbClassConversion<TDocument>(JsonTypeInfo<TDocument> typeInfo)
        where TDocument : class => _conversions.AddJsonbClass(typeInfo);

    /// <summary>
    /// Registers a struct JSON document stored as <c>jsonb</c> and its <see cref="Nullable{T}"/>
    /// together (ADR-0027), by the document type and the metadata instance, as
    /// <see cref="AddJsonbClassConversion{TDocument}"/> does for a class.
    /// </summary>
    /// <typeparam name="TDocument">The document type.</typeparam>
    /// <param name="typeInfo">The System.Text.Json source-generated metadata of the document.</param>
    /// <exception cref="ArgumentNullException"><paramref name="typeInfo"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="TDocument"/> is a provider type.</exception>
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
    /// <exception cref="InvalidOperationException">The entity is already registered.</exception>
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

        var model = new EntityModel<TEntity, TId, TSnapshot, TPersistence>();

        if (index >= _models.Length)
        {
            Array.Resize(ref _models, Math.Max(index + 1, _models.Length * 2));
        }

        _models[index] = model;
        _conversions.AddEntity<TEntity>();
    }
}
