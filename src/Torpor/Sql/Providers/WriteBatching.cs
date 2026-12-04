namespace Torpor.Sql.Providers;

/// <summary>
/// How a flush with two or more writes reaches the database. A flush with a single write sends one
/// command whatever this says, and any batching needs a connection whose
/// <see cref="System.Data.Common.DbConnection.CanCreateBatch"/> is <see langword="true"/>;
/// otherwise the session sends one command per write.
/// </summary>
public enum WriteBatching
{
    /// <summary>
    /// One command per write, in a transaction the session opens when the user has none.
    /// </summary>
    None,

    /// <summary>
    /// One <see cref="System.Data.Common.DbBatch"/> per flush, in a transaction the session opens
    /// when the user has none: for a driver that does not guarantee a batch is all-or-nothing on
    /// its own.
    /// </summary>
    InTransaction,

    /// <summary>
    /// One <see cref="System.Data.Common.DbBatch"/> per flush and, when the user has no
    /// transaction, nothing around it: the driver guarantees that a batch outside a transaction
    /// applies every statement or none (PostgreSQL through Npgsql runs it as one implicit
    /// transaction). Inside the user's transaction the batch joins it.
    /// </summary>
    Atomic,
}
