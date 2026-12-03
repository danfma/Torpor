using System;
using System.IO;

namespace Ordering.Persistence;

/// <summary>
/// The database schema the Ordering mappings read and write, kept in one place for the app and
/// the tests.
/// </summary>
public static class OrderingSchema
{
    // Matches the LogicalName in Ordering.Persistence.csproj, so renaming the project or the folder
    // cannot change it.
    private const string PostgreSqlResource = "Ordering.Persistence.orders.postgresql.sql";

    /// <summary>Reads the PostgreSQL DDL; every statement is idempotent (<c>IF NOT EXISTS</c>).</summary>
    /// <exception cref="InvalidOperationException">The embedded schema is missing from the assembly.</exception>
    public static string ReadPostgreSql() => ReadEmbedded(PostgreSqlResource);

    private static string ReadEmbedded(string resource)
    {
        using var stream = typeof(OrderingSchema).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The embedded resource {resource} is missing.");

        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }
}
