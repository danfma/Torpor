using System;
using System.IO;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Schema;

/// <summary>
/// Keeps the committed create script of the Ordering mappings current (ADR-0040): a mapping change
/// shows as a diff of <c>schema.sql</c>, next to which a person writes the migration. The sample
/// application does not run that file: it runs <c>orders.postgresql.sql</c>, written by hand, which a
/// mapping change has to reach too.
/// </summary>
public sealed class OrderingSchemaSnapshotTests
{
    [Test]
    public async Task TheCommittedScriptIsTheOneTheMappingsGive()
    {
        // Writing the script opens no connection, so this data source never connects.
        await using var dataSource = NpgsqlDataSource.Create("Host=localhost");

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            OrderingMappings.AddTo
        );

        var script = factory.GenerateSchemaCreationScript().ToString();
        var received = Path.Combine(AppContext.BaseDirectory, "schema.received.sql");

        await File.WriteAllTextAsync(received, script);

        var committed = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "schema.sql")
        );

        await Assert
            .That(script)
            .IsEqualTo(committed)
            .Because(
                $"the new script is in {received}: copy it over samples/Ordering/Ordering.Persistence/Schema/schema.sql"
            );
    }
}
