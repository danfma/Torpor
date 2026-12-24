using System;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Torpor.Sessions.Queries;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Conversion;

/// <summary>
/// The value conversions of one session factory (ADR-0006, Decisions 4 and 5): how a value of any
/// type becomes a parameter, and how a single column becomes a value, outside a mapped column. It
/// holds the core's nullable set and the conversions the mapping assemblies registered through
/// <c>MappingCatalog.AddStructConversion</c>, <c>AddClassConversion</c> and <c>AddComponent</c>.
/// Immutable and thread-safe.
/// </summary>
/// <remarks>
/// <para>
/// <b>Binary contract with generated code.</b> Generated projection code compiled into user
/// assemblies calls <see cref="Read{T}"/> and <see cref="EnsureReadable{T}"/> (ADR-0006,
/// Decision 7). Before 1.0 any release may break them, recorded as <c>feat!:</c> or
/// <c>refactor!:</c>, and user assemblies are rebuilt; from 1.0 they change only additively, and a
/// break needs a major release. Only Torpor creates an instance.
/// </para>
/// <para>
/// <b>Collections.</b> A registered type also gives an entry to its array and its list, which bind
/// as one array of the provider type. Binding one Torpor cannot write (such as a type with a
/// <see cref="byte"/> or <see cref="sbyte"/> provider) throws
/// <see cref="System.InvalidOperationException"/>; reading is the driver's.
/// </para>
/// <para>
/// <b>Lookup.</b> One entry per type, at the type's process-wide slot: finding it costs one array
/// read and no hashing or reflection. A value object costs one virtual call more (its converter);
/// a provider type or an unregistered type has no entry and is read or bound as is, with no
/// virtual call. A <see cref="Nullable{T}"/> goes through its entry: one of the core's 16, or a
/// struct value object's. Any other <see cref="Nullable{T}"/> is rejected with
/// <see cref="NotSupportedException"/>, because Native AOT cannot unwrap it without reflection.
/// </para>
/// <para>
/// <b>Rejected types.</b> A mapped entity, a component, a type that two registrations claim, and a
/// <see cref="SqlFragment"/> with its nullable, array and list, which are SQL text (ADR-0042,
/// Decision 4), cannot be read or bound: every use throws <see cref="InvalidOperationException"/>. Callers check first with
/// <see cref="EnsureReadable{T}"/>, so the error comes before any I/O.
/// </para>
/// </remarks>
public sealed class ValueConversions
{
    private readonly ValueConversion?[] _entries;

    /// <summary>Initializes the registry over its entries.</summary>
    /// <param name="entries">
    /// The entries by slot. Invariant: the entry at index <c>i</c>, when present, is a
    /// <see cref="ValueConversion{T}"/> whose <see cref="ValueConversion.Slot"/> is <c>i</c>, so its
    /// <c>T</c> is the type that owns slot <c>i</c>; the lookup's unchecked cast relies on it.
    /// <see cref="ValueConversionsBuilder"/> places every entry at its own slot.
    /// </param>
    internal ValueConversions(ValueConversion?[] entries)
    {
        AssertEachEntryIsAtItsSlot(entries);

        _entries = entries;
    }

    /// <summary>
    /// Reads one column as <typeparamref name="T"/>: a registered value object through its
    /// converter, a provider type with its typed getter, and any other type with
    /// <see cref="DbDataReader.GetFieldValue{T}"/>.
    /// </summary>
    /// <remarks>
    /// A <see cref="Nullable{T}"/> of the core's set or of a registered struct value object asks
    /// <see cref="DbDataReader.IsDBNull"/> first and returns null on NULL. Any other type expects a
    /// non-NULL column: the caller asks for NULL first, as generated projections do for every
    /// nullable or reference member.
    /// </remarks>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <param name="ordinal">The column.</param>
    /// <returns>The value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a mapped entity, a component, or two registrations claim it.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/> outside the core's set that no value
    /// object registers.
    /// </exception>
    public T Read<T>(DbDataReader reader, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var entry = EntryOf<T>();

        if (entry is not null)
        {
            return entry.Read(reader, ordinal);
        }

        if (IsNullableValue<T>())
        {
            throw Unsupported<T>(null);
        }

        return ProviderColumns.Read<T>(reader, ordinal);
    }

