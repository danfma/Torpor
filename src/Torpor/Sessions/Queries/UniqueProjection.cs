using System.Data.Common;
using Torpor.Conversion;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery{TResult}.UniqueResult"/> for a transformed query
/// (ADR-0006, Decisions 6 and 7): no row gives <see langword="null"/>, and a second row throws
/// <see cref="NonUniqueResultException"/>, because every row is a new instance. It reads at most
/// two rows.
/// </summary>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
internal struct UniqueProjection<TResult> : IMaterializer<TResult?>
    where TResult : class
{
    private readonly RowReader<TResult> _rows;

    private TResult? _result;
    private bool _found;

    public UniqueProjection(RowReader<TResult> rows) => _rows = rows;

    public readonly TResult? Result => _result;

    public readonly void Begin(DbDataReader reader) => _rows.Begin(reader);

    public bool Take(DbDataReader reader)
    {
        if (_found)
        {
            throw new NonUniqueResultException(
                $"UniqueResult() expected at most one {TypeNames.Of<TResult>()}, but the query returned more than one row."
            );
        }

        _found = true;
        _result = _rows.Read(reader);

        return true;
    }
}
