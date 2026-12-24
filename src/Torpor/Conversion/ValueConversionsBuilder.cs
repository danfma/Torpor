using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization.Metadata;
using Torpor.Sql;

namespace Torpor.Conversion;

/// <summary>
/// Collects the value conversions of one session factory and builds its
/// <see cref="ValueConversions"/> (ADR-0006, Decision 5). <c>MappingCatalog</c> forwards its
/// registrations here. Not thread-safe: registration belongs to configuration time.
/// </summary>
/// <remarks>
/// Each registration claims one slot, or two for a struct (<c>T</c> and <c>T?</c>, so neither can
/// be registered without the other). A slot keeps its distinct claims: registering the same claim
/// again is a no-op, and two different claims make the slot ambiguous when the registry is built,
/// whatever their order.
/// <para>
/// Slots are process-global (<see cref="ValueSlot{T}"/>), so the claims array, and the registry's
/// entry array, grow to the highest slot index claimed, not to the number of claims: a factory that
/// registers few types in a process that touched many keeps unused, null entries.
/// </para>
/// <para>
/// Building also adds the entries of the array and the list of each claimed type, in the slots no
/// registration claimed.
/// </para>
/// </remarks>
internal sealed class ValueConversionsBuilder
{
    private readonly List<ValueConversion> _sqlText = [];
    private List<ValueConversion>?[] _claims = [];

    /// <summary>Registers a struct value object and its nullable.</summary>
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TDomain"/> is a provider type, or <typeparamref name="TProvider"/> is a
    /// <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddStruct<TDomain, TProvider, TConverter>()
        where TDomain : struct
        where TProvider : notnull
        where TConverter : IValueConverter<TDomain, TProvider>
    {
        RejectProviderType<TDomain>();
        RejectNullableProvider<TProvider, TConverter>();

        Claim(new StructConversion<TDomain, TProvider, TConverter>());
        Claim(new NullableStructConversion<TDomain, TProvider, TConverter>());
    }

    /// <summary>
    /// Registers an enum stored as an integer or as text, and its nullable, by <paramref name="storageKey"/>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="storageKey"/> is blank, or <typeparamref name="TProvider"/> is a <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddEnum<TEnum, TProvider, TConverter>(string storageKey)
        where TEnum : struct, Enum
        where TProvider : notnull
        where TConverter : IValueConverter<TEnum, TProvider>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        RejectNullableProvider<TProvider, TConverter>();

