using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sql.Syntax;

/// <summary>
/// Neutral scalar cast targets for text extracted from a JSON document (ADR-0037).
/// </summary>
/// <remarks>
/// <c>TimeSpan</c> is intentionally excluded because <c>System.Text.Json</c> formats durations in
/// a shape PostgreSQL rejects as <c>interval</c> (<c>22007</c>).
/// </remarks>
[SuppressMessage(
    "Naming",
    "CA1720:Identifier contains type name",
    Justification = "Enum members deliberately name neutral CLR-width scalar cast kinds (ADR-0037)."
)]
public enum JsonScalarType
{
    /// <summary>16-bit signed integer (PostgreSQL: <c>smallint</c>).</summary>
    Int16,

    /// <summary>32-bit signed integer (PostgreSQL: <c>integer</c>).</summary>
    Int32,

    /// <summary>64-bit signed integer (PostgreSQL: <c>bigint</c>).</summary>
    Int64,

    /// <summary>Exact decimal number (PostgreSQL: <c>numeric</c>).</summary>
    Decimal,

    /// <summary>32-bit floating-point number (PostgreSQL: <c>real</c>).</summary>
    Float32,

    /// <summary>64-bit floating-point number (PostgreSQL: <c>double precision</c>).</summary>
    Float64,

    /// <summary>Boolean value (PostgreSQL: <c>boolean</c>).</summary>
    Boolean,

    /// <summary>UUID / GUID value (PostgreSQL: <c>uuid</c>).</summary>
    Guid,

    /// <summary>Instant with UTC offset (PostgreSQL: <c>timestamptz</c>).</summary>
    DateTimeOffset,

    /// <summary>Date and time value cast as UTC timestamp with time zone (PostgreSQL: <c>timestamptz</c>).</summary>
    DateTime,

    /// <summary>Calendar date without time of day (PostgreSQL: <c>date</c>).</summary>
    DateOnly,

    /// <summary>Time of day without date (PostgreSQL: <c>time</c>).</summary>
    TimeOnly,
}
