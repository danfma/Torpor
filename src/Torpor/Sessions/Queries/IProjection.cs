using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// How the rows of a native query, or of a criteria that reads columns, become
/// <typeparamref name="TResult"/> (ADR-0006, Decision 7):
/// the port the generator implements for each <c>Transformers.AliasToBean&lt;T&gt;()</c> call, as
/// <see cref="IEntityPersistence{TEntity, TId, TSnapshot}"/> is for an entity. A projection written
/// by hand is used through <see cref="ResultTransformer{TResult}.Generated{TProjection}"/>.
/// </summary>
/// <remarks>
/// <para>
/// Every member is static: an implementation holds no state, so one projection serves every
/// factory, session and thread. A <see langword="struct"/> implementation lets the runtime
/// specialize the row loop for it.
/// </para>
/// <para>
/// <b>Binary contract with generated code.</b> Generated code compiled into user assemblies
/// implements this interface. Before 1.0 any release may break it, recorded as <c>feat!:</c> or
/// <c>refactor!:</c>, and user assemblies are rebuilt; from 1.0 it changes only additively, and a
/// break needs a major release.
/// </para>
/// </remarks>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
public interface IProjection<TResult>
    where TResult : class
{
    /// <summary>
    /// Gets the members a result fills, in the order <see cref="Read"/> numbers them: the names
    /// each accepts and whether it needs a column. The same instance on every call.
    /// </summary>
    static abstract ProjectionShape Shape { get; }

    /// <summary>
    /// Gets whether <see cref="Read"/> takes each value from
    /// <see cref="ProjectionColumnReaders.TryGet{TMember}"/> when a column reader is there. A
    /// criteria refuses a projection that does not say so, because it would return values as the
    /// database stores them. This is the implementer's promise, which Torpor cannot check; the
    /// generated projections keep it.
    /// </summary>
    static virtual bool UsesColumnReaders => false;

    /// <summary>
    /// Checks, before any I/O, that every member read through <paramref name="conversions"/> can be
    /// read (<see cref="ValueConversions.EnsureReadable{T}"/>), so a member the factory cannot read
    /// fails on every execution, even one that returns no row, and never after a flush wrote.
    /// </summary>
    /// <param name="conversions">The value conversions of the session's factory.</param>
    /// <param name="readers">
    /// The column readers of a criteria, checked here with
    /// <see cref="ProjectionColumnReaders.EnsureMember{TMember}"/>;
    /// <see cref="ProjectionColumnReaders.None"/> for native SQL.
    /// </param>
    static abstract void Validate(ValueConversions conversions, ProjectionColumnReaders readers);

    /// <summary>Reads the current row.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <param name="columns">
    /// The reader ordinal of each member of <see cref="Shape"/>; a member that is not needed may
    /// have none (<see cref="ProjectionColumnMap.Has"/>).
    /// </param>
    /// <param name="readers">The column readers of a criteria; <see cref="ProjectionColumnReaders.None"/> for native SQL.</param>
    /// <param name="conversions">The value conversions of the session's factory.</param>
    /// <returns>A new instance.</returns>
    static abstract TResult Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    );
}
