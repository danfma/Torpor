using System;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions;

/// <summary>
/// The discriminator values that select the rows of one table-per-hierarchy subclass (ADR-0034,
/// §3.3): the values of every concrete type in the subclass's subtree, as the provider stores them.
/// Every value is bound as a parameter. Immutable; two filters are equal when they hold the same
/// values of the same provider type, in any order.
/// </summary>
public sealed class DiscriminatorFilter : IEquatable<DiscriminatorFilter>, IRowRestriction
{
    private readonly DiscriminatorValues _values;

    private DiscriminatorFilter(DiscriminatorValues values) => _values = values;

    /// <summary>Gets the number of parameters <see cref="Bind"/> appends.</summary>
    internal int ParameterCount => _values.Count;

    int IRowRestriction.ParameterCount => ParameterCount;

    /// <summary>Creates the filter of a text discriminator, or of an enum stored as text.</summary>
    /// <param name="values">The stored texts; at least one, without nulls or duplicates.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">No value, a null value or a duplicate.</exception>
    public static DiscriminatorFilter Of(params string[] values) =>
        new(DiscriminatorValues<string>.From(values));

    /// <summary>Creates the filter of an <see cref="int"/> discriminator.</summary>
    /// <param name="values">The stored numbers; at least one, without duplicates.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">No value or a duplicate.</exception>
    public static DiscriminatorFilter Of(params int[] values) =>
        new(DiscriminatorValues<int>.From(values));

    /// <summary>Creates the filter of a <see cref="short"/> discriminator, such as a small enum stored as an integer.</summary>
    /// <param name="values">The stored numbers; at least one, without duplicates.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">No value or a duplicate.</exception>
    public static DiscriminatorFilter Of(params short[] values) =>
        new(DiscriminatorValues<short>.From(values));

    /// <summary>Creates the filter of a <see cref="long"/> discriminator, such as a wide enum stored as an integer.</summary>
    /// <param name="values">The stored numbers; at least one, without duplicates.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">No value or a duplicate.</exception>
    public static DiscriminatorFilter Of(params long[] values) =>
        new(DiscriminatorValues<long>.From(values));

    /// <summary>Creates the filter of a <see cref="char"/> discriminator.</summary>
    /// <param name="values">The stored characters; at least one, without duplicates.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">No value or a duplicate.</exception>
    public static DiscriminatorFilter Of(params char[] values) =>
        new(DiscriminatorValues<char>.From(values));

    /// <summary>Creates the filter of a PostgreSQL native enum discriminator.</summary>
    /// <param name="databaseType">The unquoted enum type name, optionally schema-qualified.</param>
    /// <param name="labels">The stored labels; at least one, without nulls or duplicates.</param>
    /// <returns>The filter.</returns>
    /// <exception cref="ArgumentException">
    /// A blank or malformed type name, no label, a null label or a duplicate.
    /// </exception>
    public static DiscriminatorFilter NativeEnum(string databaseType, params string[] labels)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseType);

        return new DiscriminatorFilter(NativeEnumValues.From(databaseType, labels));
    }

    /// <summary>
    /// Whether the values are bound as <paramref name="column"/> stores its own: the same provider
    /// type, and the same database type for a native enum.
    /// </summary>
    internal bool CanFilter(ColumnDefinition column) =>
        _values.ProviderType == column.ProviderType && _values.DatabaseType == column.DatabaseType;

    /// <summary>
    /// Binds what follows the key in a select of one subtype's collection, in a tracked or a
    /// stateless session: these values, then the tenant (ADR-0034, §4.2).
    /// </summary>
    internal void BindScope(ParameterSink sink, ITenantBinder tenant)
    {
        Bind(sink);
        tenant.BindTenant(sink);
    }

    /// <summary>Tells whether the two filters bind their values as the same type.</summary>
    internal bool BindsSameTypeAs(DiscriminatorFilter other) =>
        _values.ProviderType == other._values.ProviderType
        && _values.DatabaseType == other._values.DatabaseType;

    /// <summary>Tells whether every value of <paramref name="other"/> is one of these.</summary>
    internal bool Includes(DiscriminatorFilter other) => _values.Includes(other._values);

    /// <summary>Tells whether the two filters hold a value in common.</summary>
    internal bool Overlaps(DiscriminatorFilter other) => _values.Overlaps(other._values);

    /// <inheritdoc />
    public bool Equals(DiscriminatorFilter? other) =>
        other is not null && _values.SameValues(other._values);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as DiscriminatorFilter);

    /// <inheritdoc />
    public override int GetHashCode() => _values.Hash();

    /// <summary>
    /// The predicate on <paramref name="column"/>: an equality for one value, a membership test for
    /// several, with one parameter per value from <paramref name="firstParameter"/> on.
    /// </summary>
    internal SqlExpression Predicate(ColumnReference column, int firstParameter)
    {
        if (_values.Count == 1)
        {
            return Equality.Of(column, ParameterReference.At(firstParameter));
        }

        var parameters = new SqlExpression[_values.Count];

        for (var index = 0; index < parameters.Length; index++)
        {
            parameters[index] = ParameterReference.At(firstParameter + index);
        }

        return InPredicate.Of(column, parameters);
    }

    /// <summary>Appends the values, in the order <see cref="Predicate"/> numbers them.</summary>
    internal void Bind(ParameterSink sink) => _values.Bind(sink);

    SqlExpression IRowRestriction.Predicate(ColumnReference column, int firstParameter) =>
        Predicate(column, firstParameter);
}
