using System;
using System.ComponentModel;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The criterion of a whole composite identifier (ADR-0026, Decision 6). Generated code names it
/// through <c>IdEq</c> of the entity's <c>&lt;Stem&gt;Columns</c>; it is not an application API.
/// </summary>
public static class IdentifierCriteria
{
    /// <summary>
    /// Compares every key column of the entity with the identifier, binding it as the persistence's
    /// own <c>BindId</c> does; not an application extension point, public only because generated code
    /// lives in the mapping assembly.
    /// </summary>
    /// <typeparam name="TEntity">The mapped entity.</typeparam>
    /// <typeparam name="TId">The identifier type.</typeparam>
    /// <typeparam name="TSnapshot">The entity's snapshot type.</typeparam>
    /// <typeparam name="TPersistence">The entity's generated persistence.</typeparam>
    /// <param name="id">The whole key.</param>
    /// <returns>The conjunction of the key columns' equalities, in key order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Criterion<TEntity> Eq<TEntity, TId, TSnapshot, TPersistence>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot> =>
        new IdentifierCriterion<TEntity, TId, TSnapshot, TPersistence>(id);
}

internal sealed class IdentifierCriterion<TEntity, TId, TSnapshot, TPersistence>(TId id)
    : Criterion<TEntity>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    internal override void Validate(EntityShape shape) => ValidateShape(TPersistence.Shape, shape);

    internal override SqlExpression Syntax(ref int parameter)
    {
        var shape = TPersistence.Shape;
        var keys = shape.KeyOrdinals;
        var terms = new SqlExpression[keys.Length];

        for (var i = 0; i < terms.Length; i++)
        {
            terms[i] = Equality.Of(
                ColumnReference.Named(shape.ColumnAt(keys[i])),
                ParameterReference.At(parameter++)
            );
        }

        return terms.Length == 1 ? terms[0] : Conjunction.Of(terms);
    }

    internal override void Bind(ParameterSink sink) => TPersistence.BindId(id, sink);
}
