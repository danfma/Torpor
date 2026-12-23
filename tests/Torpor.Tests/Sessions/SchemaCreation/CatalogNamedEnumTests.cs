using System;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.SchemaCreation;

/// <summary>
/// A native enum named like a type of PostgreSQL's catalog, over the mappings the generator reads
/// (ADR-0040, Decision 6).
/// </summary>
public sealed class CatalogNamedEnumTests
{
    [Test]
    public async Task TheScriptOfAGeneratedMappingIsRefused()
    {
        await using var source = new NoopDataSource();

        var provider = new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), source)
        {
            WriteBatching = WriteBatching.None,
        };

        var factory = SessionFactory.Create(provider, TorporMappings.AddTo);

        await Assert
            .That(() => factory.GenerateSchemaCreationScript())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(
                "The enum type 'circle' has no schema and has the name of a type of the database's catalog"
            );
    }
}

public sealed class Dial
{
    public Guid Id { get; private set; }

    public DialShape Shape { get; private set; }
}

public enum DialShape
{
    Round,
    Square,
}

public sealed class DialMapping : ClassMapping<Dial>
{
    public DialMapping()
    {
        Table("dials");
        Id<Guid>("<Id>k__BackingField");
        Property(dial => dial.Shape).AsNativeEnum("circle");
    }
}
