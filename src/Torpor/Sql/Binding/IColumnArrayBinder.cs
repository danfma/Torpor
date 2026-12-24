using System;
using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// Implemented by parameter binders that can bind pooled column-array slices for one statement over
/// many rows, such as a multi-row update (<see cref="Syntax.ColumnArrayUpdateStatement"/>) or the
/// writes of many join rows, without allocating a per-row parameter or a per-call array.
/// </summary>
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
