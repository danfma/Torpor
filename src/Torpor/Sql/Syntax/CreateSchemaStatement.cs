using System;

namespace Torpor.Sql.Syntax;

/// <summary><c>CREATE SCHEMA</c> of a schema that may exist already.</summary>
public sealed class CreateSchemaStatement : SqlStatement
{
    private CreateSchemaStatement(string schema) => Schema = schema;

    /// <summary>Gets the schema, unquoted.</summary>
    public string Schema { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer) =>
        SchemaDdlSyntax.RequireDialect(writer, nameof(CreateSchemaStatement)).Write(this, writer);

    /// <summary>Creates the statement.</summary>
    /// <param name="schema">The schema, unquoted.</param>
    /// <returns>The statement.</returns>
    public static CreateSchemaStatement Of(string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        return new CreateSchemaStatement(schema);
    }
}
