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

    /// <summary>
    /// <see cref="Eq"/> for a table-per-hierarchy subclass (ADR-0034, Section 5), which has no
    /// persistence of its own: the root's binds the key, over the shape both share.
    /// </summary>
    /// <typeparam name="TSub">The mapped subclass.</typeparam>
    /// <typeparam name="TRoot">The root of its hierarchy.</typeparam>
    /// <typeparam name="TId">The identifier type.</typeparam>
    /// <typeparam name="TSnapshot">The root's snapshot type.</typeparam>
    /// <typeparam name="TPersistence">The root's generated persistence.</typeparam>
    /// <param name="id">The whole key.</param>
    /// <returns>The conjunction of the key columns' equalities, in key order.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Criterion<TSub> RootEq<TSub, TRoot, TId, TSnapshot, TPersistence>(TId id)
        where TSub : class, TRoot
        where TRoot : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
        where TPersistence : IEntityPersistence<TRoot, TId, TSnapshot> =>
        new RootIdentifierCriterion<TSub, TRoot, TId, TSnapshot, TPersistence>(id);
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
        var keys = TPersistence.Shape.KeyColumns;
        var syntax = KeyPredicate.Equal(keys, parameter);

        parameter += keys.Count;

        return syntax;
    }

    internal override void Bind(ParameterSink sink) => TPersistence.BindId(id, sink);
}

internal sealed class RootIdentifierCriterion<TSub, TRoot, TId, TSnapshot, TPersistence>(TId id)
    : Criterion<TSub>
    where TSub : class, TRoot
    where TRoot : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TRoot, TId, TSnapshot>
{
    private readonly IdentifierCriterion<TRoot, TId, TSnapshot, TPersistence> _root = new(id);

    internal override void Validate(EntityShape shape) => _root.Validate(shape);

    internal override SqlExpression Syntax(ref int parameter) => _root.Syntax(ref parameter);

    internal override void Bind(ParameterSink sink) => _root.Bind(sink);
}
