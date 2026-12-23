using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The result of a function, compared as a column is (ADR-0023, Decision 9). <see cref="Functions"/>
/// creates it.
/// </summary>
/// <typeparam name="TEntity">The mapped entity of the criteria.</typeparam>
/// <typeparam name="TValue">The non-null type of the result.</typeparam>
public sealed class Computed<TEntity, TValue> : Operand<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private readonly FunctionOperands<TEntity> _call;
    private readonly Action<TValue, ParameterSink> _bind;

    internal Computed(FunctionOperands<TEntity> call, Action<TValue, ParameterSink> bind)
    {
        _call = call;
        _bind = bind;
    }

    /// <summary>Compares equality.</summary>
    public Criterion<TEntity> Eq(TValue value) => Compare(value, Equality.Of);

    /// <summary>Compares inequality.</summary>
    public Criterion<TEntity> Ne(TValue value) => Compare(value, Inequality.Of);

    /// <summary>Compares less than.</summary>
    public Criterion<TEntity> Lt(TValue value) => Compare(value, LessThan.Of);

    /// <summary>Compares less than or equal.</summary>
    public Criterion<TEntity> Le(TValue value) => Compare(value, LessThanOrEqual.Of);

    /// <summary>Compares greater than.</summary>
    public Criterion<TEntity> Gt(TValue value) => Compare(value, GreaterThan.Of);

    /// <summary>Compares greater than or equal.</summary>
    public Criterion<TEntity> Ge(TValue value) => Compare(value, GreaterThanOrEqual.Of);

    /// <summary>Tests SQL NULL.</summary>
    public Criterion<TEntity> IsNull() => new ComputedNullCriterion<TEntity>(this, false);

    /// <summary>Tests absence of SQL NULL.</summary>
    public Criterion<TEntity> IsNotNull() => new ComputedNullCriterion<TEntity>(this, true);

    internal override void ValidateOperand(EntityShape shape) => _call.Validate(shape);

    internal override SqlExpression OperandSyntax(ref int parameter) => _call.Syntax(ref parameter);

    internal override void BindOperand(ParameterSink sink) => _call.Bind(sink);

    internal override void BindValue(TValue value, ParameterSink sink) => _bind(value, sink);

    private Criterion<TEntity> Compare(
        TValue value,
        Func<SqlExpression, SqlExpression, SqlExpression> comparison
    )
    {
        ArgumentNullException.ThrowIfNull(value);

        return new ComputedCriterion<TEntity, TValue>(this, ValueSnapshot.Copy(value), comparison);
    }

    /// <summary>A result that no mapping converts: what is compared with it is bound as it is.</summary>
    internal static Computed<TEntity, TValue> Unconverted(FunctionOperands<TEntity> call) =>
        new(call, static (bound, sink) => sink.Add(bound));
}
