using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Npgsql;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Npgsql.Binding;

/// <summary>
/// Binds values as Npgsql parameters without boxing: every value goes into an
/// <see cref="NpgsqlParameter{T}"/>, unnamed, so the positional <c>$1</c>, <c>$2</c> placeholders
/// of the statement reach PostgreSQL as written. It binds a command or one command of a batch
/// alike: each <see cref="NpgsqlBatchCommand"/> numbers its own placeholders from <c>$1</c>.
/// </summary>
/// <remarks>
/// A NULL is typed with the PostgreSQL type a non-null value of the same provider type is sent as,
/// so a column never sees a different type depending on whether the value is NULL; see
/// <see cref="AddNull{T}"/>. A <see cref="uint"/> is bound as <c>xid</c>, and an array or a list of
/// one as <c>xid[]</c> (ADR-0030, Decision 2): Npgsql refuses a bare <see cref="uint"/>, which it
/// only reads (from <c>oid</c>, <c>xid</c> or <c>cid</c>).
/// </remarks>
public sealed class NpgsqlParameterBinder : IParameterBinder, IColumnArrayBinder
{
    private NpgsqlParameterBinder() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static NpgsqlParameterBinder Instance { get; } = new();

    /// <summary>Gets <see cref="PlaceholderStyle.Positional"/>: Npgsql sends <c>$n</c> as is.</summary>
    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    /// <summary>Appends an unnamed <see cref="NpgsqlParameter{T}"/> holding <paramref name="value"/>.</summary>
    /// <typeparam name="T">The provider type of the value; never nullable.</typeparam>
    /// <param name="parameters">
    /// The <see cref="NpgsqlParameterCollection"/> of an <see cref="NpgsqlCommand"/> or an
    /// <see cref="NpgsqlBatchCommand"/>, receiving the parameter in placeholder order.
    /// </param>
    /// <param name="value">The value; a NULL goes through <see cref="AddNull{T}"/> instead.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="parameters"/> or <paramref name="value"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="parameters"/> is not an <see cref="NpgsqlParameterCollection"/>, or
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/>.
    /// </exception>
    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull
    {
        ThrowIfNullable<T>();

        var npgsqlParameters = NpgsqlParametersOf(parameters);

        // A null check, not ArgumentNullException.ThrowIfNull(object), which would box a value type.
        if (value is null)
        {
            throw new ArgumentNullException(
                nameof(value),
                "A NULL is bound with AddNull<T>, which types it."
            );
        }

        npgsqlParameters.Add(
            Typed(new NpgsqlParameter<T> { TypedValue = value }, TransactionIdTypes.Of<T>())
        );
    }

    /// <summary>Appends a typed NULL parameter.</summary>
    /// <remarks>
    /// A reference type binds an <see cref="NpgsqlParameter{T}"/> without a value, which Npgsql types
    /// from <typeparamref name="T"/> itself. A value type cannot be NULL in an
    /// <see cref="NpgsqlParameter{T}"/>, so it binds an <see cref="NpgsqlParameter"/> holding
    /// <see cref="DBNull"/> with the matching <see cref="NpgsqlTypes.NpgsqlDbType"/>. A value type
    /// without one (<see cref="DateTime"/>, whose type depends on its <see cref="DateTimeKind"/>, or a
    /// type an Npgsql plugin maps) binds an untyped NULL, and PostgreSQL takes the type of the column it
    /// is assigned or compared to.
    /// </remarks>
    /// <typeparam name="T">The provider type of the column the NULL is written to; never nullable.</typeparam>
    /// <param name="parameters">
    /// The <see cref="NpgsqlParameterCollection"/> of an <see cref="NpgsqlCommand"/> or an
    /// <see cref="NpgsqlBatchCommand"/>, receiving the parameter in placeholder order.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="parameters"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="parameters"/> is not an <see cref="NpgsqlParameterCollection"/>, or
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull
    {
        ThrowIfNullable<T>();
        NpgsqlParametersOf(parameters).Add(NullParameter<T>());
    }

