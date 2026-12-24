using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;
using Torpor.Tests.Conversion.Fakes;

namespace Torpor.Tests.Sessions.Inheritance;

public sealed class DiscriminatorFilterTests
{
    [Test]
    public async Task EveryFactoryRefusesAnEmptyOrDuplicatedList()
    {
        Action[] refused =
        [
            static () => DiscriminatorFilter.Of(Array.Empty<string>()),
            static () => DiscriminatorFilter.Of(Array.Empty<int>()),
            static () => DiscriminatorFilter.Of("card", "card"),
            static () => DiscriminatorFilter.Of(1, 1),
            static () => DiscriminatorFilter.Of((short)1, (short)1),
            static () => DiscriminatorFilter.Of(1L, 1L),
            static () => DiscriminatorFilter.Of('c', 'c'),
            static () => DiscriminatorFilter.Of("card", null!),
            static () => DiscriminatorFilter.NativeEnum(" ", "card"),
            static () => DiscriminatorFilter.NativeEnum("billing.kind"),
            static () => DiscriminatorFilter.NativeEnum("a.billing.kind", "card"),
        ];

        foreach (var factory in refused)
        {
            await Assert.That(factory).Throws<ArgumentException>();
        }
    }

    [Test]
    public async Task FiltersWithTheSameValuesAreEqualWhateverTheOrder()
    {
        var first = DiscriminatorFilter.Of("card", "credit_card");
        var second = DiscriminatorFilter.Of("credit_card", "card");

        await Assert.That(first.Equals(second)).IsTrue();
        await Assert.That(first.GetHashCode()).IsEqualTo(second.GetHashCode());
    }

    [Test]
    public async Task FiltersOfDifferentValuesOrProviderTypesAreNotEqual()
    {
        var one = DiscriminatorFilter.Of(1);

        await Assert.That(one.Equals(DiscriminatorFilter.Of(2))).IsFalse();
        await Assert.That(one.Equals(DiscriminatorFilter.Of(1L))).IsFalse();
        await Assert.That(one.Equals(DiscriminatorFilter.Of((short)1))).IsFalse();

        await Assert
            .That(
                DiscriminatorFilter
                    .Of("card")
                    .Equals(DiscriminatorFilter.NativeEnum("billing.kind", "card"))
            )
            .IsFalse();
    }

    [Test]
    public async Task TheFilterCopiesItsValues()
    {
        var values = new[] { "card", "credit_card" };
        var filter = DiscriminatorFilter.Of(values);

        values[0] = "wire";

        await Assert.That(filter.Equals(DiscriminatorFilter.Of("card", "credit_card"))).IsTrue();
    }

    [Test]
    public async Task OneValueRendersAnEqualityAndSeveralRenderAMembership()
    {
        await Assert
            .That(Render(DiscriminatorFilter.Of("card")))
            .IsEqualTo("SELECT \"id\" FROM \"t\" WHERE \"kind\" = $1");

        await Assert
            .That(Render(DiscriminatorFilter.Of(1, 2, 3)))
            .IsEqualTo("SELECT \"id\" FROM \"t\" WHERE \"kind\" IN ($1, $2, $3)");
    }

    [Test]
    public async Task ValuesBindAsParametersOfTheirProviderType()
    {
        await Assert.That(Bind(DiscriminatorFilter.Of(2, 1))).IsEqualTo("Int32:1|Int32:2");
        await Assert.That(Bind(DiscriminatorFilter.Of((short)4))).IsEqualTo("Int16:4");
        await Assert.That(Bind(DiscriminatorFilter.Of(4L))).IsEqualTo("Int64:4");
        await Assert.That(Bind(DiscriminatorFilter.Of('c'))).IsEqualTo("Char:c");

        await Assert
            .That(Bind(DiscriminatorFilter.NativeEnum("billing.kind", "card")))
            .IsEqualTo("billing.kind:card");
    }

    private static string Render(DiscriminatorFilter filter) =>
        new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Positional).Render(
            SelectStatement.From(
                TableName.From("t"),
                [ColumnReference.Named("id")],
                filter.Predicate(ColumnReference.Named("kind"), firstParameter: 0)
            )
        );

    private static string Bind(DiscriminatorFilter filter)
    {
        var binder = new TypedBinder();

        filter.Bind(new ParameterSink(new InertParameters(), binder));

        return string.Join("|", binder.Values);
    }

    private sealed class TypedBinder : IParameterBinder
    {
        public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

        public List<string> Values { get; } = [];

        public void Add<T>(DbParameterCollection parameters, T value)
            where T : notnull => Values.Add($"{typeof(T).Name}:{value}");

        public void AddNull<T>(DbParameterCollection parameters)
            where T : notnull { }

        public void AddWithDatabaseType(
            DbParameterCollection parameters,
            string value,
            string databaseType
        ) => Values.Add($"{databaseType}:{value}");

        public void AddNullWithDatabaseType(
            DbParameterCollection parameters,
            string databaseType
        ) { }

        public void AddArrayWithDatabaseType(
            DbParameterCollection parameters,
            string?[] values,
            string databaseType
        ) { }

        public void AddArray<T>(DbParameterCollection parameters, T[] values)
            where T : notnull => throw new NotSupportedException();
    }
}
