using NpgsqlTypes;

namespace Torpor.Npgsql.Binding;

/// <summary>
/// The PostgreSQL type of a NULL of the value type <typeparamref name="T"/>: the type Npgsql 11
/// sends for a non-null <typeparamref name="T"/>, resolved once per type.
/// </summary>
/// <typeparam name="T">
/// A provider type. It is unconstrained: <see cref="NpgsqlParameterBinder"/> reads it only for value
/// types and binds a reference type as an empty <c>NpgsqlParameter&lt;T&gt;</c> instead.
/// </typeparam>
internal static class NullParameterType<T>
{
    /// <summary>
    /// Gets the type, or <see langword="null"/> when a NULL of <typeparamref name="T"/> stays untyped
    /// (the server then takes the type of the column).
    /// </summary>
    public static NpgsqlDbType? DbType { get; } = NullParameterTypes.Of(typeof(T));
}