        Claim(new EnumConversion<TEnum, TProvider, TConverter>(storageKey));
        Claim(new NullableEnumConversion<TEnum, TProvider, TConverter>(storageKey));
    }

    /// <summary>
    /// Registers an enum stored as a native database enum, and its nullable, by <paramref name="storageKey"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="storageKey"/> or <paramref name="databaseType"/> is blank.</exception>
    public void AddNativeEnum<TEnum, TConverter>(string storageKey, string databaseType)
        where TEnum : struct, Enum
        where TConverter : IValueConverter<TEnum, string>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseType);

        Claim(new NativeEnumConversion<TEnum, TConverter>(storageKey, databaseType));
        Claim(new NullableNativeEnumConversion<TEnum, TConverter>(storageKey, databaseType));
    }

    /// <summary>Registers a class JSON document, claimed by its metadata instance (ADR-0027).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="typeInfo"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="TDocument"/> is a type the driver or Torpor binds as a value.</exception>
    public void AddJsonbClass<TDocument>(JsonTypeInfo<TDocument> typeInfo)
        where TDocument : class
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        RejectValueDocument<TDocument>();

        Claim(new JsonbClassConversion<TDocument>(typeInfo));
    }

    /// <summary>Registers a struct JSON document and its nullable, claimed by its metadata instance (ADR-0027).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="typeInfo"/> is null.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="TDocument"/> is a type the driver or Torpor binds as a value.</exception>
    public void AddJsonbStruct<TDocument>(JsonTypeInfo<TDocument> typeInfo)
        where TDocument : struct
    {
        ArgumentNullException.ThrowIfNull(typeInfo);
        RejectValueDocument<TDocument>();

        Claim(new JsonbStructConversion<TDocument>(typeInfo));
        Claim(new NullableJsonbStructConversion<TDocument>(typeInfo));
    }

    /// <summary>Registers a class value object.</summary>
    /// <exception cref="ArgumentException">
    /// <typeparamref name="TDomain"/> is a provider type, or <typeparamref name="TProvider"/> is a
    /// <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddClass<TDomain, TProvider, TConverter>()
        where TDomain : class
        where TProvider : notnull
        where TConverter : IValueConverter<TDomain, TProvider>
    {
        RejectProviderType<TDomain>();
        RejectNullableProvider<TProvider, TConverter>();

        Claim(new ClassConversion<TDomain, TProvider, TConverter>());
    }

    /// <summary>Marks a component type and its nullable as multi-column.</summary>
    /// <exception cref="ArgumentException"><typeparamref name="TComponent"/> is a provider type.</exception>
    public void AddComponent<TComponent>()
        where TComponent : struct
    {
        RejectProviderType<TComponent>();

        Claim(new ComponentConversion<TComponent>());
        Claim(new ComponentConversion<TComponent?>());
    }

    /// <summary>
    /// Marks a mapped entity type, so using it as a parameter or a single-column result throws
    /// before any I/O, naming <c>AddEntity</c>. Idempotent.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    public void AddEntity<TEntity>()
        where TEntity : class => Claim(new EntityConversion<TEntity>());

    /// <summary>
    /// Marks a type that holds SQL text, so binding it as a value throws (ADR-0042, Decision 4). No
    /// registration replaces the rejection.
    /// </summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <param name="typeName">How the message names <typeparamref name="T"/>.</param>
    /// <param name="remedy">What to write instead.</param>
    public void RejectSqlText<T>(string typeName, string remedy) =>
        _sqlText.Add(new SqlTextConversion<T>(typeName, remedy));

    /// <summary>
    /// Builds the registry: the core's nullable set and the rejections of SQL text, plus one entry per
    /// claimed slot, ambiguous when the slot has two or more claims. The registry shares nothing mutable with the builder.
    /// </summary>
    /// <returns>The registry.</returns>
    public ValueConversions Build()
    {
        var collections = CollectionEntries();
        var entries = new ValueConversion?[Length(collections)];

        foreach (var entry in CoreNullableConversions.All)
        {
            entries[entry.Slot] = entry;
        }

        for (var slot = 0; slot < _claims.Length; slot++)
        {
            if (_claims[slot] is { Count: > 0 } claims)
            {
                entries[slot] = claims.Count == 1 ? claims[0] : claims[0].AmbiguousWith(claims);
            }
        }

        // A claim of the collection type itself wins over the one derived from its element type.
        foreach (var collection in collections)
        {
            entries[collection.Slot] ??= collection;
        }

        // Last, so that no registration turns SQL text into a value.
        foreach (var rejection in _sqlText)
        {
            entries[rejection.Slot] = rejection;
        }

        return new ValueConversions(entries);
    }

    private void Claim(ValueConversion conversion)
    {
        var slot = conversion.Slot;

        if (slot >= _claims.Length)
        {
            Array.Resize(ref _claims, Math.Max(slot + 1, _claims.Length * 2));
        }

        var claims = _claims[slot] ??= [];

        if (!claims.Exists(conversion.IsSameRegistrationAs))
        {
            claims.Add(conversion);
        }
    }

    /// <summary>
    /// The entries of the collections of every claimed type, ambiguous when their element type is.
    /// </summary>
    private List<ValueConversion> CollectionEntries()
    {
        var entries = new List<ValueConversion>();

        foreach (var claims in _claims)
        {
            if (claims is not { Count: > 0 })
            {
                continue;
            }

            // A component has no collection entries; the converter it competes with has them.
            var collections = claims
                .Select(claim => claim.Collections)
                .FirstOrDefault(found => found.Count > 0)
                ?? [];

            entries.AddRange(
                claims.Count == 1
                    ? collections
                    : collections.Select(collection => collection.AmbiguousWith(claims))
            );
        }

        return entries;
    }

    private int Length(List<ValueConversion> collections)
    {
        var length = Math.Max(_claims.Length, CoreLength());

        foreach (var entry in collections.Concat(_sqlText))
        {
            length = Math.Max(length, entry.Slot + 1);
        }

        return length;
    }

    private static int CoreLength()
    {
        var length = 0;

        foreach (var entry in CoreNullableConversions.All)
        {
            length = Math.Max(length, entry.Slot + 1);
        }

        return length;
    }

    /// <summary>
    /// <c>notnull</c> is only a compiler warning, so a <see cref="Nullable{T}"/> provider type can
    /// reach here; the binder must never receive one (ADR-0006, Decision 4).
    /// </summary>
    private static void RejectNullableProvider<TProvider, TConverter>()
    {
        if (default(TProvider) is null && typeof(TProvider).IsValueType)
        {
            throw new ArgumentException(
                $"Converter '{TypeNames.Of<TConverter>()}' declares the provider type "
                    + $"'{TypeNames.Of<TProvider>()}', a Nullable<T>: converters never receive or return "
                    + "NULL, and the binder never receives a Nullable<T>. Declare the non-nullable "
                    + "provider type; a NULL binds as the NULL of that type."
            );
        }
    }

    /// <summary>
    /// Rejects a document type the driver or Torpor already binds as a value, whose registration
    /// would take over every parameter, scalar and projection member of it (ADR-0027, Decision 3): a
    /// provider type, <see cref="object"/>, an enum, or a collection of a provider type.
    /// </summary>
    private static void RejectValueDocument<T>()
    {
        RejectProviderType<T>();

        var reason =
            typeof(T) == typeof(object)
                ? "object names no document type, and a registration of it would take over every parameter typed object"
            : typeof(T).IsEnum
                ? $"'{TypeNames.Of<T>()}' is an enum, stored by an enum storage (ADR-0021)"
            : ProviderTypes.ContainsElementsOf(typeof(T))
                ? $"'{TypeNames.Of<T>()}' is a collection of a provider type, which the driver binds as an array"
            : null;

        if (reason is not null)
        {
            throw new ArgumentException(
                $"{reason}: it cannot be registered as a jsonb document for a whole session factory."
            );
        }
    }

    private static void RejectProviderType<T>()
    {
        if (ProviderTypes.Contains(typeof(T)))
        {
            throw new ArgumentException(
                $"'{TypeNames.Of<T>()}' is a provider type: a converter or a component of it applies "
                    + "to its mapped columns only, and is never registered for a whole session factory, "
                    + $"where it would change every {TypeNames.Of<T>()} parameter, scalar and projection member."
            );
        }
    }
}
