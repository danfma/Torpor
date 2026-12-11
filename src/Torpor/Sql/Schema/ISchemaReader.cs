using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sql.Schema;

/// <summary>
/// Reads a database's catalog and judges its column types, for <c>SessionFactory.ValidateSchemaAsync</c>
/// (ADR-0029). One implementation per database; the comparison itself is the core's and
/// dialect-neutral. Implementations must be thread-safe and stateless between calls.
/// </summary>
public interface ISchemaReader
{
    /// <summary>
    /// Reads what the comparison needs: the search path, and every column, enum type and check
    /// constraint of the schemas of that search path and of <paramref name="schemas"/>. Sends only
    /// catalog queries; changes nothing.
    /// </summary>
    /// <param name="connection">An open connection, owned by the caller.</param>
    /// <param name="schemas">The schemas the mappings name explicitly (a qualified table or type).</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The snapshot.</returns>
    Task<DatabaseSchema> ReadAsync(
        DbConnection connection,
        IReadOnlyCollection<string> schemas,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Tells whether a column's type holds the provider type of a mapped column. A provider type
    /// the reader does not know is accepted: it is not compared.
    /// </summary>
    /// <param name="column">What the mapping says about the column.</param>
    /// <param name="actual">The column as the database has it.</param>
    /// <returns><see langword="true"/> when the type holds the provider type, or is not compared.</returns>
    bool Stores(ColumnDefinition column, DatabaseColumn actual);

    /// <summary>Names the database types that hold the provider type of a mapped column, for a message.</summary>
    /// <param name="column">What the mapping says about the column.</param>
    /// <returns>The accepted types, such as <c>int4</c> or <c>text, varchar, bpchar, citext or name</c>.</returns>
    string Describe(ColumnDefinition column);
}
