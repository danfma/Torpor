using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

/// <summary>
/// Proves the scenarios of a suite run on the generated tables: the index of a collection key is in
/// no hand-written DDL of these scenarios.
/// </summary>
public abstract class GeneratedSchemaScenarios(ScenarioDatabase database)
{
    [Test]
    public async Task TheScenarioTablesComeFromTheScript()
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT count(*) FROM pg_indexes WHERE indexname IN ('tracks_album_id_idx', 'tenant_documents_tenant_id_folder_id_idx', 'ec_ticket_tags_ticket_id_idx')"
        );

        await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo(3L);
    }
}
