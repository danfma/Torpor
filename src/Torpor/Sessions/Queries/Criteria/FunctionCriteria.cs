using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A comparison of a function's result with a value.</summary>
internal sealed class ComputedCriterion<TEntity, TValue>(
    Computed<TEntity, TValue> computed,
    TValue value,
    Func<SqlExpression, SqlExpression, SqlExpression> comparison
) : Criterion<TEntity>
    where TEntity : class
    where TValue : notnull
{
    internal override void Validate(EntityShape shape) => computed.ValidateOperand(shape);

    internal override SqlExpression Syntax(ref int parameter)
    {
        var left = computed.OperandSyntax(ref parameter);

        return comparison(left, ParameterReference.At(parameter++));
    }

    internal override void Bind(ParameterSink sink)
    {
        computed.BindOperand(sink);
        computed.BindValue(ValueSnapshot.Copy(value), sink);
    }
}

/// <summary>A null test of a function's result.</summary>
internal sealed class ComputedNullCriterion<TEntity>(Operand<TEntity> operand, bool notNull)
    : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape shape) => operand.ValidateOperand(shape);

    internal override SqlExpression Syntax(ref int parameter) =>
        notNull
            ? Sql.Syntax.IsNotNull.Of(operand.OperandSyntax(ref parameter))
            : Sql.Syntax.IsNull.Of(operand.OperandSyntax(ref parameter));

    internal override void Bind(ParameterSink sink) => operand.BindOperand(sink);
}

/// <summary>A function that is a condition by itself.</summary>
internal sealed class FunctionCriterion<TEntity>(Operand<TEntity> call) : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape shape) => call.ValidateOperand(shape);

    internal override SqlExpression Syntax(ref int parameter) => call.OperandSyntax(ref parameter);

    internal override void Bind(ParameterSink sink) => call.BindOperand(sink);
}

/// <summary>SQL's LIKE over two operands.</summary>
internal sealed class LikeCriterion<TEntity>(Operand<TEntity> value, Operand<TEntity> pattern)
    : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape shape)
    {
        value.ValidateOperand(shape);
        pattern.ValidateOperand(shape);
    }

    internal override SqlExpression Syntax(ref int parameter)
    {
        var left = value.OperandSyntax(ref parameter);

        return Like.Of(left, pattern.OperandSyntax(ref parameter));
    }

    internal override void Bind(ParameterSink sink)
    {
        value.BindOperand(sink);
        pattern.BindOperand(sink);
    }
}
