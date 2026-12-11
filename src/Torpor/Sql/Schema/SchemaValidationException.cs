using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql.Schema;

/// <summary>
/// The database does not match the mappings (ADR-0029): <see cref="Mismatches"/> lists every
/// difference found, and the message lists them one per line.
/// </summary>
public sealed class SchemaValidationException : Exception
{
    /// <summary>Initializes the exception with the mismatches found; only the comparison creates one.</summary>
    /// <param name="mismatches">Every mismatch; at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="mismatches"/> is empty.</exception>
    internal SchemaValidationException(IReadOnlyList<SchemaMismatch> mismatches)
        : base(MessageOf(mismatches)) => Mismatches = [.. mismatches];

    /// <summary>Gets every mismatch found, ordered by table, then column.</summary>
    public IReadOnlyList<SchemaMismatch> Mismatches { get; }

    private static string MessageOf(IReadOnlyList<SchemaMismatch> mismatches)
    {
        ArgumentNullException.ThrowIfNull(mismatches);

        if (mismatches.Count == 0)
        {
            throw new ArgumentException(
                "A schema validation failure lists at least one mismatch.",
                nameof(mismatches)
            );
        }

        return $"The database does not match the Torpor mappings ({mismatches.Count} mismatch{(mismatches.Count == 1 ? "" : "es")}):"
            + string.Concat(mismatches.Select(mismatch => Environment.NewLine + "- " + mismatch));
    }
}
