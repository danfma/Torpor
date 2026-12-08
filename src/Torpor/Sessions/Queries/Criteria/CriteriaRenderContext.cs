using System;
using System.Runtime.CompilerServices;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The complete key of a criteria statement's cached SQL text.</summary>
internal readonly struct CriteriaRenderContext(
    ISqlDialect dialect,
    PlaceholderStyle placeholders,
    EntityShape? tenantShape = null
) : IEquatable<CriteriaRenderContext>
{
    internal ISqlDialect Dialect { get; } = dialect;

    internal PlaceholderStyle Placeholders { get; } = placeholders;

    internal EntityShape? TenantShape { get; } = tenantShape;

    internal SqlExpression? Filter(SqlExpression? predicate, ref int parameter)
    {
        if (TenantShape is not { } shape)
        {
            return predicate;
        }

        var tenant = Equality.Of(
            ColumnReference.Named(shape.ColumnAt(shape.TenantOrdinal)),
            ParameterReference.At(parameter++)
        );

        return predicate is null ? tenant : Conjunction.Of([predicate, tenant]);
    }

    public bool Equals(CriteriaRenderContext other) =>
        ReferenceEquals(Dialect, other.Dialect)
        && Placeholders == other.Placeholders
        && ReferenceEquals(TenantShape, other.TenantShape);

    public override bool Equals(object? obj) => obj is CriteriaRenderContext other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(RuntimeHelpers.GetHashCode(Dialect), Placeholders, TenantShape);
}
