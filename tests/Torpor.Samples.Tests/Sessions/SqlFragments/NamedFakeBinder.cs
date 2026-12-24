using System.Data.Common;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>The recording binder, for a driver that names its placeholders.</summary>
internal sealed class NamedFakeBinder : IParameterBinder
{
    private readonly FakeBinder _recording = new();

    public PlaceholderStyle Placeholders => PlaceholderStyle.Named;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull => _recording.Add(parameters, value);

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => _recording.AddNull<T>(parameters);

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => _recording.AddArray(parameters, values);

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => _recording.AddWithDatabaseType(parameters, value, databaseType);

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        _recording.AddNullWithDatabaseType(parameters, databaseType);

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) => _recording.AddArrayWithDatabaseType(parameters, values, databaseType);
}
