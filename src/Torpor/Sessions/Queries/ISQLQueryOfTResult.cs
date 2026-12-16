using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A native SQL query whose rows are read as <typeparamref name="TResult"/>, returned by
/// <see cref="ISQLQuery.AddEntity{TEntity}()"/> or
/// <see cref="ISQLQuery.SetResultTransformer{TResult}"/>. It runs once, like <see cref="ISQLQuery"/>, under the
/// same flushing and failure rules.
/// </summary>
/// <remarks>
/// <para>
/// <b>Entities.</b> On an <see cref="ISession"/>, a row of an entity already tracked returns the
/// tracked instance and changes nothing; a new row is hydrated and tracked as loaded. Inside an
/// explicit transaction the new entities join the session as they are read. Outside one they are
/// tracked only when the whole call succeeded (every row read and, when writes were flushed with
/// it, the implicit transaction committed): a call that fails tracks none of them. While the call
/// reads, adding another instance with the key of a row it read throws. On an
/// <see cref="IStatelessSession"/>, every row hydrates a fresh untracked instance with no identity
/// map (ADR-0033, Decision 5).
/// </para>
/// <para>
/// <b>Transformed results.</b> Each row gives a new instance the session does not track. The
/// result's columns are matched to the type's members before the first row: a column no member
/// accepts, two columns of one member, and a needed member without a column throw
/// <see cref="InvalidOperationException"/>, and so does an SQL NULL read into a non-nullable
/// member. A member the factory cannot read (a component, or a type two converters claim) throws
/// from the call, before any flush or I/O.
/// </para>
/// <para>
/// The usage errors (a second execution, an unusable session) throw from the call itself, also
/// from the asynchronous methods; a token cancelled at the call returns a cancelled task and
/// leaves the query usable.
/// </para>
/// </remarks>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
public interface ISQLQuery<TResult>
    where TResult : class
{
    /// <summary>Runs the query and returns its rows, in order.</summary>
    /// <remarks>
    /// On an <see cref="ISession"/>, two rows of one entity give the same tracked instance twice, as
    /// in NHibernate. On an <see cref="IStatelessSession"/> there is no identity map, so each row
    /// hydrates a fresh instance and two rows of one entity give two distinct instances with the same
    /// identifier.
    /// </remarks>
    /// <returns>A new list, empty when the query returned no row.</returns>
    /// <exception cref="InvalidOperationException">
    /// The query already executed; the session is discarded, or its connection opened and is no
    /// longer open; or a mapped column is missing from the result, or matches several of its
    /// columns.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    IList<TResult> List();

    /// <summary>Runs the query and returns its rows, asynchronously; see <see cref="List"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A new list, empty when the query returned no row.</returns>
    /// <exception cref="InvalidOperationException">See <see cref="List"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<IList<TResult>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs the query and returns its single result, or <see langword="null"/> when it returns no
    /// row.
    /// </summary>
    /// <remarks>
    /// Several rows that all belong to one entity (the same tracked instance on an
    /// <see cref="ISession"/>, or the same mapped identifier on an <see cref="IStatelessSession"/>)
    /// return the first instance, as NHibernate's <c>UniqueResult</c> does; it reads until a
    /// different entity or the end.
    /// </remarks>
    /// <returns>The result, or <see langword="null"/>.</returns>
    /// <exception cref="NonUniqueResultException">
    /// Two rows gave different results; for a transformed query, any second row.
    /// </exception>
    /// <exception cref="InvalidOperationException">See <see cref="List"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    TResult? UniqueResult();

    /// <summary>
    /// Runs the query and returns its single result, asynchronously; see <see cref="UniqueResult"/>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The result, or <see langword="null"/>.</returns>
    /// <exception cref="NonUniqueResultException">Two rows gave different results.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="List"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<TResult?> UniqueResultAsync(CancellationToken cancellationToken = default);
}
