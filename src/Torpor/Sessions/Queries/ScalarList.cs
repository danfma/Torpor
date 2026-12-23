using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery.List{T}"/> (ADR-0006, Decision 6): column 0 of every
/// row, in order. An SQL NULL is <see langword="null"/> for a reference type or a
/// <see cref="Nullable{T}"/>, and an error naming <typeparamref name="T"/> and the row for a
/// non-nullable value type.
/// </summary>
/// <typeparam name="T">The type of the values.</typeparam>
internal struct ScalarList<T> : IMaterializer<IList<T?>>
{
    private readonly ValueConversions _conversions;
    private readonly List<T?> _values;

    public ScalarList(ValueConversions conversions)
    {
        _conversions = conversions;
        _values = [];
    }

    public readonly IList<T?> Result => _values;

    public readonly void Begin(DbDataReader reader) =>
        ScalarColumn.ThrowIfNotSingle<T>(reader, nameof(ISQLQuery.List));

    public readonly bool Take(DbDataReader reader)
    {
        if (_conversions.TryReadScalar(reader, 0, out T? value) || !ScalarColumn.RejectsNull<T>())
        {
            _values.Add(value);

            return true;
        }

        var type = TypeNames.Of<T>();

        throw new InvalidOperationException(
            $"List<{type}>() read an SQL NULL in row {_values.Count + 1}, which the non-nullable {type} cannot hold. "
                + $"Read it as {type}?, or leave the NULLs out in SQL."
        );
    }
}
