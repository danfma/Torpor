using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Contract;

/// <summary>
/// A binder that records each parameter's provider type, its invariant text and whether it was a
/// typed NULL. It stays generic down to the formatting, so recording never boxes a value either.
/// </summary>
internal sealed class RecordingBinder : IParameterBinder
{
    private readonly List<BoundParameter> _parameters = [];

    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    public IReadOnlyList<BoundParameter> Parameters => _parameters;

    /// <summary>A sink over parameters that only the binder ever sees.</summary>
    public ParameterSink Sink() => new(new InertParameters(), this);

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull =>
        _parameters.Add(
            new BoundParameter(typeof(T), string.Create(CultureInfo.InvariantCulture, $"{value}"))
        );

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => _parameters.Add(new BoundParameter(typeof(T), null));

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull =>
        _parameters.Add(
            new BoundParameter(
                typeof(T[]),
                string.Join(
                    ",",
                    System.Linq.Enumerable.Select(values, value =>
                        string.Create(CultureInfo.InvariantCulture, $"{value}")
                    )
                )
            )
        );

    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => _parameters.Add(new BoundParameter(typeof(string), $"{value}::{databaseType}"));

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        _parameters.Add(new BoundParameter(typeof(string), null, databaseType));

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) =>
        _parameters.Add(
            new BoundParameter(typeof(string[]), string.Join(",", values), databaseType)
        );

    /// <summary>The parameters in binding order: <c>Type:value</c>, or <c>Type:NULL</c> for AddNull.</summary>
    public override string ToString() => string.Join(" | ", _parameters);
}

/// <summary>One recorded parameter; <see cref="Value"/> is null only for a typed NULL.</summary>
internal sealed record BoundParameter(Type Type, string? Value, string? DatabaseType = null)
{
    public override string ToString() =>
        DatabaseType is null
            ? $"{Type.Name}:{Value ?? "NULL"}"
            : $"{Type.Name}:{Value ?? "NULL"}@{DatabaseType}";
}
