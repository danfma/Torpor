using System;
using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery.UniqueResult{T}"/> (ADR-0006, Decision 6 and D5): it reads
/// column 0 of the first row and asks for a second row, which throws
/// <see cref="NonUniqueResultException"/>, so it reads at most two rows. No row and an SQL NULL are
/// treated alike: <see langword="null"/> for a reference type or a <see cref="Nullable{T}"/>, an
/// error naming <typeparamref name="T"/> for a non-nullable value type.
/// </summary>
/// <typeparam name="T">The type of the value.</typeparam>
internal struct UniqueScalar<T> : IMaterializer<T?>
{
    private readonly ValueConversions _conversions;

    private T? _value;
    private bool _found;
    private bool _present;

    public UniqueScalar(ValueConversions conversions) => _conversions = conversions;

    /// <summary>Gets the value, once the reader closed.</summary>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a non-nullable value type and the query found no row or an SQL NULL.
    /// </exception>
    public readonly T? Result =>
        _present || !ScalarColumn.RejectsNull<T>() ? _value : throw Missing();

    public readonly void Begin(DbDataReader reader) =>
        ScalarColumn.ThrowIfNotSingle<T>(reader, nameof(ISQLQuery.UniqueResult));

    public bool Take(DbDataReader reader)
    {
        if (_found)
        {
            throw new NonUniqueResultException(
                $"UniqueResult<{TypeNames.Of<T>()}>() expected at most one row, but the query returned more."
            );
        }

        _found = true;
        _present = _conversions.TryReadScalar(reader, 0, out _value);

        return true;
    }

    private readonly InvalidOperationException Missing()
    {
        var type = TypeNames.Of<T>();
        var found = _found ? "read an SQL NULL" : "found no row";

        return new InvalidOperationException(
            $"UniqueResult<{type}>() {found}, which the non-nullable {type} cannot represent. "
                + $"Read it as {type}? to get null."
        );
    }
}
