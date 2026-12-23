using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A closed, immutable typed predicate.</summary>
/// <remarks>
/// <para>
/// <c>&amp;</c>, <c>|</c> and <c>!</c> build what <see cref="Restrictions.And"/>,
/// <see cref="Restrictions.Or"/> and <see cref="Restrictions.Not"/> build, and <c>&amp;&amp;</c> and
/// <c>||</c> the same as <c>&amp;</c> and <c>|</c>, as in NHibernate. Both operands are always
/// evaluated. Each binary operator makes a group of two terms: to combine a list of terms in one
/// group, pass them all to <see cref="Restrictions.And"/> or <see cref="Restrictions.Or"/>.
/// </para>
/// <para>
/// <strong>Warning:</strong> a criterion is not a condition. <c>if (criterion)</c> compiles and
/// never enters its block, whatever the criterion says, and <c>criterion ? x : y</c> is always
/// <c>y</c>: a criterion is evaluated only by the database.
/// </para>
/// </remarks>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public abstract class Criterion<TEntity>
    where TEntity : class
{
    internal Criterion() { }

    /// <summary>Combines two criteria with AND, as <see cref="Restrictions.And"/> does.</summary>
    /// <param name="left">The first term.</param>
    /// <param name="right">The second term.</param>
    /// <returns>A criterion that requires both terms. <c>&amp;&amp;</c> builds the same.</returns>
    /// <exception cref="ArgumentNullException">
    /// A term is null. The parameter name is the one of <see cref="Restrictions"/>: <c>term</c>.
    /// </exception>
    public static Criterion<TEntity> operator &(
        Criterion<TEntity> left,
        Criterion<TEntity> right
    ) => Restrictions.And(left, right);

    /// <summary>Combines two criteria with OR, as <see cref="Restrictions.Or"/> does.</summary>
    /// <param name="left">The first term.</param>
    /// <param name="right">The second term.</param>
    /// <returns>A criterion that requires either term. <c>||</c> builds the same.</returns>
    /// <exception cref="ArgumentNullException">
    /// A term is null. The parameter name is the one of <see cref="Restrictions"/>: <c>term</c>.
    /// </exception>
    public static Criterion<TEntity> operator |(
        Criterion<TEntity> left,
        Criterion<TEntity> right
    ) => Restrictions.Or(left, right);

    /// <summary>Negates a criterion, as <see cref="Restrictions.Not"/> does.</summary>
    /// <param name="term">The term to negate.</param>
    /// <returns>The negated criterion.</returns>
    /// <exception cref="ArgumentNullException">
    /// The term is null. The parameter name is the one of <see cref="Restrictions"/>: <c>term</c>.
    /// </exception>
    public static Criterion<TEntity> operator !(Criterion<TEntity> term) => Restrictions.Not(term);

    /// <summary>
    /// Always false, so that <c>||</c> evaluates both sides and builds what <c>|</c> builds.
    /// </summary>
    /// <remarks>
    /// <strong>Warning:</strong> it lets <c>if (criterion)</c> compile, which says nothing about the
    /// criterion and never enters its block.
    /// </remarks>
    /// <param name="criterion">The left operand of <c>||</c>; not read.</param>
    /// <returns>False.</returns>
    public static bool operator true(Criterion<TEntity> criterion) => false;

    /// <summary>
    /// Always false, so that <c>&amp;&amp;</c> evaluates both sides and builds what <c>&amp;</c>
    /// builds.
    /// </summary>
    /// <remarks>
    /// <strong>Warning:</strong> false here does not mean that the criterion is true or false: a
    /// criterion is evaluated only by the database.
    /// </remarks>
    /// <param name="criterion">The left operand of <c>&amp;&amp;</c>; not read.</param>
    /// <returns>False.</returns>
    public static bool operator false(Criterion<TEntity> criterion) => false;

    internal abstract void Validate(EntityShape shape);
    internal abstract SqlExpression Syntax(ref int parameter);
    internal abstract void Bind(ParameterSink sink);

    internal static void ValidateShape(EntityShape owner, EntityShape shape)
    {
        if (!ReferenceEquals(owner, shape))
        {
            throw new InvalidOperationException("The column belongs to another persistence shape.");
        }
    }
}

internal sealed class ValueCriterion<TEntity, TValue>(
    EntityShape shape,
    int ordinal,
    TValue value,
    Action<TValue, ParameterSink> bind,
    Func<SqlExpression, SqlExpression, SqlExpression> comparison
) : Criterion<TEntity>
    where TEntity : class
    where TValue : notnull
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter) =>
        comparison(
            ColumnReference.Named(shape.ColumnAt(ordinal)),
            ParameterReference.At(parameter++)
        );

    internal override void Bind(ParameterSink sink) => bind(ValueSnapshot.Copy(value), sink);
}

internal sealed class NullCriterion<TEntity>(EntityShape shape, int ordinal, bool notNull)
    : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter) =>
        notNull
            ? Sql.Syntax.IsNotNull.Of(ColumnReference.Named(shape.ColumnAt(ordinal)))
            : Sql.Syntax.IsNull.Of(ColumnReference.Named(shape.ColumnAt(ordinal)));

    internal override void Bind(ParameterSink sink) { }
}

internal sealed class InCriterion<TEntity, TValue> : Criterion<TEntity>
    where TEntity : class
    where TValue : notnull
{
    private readonly Column<TEntity, TValue> _column;
    private readonly TValue[] _values;

    internal InCriterion(Column<TEntity, TValue> column, ReadOnlySpan<TValue> values)
    {
        _column = column;
        _values = values.ToArray();

        for (var i = 0; i < _values.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(_values[i]);
            _values[i] = ValueSnapshot.Copy(_values[i]);
        }
    }

    internal override void Validate(EntityShape shape) => ValidateShape(_column.Shape, shape);

    internal override SqlExpression Syntax(ref int parameter)
    {
        if (_values.Length == 0)
        {
            return FalsePredicate.Create();
        }

        var values = new SqlExpression[_values.Length];

        for (var i = 0; i < values.Length; i++)
        {
            values[i] = ParameterReference.At(parameter++);
        }

        return InPredicate.Of(
            ColumnReference.Named(_column.Shape.ColumnAt(_column.Ordinal)),
            values
        );
    }

    internal override void Bind(ParameterSink sink)
    {
        foreach (var value in _values)
        {
            _column.BindValue(ValueSnapshot.Copy(value), sink);
        }
    }
}

internal static class ValueSnapshot
{
    internal static T Copy<T>(T value) => value is Array array ? (T)(object)array.Clone() : value;
}
