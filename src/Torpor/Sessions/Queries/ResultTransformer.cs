using System.ComponentModel;
using Torpor.Conversion;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Sessions.Queries;

/// <summary>
/// How the rows of a native query become <typeparamref name="TResult"/>, NHibernate's
/// <c>IResultTransformer</c> (ADR-0006, Decision 7): what
/// <see cref="Transformers.AliasToBean{TResult}"/> returns and
/// <see cref="ISQLQuery.SetResultTransformer{TResult}"/> takes. Only Torpor derives from it.
/// </summary>
/// <remarks>
/// A transformer is stateless and thread-safe: it holds no factory, column map or reader. Keep one
/// in a <c>static readonly</c> field, pass it down, and use it from several factories and threads
/// at once.
/// </remarks>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
public abstract class ResultTransformer<TResult>
    where TResult : class
{
    private protected ResultTransformer() { }

    /// <summary>
    /// Gets the transformer that reads rows through <typeparamref name="TProjection"/>: what the
    /// generated interceptor of <see cref="Transformers.AliasToBean{TResult}"/> returns, and the way
    /// to use an <see cref="IProjection{TResult}"/> written by hand.
    /// </summary>
    /// <remarks>
    /// <b>Binary contract with generated code.</b> Generated code compiled into user assemblies
    /// calls it. Before 1.0 any release may break it, recorded as <c>feat!:</c> or
    /// <c>refactor!:</c>; from 1.0 it changes only additively.
    /// </remarks>
    /// <typeparam name="TProjection">The projection that reads each row.</typeparam>
    /// <returns>The one instance of this result type and projection.</returns>
    // ADR-0006, Decision 7 fixes this shape: TResult comes from the type, so a caller names only
    // the projection.
#pragma warning disable CA1000
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ResultTransformer<TResult> Generated<TProjection>()
        where TProjection : IProjection<TResult> =>
        ProjectionTransformer<TResult, TProjection>.Instance;
#pragma warning restore CA1000

    /// <summary>Creates the row reader of one execution in a session of <paramref name="catalog"/>'s factory.</summary>
    /// <param name="catalog">The compiled catalog of the session's factory.</param>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    /// <returns>A new reader, for that execution only.</returns>
    internal abstract RowReader<TResult> CreateReader(CompiledCatalog catalog, string commandText);

    /// <summary>
    /// Creates the rows of a criteria's list of columns, checking their names and types against the
    /// result, before any I/O (ADR-0041, Decision 2).
    /// </summary>
    /// <param name="conversions">The value conversions of the session's factory.</param>
    /// <param name="columns">The selected columns, in select order.</param>
    /// <param name="aliases">The member each column fills, in the same order.</param>
    /// <returns>The reader of each row.</returns>
    /// <exception cref="System.InvalidOperationException">The columns do not fit the result.</exception>
    internal abstract IRowSource<TResult> CreateProjected(
        ValueConversions conversions,
        ProjectedColumn[] columns,
        string[] aliases
    );
}
