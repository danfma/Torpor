using System;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions.SchemaCreation;

/// <summary>PostgreSQL's script dialect with one more type that needs no creation.</summary>
internal sealed class CitextDialect : DelegatingDialect, ISchemaDdlDialect
{
    private static readonly PostgreSqlDialect Schema = PostgreSqlDialect.Instance;

    public bool IsCatalogTypeName(string name) => Schema.IsCatalogTypeName(name);

    public bool IsCatalogRelationName(string name) => Schema.IsCatalogRelationName(name);

    public bool IsReservedSchemaName(string name) => Schema.IsReservedSchemaName(name);

    public bool IsBuiltInType(DatabaseTypeName type) =>
        type == DatabaseTypeName.From("citext") || Schema.IsBuiltInType(type);

    public bool IsBuiltInSchema(string name) => Schema.IsBuiltInSchema(name);

    public string? DefaultTypeOf(Type providerType) => Schema.DefaultTypeOf(providerType);

    public void Write(CreateSchemaStatement statement, SqlTextWriter writer) =>
        Schema.Write(statement, writer);

    public void Write(CreateTableStatement statement, SqlTextWriter writer) =>
        Schema.Write(statement, writer);

    public void Write(AddForeignKeyStatement statement, SqlTextWriter writer) =>
        Schema.Write(statement, writer);

    public void Write(CreateIndexStatement statement, SqlTextWriter writer) =>
        Schema.Write(statement, writer);
}
