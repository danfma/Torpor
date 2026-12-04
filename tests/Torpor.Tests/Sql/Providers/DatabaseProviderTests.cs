using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Failures;
using Torpor.Sql.Providers;

namespace Torpor.Tests.Sql.Providers;

public sealed class DatabaseProviderTests
{
    private static readonly IParameterBinder Binder = new NoopBinder();

    [Test]
    public async Task KeepsWhatItWasBuiltFrom()
    {
        await using var source = new NoopDataSource();
        var provider = new DatabaseProvider(PostgreSqlDialect.Instance, Binder, source);

        await Assert.That(provider.Dialect).IsSameReferenceAs(PostgreSqlDialect.Instance);
        await Assert.That(provider.Binder).IsSameReferenceAs(Binder);
        await Assert.That(provider.DataSource).IsSameReferenceAs(source);
    }

    [Test]
    public async Task RejectsANullDialect()
    {
        await using var source = new NoopDataSource();

        await Assert
            .That(() => new DatabaseProvider(null!, Binder, source))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANullBinder()
    {
        await using var source = new NoopDataSource();

        await Assert
            .That(() => new DatabaseProvider(PostgreSqlDialect.Instance, null!, source))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANullDataSource()
    {
        await Assert
            .That(() => new DatabaseProvider(PostgreSqlDialect.Instance, Binder, null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsNullsInWithExpressionsToo()
    {
        await using var source = new NoopDataSource();
        var provider = new DatabaseProvider(PostgreSqlDialect.Instance, Binder, source);

        await Assert.That(() => provider with { Dialect = null! }).Throws<ArgumentNullException>();
        await Assert.That(() => provider with { Binder = null! }).Throws<ArgumentNullException>();

        await Assert
            .That(() => provider with { DataSource = null! })
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ReplacesOnePartWithAWithExpression()
    {
        await using var source = new NoopDataSource();
        var provider = new DatabaseProvider(PostgreSqlDialect.Instance, Binder, source);
        var other = new NoopBinder();

        var changed = provider with { Binder = other };

        await Assert.That(changed.Binder).IsSameReferenceAs(other);
        await Assert.That(changed.Dialect).IsSameReferenceAs(provider.Dialect);
    }

    [Test]
    public async Task BatchesInATransactionAndClassifiesBySqlStateByDefault()
    {
        await using var source = new NoopDataSource();
        var provider = new DatabaseProvider(PostgreSqlDialect.Instance, Binder, source);

        await Assert.That(provider.WriteBatching).IsEqualTo(WriteBatching.InTransaction);

        await Assert
            .That(provider.FailureClassifier)
            .IsSameReferenceAs(SqlStateFailureClassifier.Instance);
    }

    [Test]
    public async Task RejectsAnUndefinedWriteBatchingAndANullClassifier()
    {
        await using var source = new NoopDataSource();
        var provider = new DatabaseProvider(PostgreSqlDialect.Instance, Binder, source);

        await Assert
            .That(() => provider with { WriteBatching = (WriteBatching)42 })
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(() => provider with { FailureClassifier = null! })
            .Throws<ArgumentNullException>();
    }

    private sealed class NoopBinder : IParameterBinder
    {
        public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

        public void Add<T>(DbParameterCollection parameters, T value)
            where T : notnull { }

        public void AddNull<T>(DbParameterCollection parameters)
            where T : notnull { }
    }

    private sealed class NoopDataSource : DbDataSource
    {
        public override string ConnectionString => "";

        protected override DbConnection CreateDbConnection() => throw new NotSupportedException();
    }
}
