namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// A criteria with a list of columns, which has no rows of its own: say what each row is read as.
/// </summary>
public interface IProjectionListCriteria
{
    /// <summary>
    /// Reads each row into a new <typeparamref name="TResult"/>, with the reader of
    /// <see cref="Transformers.AliasToBean{TResult}"/>: a column fills the member its alias names,
    /// converted as entity hydration converts it, and the member must have the column's type or its
    /// nullable form. Names and types are checked here, before any I/O.
    /// </summary>
    /// <typeparam name="TResult">The type each row is read as.</typeparam>
    /// <param name="transformer">The transformer.</param>
    /// <returns>A criteria of the results.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// An alias names no member, a member that needs a column has none, a member's type is not the
    /// column's, or the projection is written by hand and does not declare
    /// <see cref="IProjection{TResult}.UsesColumnReaders"/>.
    /// </exception>
    IProjectedCriteria<TResult> SetResultTransformer<TResult>(
        ResultTransformer<TResult> transformer
    )
        where TResult : class;
}
