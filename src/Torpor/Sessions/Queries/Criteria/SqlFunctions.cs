using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// SQL functions over text columns, for criteria (design spike, session context): the minimum the
/// spike's lower-casing, null-coalescing and prefix queries need. Spike: not a supported API.
/// </summary>
public static class SqlFunctions
{
    /// <summary><c>lower(column)</c>.</summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <param name="column">The text column.</param>
    /// <returns>The computed text, to compare.</returns>
    public static ComputedText<TEntity> Lower<TEntity>(TextColumn<TEntity, string> column)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(column);

        return new ComputedText<TEntity>(
            column.Shape,
            (ref int _) => FunctionCall.Of("lower", ColumnOf(column)),
            static _ => { }
        );
    }

    /// <summary><c>coalesce(column, fallback)</c>.</summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <param name="column">The nullable text column.</param>
    /// <param name="fallback">The value used when the column is NULL.</param>
    /// <returns>The computed text, to compare.</returns>
    public static ComputedText<TEntity> Coalesce<TEntity>(
        TextColumn<TEntity, string> column,
        string fallback
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(fallback);

        return new ComputedText<TEntity>(
            column.Shape,
            (ref int parameter) =>
                FunctionCall.Of("coalesce", ColumnOf(column), ParameterReference.At(parameter++)),
            sink => sink.Add(fallback)
        );
    }

    /// <summary><c>starts_with(column, prefix)</c>: a prefix test with no LIKE escaping.</summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <param name="column">The text column.</param>
    /// <param name="prefix">The prefix.</param>
    /// <returns>The predicate.</returns>
    public static Criterion<TEntity> StartsWith<TEntity>(
        TextColumn<TEntity, string> column,
        string prefix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(prefix);

        return new FunctionCriterion<TEntity>(
            column.Shape,
            (ref int parameter) =>
                FunctionCall.Of(
                    "starts_with",
                    ColumnOf(column),
                    ParameterReference.At(parameter++)
                ),
            sink => sink.Add(prefix)
        );
    }

    /// <summary><c>name(column)</c> for a text function the generator checked (a declared one).</summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <param name="name">The function's SQL name.</param>
    /// <param name="column">The text column.</param>
    /// <returns>The computed text, to compare.</returns>
    public static ComputedText<TEntity> Call<TEntity>(
        string name,
        TextColumn<TEntity, string> column
    )
        where TEntity : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(column);

        return new ComputedText<TEntity>(
            column.Shape,
            (ref int _) => FunctionCall.Of(name, ColumnOf(column)),
            static _ => { }
        );
    }

    private static ColumnReference ColumnOf<TEntity>(TextColumn<TEntity, string> column)
        where TEntity : class => ColumnReference.Named(column.Shape.ColumnAt(column.Ordinal));
}

/// <summary>Builds the syntax of a computed operand, numbering its parameters.</summary>
internal delegate SqlExpression OperandSyntax(ref int parameter);

/// <summary>A computed text value of an entity's row, such as <c>lower(name)</c> (design spike).</summary>
/// <typeparam name="TEntity">The entity.</typeparam>
public sealed class ComputedText<TEntity>
    where TEntity : class
{
    private readonly EntityShape _shape;
    private readonly OperandSyntax _syntax;
    private readonly Action<ParameterSink> _bind;

    internal ComputedText(EntityShape shape, OperandSyntax syntax, Action<ParameterSink> bind)
    {
        _shape = shape;
        _syntax = syntax;
        _bind = bind;
    }

    /// <summary><c>computed = value</c>.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The predicate.</returns>
    public Criterion<TEntity> Eq(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var syntax = _syntax;
        var bind = _bind;

        return new FunctionCriterion<TEntity>(
            _shape,
            (ref int parameter) =>
                Equality.Of(syntax(ref parameter), ParameterReference.At(parameter++)),
            sink =>
            {
                bind(sink);
                sink.Add(value);
            }
        );
    }
}

/// <summary>A predicate built from computed operands; its parameters bind in syntax order.</summary>
internal sealed class FunctionCriterion<TEntity>(
    EntityShape shape,
    OperandSyntax syntax,
    Action<ParameterSink> bind
) : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter) => syntax(ref parameter);

    internal override void Bind(ParameterSink sink) => bind(sink);
}
