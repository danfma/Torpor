using System;
using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// The destination generated code binds values to: the parameters of a command, or of one command
/// of a batch, paired with the binder of its driver. A default instance is invalid.
/// </summary>
public readonly struct ParameterSink
{
    private readonly DbParameterCollection _parameters;
    private readonly IParameterBinder _binder;

    /// <summary>Initializes a new sink.</summary>
    /// <param name="parameters">
    /// The parameters of the command receiving them: <see cref="DbCommand.Parameters"/> or
    /// <see cref="DbBatchCommand.Parameters"/>.
    /// </param>
    /// <param name="binder">The binder of the driver that owns the command.</param>
    public ParameterSink(DbParameterCollection parameters, IParameterBinder binder)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(binder);

        _parameters = parameters;
        _binder = binder;
    }

    /// <summary>Appends a parameter holding <paramref name="value"/>.</summary>
    /// <typeparam name="T">The provider type of the value; never nullable.</typeparam>
    /// <param name="value">The value.</param>
    public void Add<T>(T value)
        where T : notnull => _binder.Add(_parameters, value);

    /// <summary>Appends a typed NULL parameter.</summary>
    /// <typeparam name="T">The provider type of the column the NULL is written to; never nullable.</typeparam>
    public void AddNull<T>()
        where T : notnull => _binder.AddNull<T>(_parameters);

    /// <summary>
    /// Appends a text parameter written as a named database type, such as a native enum or a
    /// <c>jsonb</c> document.
    /// </summary>
    /// <param name="value">The text; never null.</param>
    /// <param name="databaseType">The unquoted database type name, optionally schema-qualified.</param>
    public void AddWithDatabaseType(string value, string databaseType) =>
        _binder.AddWithDatabaseType(_parameters, value, databaseType);

    /// <summary>Appends a NULL parameter for a column of a named database type.</summary>
    /// <param name="databaseType">The unquoted database type name, optionally schema-qualified.</param>
    public void AddNullWithDatabaseType(string databaseType) =>
        _binder.AddNullWithDatabaseType(_parameters, databaseType);

    /// <summary>Appends a parameter holding an array of a named database type, such as a native enum.</summary>
    /// <param name="values">The elements, null for a NULL one; a NULL array goes through <see cref="AddNullWithDatabaseType"/>.</param>
    /// <param name="databaseType">The unquoted database type name of an element, optionally schema-qualified.</param>
    public void AddArrayWithDatabaseType(string?[] values, string databaseType) =>
        _binder.AddArrayWithDatabaseType(_parameters, values, databaseType);
}
