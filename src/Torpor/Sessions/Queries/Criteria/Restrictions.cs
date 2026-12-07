using System;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Explicit typed logical composition, using NHibernate vocabulary.</summary>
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
