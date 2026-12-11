using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// The rules about how a repository query is declared (TORP0077, ADR-0023, Decision 4), which
/// every kind of query shares: no generic method, no return by reference, no <c>ref</c>, <c>in</c>
/// or <c>out</c> parameter, at most one <c>CancellationToken</c>, and neither the name and the
/// parameter types of a generated member nor the name of the <c>Session</c> property. They are
/// kept in the order the message lists them: the first that gives a reason speaks.
/// </summary>
internal sealed class DeclarationRules
{
    private readonly Func<QueryMethod, string?>[] _rules;

    public DeclarationRules(IReadOnlyList<Forwarder> forwarders) =>
        _rules = [
            static method => method.IsGeneric ? "it is generic" : null,
            static method => method.ReturnsByReference ? "it returns by reference" : null,
            static method =>
                method
                    .Parameters.Where(parameter => parameter.IsByReference)
                    .Select(parameter => $"parameter '{parameter.Name}' is ref, in or out")
                    .FirstOrDefault(),
            static method =>
                method.Parameters.Count(parameter => parameter.IsCancellationToken) > 1
                    ? "it has two CancellationToken parameters"
                    : null,
            method =>
                forwarders
                    .Where(forwarder => forwarder.IsRedeclaredBy(method))
                    .Select(forwarder =>
                        $"it has the name and the parameters of the generated member '{forwarder.Display}'"
                    )
                    .FirstOrDefault(),
            static method =>
                ContextNames.IsSessionName(method.Name)
                    ? $"it has the name of the generated property '{ContextNames.SessionProperty}'"
                    : null,
        ];

    /// <summary>TORP0077: the first rule the declaration breaks, or <see langword="null"/>.</summary>
    public PipelineDiagnostic? RefusalOf(QueryMethod method) =>
        _rules
            .Select(rule => rule(method))
            .OfType<string>()
            .Select(reason => NotAQuery(method, reason))
            .FirstOrDefault();

    /// <summary>TORP0077 for a reason a kind found by itself.</summary>
    public static PipelineDiagnostic NotAQuery(QueryMethod method, string reason) =>
        PipelineDiagnostic.Of(
            ContextDiagnostics.NotARepositoryQuery,
            method.Identifier,
            method.Name,
            reason
        );
}
