using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Tests.Conversion.Fakes;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>A <see cref="RecordingBinder"/> that also binds the column slices of a statement.</summary>
internal sealed class ArrayRecordingBinder(RecordingBinder calls)
    : IParameterBinder,
        IColumnArrayBinder
{
    public PlaceholderStyle Placeholders => calls.Placeholders;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull => calls.Add(parameters, value);

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => calls.AddNull<T>(parameters);

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => calls.AddWithDatabaseType(parameters, value, databaseType);

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        calls.AddNullWithDatabaseType(parameters, databaseType);

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) => calls.AddArrayWithDatabaseType(parameters, values, databaseType);

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => calls.AddArray(parameters, values);

    public void AddSlice<T>(DbParameterCollection parameters, ArraySegment<T> values)
        where T : notnull => calls.Add(parameters, values.ToArray());

    public void AddNullableValueSlice<T>(DbParameterCollection parameters, ArraySegment<T?> values)
        where T : struct => throw new NotSupportedException("A join key is never null.");

    public void AddNullableReferenceSlice<T>(
        DbParameterCollection parameters,
        ArraySegment<T?> values
    )
        where T : class => throw new NotSupportedException("A join key is never null.");
}
