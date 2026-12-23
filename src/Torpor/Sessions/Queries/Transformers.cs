using System;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The result transformers of native queries and of criteria that read columns, NHibernate's
/// <c>Transformers</c>.
/// </summary>
public static class Transformers
{
    /// <summary>
    /// Reads each row into a new <typeparamref name="TResult"/>, matching columns to its public
    /// constructor parameters and settable properties by name: NHibernate's <c>AliasToBean</c>,
    /// without reflection. The Torpor generator replaces each call that names a concrete class with
    /// a reader written at build time (ADR-0006, Decision 7); this body only runs for a call it
    /// could not replace.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A column fills the member whose name or snake_case name equals its own, ignoring case
    /// (<c>placed_at</c> or <c>PlacedAt</c> for <c>PlacedAt</c>). A column no member accepts
    /// throws, as in NHibernate. A constructor parameter without a default, a <c>required</c>
    /// property and an <c>init</c> property each need a column; a parameter with a default takes
    /// it, and a <c>set</c> property stays as constructed. Unlike NHibernate, an SQL NULL in a
    /// non-nullable member throws, naming the member and the column, and only public members are
    /// used.
    /// </para>
    /// <para>
    /// An enum member is read with the storage some entity mapping gave that enum (integer, text or
    /// native enum, ADR-0021), so an enum that no mapping of the session factory stores cannot be
    /// projected: the driver refuses it when the row is read. Map it in an entity, or read the
    /// column as its provider type.
    /// </para>
    /// <para>
    /// The transformer is stateless: keep it in a <c>static readonly</c> field and share it.
    /// </para>
    /// </remarks>
    /// <typeparam name="TResult">A concrete, non-abstract class with one public constructor.</typeparam>
    /// <returns>The transformer, for <see cref="ISQLQuery.SetResultTransformer{TResult}"/>.</returns>
    /// <exception cref="NotSupportedException">
    /// The call was not replaced at build time: <typeparamref name="TResult"/> is a type parameter
    /// at the call site, or the Torpor generator did not run in the calling project.
    /// </exception>
    public static ResultTransformer<TResult> AliasToBean<TResult>()
        where TResult : class =>
        throw new NotSupportedException(
            $"Transformers.AliasToBean<{TypeNames.Of<TResult>()}>() was not replaced at build time, and Torpor fills no type by reflection. "
                + "Either the call does not name a concrete class (it sits in generic code, or is used as a method group): "
                + "call AliasToBean<T>() where T is a concrete class and pass the ResultTransformer<T> down, "
                + "or implement IProjection<T> by hand and pass ResultTransformer<T>.Generated<TProjection>(). "
                + "Or the Torpor generator did not run in the project that makes the call: check that Torpor.Generators is in "
                + "that project's analyzer list (it comes with the Torpor package) and that its InterceptorsNamespaces "
                + "includes Torpor.Generated."
        );
}
