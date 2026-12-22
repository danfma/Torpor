using System;
using System.Runtime.CompilerServices;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The complete key of a criteria statement's cached SQL text.</summary>
internal readonly struct CriteriaRenderContext(
    ISqlDialect dialect,
    PlaceholderStyle placeholders,
    EntityShape? tenantShape = null,
    EntityShape? discriminatorShape = null,
    DiscriminatorFilter? discriminator = null
) : IEquatable<CriteriaRenderContext>
{
    internal ISqlDialect Dialect { get; } = dialect;

    internal PlaceholderStyle Placeholders { get; } = placeholders;

    internal EntityShape? TenantShape { get; } = tenantShape;

    internal EntityShape? DiscriminatorShape { get; } = discriminatorShape;

    internal DiscriminatorFilter? Discriminator { get; } = discriminator;

    /// <summary>
    /// The predicate of the statement: the criteria's own, then the discriminator, then the tenant
    /// (ADR-0034, Section 5), which is the order their parameters are numbered and bound in.
    /// </summary>
    internal SqlExpression? Filter(SqlExpression? predicate, ref int parameter) =>
        AndTenant(AndDiscriminator(predicate, ref parameter), ref parameter);

    public bool Equals(CriteriaRenderContext other) =>
        ReferenceEquals(Dialect, other.Dialect)
        && Placeholders == other.Placeholders
        && ReferenceEquals(TenantShape, other.TenantShape)
        && ReferenceEquals(DiscriminatorShape, other.DiscriminatorShape)
        && Equals(Discriminator, other.Discriminator);

    public override bool Equals(object? obj) => obj is CriteriaRenderContext other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(
            RuntimeHelpers.GetHashCode(Dialect),
            Placeholders,
            TenantShape,
            DiscriminatorShape,
            Discriminator
        );

    private SqlExpression? AndDiscriminator(SqlExpression? predicate, ref int parameter)
    {
        if (Discriminator is not { } filter || DiscriminatorShape is not { } shape)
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
        if (TenantShape is not { } shape)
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
