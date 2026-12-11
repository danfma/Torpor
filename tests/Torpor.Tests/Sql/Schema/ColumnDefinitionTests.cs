using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql.Schema;

/// <summary>The definition of a mapped column, which generated persistence lists (ADR-0029, Decision 3).</summary>
public sealed class ColumnDefinitionTests
{
    [Test]
    public async Task ADefinitionKeepsWhatTheMappingSays()
    {
        var definition = new ColumnDefinition("mood", typeof(string), true, "billing.mood");

        await Assert.That(definition.Name).IsEqualTo("mood");
        await Assert.That(definition.ProviderType).IsEqualTo(typeof(string));
        await Assert.That(definition.IsNullable).IsTrue();
        await Assert
            .That(definition.DatabaseType)
            .IsEqualTo(DatabaseTypeName.From("billing", "mood"));
    }

    [Test]
    public async Task ANullableProviderTypeIsRefused() =>
        await Assert
            .That(() => new ColumnDefinition("count", typeof(int?), true))
            .Throws<ArgumentException>();

    [Test]
    public async Task ABlankNameIsRefused() =>
        await Assert
            .That(() => new ColumnDefinition(" ", typeof(int), false))
            .Throws<ArgumentException>();
}
