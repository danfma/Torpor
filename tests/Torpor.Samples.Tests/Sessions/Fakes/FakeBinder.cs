using System;
using System.Data.Common;
using System.Globalization;
using Torpor.Samples.Tests.Contract;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>A positional binder that records each parameter on the <see cref="FakeCommand"/> it is bound to.</summary>
internal sealed class FakeBinder : IParameterBinder
{
    public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

    public void Add<T>(DbCommand command, T value)
        where T : notnull =>
        FakeCommandOf(command)
            .Bind(
                new BoundParameter(
                    typeof(T),
                    string.Create(CultureInfo.InvariantCulture, $"{value}")
                )
            );

    public void AddNull<T>(DbCommand command)
        where T : notnull => FakeCommandOf(command).Bind(new BoundParameter(typeof(T), null));

    private static FakeCommand FakeCommandOf(DbCommand command) =>
        command as FakeCommand
        ?? throw new ArgumentException("FakeBinder only binds FakeCommand.", nameof(command));
}
