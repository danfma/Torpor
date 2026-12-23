using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Conversion.Fakes;

/// <summary>
/// Records every bind as one line, <c>Add&lt;Int32&gt;(5)</c> or <c>AddNull&lt;Guid&gt;</c>, with the
/// provider type the core chose, so a test sees what reached the driver.
/// </summary>
internal sealed class RecordingBinder : IParameterBinder
{
    private readonly List<string> _calls = [];

    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    public IReadOnlyList<string> Calls => _calls;

    /// <summary>Gets or sets whether binding a value throws.</summary>
    public bool FailsBinding { get; set; }

    public ParameterSink Sink() => new(new InertParameters(), this);

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull =>
        _calls.Add(
            FailsBinding
                ? throw new InvalidOperationException("binding failed")
                : $"Add<{typeof(T).Name}>({Text(value)})"
        );

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => _calls.Add($"AddNull<{typeof(T).Name}>");

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => _calls.Add($"AddWithDatabaseType({value},{databaseType})");

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        _calls.Add($"AddNullWithDatabaseType({databaseType})");

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) =>
        _calls.Add(
            $"AddArrayWithDatabaseType({string.Join(";", values.Select(value => value ?? "null"))},{databaseType})"
        );

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull => _calls.Add($"AddArray<{typeof(T).Name}>({string.Join(",", values)})");

    private static string? Text<T>(T value) =>
        value is Array array
            ? string.Join(";", array.Cast<object?>().Select(element => element ?? "null"))
            : value?.ToString();
}
