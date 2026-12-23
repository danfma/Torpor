using System;
using System.Data.Common;
using System.Globalization;
using Torpor.Samples.Tests.Contract;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A positional binder that records each parameter on the <see cref="FakeParameters"/> of the fake
/// command, or fake batch command, it is bound to.
/// </summary>
internal sealed class FakeBinder : IParameterBinder
{
    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull =>
        FakeParametersOf(parameters)
            .Bind(
                new BoundParameter(
                    typeof(T),
                    string.Create(CultureInfo.InvariantCulture, $"{value}")
                )
            );

    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => FakeParametersOf(parameters).Bind(new BoundParameter(typeof(T), null));

    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull =>
        FakeParametersOf(parameters)
            .Bind(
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
    ) => FakeParametersOf(parameters).Bind(new BoundParameter(typeof(string), value, databaseType));

    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        FakeParametersOf(parameters).Bind(new BoundParameter(typeof(string), null, databaseType));

    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) =>
        FakeParametersOf(parameters)
            .Bind(new BoundParameter(typeof(string[]), string.Join(",", values), databaseType));

    private static FakeParameters FakeParametersOf(DbParameterCollection parameters) =>
        parameters as FakeParameters
        ?? throw new ArgumentException("FakeBinder only binds FakeParameters.", nameof(parameters));
}
