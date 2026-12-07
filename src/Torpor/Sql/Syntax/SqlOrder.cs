namespace Torpor.Sql.Syntax;

/// <summary>A closed SQL sort key, laid out by its containing statement.</summary>
public abstract class SqlOrder
{
    internal SqlOrder() { }

    /// <summary>Dispatches this key to the writer's dialect.</summary>
    public abstract void Accept(SqlTextWriter writer);
}
