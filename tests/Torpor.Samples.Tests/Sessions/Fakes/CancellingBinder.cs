using System.Data.Common;
using System.Threading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A <see cref="FakeBinder"/> that cancels a token when it binds the first parameter while armed:
/// the cancellation happens while a statement is prepared, whatever entity it is for, which is
/// before the driver is called.
/// </summary>
internal sealed class CancellingBinder : IParameterBinder
{
    private readonly FakeBinder _inner = new();

    /// <summary>Gets or sets the source to cancel at the next bound parameter; <see langword="null"/> is disarmed.</summary>
    public CancellationTokenSource? Source { get; set; }

    public PlaceholderStyle Placeholders => _inner.Placeholders;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull
    {
        Source?.Cancel();
        _inner.Add(parameters, value);
    }

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull
    {
        Source?.Cancel();
        _inner.AddNull<T>(parameters);
    }

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull
    {
        Source?.Cancel();
        _inner.AddArray(parameters, values);
    }

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    )
    {
        Source?.Cancel();
        _inner.AddWithDatabaseType(parameters, value, databaseType);
    }

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)
    {
        Source?.Cancel();
        _inner.AddNullWithDatabaseType(parameters, databaseType);
    }

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    )
    {
        Source?.Cancel();
        _inner.AddArrayWithDatabaseType(parameters, values, databaseType);
    }
}
