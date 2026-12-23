using System;
using System.Data.Common;
using System.Linq;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The rules of a single-column result (ADR-0006, Decision 6): exactly one column, checked once the
/// statement executed and before the first row, so an empty result is checked too; and how an SQL
/// NULL fails for a type that cannot hold it.
/// </summary>
internal static class ScalarColumn
{
    /// <summary>Throws when the result does not have exactly one column.</summary>
    /// <typeparam name="T">The type the call reads.</typeparam>
    /// <param name="reader">The reader, not positioned on a row yet.</param>
    /// <param name="method">The result method, for the message: <c>UniqueResult</c> or <c>List</c>.</param>
    /// <exception cref="InvalidOperationException">The result has no column, or several.</exception>
    public static void ThrowIfNotSingle<T>(DbDataReader reader, string method)
    {
        var count = reader.FieldCount;

        if (count == 1)
        {
            return;
        }

        var returned =
            count == 0
                ? "no column"
                : $"{count} columns ({string.Join(", ", Enumerable.Range(0, count).Select(reader.GetName))})";

        throw new InvalidOperationException(
            $"{method}<{TypeNames.Of<T>()}>() reads a result of exactly one column, but the statement returned {returned}. "
                + "Select one column, or read an entity with AddEntity<T>()."
        );
    }

    /// <summary>Gets whether <typeparamref name="T"/> cannot hold an SQL NULL: a non-nullable value type.</summary>
    /// <typeparam name="T">The type the call reads.</typeparam>
    /// <returns>A constant per instantiation.</returns>
    public static bool RejectsNull<T>() => default(T) is not null;
}
