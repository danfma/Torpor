using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>One call of a function: its name and the operands it takes, copied.</summary>
internal sealed class FunctionOperands<TEntity>
    where TEntity : class
{
    private readonly string _name;
    private readonly bool _isBuiltIn;
    private readonly Operand<TEntity>[] _operands;

    public FunctionOperands(
        string name,
        bool isBuiltIn,
        params ReadOnlySpan<Operand<TEntity>> operands
    )
    {
        foreach (var operand in operands)
        {
            ArgumentNullException.ThrowIfNull(operand, nameof(operands));
        }

        _name = name;
        _isBuiltIn = isBuiltIn;
        _operands = operands.ToArray();
    }

    public void Validate(EntityShape shape)
    {
        foreach (var operand in _operands)
        {
            operand.ValidateOperand(shape);
        }
    }

    public FunctionCall Syntax(ref int parameter)
    {
        var arguments = new SqlExpression[_operands.Length];

        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = _operands[i].OperandSyntax(ref parameter);
        }

        return _isBuiltIn
            ? FunctionCall.BuiltIn(_name, arguments)
            : FunctionCall.Declared(_name, arguments);
    }

    public void Bind(ParameterSink sink)
    {
        foreach (var operand in _operands)
        {
            operand.BindOperand(sink);
        }
    }
}
