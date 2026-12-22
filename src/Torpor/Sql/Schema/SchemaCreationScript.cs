using System.Collections.Generic;
using System.Text;

namespace Torpor.Sql.Schema;

/// <summary>
/// The script that creates, in an empty schema, what the mappings of a factory need (ADR-0040). It
/// is text for a reviewer: the order is stable, nothing in it is destructive, and Torpor runs none
/// of it. It writes plain <c>CREATE TABLE</c>, so it stops on a database that has a table already.
/// </summary>
public sealed class SchemaCreationScript
{
    internal SchemaCreationScript(IReadOnlyList<DdlStatement> statements) =>
        Statements = statements;

    /// <summary>Gets the statements, in the order they must run.</summary>
    public IReadOnlyList<DdlStatement> Statements { get; }

    /// <summary>Gets the whole script: each statement followed by a semicolon and a line feed.</summary>
    /// <returns>The script.</returns>
    public override string ToString()
    {
        var script = new StringBuilder();

        foreach (var statement in Statements)
        {
            script.Append(statement.Sql).Append(";\n");
        }

        return script.ToString();
    }
}
