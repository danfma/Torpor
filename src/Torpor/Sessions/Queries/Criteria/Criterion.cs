using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A closed, immutable typed predicate.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public abstract class Criterion<TEntity>
    where TEntity : class
{
    internal Criterion() { }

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
            _column.Bind(ValueSnapshot.Copy(value), sink);
        }
    }
}

internal static class ValueSnapshot
{
    internal static T Copy<T>(T value) => value is Array array ? (T)(object)array.Clone() : value;
}
