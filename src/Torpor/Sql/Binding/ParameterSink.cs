using System;
using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// The destination generated code binds values to: a command paired with the binder of its driver.
/// A default instance is invalid.
/// </summary>
public readonly struct ParameterSink
{
    private readonly DbCommand _command;
    private readonly IParameterBinder _binder;

    /// <summary>Initializes a new sink.</summary>
    /// <param name="command">The command receiving the parameters.</param>
    /// <param name="binder">The binder of the driver that owns the command.</param>
    public ParameterSink(DbCommand command, IParameterBinder binder)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(binder);

        _command = command;
        _binder = binder;
    }

    /// <summary>Appends a parameter holding <paramref name="value"/>.</summary>
    /// <typeparam name="T">The provider type of the value; never nullable.</typeparam>
    /// <param name="value">The value.</param>
    public void Add<T>(T value)
        where T : notnull => _binder.Add(_command, value);

    /// <summary>Appends a typed NULL parameter.</summary>
    /// <typeparam name="T">The provider type of the column the NULL is written to; never nullable.</typeparam>
    public void AddNull<T>()
        where T : notnull => _binder.AddNull<T>(_command);
}