    /// <summary>Appends an unnamed <see cref="NpgsqlParameter{T}"/> holding the whole array.</summary>
    /// <remarks>
    /// Npgsql maps the array to the PostgreSQL array of the element type, and an array of
    /// <see cref="uint"/> is named <c>xid[]</c> (ADR-0030, Decision 2). A data source built with
    /// <c>NpgsqlSlimDataSourceBuilder</c> must call <c>EnableArrays()</c>, or the command fails when it
    /// runs: Npgsql cannot write the array without it.
    /// </remarks>
    /// <typeparam name="T">The provider type of an element; never nullable.</typeparam>
    /// <param name="parameters">The parameters of an <see cref="NpgsqlCommand"/> or an <see cref="NpgsqlBatchCommand"/>.</param>
    /// <param name="values">The elements, owned by the parameter afterwards.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> or <paramref name="values"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="parameters"/> is not an <see cref="NpgsqlParameterCollection"/>, or
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/>.
    /// </exception>
    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull
    {
        ThrowIfNullable<T>();
        ArgumentNullException.ThrowIfNull(values);

        NpgsqlParametersOf(parameters)
            .Add(
                Typed(
                    new NpgsqlParameter<T[]> { TypedValue = values },
                    TransactionIdTypes.OfArray<T>()
                )
            );
    }

