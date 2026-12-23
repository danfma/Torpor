using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The capability of a dialect to write a schema creation script (ADR-0040). It is separate from
/// <see cref="ISqlDialect"/> so dialects without it keep compiling. Like it, an implementation is
/// pure, stateless text: it writes identifiers with <see cref="SqlTextWriter.WriteIdentifier"/>.
/// </summary>
public interface ISchemaDdlDialect
{
    /// <summary>Writes the creation of a schema that may exist already.</summary>
    void Write(CreateSchemaStatement statement, SqlTextWriter writer);

    /// <summary>Writes the creation of a table.</summary>
    void Write(CreateTableStatement statement, SqlTextWriter writer);

    /// <summary>Writes a foreign key added to a table.</summary>
    void Write(AddForeignKeyStatement statement, SqlTextWriter writer);

    /// <summary>Writes the creation of an index.</summary>
    void Write(CreateIndexStatement statement, SqlTextWriter writer);

    /// <summary>
    /// The column type of a provider type, as SQL text, or <see langword="null"/> when it has no
    /// default.
    /// </summary>
    /// <param name="providerType">The type the driver reads and writes, never a <see cref="Nullable{T}"/>.</param>
    string? DefaultTypeOf(Type providerType);

    /// <summary>
    /// Whether the script may name the type in a column without creating it.
    /// </summary>
    /// <param name="type">The type a mapping names.</param>
    bool IsBuiltInType(DatabaseTypeName type);

    /// <summary>
    /// Whether a type of this name without a schema is read as one of the database's own catalog,
    /// ahead of a type of that name that a script creates.
    /// </summary>
    /// <param name="name">The type name, without a schema.</param>
    /// <returns><see langword="true"/> when the catalog's type is the one found.</returns>
    bool IsCatalogTypeName(string name);

    /// <summary>
    /// Whether a table of this name without a schema is read as a relation of the database's own
    /// catalog, ahead of a table of that name that a script creates.
    /// </summary>
    /// <param name="name">The table name, without a schema.</param>
    /// <returns><see langword="true"/> when the catalog's relation is the one found.</returns>
    bool IsCatalogRelationName(string name);

    /// <summary>Whether the database keeps this schema name for itself, so a script cannot create it.</summary>
    /// <param name="name">The schema name.</param>
    /// <returns><see langword="true"/> when the name is reserved.</returns>
    bool IsReservedSchemaName(string name);

    /// <summary>
    /// Whether a script may put objects in this schema without creating it. A reserved schema is
    /// not one: see <see cref="IsReservedSchemaName"/>.
    /// </summary>
    /// <param name="name">The schema name, as the mapping writes it.</param>
    /// <returns><see langword="true"/> when the script leaves its creation out.</returns>
    bool IsBuiltInSchema(string name);
}
