using System;
using System.Data.Common;
using Npgsql;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Npgsql.Binding;

/// <summary>
/// Binds values as Npgsql parameters without boxing: every value goes into an
/// <see cref="NpgsqlParameter{T}"/>, unnamed, so the positional <c>$1</c>, <c>$2</c> placeholders
/// of the statement reach PostgreSQL as written.
/// </summary>
/// <remarks>
/// A NULL is typed with the PostgreSQL type Npgsql would send for a non-null value of the same
/// provider type, so a column never sees a different type depending on whether the value is NULL;
/// see <see cref="AddNull{T}"/>.
/// </remarks>
public sealed class NpgsqlParameterBinder : IParameterBinder
{
    private NpgsqlParameterBinder() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static NpgsqlParameterBinder Instance { get; } = new();

    /// <summary>Gets <see cref="PlaceholderStyle.Positional"/>: Npgsql sends <c>$n</c> as is.</summary>
    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    /// <summary>Appends an unnamed <see cref="NpgsqlParameter{T}"/> holding <paramref name="value"/>.</summary>
    /// <typeparam name="T">The provider type of the value; never nullable.</typeparam>
    /// <param name="command">An <see cref="NpgsqlCommand"/>, receiving the parameter in placeholder order.</param>
    /// <param name="value">The value; a NULL goes through <see cref="AddNull{T}"/> instead.</param>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> or <paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="command"/> is not an <see cref="NpgsqlCommand"/>.</exception>
    public void Add<T>(DbCommand command, T value)
        where T : notnull
    {
        var parameters = ParametersOf(command);

        // A null check, not ArgumentNullException.ThrowIfNull(object), which would box a value type.
        if (value is null)
        {
            throw new ArgumentNullException(
                nameof(value),
                "A NULL is bound with AddNull<T>, which types it."
            );
        }

        parameters.Add(new NpgsqlParameter<T> { TypedValue = value });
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
    /// <param name="command">An <see cref="NpgsqlCommand"/>, receiving the parameter in placeholder order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="command"/> is not an <see cref="NpgsqlCommand"/>.</exception>
    public void AddNull<T>(DbCommand command)
        where T : notnull
    {
        ParametersOf(command).Add(NullParameter<T>());
    }

    private static NpgsqlParameter NullParameter<T>()
        where T : notnull
    {
        // Constant per instantiation: true only for reference types, and it never boxes.
        if (default(T) is null)
        {
            return new NpgsqlParameter<T>();
        }

        return NullParameterType<T>.DbType is { } dbType
            ? new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = dbType }
            : new NpgsqlParameter { Value = DBNull.Value };
    }

    private static NpgsqlParameterCollection ParametersOf(DbCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return command is NpgsqlCommand npgsqlCommand
            ? npgsqlCommand.Parameters
            : throw new ArgumentException(
                $"The Npgsql binder binds only an NpgsqlCommand, not '{command.GetType().FullName}'. Pair it with an NpgsqlDataSource.",
                nameof(command)
            );
    }
}
