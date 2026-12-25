using System;
using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// Implemented by parameter binders that can bind pooled column-array slices for one statement over
/// many rows, such as a multi-row update (<see cref="Syntax.ColumnArrayUpdateStatement"/>) or the
/// writes of many join rows, without allocating a per-row parameter or a per-call array.
/// </summary>
/// <remarks>
/// Before it first writes join rows as arrays, Torpor asks whether the data source writes them, with
/// two commands that hold an output parameter and are not meant to reach the database. Join rows are
/// written as arrays only when the first command, with an array parameter, fails with a
/// <see cref="NotSupportedException"/> when it runs, and the second, with a value of a type no driver
/// writes, fails with an <see cref="InvalidCastException"/>. A command that runs, any other pairing
/// of those two exceptions, or either of them thrown while a parameter is added keeps one command
/// per join row. Any other exception reaches the caller of the flush.
/// </remarks>
public interface IColumnArrayBinder
{
    /// <summary>Appends a parameter holding a non-nullable column slice.</summary>
    /// <typeparam name="T">The non-nullable provider element type.</typeparam>
    /// <param name="parameters">The command's parameter collection.</param>
    /// <param name="values">The slice covering the rows of the statement.</param>
    void AddSlice<T>(DbParameterCollection parameters, ArraySegment<T> values)
        where T : notnull;

    /// <summary>Appends a parameter holding a nullable value-type column slice.</summary>
    /// <typeparam name="T">The underlying value provider type.</typeparam>
    /// <param name="parameters">The command's parameter collection.</param>
    /// <param name="values">The slice covering the rows of the statement.</param>
    void AddNullableValueSlice<T>(DbParameterCollection parameters, ArraySegment<T?> values)
        where T : struct;

    /// <summary>Appends a parameter holding a nullable reference-type column slice.</summary>
    /// <typeparam name="T">The reference provider type.</typeparam>
    /// <param name="parameters">The command's parameter collection.</param>
    /// <param name="values">The slice covering the rows of the statement.</param>
    void AddNullableReferenceSlice<T>(DbParameterCollection parameters, ArraySegment<T?> values)
        where T : class;
}
