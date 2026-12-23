using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Inheritance.Mapped;
using Torpor.Npgsql.Scenarios.SchemaCreation;
using Torpor.Sessions;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>
/// The hand-kept list of the flat mappings against the generated registry. It reads the registered
/// entities by reflection, so it runs under JIT only, and it needs no database.
/// </summary>
public sealed class FlatScenarioMappingsTests
{
    [Test]
    public async Task TheyLeaveNoEntityOutButTheHierarchies()
    {
        await using var unreachable = NpgsqlDataSource.Create("Host=localhost");
        var registry = new MappingCatalog();
        var flat = new MappingCatalog();

        FlatScenarioMappings.AddEveryMappingTo(registry);
        FlatScenarioMappings.AddTo(flat);

        var refusal = await Assert
            .That(() =>
                SessionFactory
                    .Create(
                        NpgsqlProvider.Create(unreachable),
                        FlatScenarioMappings.AddEveryMappingTo
                    )
                    .GenerateSchemaCreationScript()
            )
            .Throws<InvalidOperationException>();

        // Neither is in the list: the script scenarios have mappings of their own, and the flat
        // entities of the generated hierarchy fixtures belong to hierarchies the script refuses.
        var leftOut = new[] { $"{typeof(Specimen).Namespace}.", $"{typeof(Campaign).Namespace}." };

        var missing = EntityNames(registry)
            .Except(EntityNames(flat))
            .Where(name =>
                !leftOut.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))
            )
            .Where(name =>
                !refusal!.Message.Contains($"'{name}' is the root", StringComparison.Ordinal)
            )
            .Order(StringComparer.Ordinal);

        await Assert.That(string.Join('\n', missing)).IsEqualTo("");
    }

    private static List<string> EntityNames(MappingCatalog catalog)
    {
        const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        var models = (Array)typeof(MappingCatalog).GetField("_models", Hidden)!.GetValue(catalog)!;

        return models
            .Cast<object?>()
            .OfType<object>()
            .Select(model =>
                (string)
                    model
                        .GetType()
                        .GetProperty("EntityName", Hidden | BindingFlags.Public)!
                        .GetValue(model)!
            )
            .ToList();
    }
}
