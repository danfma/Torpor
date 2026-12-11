using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Tests.Sql.Syntax;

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
    public async Task ThePublicSurfaceIsTheContractOfGeneratedCode()
    {
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(ColumnDefinition))))
            .IsEqualTo(
                "ColumnDefinition..ctor(String, Type, Boolean, String?) | "
                    + "ColumnDefinition.Boolean IsNullable { get; } | "
                    + "ColumnDefinition.Nullable<> DatabaseType { get; } | "
                    + "ColumnDefinition.String Name { get; } | "
                    + "ColumnDefinition.Type ProviderType { get; } | "
                    + "ColumnDefinition.override String ToString()"
            );
        await Assert
            .That(PublicSurface.Of(typeof(DatabaseTypeName)))
            .Contains("DatabaseTypeName.static DatabaseTypeName From(String, String)");
    }

    [Test]
    public async Task TheRuntimeContractDescribesItsColumnsWithADefault()
    {
        var member = typeof(Torpor.Sessions.IEntityPersistence<,,>).GetProperty(
            "ColumnDefinitions"
        )!;
        var getter = member.GetGetMethod()!;

        await Assert
            .That(member.PropertyType)
            .IsEqualTo(typeof(System.Collections.Generic.IReadOnlyList<ColumnDefinition>));
        await Assert.That(getter.IsStatic).IsTrue();
        await Assert.That(getter.IsVirtual).IsTrue();
        await Assert.That(getter.IsAbstract).IsFalse();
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
