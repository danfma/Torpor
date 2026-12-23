using System.Data.Common;

namespace Torpor.Sessions.Queries;

/// <summary>How the current row of a select of known columns becomes a value.</summary>
/// <typeparam name="TRow">What one row is read as.</typeparam>
internal interface IRowSource<out TRow>
{
    /// <summary>Reads the current row.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <returns>The value.</returns>
    TRow Read(DbDataReader reader);
}
