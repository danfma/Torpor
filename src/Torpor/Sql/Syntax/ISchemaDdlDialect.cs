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
    /// Whether every database has the named type, so a column may name it although the script does
    /// not create it.
    /// </summary>
    /// <param name="type">The type a mapping names.</param>
    bool IsBuiltInType(DatabaseTypeName type);
}
