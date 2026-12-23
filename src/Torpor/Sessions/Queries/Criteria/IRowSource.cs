using System.Data.Common;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>How a projected criteria turns the current row of its own select into a value.</summary>
/// <typeparam name="TRow">What one row is read as.</typeparam>
internal interface IRowSource<out TRow>
{
    /// <summary>Reads the current row.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <returns>The value.</returns>
    TRow Read(DbDataReader reader);
}
