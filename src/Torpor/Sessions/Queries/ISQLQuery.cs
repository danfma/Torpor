using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A native SQL query or command built by <see cref="ISession.CreateSQLQuery"/>, NHibernate's
/// <c>ISQLQuery</c>. Its holes are already bound as parameters; nothing has run yet.
/// </summary>
/// <remarks>
/// <para>
/// <b>Single use.</b> A query executes once: a second result call throws
/// <see cref="InvalidOperationException"/>, whether the first one succeeded or not. Every result
/// method first checks that the session that built it is still usable, before any flush,
/// connection open or execution.
/// </para>
/// <para>
/// <b>Flushing.</b> The session's <see cref="ISession.FlushMode"/> decides whether the pending
/// changes are written first. Under <see cref="FlushMode.Auto"/>, inside the user's transaction
/// the flush and the statement join it. Without one, a call with changes to write runs the flush and
/// the statement in one implicit transaction: it commits and accepts the writes when the call
/// succeeds, and when it fails it rolls back and every change stays pending. A call with nothing to
/// write runs the statement alone in autocommit.
/// </para>
/// <para>
/// <b>Failures inside the user's transaction.</b> A failure of the driver while it executes the
/// statement, reads a row or closes the reader (a cancellation included) makes that transaction
/// rollback-only: PostgreSQL has aborted it already, so its commit throws instead of reporting a
/// commit. A failure before the statement is sent, or while a row becomes a value (a converter, an
/// SQL NULL in a non-nullable type, a second row for <see cref="UniqueResult{T}"/>), leaves it
/// committable.
/// </para>
/// <para>
/// <b>Single-column results.</b> <see cref="UniqueResult{T}"/> and <see cref="List{T}"/> read a
/// result of exactly one column, as a provider type (<see cref="int"/>, <see cref="string"/>, ...),
/// a value object a mapping converts, or a <see cref="Nullable{T}"/> of either. A mapped entity type
/// is rejected before any I/O. The usage errors (a second execution, an unusable session, a type
/// that cannot be read) throw from the call itself, also from the asynchronous methods.
/// </para>
/// <para>
/// The identity map is not updated by a native command: an entity it changed stays as loaded, as in
/// NHibernate.
/// </para>
/// </remarks>
public interface ISQLQuery
{
    /// <summary>
    /// Reads the entities of <see cref="AddEntity{TEntity}()"/> read-only, or writable, whatever the
    /// session's <see cref="ISession.DefaultReadOnly"/> says (ADR-0032, Decision 1), and returns this
    /// query; NHibernate's <c>SetReadOnly</c>. It is called before <c>AddEntity</c>, which reads it;
    /// the last call wins, and a query that never calls it reads in the session's default mode as it
    /// is when the query runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A read-only entity is tracked (the identity map returns it, its lazy collections load) but
    /// keeps no snapshot, so the session <b>never writes a change made to it</b>: the change is
    /// ignored without notice. A row whose entity the session already tracks gives the tracked
    /// instance: a read-only query leaves its mode as it is, a writable one makes a read-only
    /// instance writable, with its current state as the state to compare with (a promotion,
    /// ADR-0032, Decision 5).
    /// </para>
    /// <para>
    /// Only entities have a mode: <see cref="SetResultTransformer{TResult}"/>, <see cref="List{T}"/>,
    /// <see cref="UniqueResult{T}"/> and <see cref="ExecuteUpdate"/> track nothing and ignore it.
    /// Unlike NHibernate, whose <c>SetReadOnly</c> comes after <c>AddEntity</c>, the flag comes
    /// before it, because <c>AddEntity</c> hands this query over to the one it returns.
    /// </para>
    /// </remarks>
    /// <param name="readOnly"><see langword="true"/> for read-only entities, <see langword="false"/> for writable ones.</param>
    /// <returns>This query.</returns>
    /// <exception cref="InvalidOperationException">
    /// The query was already executed or consumed, or the session is discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0032 Decision 1 keeps NHibernate's parameter name; Torpor targets C# consumers."
    )]
    ISQLQuery SetReadOnly(bool readOnly);

    /// <summary>
    /// Reads the query's rows as tracked entities of <typeparamref name="TEntity"/>, NHibernate's
    /// <c>AddEntity</c>: returns a query that takes this one's command over, so this query is
    /// consumed and any later call on it throws.
    /// </summary>
    /// <remarks>
    /// Each row's columns are matched to the entity's mapped columns by name, ignoring case; extra
    /// columns are ignored, and a missing or ambiguous one throws before the first row. A row whose
    /// entity is already tracked returns the tracked instance unchanged (<see cref="AddEntity{TEntity}(EntityRefresh)"/> says otherwise); any other row is hydrated
    /// and tracked as loaded, so changes to it are flushed, unless the query reads read-only, by
    /// <see cref="SetReadOnly"/> or the session's <see cref="ISession.DefaultReadOnly"/>. Outside an
    /// explicit transaction the new entities are tracked only once the whole call succeeded: a call
    /// that fails leaves none of them in the session.
    /// </remarks>
    /// <typeparam name="TEntity">The entity type, mapped in the session's factory.</typeparam>
    /// <returns>The typed query, not executed yet.</returns>
    /// <exception cref="InvalidOperationException">
    /// The query was already executed or consumed; the session is discarded; or
    /// <typeparamref name="TEntity"/> is not mapped, which also disposes the command. A connection
    /// that opened and is no longer open is reported when the returned query executes, not here.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ISQLQuery<TEntity> AddEntity<TEntity>()
        where TEntity : class;

    /// <summary>
    /// <see cref="AddEntity{TEntity}()"/>, with a say in what a row of an entity the session already
    /// tracks does to the tracked instance (ADR-0023, Amendment 2): <see cref="EntityRefresh.None"/>
    /// is the overload without it, <see cref="EntityRefresh.Version"/> takes the row's version and
    /// <see cref="EntityRefresh.Full"/> is NHibernate's <c>Refresh</c>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type, mapped in the session's factory.</typeparam>
    /// <param name="refresh">What a tracked row does to its entity.</param>
    /// <returns>The typed query, not executed yet.</returns>
    /// <exception cref="InvalidOperationException">
    /// As <see cref="AddEntity{TEntity}()"/>; or <paramref name="refresh"/> is
    /// <see cref="EntityRefresh.Version"/> and the entity has no version column, which also
    /// disposes the command.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="refresh"/> is not a defined value.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ISQLQuery<TEntity> AddEntity<TEntity>(EntityRefresh refresh)
        where TEntity : class;

    /// <summary>
    /// Reads each row as a new <typeparamref name="TResult"/> through
    /// <paramref name="transformer"/>, NHibernate's <c>SetResultTransformer</c>: returns a query
    /// that takes this one's command over, so this query is consumed and any later call on it
    /// throws.
    /// </summary>
    /// <remarks>
    /// The usual transformer is <see cref="Transformers.AliasToBean{TResult}"/>. The results are
    /// plain objects: the session does not track them. Unlike NHibernate's untyped
    /// <c>SetResultTransformer</c>, the returned query is typed, so <c>List()</c> needs no type
    /// argument.
    /// </remarks>
    /// <typeparam name="TResult">The type each row is read as.</typeparam>
    /// <param name="transformer">How a row becomes a <typeparamref name="TResult"/>.</param>
    /// <returns>The typed query, not executed yet.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="transformer"/> is null; the query stays usable.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The query was already executed or consumed, or the session is discarded.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ISQLQuery<TResult> SetResultTransformer<TResult>(ResultTransformer<TResult> transformer)
        where TResult : class;

    /// <summary>
    /// Runs the query and returns its single value, or <see langword="null"/> when it returns no
    /// row or an SQL NULL. It reads at most two rows.
    /// </summary>
    /// <remarks>
    /// Unlike NHibernate, a non-nullable value type (<c>UniqueResult&lt;int&gt;</c>, or a value
    /// object struct) cannot represent "no value", so no row or an SQL NULL throws instead of
    /// returning its default. Read it as <c>int?</c> to get <see langword="null"/>. A reference
    /// type returns <see langword="null"/>, which <c>T?</c> states.
    /// </remarks>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <returns>The value, or <see langword="null"/>.</returns>
    /// <exception cref="NonUniqueResultException">The query returned two rows or more.</exception>
    /// <exception cref="InvalidOperationException">
    /// The query already executed; the session is discarded, or its connection opened and is no
    /// longer open; <typeparamref name="T"/> is a mapped entity, a component or claimed by two
    /// registrations; the result does not have exactly one column; or a non-nullable value type
    /// found no row or an SQL NULL.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/> outside the core's set that no value
    /// object registers, such as <c>uint?</c>.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    T? UniqueResult<T>();

    /// <summary>Runs the query and returns its single value, asynchronously; see <see cref="UniqueResult{T}"/>.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The value, or <see langword="null"/>.</returns>
    /// <exception cref="NonUniqueResultException">The query returned two rows or more.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="UniqueResult{T}"/>.</exception>
    /// <exception cref="NotSupportedException">See <see cref="UniqueResult{T}"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<T?> UniqueResultAsync<T>(CancellationToken cancellationToken = default);

    /// <summary>Runs the query and returns the value of each row, in order.</summary>
    /// <remarks>
    /// The elements are <c>T?</c> because the runtime cannot check the nullability of a reference
    /// type: <c>List&lt;string&gt;()</c> may hold <see langword="null"/>. For a non-nullable value
    /// type <c>T?</c> is <typeparamref name="T"/> itself, and an SQL NULL throws, naming the row.
    /// </remarks>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <returns>A new list, empty when the query returned no row.</returns>
    /// <exception cref="InvalidOperationException">
    /// See <see cref="UniqueResult{T}"/>; a non-nullable value type found an SQL NULL.
    /// </exception>
    /// <exception cref="NotSupportedException">See <see cref="UniqueResult{T}"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    IList<T?> List<T>();

    /// <summary>Runs the query and returns the value of each row, asynchronously; see <see cref="List{T}"/>.</summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A new list, empty when the query returned no row.</returns>
    /// <exception cref="InvalidOperationException">See <see cref="List{T}"/>.</exception>
    /// <exception cref="NotSupportedException">See <see cref="UniqueResult{T}"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<IList<T?>> ListAsync<T>(CancellationToken cancellationToken = default);

    /// <summary>Runs the statement as a command and returns the number of rows it affected.</summary>
    /// <returns>The rows affected, as the driver reports them.</returns>
    /// <exception cref="InvalidOperationException">
    /// The query already executed, or the session is discarded, or its connection opened and is no
    /// longer open.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    int ExecuteUpdate();

    /// <summary>Runs the statement as a command, asynchronously; see <see cref="ExecuteUpdate"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The rows affected, as the driver reports them.</returns>
    /// <exception cref="InvalidOperationException">See <see cref="ExecuteUpdate"/>.</exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    ValueTask<int> ExecuteUpdateAsync(CancellationToken cancellationToken = default);
}
