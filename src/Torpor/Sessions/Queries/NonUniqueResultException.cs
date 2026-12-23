using System;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Thrown when <see cref="ISQLQuery.UniqueResult{T}"/> finds two rows or more, even of equal
/// values, as NHibernate does. NHibernate's name; it derives from
/// <see cref="InvalidOperationException"/> because Torpor has no exception root of its own.
/// </summary>
public sealed class NonUniqueResultException : InvalidOperationException
{
    /// <summary>Initializes a new exception with the default message.</summary>
    public NonUniqueResultException()
        : base("The query returned more than one row where at most one was expected.") { }

    /// <summary>Initializes a new exception with a message.</summary>
    /// <param name="message">The message.</param>
    public NonUniqueResultException(string? message)
        : base(message) { }

    /// <summary>Initializes a new exception with a message and the exception that caused it.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public NonUniqueResultException(string? message, Exception? innerException)
        : base(message, innerException) { }

    /// <summary>A second row of a <c>UniqueResult</c> that reads each row as a new value.</summary>
    internal static NonUniqueResultException SecondRowOf<TRow>() =>
        new(
            $"UniqueResult() expected at most one {TypeNames.Of<TRow>()}, but the query returned more than one row."
        );
}
