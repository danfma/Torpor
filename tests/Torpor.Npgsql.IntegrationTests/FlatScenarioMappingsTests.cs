using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Inheritance.Mapped;
using Torpor.Npgsql.Scenarios.ManyToMany;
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
    public async Task TheyLeaveNoEntityOutButTheRefusedOnes()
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

        // Neither is in the list: the script scenarios have mappings of their own, and these flat
        // entities belong to the generated hierarchy fixtures, which the script refuses. They are
        // named one by one, so a new flat entity beside them is reported.
        var scriptScenarios = $"{typeof(Specimen).Namespace}.";

        var hierarchyFixtures = new[]
        {
            typeof(Attachment),
            typeof(CampaignNote),
            typeof(EmailRecipient),
            typeof(Scenarios.Inheritance.Mapped.Folder),
            typeof(Planner),
            typeof(Reminder),
            typeof(SmsRecipient),
        }.Select(type => type.FullName!);

        // The script refuses a join table (ADR-0035), so the many-to-many fixtures are out too.
        var manyToManyFixtures = new[]
        {
            typeof(M2mAccount),
            typeof(M2mBook),
            typeof(M2mCourse),
            typeof(M2mMember),
            typeof(M2mProject),
            typeof(M2mRoute),
            typeof(M2mShelf),
            typeof(M2mStop),
            typeof(M2mTag),
        }.Select(type => type.FullName!);

        var missing = EntityNames(registry)
            .Except(EntityNames(flat))
            .Except(hierarchyFixtures)
            .Except(manyToManyFixtures)
            .Where(name => !name.StartsWith(scriptScenarios, StringComparison.Ordinal))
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
