using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Writes;

/// <summary>
/// What a <see cref="WriteExecution{TWrites}"/> needs from the session it flushes: the connection, the
/// binder, the implicit transaction and how a failed write outside any transaction is settled. It
/// keeps the executions independent of the session class, as <see cref="ITransactionOwner"/> does
/// for the explicit transaction.
/// </summary>
internal interface IWriteTarget
{
    /// <summary>Gets the session's connection, which creates the commands and batches.</summary>
    SessionConnection Connection { get; }

    /// <summary>Gets the binder of the connection's driver.</summary>
    IParameterBinder Binder { get; }

    /// <summary>
    /// Gets the transaction a flush, or a call of a stateless session, opens around its writes when the
    /// user has none.
    /// </summary>
    ImplicitTransaction ImplicitTransaction { get; }

    /// <summary>Gets how a failed write outside any transaction is settled.</summary>
    AutocommitOutcome Autocommit { get; }

    /// <summary>
    /// Tells the target that the execution is about to hand a command or a batch to the driver: the
    /// statement is bound and the connection is open, and what fails from here on may have reached
    /// the server. Every execution calls it once per command or batch, after binding and before the
    /// driver call, so a target that settles a failure by whether anything was sent (the stateless
    /// session, inside a transaction) learns it; <c>Session</c> settles a failed flush the same way
    /// whatever happened and ignores it.
    /// </summary>
    void BeforeSend();
}
