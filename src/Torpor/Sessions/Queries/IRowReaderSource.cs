namespace Torpor.Sessions.Queries;

/// <summary>
/// Where <see cref="ISQLQuery.SetResultTransformer{TResult}"/> finds the row reader of its
/// execution: the transformer creates it against the session's factory, whose compiled catalog only
/// the session holds (ADR-0006, Decisions 7 and 12). A port of its own, like
/// <see cref="IEntityRowsSource"/>, received only by the untyped query.
/// </summary>
internal interface IRowReaderSource
{
    /// <summary>Creates the row reader of one command's execution through a transformer.</summary>
    /// <typeparam name="TResult">The type each row is read as.</typeparam>
    /// <param name="transformer">The transformer.</param>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    /// <returns>A new reader, for that execution only.</returns>
    RowReader<TResult> RowReaderOf<TResult>(
        ResultTransformer<TResult> transformer,
        string commandText
    )
        where TResult : class;
}