    /// <summary>
    /// Checks that <typeparamref name="T"/> can be read by <see cref="Read{T}"/>, so a structural
    /// error fails before any I/O and on every execution, even with no row. Generated projections
    /// call it from <c>Validate</c> for each member read through this registry.
    /// </summary>
    /// <typeparam name="T">The type of the member.</typeparam>
    /// <param name="memberName">The member, named in the error.</param>
    /// <exception cref="ArgumentException"><paramref name="memberName"/> is null, empty or whitespace.</exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a mapped entity, a component, or two registrations claim it.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/> outside the core's set that no value
    /// object registers.
    /// </exception>
    public void EnsureReadable<T>(string memberName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberName);

        Ensure<T>(memberName);
    }

    /// <summary>
    /// Checks that <typeparamref name="T"/> can be a scalar result or an unconstrained parameter
    /// hole, before any I/O: the check of <see cref="EnsureReadable{T}"/>, with no member to name.
    /// </summary>
    /// <typeparam name="T">The scalar type.</typeparam>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a mapped entity, a component, or two registrations claim it.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/> outside the core's set that no value
    /// object registers.
    /// </exception>
    internal void EnsureScalar<T>() => Ensure<T>(null);

    /// <summary>
    /// Reads column <paramref name="ordinal"/> as a scalar result, asking for NULL once: through the
    /// entry for a <see cref="Nullable{T}"/> of the core's set or of a struct value object (which
    /// asks itself), and with <see cref="DbDataReader.IsDBNull"/> before <see cref="Read{T}"/> for
    /// any other type. The materializer then applies its own rule to a NULL: null for a reference
    /// type or a <see cref="Nullable{T}"/>, an error naming <typeparamref name="T"/> for a
    /// non-nullable value type.
    /// </summary>
    /// <remarks>
    /// Call <see cref="EnsureScalar{T}"/> first, before any I/O. A component, an ambiguous type or a
    /// <see cref="Nullable{T}"/> outside the set throws here too, on a NULL as on a value, but only
    /// once a row is read.
    /// </remarks>
    /// <typeparam name="T">The scalar type.</typeparam>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <param name="ordinal">The column.</param>
    /// <param name="value">The value; <see langword="default"/> when the column is NULL.</param>
    /// <returns>Whether the column held a value; false on SQL NULL.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a mapped entity, a component, or two registrations claim it.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/> outside the core's set that no value
    /// object registers.
    /// </exception>
    internal bool TryReadScalar<T>(
        DbDataReader reader,
        int ordinal,
        [MaybeNullWhen(false)] out T value
    )
    {
        ArgumentNullException.ThrowIfNull(reader);

        var entry = EntryOf<T>();

        if (entry is null)
        {
            return TryReadUnregistered(reader, ordinal, out value);
        }

        // A nullable struct's entry asks for NULL itself, and a rejected one throws.
        if (IsNullableValue<T>())
        {
            value = entry.Read(reader, ordinal);

            return value is not null;
        }

        if (reader.IsDBNull(ordinal))
        {
            // A NULL must not hide that T is a component or ambiguous.
            entry.EnsureUsable(null);
            value = default;

            return false;
        }

        value = entry.Read(reader, ordinal);

        return true;
    }

    /// <summary>
    /// Binds <paramref name="value"/> as one parameter, for a hole whose type is unconstrained
    /// (<c>AppendFormatted&lt;T&gt;(T value)</c>). A registered value object binds its provider
    /// value, or the NULL of its provider type; a <see cref="Nullable{T}"/> of the core's set binds
    /// its value or <c>AddNull&lt;X&gt;</c>; an array or list of a registered type binds one array of
    /// its provider type; any other type binds as is, and a null reference binds
    /// <c>AddNull&lt;T&gt;</c>. The binder never receives a <see cref="Nullable{T}"/>.
    /// </summary>
    /// <typeparam name="T">The type of the hole.</typeparam>
    /// <param name="sink">The parameters of the command and the driver's binder.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a component, two registrations claim it, or it is a collection that
    /// cannot be bound; nothing is bound.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/> outside the core's set that no value
    /// object registers; nothing is bound.
    /// </exception>
    internal void Bind<T>(ParameterSink sink, T value)
    {
        // A constant per instantiation: the only hole type that could hide a fragment from its entry.
        if (typeof(T) == typeof(object) && value is SqlFragment)
        {
            SqlTextConversions.Single.EnsureUsable(null);
        }

        var entry = EntryOf<T>();

        if (entry is not null)
        {
            entry.Bind(sink, value);

            return;
        }

        if (IsNullableValue<T>())
        {
            throw Unsupported<T>(null);
        }

        // T is no Nullable<X> here, and a null reference takes AddNull, so the binder's notnull
        // contract holds even though T is unconstrained.
#pragma warning disable CS8714
        if (value is null)
        {
            sink.AddNull<T>();

            return;
        }

        sink.Add(value);
#pragma warning restore CS8714
    }

    /// <summary>
    /// Binds a <see cref="Nullable{T}"/> hole of a concrete type
    /// (<c>AppendFormatted&lt;T&gt;(T? value) where T : struct</c>): its value as
    /// <see cref="Bind{T}"/> binds a <typeparamref name="T"/>, or the NULL of
    /// <typeparamref name="T"/>'s provider type (<c>int?</c> binds <c>AddNull&lt;int&gt;</c>, a
    /// value object its converter's provider type). Any struct works here, inside the core's set
    /// or not, because <typeparamref name="T"/> is known.
    /// </summary>
    /// <typeparam name="T">The struct under the nullable.</typeparam>
    /// <param name="sink">The parameters of the command and the driver's binder.</param>
    /// <param name="value">The value, or null.</param>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a component, or two registrations claim it; nothing is bound.
    /// </exception>
    internal void BindNullable<T>(ParameterSink sink, T? value)
        where T : struct
    {
        if (value is { } present)
        {
            Bind(sink, present);

            return;
        }

        var entry = EntryOf<T>();

        if (entry is null)
        {
            sink.AddNull<T>();

            return;
        }

        entry.BindNull(sink);
    }

    private static bool TryReadUnregistered<T>(
        DbDataReader reader,
        int ordinal,
        [MaybeNullWhen(false)] out T value
    )
    {
        if (IsNullableValue<T>())
        {
            throw Unsupported<T>(null);
        }

        if (reader.IsDBNull(ordinal))
        {
            value = default;

            return false;
        }

        value = ProviderColumns.Read<T>(reader, ordinal);

        return true;
    }

    private void Ensure<T>(string? memberName)
    {
        var entry = EntryOf<T>();

        if (entry is not null)
        {
            entry.EnsureUsable(memberName);

            return;
        }

        if (IsNullableValue<T>())
        {
            throw Unsupported<T>(memberName);
        }
    }

    private ValueConversion<T>? EntryOf<T>()
    {
        var slot = ValueSlot<T>.Index;
        var entries = _entries;

        // The slot of T only ever holds an entry of T (ValueConversion<T>.Slot), so the checked
        // cast could never fail; it is skipped to keep the lookup at one array read.
        return (uint)slot < (uint)entries.Length
            ? Unsafe.As<ValueConversion<T>>(entries[slot])
            : null;
    }

    [Conditional("DEBUG")]
    private static void AssertEachEntryIsAtItsSlot(ValueConversion?[] entries)
    {
        for (var slot = 0; slot < entries.Length; slot++)
        {
            Debug.Assert(
                entries[slot] is not { } entry || entry.Slot == slot,
                $"An entry is not at its own slot {slot}."
            );
        }
    }

    /// <summary>Whether <typeparamref name="T"/> is a <see cref="Nullable{T}"/>; a constant per instantiation.</summary>
    private static bool IsNullableValue<T>() => default(T) is null && typeof(T).IsValueType;

    private static NotSupportedException Unsupported<T>(string? memberName)
    {
        var type = TypeNames.Of<T>();
        var underlying = type[..^1];
        var member = memberName is null ? "" : $"Member '{memberName}': ";

        return new NotSupportedException(
            $"{member}'{type}' is not in the core's nullable set and no value object registers it, "
                + "so Torpor cannot unwrap it without reflection under Native AOT. Use a parameter "
                + $"of the concrete type '{type}' (the struct overload of the hole), or read "
                + $"'{underlying}' from a column that is never NULL."
        );
    }
}
