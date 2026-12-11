using System;

namespace Torpor.NHibernateReference.Audits;

/// <summary>
/// A record of an append-only audit log, the immutable entity under observation: its mapping says
/// <c>mutable="false"</c> (ADR-0032, Decision 7), yet the class itself can still be changed in memory.
/// </summary>
public sealed class AuditRecord
{
    private readonly Guid _id;
    private string _message;

    private AuditRecord(Guid id, string message)
    {
        _id = id;
        _message = message;
    }

    // NHibernate creates hydrated instances through the parameterless constructor.
    private AuditRecord()
        : this(Guid.Empty, string.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the message.</summary>
    public string Message => _message;

    /// <summary>Creates a record that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="message">The message.</param>
    /// <returns>The new record.</returns>
    public static AuditRecord Of(Guid id, string message) => new(id, message);

    /// <summary>Changes the message in memory, which the immutable mapping never writes.</summary>
    /// <param name="message">The new message.</param>
    public void Rewrite(string message) => _message = message;
}
