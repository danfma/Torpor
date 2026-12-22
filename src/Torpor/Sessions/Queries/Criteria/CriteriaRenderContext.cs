using System;
using System.Runtime.CompilerServices;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The complete key of a criteria statement's cached SQL text.</summary>
internal readonly struct CriteriaRenderContext(
    ISqlDialect dialect,
    PlaceholderStyle placeholders,
    CriteriaSource? restriction = null
) : IEquatable<CriteriaRenderContext>
{
    internal ISqlDialect Dialect { get; } = dialect;

    internal PlaceholderStyle Placeholders { get; } = placeholders;

    /// <summary>Gets the source whose own predicates the statement adds, if it has any.</summary>
    internal CriteriaSource? Restriction { get; } = restriction;

    /// <summary>
    /// The predicate of the statement: the criteria's own, then the discriminator, then the tenant
    /// (ADR-0034, Section 5), which is the order their parameters are numbered and bound in.
    /// </summary>
    internal SqlExpression? Filter(SqlExpression? predicate, ref int parameter) =>
        AndTenant(AndDiscriminator(predicate, ref parameter), ref parameter);

    public bool Equals(CriteriaRenderContext other) =>
        ReferenceEquals(Dialect, other.Dialect)
        && Placeholders == other.Placeholders
        && Equals(Restriction, other.Restriction);

    public override bool Equals(object? obj) => obj is CriteriaRenderContext other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(RuntimeHelpers.GetHashCode(Dialect), Placeholders, Restriction);

    private SqlExpression? AndDiscriminator(SqlExpression? predicate, ref int parameter)
    {
        if (Restriction is not { Discriminator: { } filter, Shape: var shape })
        {
            return predicate;
        }

        var rows = filter.Predicate(
            ColumnReference.Named(shape.ColumnAt(shape.DiscriminatorOrdinal)),
            parameter
        );

        parameter += filter.ParameterCount;

        return And(predicate, rows);
    }

    private SqlExpression? AndTenant(SqlExpression? predicate, ref int parameter)
    {
        if (Restriction is not { Shape: { IsTenantScoped: true } shape })
        {
            return predicate;
        }

        var tenant = Equality.Of(
            ColumnReference.Named(shape.ColumnAt(shape.TenantOrdinal)),
            ParameterReference.At(parameter++)
        );

        return And(predicate, tenant);
    }

    private static SqlExpression And(SqlExpression? predicate, SqlExpression next) =>
        predicate is null ? next : Conjunction.Of([predicate, next]);
}
