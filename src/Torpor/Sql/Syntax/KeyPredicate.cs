using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The predicates over the columns of one key, one place for every statement and criterion that
/// compares a key (ADR-0026): each column equal to its own parameter, or every column in the arrays
/// of its position. A key of one column renders exactly as before composite keys.
/// </summary>
internal static class KeyPredicate
{
    /// <summary>Each column equal to the parameter at its position, from <paramref name="firstParameter"/> on, in key order.</summary>
    /// <param name="columns">The key columns, in key order.</param>
    /// <param name="firstParameter">The ordinal of the parameter of the first column.</param>
    /// <returns>One equality, or their conjunction.</returns>
    public static SqlExpression Equal(KeyColumns columns, int firstParameter)
    {
        if (columns.Count == 1)
        {
            return Term(columns, 0, firstParameter);
        }

        var terms = new SqlExpression[columns.Count];

        for (var i = 0; i < terms.Length; i++)
        {
            terms[i] = Term(columns, i, firstParameter);
        }

        return Conjunction.Of(terms);
    }

    /// <summary>One column in one array parameter, or several columns in their arrays taken together (ADR-0026, Decision 5).</summary>
    /// <param name="columns">The key columns, in key order.</param>
    /// <param name="firstParameter">The ordinal of the array of the first column.</param>
    /// <param name="valueTypes">Optional database type casts per key column for text-backed types such as native enums.</param>
    /// <returns>The membership predicate.</returns>
    public static SqlExpression In(
        KeyColumns columns,
        int firstParameter,
        DatabaseTypeName?[]? valueTypes = null
    )
    {
        if (columns.Count == 1)
        {
            if (valueTypes is not null)
            {
                throw new ArgumentException(
                    "Database type casts are only supported for composite keys (at least two columns).",
                    nameof(valueTypes)
                );
            }

            return InArrayPredicate.Of(
                ColumnReference.Named(columns[0]),
                ParameterReference.At(firstParameter)
            );
        }

        var operands = new SqlExpression[columns.Count];
        var values = new ParameterReference[columns.Count];

        for (var i = 0; i < operands.Length; i++)
        {
            operands[i] = ColumnReference.Named(columns[i]);
            values[i] = ParameterReference.At(firstParameter + i);
        }

        return InKeysPredicate.Of(operands, values, valueTypes);
    }

    private static Equality Term(KeyColumns columns, int index, int firstParameter) =>
        Equality.Of(
            ColumnReference.Named(columns[index]),
            ParameterReference.At(firstParameter + index)
        );
}
