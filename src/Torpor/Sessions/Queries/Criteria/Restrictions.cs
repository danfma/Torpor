using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// Explicit typed conditions, using NHibernate vocabulary: logical composition, the tests of a
/// text and a function used as a condition.
/// </summary>
/// <remarks>
/// A value given to one of the tests is bound as it is: no converter of a mapping applies to it.
/// </remarks>
public static class Restrictions
{
    /// <summary>Combines at least two terms with AND.</summary>
    public static Criterion<TEntity> And<TEntity>(params ReadOnlySpan<Criterion<TEntity>> terms)
        where TEntity : class => new JunctionCriterion<TEntity>(terms, false);

    /// <summary>Combines at least two terms with OR.</summary>
    public static Criterion<TEntity> Or<TEntity>(params ReadOnlySpan<Criterion<TEntity>> terms)
        where TEntity : class => new JunctionCriterion<TEntity>(terms, true);

    /// <summary>Negates one term, preserving its grouping.</summary>
    public static Criterion<TEntity> Not<TEntity>(Criterion<TEntity> term)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(term);
        return new NegatedCriterion<TEntity>(term);
    }

    /// <summary>Tests that a text starts with another, taken literally.</summary>
    public static Criterion<TEntity> StartsWith<TEntity>(
        Operand<TEntity, string> value,
        string prefix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(prefix);

        return StartsWith(value, Functions.Value<TEntity, string>(prefix));
    }

    /// <summary>Tests that a text starts with another, taken literally.</summary>
    public static Criterion<TEntity> StartsWith<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> prefix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(prefix);

        return Condition(FunctionCall.StartsWith, value, prefix);
    }

    /// <summary>Tests that a text ends with another, taken literally.</summary>
    public static Criterion<TEntity> EndsWith<TEntity>(
        Operand<TEntity, string> value,
        string suffix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(suffix);

        return EndsWith(value, Functions.Value<TEntity, string>(suffix));
    }

    /// <summary>Tests that a text ends with another, taken literally.</summary>
    public static Criterion<TEntity> EndsWith<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> suffix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(suffix);

        return Condition(FunctionCall.EndsWith, value, suffix);
    }

    /// <summary>Tests that a text holds another, taken literally.</summary>
    public static Criterion<TEntity> Contains<TEntity>(Operand<TEntity, string> value, string part)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(part);

        return Contains(value, Functions.Value<TEntity, string>(part));
    }

    /// <summary>Tests that a text holds another, taken literally.</summary>
    public static Criterion<TEntity> Contains<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> part
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(part);

        return Condition(FunctionCall.Contains, value, part);
    }

    /// <summary>Matches a text against a SQL pattern, where <c>%</c> and <c>_</c> are wildcards.</summary>
    public static Criterion<TEntity> Like<TEntity>(Operand<TEntity, string> value, string pattern)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(pattern);

        return Like(value, Functions.Value<TEntity, string>(pattern));
    }

    /// <summary>Matches a text against a SQL pattern, where <c>%</c> and <c>_</c> are wildcards.</summary>
    public static Criterion<TEntity> Like<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> pattern
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(pattern);

        return new LikeCriterion<TEntity>(value, pattern);
    }

    /// <summary>Uses a function that returns a <c>bool</c> as a condition.</summary>
    public static Criterion<TEntity> IsTrue<TEntity>(Computed<TEntity, bool> call)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(call);

        return new FunctionCriterion<TEntity>(call);
    }

    private static Criterion<TEntity> Condition<TEntity>(
        string function,
        Operand<TEntity, string> value,
        Operand<TEntity, string> argument
    )
        where TEntity : class =>
        new FunctionCriterion<TEntity>(
            Functions.Unconverted<TEntity, bool>(new(function, isBuiltIn: true, value, argument))
        );
}

internal sealed class JunctionCriterion<TEntity> : Criterion<TEntity>
    where TEntity : class
{
    private readonly Criterion<TEntity>[] _terms;
    private readonly bool _or;

    internal JunctionCriterion(ReadOnlySpan<Criterion<TEntity>> terms, bool or)
    {
        if (terms.Length < 2)
        {
            throw new ArgumentException(
                "A logical group requires at least two terms.",
                nameof(terms)
            );
        }

        _terms = terms.ToArray();
        _or = or;

        foreach (var term in _terms)
        {
            ArgumentNullException.ThrowIfNull(term);
        }
    }

    internal override void Validate(EntityShape shape)
    {
        foreach (var term in _terms)
        {
            term.Validate(shape);
        }
    }

    internal override SqlExpression Syntax(ref int parameter)
    {
        var terms = new SqlExpression[_terms.Length];

        for (var i = 0; i < terms.Length; i++)
        {
            terms[i] = _terms[i].Syntax(ref parameter);
        }

        return _or ? Disjunction.Of(terms) : Conjunction.Of(terms);
    }

    internal override void Bind(ParameterSink sink)
    {
        foreach (var term in _terms)
        {
            term.Bind(sink);
        }
    }
}

internal sealed class NegatedCriterion<TEntity>(Criterion<TEntity> term) : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape shape) => term.Validate(shape);

    internal override SqlExpression Syntax(ref int parameter) =>
        Negation.Of(term.Syntax(ref parameter));

    internal override void Bind(ParameterSink sink) => term.Bind(sink);
}
