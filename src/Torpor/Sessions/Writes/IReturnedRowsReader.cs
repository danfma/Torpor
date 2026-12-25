using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Writes;

/// <summary>
/// A <see cref="WriteSource"/> whose statement returns rows of its own, which are not a generated
/// version: the source reads them, and checks what it read in
/// <see cref="WriteSource.VerifyAffected"/>. Such a write runs in a transaction.
/// </summary>
internal interface IReturnedRowsReader
{
    /// <summary>Reads the result set of the write.</summary>
    /// <param name="reader">The reader, at the write's result set.</param>
    void ReadRows(DbDataReader reader);

    /// <summary>Asynchronous <see cref="ReadRows"/>.</summary>
    /// <param name="reader">The reader, at the write's result set.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>
    /// <see langword="true"/> once the rows are read. The value keeps the awaiter the type of a
    /// row read, so the batch read that entity flushes share does not grow.
    /// </returns>
    Task<bool> ReadRowsAsync(DbDataReader reader, CancellationToken cancellationToken);
}
