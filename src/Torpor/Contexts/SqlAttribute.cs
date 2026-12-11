using System;
using Torpor.Sessions;

namespace Torpor.Contexts;

/// <summary>
/// Makes a partial method of a repository a native SQL query (ADR-0023, Decision 6): the generator
/// implements it as <c>CreateSQLQuery($"...")</c>, so <c>:name</c> is the method's parameter of
/// that name, bound and never spliced into the text, and a placeholder in braces is a mapped name
/// the session's dialect writes, quoted, at run time.
/// </summary>
/// <remarks>
/// <para>
/// <b>Placeholders.</b> <c>{Order}</c> is the table, schema-qualified when the mapping has one;
/// <c>{Order o}</c> is the same and registers <c>o</c> as the alias of <c>Order</c> for the whole
/// text, wherever it appears; <c>{o.Status}</c> is the column of that alias (<c>o."status"</c>);
/// <c>{Order.Status}</c> is the bare column (<c>"status"</c>); <c>{o.*}</c> and <c>{Order.*}</c> are
/// every mapped column, in the order an entity result reads them. A member of a component is written
/// <c>{o.Total.Amount}</c>. <c>{{</c> and <c>}}</c> are literal braces. An entity is named by its
/// simple name, or by its namespace-qualified name when two mapped entities share a simple name.
/// </para>
/// <para>
/// <b>What the generator reads.</b> Placeholders and <c>:name</c> only, and it skips, unchanged,
/// single-quoted strings, double-quoted identifiers, comments and dollar-quoted strings (PostgreSQL's lexical rules, including <c>E'...'</c>); one that is never closed is an error. A <c>:</c> starts a parameter when a letter or <c>_</c> follows and no <c>:</c> precedes, so <c>::</c> stays a cast, but <c>a[lo:hi]</c> reads <c>:hi</c> as a parameter: write a slice over names with a space, <c>a[lo : hi]</c>. It never
/// parses SQL, validates the statement or its result, adds no tenant predicate, lock, ordering or
/// paging, and does not rewrite: a statement the database rejects fails when it first runs.
/// </para>
/// <para>
/// <b>Results.</b> The return type decides: <c>ValueTask&lt;IList&lt;T&gt;&gt;</c>,
/// <c>ValueTask&lt;T?&gt;</c> or <c>ValueTask&lt;T&gt;</c> for a mapped entity (tracked, as
/// <c>AddEntity</c>) or a class (a new object per row, columns matched to members by name or
/// snake_case); <c>ValueTask&lt;S&gt;</c>, <c>ValueTask&lt;S?&gt;</c> or
/// <c>ValueTask&lt;IList&lt;S?&gt;&gt;</c> for a scalar; <c>ValueTask</c> for a statement whose
/// count is discarded. A write that returns no row gives <see langword="null"/> where the type
/// allows it, so <c>INSERT ... ON CONFLICT DO NOTHING RETURNING id</c> returns <c>Guid?</c>; where
/// the type promises one row, no row (or a NULL scalar) throws <see cref="InvalidOperationException"/>
/// naming the method.
/// </para>
/// <para>
/// <b>A tracked entity in the result.</b> A row of an entity the session already tracks returns the
/// tracked instance unchanged, in-memory state and all: an <c>UPDATE ... RETURNING</c> of a tracked
/// entity hands back its in-memory state, not the row it just wrote, and a later flush does not
/// know the row changed (unless the statement bumped the version). <see cref="RefreshEntity"/> says
/// otherwise. The statement is native SQL: the session's flush mode flushes before it as for any
/// <c>CreateSQLQuery</c>, and a tenant-column session adds no predicate to it.
/// </para>
/// </remarks>
/// <param name="sql">The SQL, with placeholders and <c>:name</c> parameters.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class SqlAttribute(string sql) : Attribute
{
    /// <summary>Gets the SQL.</summary>
    public string Sql { get; } = sql;

    /// <summary>
    /// Gets or sets what a row of an entity the session already tracks does to the tracked instance
    /// (<see cref="EntityRefresh.None"/>, the default, returns it unchanged). It applies to a query
    /// that returns entities only.
    /// </summary>
    public EntityRefresh RefreshEntity { get; set; }

    /// <summary>
    /// Gets or sets whether the entities the query returns are read-only (ADR-0032, Decision 1):
    /// <see langword="true"/> reads them read-only whatever the session's
    /// <see cref="Sessions.ISession.DefaultReadOnly"/> says, as <c>SetReadOnly(true)</c> before
    /// <c>AddEntity</c> does; <see langword="false"/>, the default, reads them in the session's
    /// default mode, not necessarily writable. It applies to a query that returns entities only.
    /// </summary>
    /// <remarks>
    /// A read-only entity is tracked but keeps no snapshot, so the session never writes a change
    /// made to it: the change is ignored without notice. A read-only query's row of an entity the
    /// session already tracks gives the tracked instance and leaves its mode as it is.
    /// </remarks>
    public bool ReadOnly { get; set; }
}
