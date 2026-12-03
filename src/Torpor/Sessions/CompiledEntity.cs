namespace Torpor.Sessions;

/// <summary>
/// One entity as a session factory serves it: its model and the SQL rendered for the factory's
/// provider. Immutable and shared by every session of the factory.
/// </summary>
internal sealed class CompiledEntity
{
    public CompiledEntity(EntityModel model, EntityStatements statements)
    {
        Model = model;
        Statements = statements;
    }

    public EntityModel Model { get; }

    public EntityStatements Statements { get; }
}