    /// <summary>
    /// Appends an unnamed <see cref="NpgsqlParameter{T}"/> of <see cref="string"/> whose
    /// <see cref="NpgsqlParameter.DataTypeName"/> is <paramref name="databaseType"/>, so PostgreSQL
    /// reads the text as a value of that type (a native enum, or a <c>jsonb</c> document) in an
    /// INSERT, an UPDATE and a WHERE.
    /// </summary>
    /// <remarks>
    /// The name is the unquoted type name, exact case, optionally schema-qualified (<c>billing.order_status</c>);
    /// a quoted name is not found by Npgsql. Npgsql knows only the types that existed when its data
    /// source first connected, so the type must be created before the application's data source opens.
    /// <c>jsonb</c> is built in and needs no plugin: a plain <c>NpgsqlSlimDataSourceBuilder</c> writes
    /// the serialized text as <c>jsonb</c>, without <c>EnableDynamicJson</c> (ADR-0027, Decision 4).
    /// </remarks>
    /// <param name="parameters">The parameters of an <see cref="NpgsqlCommand"/> or an <see cref="NpgsqlBatchCommand"/>.</param>
    /// <param name="value">The text, such as an enum label or a serialized document.</param>
    /// <param name="databaseType">The PostgreSQL type name.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> or <paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="databaseType"/> is empty or white space, or <paramref name="parameters"/> is
    /// not an <see cref="NpgsqlParameterCollection"/>.
    /// </exception>
    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    )
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseType);

        NpgsqlParametersOf(parameters)
            .Add(new NpgsqlParameter<string> { TypedValue = value, DataTypeName = databaseType });
    }

    /// <summary>
    /// Appends a NULL <see cref="NpgsqlParameter{T}"/> of <see cref="string"/>, or of a
    /// <see cref="string"/> array when <paramref name="databaseType"/> ends in <c>[]</c>, whose
    /// <see cref="NpgsqlParameter.DataTypeName"/> is <paramref name="databaseType"/>.
    /// </summary>
    /// <param name="parameters">The parameters of an <see cref="NpgsqlCommand"/> or an <see cref="NpgsqlBatchCommand"/>.</param>
    /// <param name="databaseType">The PostgreSQL type name.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="databaseType"/> is empty or white space, or <paramref name="parameters"/> is
    /// not an <see cref="NpgsqlParameterCollection"/>.
    /// </exception>
    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseType);

        // Npgsql refuses to write a string parameter typed as an array, even a NULL one.
        var parameter = databaseType.EndsWith("[]", StringComparison.Ordinal)
            ? (NpgsqlParameter)new NpgsqlParameter<string?[]> { DataTypeName = databaseType }
            : new NpgsqlParameter<string> { DataTypeName = databaseType };

        NpgsqlParametersOf(parameters).Add(parameter);
    }

    /// <summary>
    /// Appends an unnamed <see cref="NpgsqlParameter{T}"/> of <see cref="string"/> array whose
    /// <see cref="NpgsqlParameter.DataTypeName"/> is <paramref name="databaseType"/> followed by
    /// <c>[]</c>, so PostgreSQL reads each text as a value of that type.
    /// </summary>
    /// <remarks>
    /// The name is written as for <see cref="AddWithDatabaseType"/>. The data source needs arrays
    /// enabled, as for <see cref="AddArray{T}"/>.
    /// </remarks>
    /// <param name="parameters">The parameters of an <see cref="NpgsqlCommand"/> or an <see cref="NpgsqlBatchCommand"/>.</param>
    /// <param name="values">The labels, null for a NULL element.</param>
    /// <param name="databaseType">The PostgreSQL type name of an element.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> or <paramref name="values"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="databaseType"/> is empty or white space, or <paramref name="parameters"/> is
    /// not an <see cref="NpgsqlParameterCollection"/>.
    /// </exception>
    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    )
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseType);

        NpgsqlParametersOf(parameters)
            .Add(
                new NpgsqlParameter<string?[]>
                {
                    TypedValue = values,
                    DataTypeName = $"{databaseType}[]",
                }
            );
    }

    /// <inheritdoc />
    public void AddSlice<T>(DbParameterCollection parameters, ArraySegment<T> values)
        where T : notnull
    {
        ThrowIfNullable<T>();
        ArgumentNullException.ThrowIfNull(values.Array, nameof(values));
        ThrowIfByteOrSByte<T>();

        NpgsqlParametersOf(parameters)
            .Add(
                Typed(
                    new NpgsqlParameter<ArraySegment<T>> { TypedValue = values },
                    TransactionIdTypes.OfArray<T>()
                )
            );
    }

    /// <inheritdoc />
    public void AddNullableValueSlice<T>(DbParameterCollection parameters, ArraySegment<T?> values)
        where T : struct
    {
        ArgumentNullException.ThrowIfNull(values.Array, nameof(values));
        ThrowIfByteOrSByte<T>();

        NpgsqlParametersOf(parameters)
            .Add(
                Typed(
                    new NpgsqlParameter<ArraySegment<T?>> { TypedValue = values },
                    TransactionIdTypes.OfArray<T>()
                )
            );
    }

    /// <inheritdoc />
    public void AddNullableReferenceSlice<T>(
        DbParameterCollection parameters,
        ArraySegment<T?> values
    )
        where T : class
    {
        ArgumentNullException.ThrowIfNull(values.Array, nameof(values));

        NpgsqlParametersOf(parameters)
            .Add(new NpgsqlParameter<ArraySegment<T?>> { TypedValue = values });
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ThrowIfByteOrSByte<T>()
    {
        if (typeof(T) == typeof(byte) || typeof(T) == typeof(sbyte))
        {
            throw new NotSupportedException(
                $"Column slice binding does not support element type '{typeof(T).Name}': Npgsql maps byte[] to scalar bytea, which PostgreSQL cannot unnest."
            );
        }
    }

    private static NpgsqlParameter NullParameter<T>()
        where T : notnull
    {
        // Constant per instantiation, and it never boxes. Not `default(T) is null`, which is also
        // true for a Nullable<X>; ThrowIfNullable has rejected those already.
        if (!typeof(T).IsValueType)
        {
            return Typed(new NpgsqlParameter<T>(), TransactionIdTypes.Of<T>());
        }

        return NullParameterType<T>.DbType is { } dbType
            ? new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = dbType }
            : new NpgsqlParameter { Value = DBNull.Value };
    }

    /// <summary>
    /// Names <paramref name="dataTypeName"/> on <paramref name="parameter"/>, or leaves Npgsql's own
    /// type when it is <see langword="null"/>: only a <see cref="uint"/> is renamed (ADR-0030).
    /// </summary>
    private static TParameter Typed<TParameter>(TParameter parameter, string? dataTypeName)
        where TParameter : NpgsqlParameter
    {
        if (dataTypeName is not null)
        {
            parameter.DataTypeName = dataTypeName;
        }

        return parameter;
    }

    /// <summary>
    /// Rejects a <see cref="Nullable{T}"/>: the binder's <typeparamref name="T"/> is the provider type,
    /// never nullable, so the caller binds <c>X</c> or a NULL of <c>X</c>.
    /// </summary>
    /// <remarks>
    /// Inlined, so the constant condition removes the whole check from every other instantiation.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ThrowIfNullable<T>()
    {
        // Constant per instantiation: only a Nullable<X> is a value type whose default is null.
        if (typeof(T).IsValueType && default(T) is null)
        {
            throw NullableRejected(Nullable.GetUnderlyingType(typeof(T))!);
        }
    }

    private static ArgumentException NullableRejected(Type underlying) =>
        new(
            $"The Npgsql binder takes the provider type, not Nullable<{underlying.Name}>: bind a value with Add<{underlying.Name}> and a NULL with AddNull<{underlying.Name}>."
        );

    private static NpgsqlParameterCollection NpgsqlParametersOf(DbParameterCollection parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        return parameters as NpgsqlParameterCollection
            ?? throw new ArgumentException(
                $"The Npgsql binder binds only into an NpgsqlParameterCollection, not '{parameters.GetType().FullName}'. Pair it with an NpgsqlDataSource.",
                nameof(parameters)
            );
    }
}
