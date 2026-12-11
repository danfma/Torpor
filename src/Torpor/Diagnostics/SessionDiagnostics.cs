using Microsoft.Extensions.Logging;

namespace Torpor.Diagnostics;

/// <summary>
/// How the sessions of a factory report their statements (ADR-0028): the logger factory of the
/// statement log, and the two opt-ins that expose what the statements carry. Tracing and metrics
/// need no option: they report whenever a listener subscribes to the <c>Torpor</c> activity source
/// or meter (<see cref="TorporDiagnostics"/>).
/// </summary>
/// <remarks>
/// Immutable; pass it to <c>SessionFactory.Create</c>. A factory keeps the instance it was built
/// with, and every session of it, routed tenant sessions included, reports through it.
/// </remarks>
public sealed record SessionDiagnostics
{
    /// <summary>Gets the options that log nothing and expose nothing: the default of a factory.</summary>
    public static SessionDiagnostics None { get; } = new();

    /// <summary>
    /// Gets the logger factory of the statement log, whose category is
    /// <see cref="TorporDiagnostics.StatementLogCategory"/>. <see langword="null"/>, the default,
    /// logs nothing.
    /// </summary>
    public ILoggerFactory? LoggerFactory { get; init; }

    /// <summary>
    /// Gets whether the statement log shows parameter values. <see langword="false"/>, the default,
    /// masks every value (<c>$1=?</c>) without reading it.
    /// </summary>
    public bool LogParameterValues { get; init; }

    /// <summary>
    /// Gets whether a statement's activity carries its text (<c>db.query.text</c>).
    /// <see langword="false"/>, the default, leaves it out.
    /// </summary>
    public bool TraceStatementText { get; init; }
}
