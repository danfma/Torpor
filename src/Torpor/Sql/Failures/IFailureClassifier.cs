using System;

namespace Torpor.Sql.Failures;

/// <summary>
/// Tells a statement the server rejected from a failure whose outcome is unknown. A session relies
/// on it after a write that ran outside any transaction failed: a write the server rejected applied
/// nothing, so it stays pending and the session stays usable; any other failure may hide a write
/// that committed, so the session is discarded.
/// </summary>
/// <remarks>
/// Each driver adapter supplies the classification its driver needs; the default reads
/// <see cref="System.Data.Common.DbException.SqlState"/>. Answering <see langword="true"/> for a
/// failure that may have applied invites a retry that writes the same change twice, so an
/// implementation answers <see langword="false"/> whenever it is unsure. The session separately
/// requires the connection to still be open.
/// </remarks>
public interface IFailureClassifier
{
    /// <summary>
    /// Tells whether <paramref name="failure"/> is an error the server reported for the statement
    /// or batch, so it did not apply.
    /// </summary>
    /// <param name="failure">
    /// The exception the statement or batch threw, as the driver threw it.
    /// </param>
    /// <returns><see langword="true"/> only if the server certainly rejected it.</returns>
    bool IsServerError(Exception failure);
}
