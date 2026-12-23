using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>What a function takes: a column, a value or the result of another function.</summary>
/// <typeparam name="TEntity">The mapped entity of the criteria.</typeparam>
public abstract class Operand<TEntity>
    where TEntity : class
{
    private protected Operand() { }

    internal abstract void ValidateOperand(EntityShape shape);

    internal abstract SqlExpression OperandSyntax(ref int parameter);

    internal abstract void BindOperand(ParameterSink sink);
}

/// <summary>An operand with a type, which decides the functions that take it.</summary>
/// <typeparam name="TEntity">The mapped entity of the criteria.</typeparam>
/// <typeparam name="TValue">The non-null type of the value.</typeparam>
public abstract class Operand<TEntity, TValue> : Operand<TEntity>
    where TEntity : class
    where TValue : notnull
{
    private protected Operand() { }

    /// <summary>Binds a value compared with this operand, or given in place of it.</summary>
    internal abstract void BindValue(TValue value, ParameterSink sink);
}

/// <summary>A value that stands in for an operand, bound as that operand binds what it is compared with.</summary>
internal sealed class FallbackOperand<TEntity, TValue>(
    Operand<TEntity, TValue> replaced,
    TValue value
) : Operand<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private readonly TValue _value = ValueSnapshot.Copy(value);

    internal override void ValidateOperand(EntityShape shape) { }

    internal override SqlExpression OperandSyntax(ref int parameter) =>
        ParameterReference.At(parameter++);

    internal override void BindOperand(ParameterSink sink) =>
        replaced.BindValue(ValueSnapshot.Copy(_value), sink);

    internal override void BindValue(TValue bound, ParameterSink sink) =>
        replaced.BindValue(bound, sink);
}

/// <summary>A parameter or a constant given to a function.</summary>
internal sealed class ValueOperand<TEntity, TValue>(TValue value) : Operand<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    internal override void ValidateOperand(EntityShape shape) { }

    internal override SqlExpression OperandSyntax(ref int parameter) =>
        ParameterReference.At(parameter++);

    internal override void BindOperand(ParameterSink sink) =>
        BindValue(ValueSnapshot.Copy(value), sink);

    internal override void BindValue(TValue bound, ParameterSink sink) => sink.Add(bound);
}
